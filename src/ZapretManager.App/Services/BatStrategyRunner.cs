using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using ZapretManager.App.Core;
using ZapretManager.App.Infrastructure;

namespace ZapretManager.App.Services;

public sealed class BatStrategyRunner : IZapretRunner
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StartupPollInterval = TimeSpan.FromMilliseconds(100);
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];
    private static readonly Regex BackgroundStartPattern = new(
        $"""^[ \t]*start[ \t]+("zapret:[^"\r\n]*")[ \t]+/(?:min|b)[ \t]+("%BIN%(?<exe>{string.Join("|", ZapretExecutable.Names.Select(Regex.Escape))})")""",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);

    internal const string LaunchScriptFileName = "zapret-manager-run.cmd";

    private readonly ICommandRunner _commandRunner;
    private readonly AppConfig _config;
    private readonly ProcessSupervisor _processSupervisor;
    private readonly TimeSpan _startupTimeout;
    private readonly TimeSpan _startupPollInterval;

    public BatStrategyRunner(
        ICommandRunner commandRunner,
        AppConfig config,
        IWinwsProcessInspector? processInspector = null,
        TimeSpan? startupTimeout = null,
        TimeSpan? startupPollInterval = null)
    {
        _commandRunner = commandRunner;
        _config = config;
        _processSupervisor = new ProcessSupervisor(processInspector ?? new WinwsProcessInspector(), config);
        _startupTimeout = startupTimeout ?? StartupTimeout;
        _startupPollInterval = startupPollInterval ?? StartupPollInterval;
    }

    public ZapretRunResult Start(StrategyInfo? strategy)
    {
        if (strategy is null)
        {
            return new ZapretRunResult(ZapretRunStatus.NoStrategySelected, "Стратегия не выбрана.");
        }

        if (_processSupervisor.ReconcileManagedProcess() is not null)
        {
            return new ZapretRunResult(
                ZapretRunStatus.AlreadyRunningManaged,
                "zapret уже запущен менеджером.");
        }

        if (_processSupervisor.FindExternalProcesses().Count > 0)
        {
            return new ZapretRunResult(
                ZapretRunStatus.AlreadyRunningNotOwned,
                "Обнаружен внешний процесс zapret. Закройте его через исходный launcher или вручную, затем повторите запуск. Менеджер не останавливает чужие процессы автоматически.");
        }

        var runtimeDirectory = Path.GetDirectoryName(strategy.FullPath);
        if (string.IsNullOrWhiteSpace(runtimeDirectory))
        {
            return new ZapretRunResult(ZapretRunStatus.CommandFailed, "Не удалось определить папку runtime для выбранной стратегии.");
        }

        var launchScript = BuildLaunchScript(strategy.FullPath, out var executableName);
        var winwsPath = executableName is null
            ? ZapretExecutable.FindInRuntime(runtimeDirectory)
            : ZapretExecutable.GetRuntimePath(runtimeDirectory, executableName);
        if (winwsPath is null || !File.Exists(winwsPath))
        {
            return new ZapretRunResult(
                ZapretRunStatus.CommandFailed,
                "В папке runtime\\bin не найден исполняемый файл стратегии: " +
                (executableName ?? string.Join(" или ", ZapretExecutable.Names)) + ".");
        }

        File.WriteAllText(Path.Combine(runtimeDirectory, LaunchScriptFileName), launchScript, Encoding.Latin1);

        var baseline = _processSupervisor.CaptureLaunchBaseline();
        var result = _commandRunner.StartDetached("cmd.exe", "/d /c " + LaunchScriptFileName, runtimeDirectory);
        if (result.ExitCode != 0)
        {
            return new ZapretRunResult(ZapretRunStatus.CommandFailed, result.StandardError);
        }

        if (!WaitForManagedProcess(baseline, winwsPath, strategy.FileName, out var processError))
        {
            return new ZapretRunResult(ZapretRunStatus.CommandFailed, processError);
        }

        return new ZapretRunResult(ZapretRunStatus.Started, $"Запущена стратегия: {strategy.DisplayName}");
    }

    public ZapretRunResult Stop()
    {
        return _processSupervisor.StopManagedProcess();
    }

    public ZapretRunResult Restart(StrategyInfo? strategy)
    {
        var stopResult = Stop();
        if (stopResult.Status is ZapretRunStatus.CommandFailed)
        {
            return stopResult;
        }

        var startResult = Start(strategy);
        return startResult.IsSuccess
            ? new ZapretRunResult(ZapretRunStatus.Restarted, startResult.Message)
            : startResult;
    }

    private bool WaitForManagedProcess(
        IReadOnlyList<WinwsProcessInfo> baseline,
        string winwsPath,
        string strategyFileName,
        out string errorMessage)
    {
        var stopwatch = Stopwatch.StartNew();
        do
        {
            if (_processSupervisor.TryRegisterNewProcess(baseline, winwsPath, strategyFileName, out errorMessage))
            {
                return true;
            }

            if (stopwatch.Elapsed < _startupTimeout && _startupPollInterval > TimeSpan.Zero)
            {
                Thread.Sleep(_startupPollInterval);
            }
        }
        while (stopwatch.Elapsed < _startupTimeout);

        errorMessage = "Не удалось подтвердить запуск zapret за отведённое время. " + errorMessage;
        return false;
    }

    /// <summary>
    /// Готовит копию стратегии, где zapret запускается в фоне (/b) вместо свёрнутого окна (/min).
    /// Копию нужно сохранить рядом со стратегией, потому что она использует %~dp0.
    /// Байты исходника сохраняются как есть (Latin1 — побайтовое преобразование): bat может быть
    /// в UTF-8 или OEM-кодировке, и перекодирование испортило бы кириллицу; UTF-8 BOM отбрасывается,
    /// иначе cmd не распознает первую строку.
    /// </summary>
    internal static string BuildLaunchScript(string strategyPath, out string? executableName)
    {
        var bytes = File.ReadAllBytes(strategyPath);
        var offset = bytes.AsSpan().StartsWith(Utf8Bom) ? Utf8Bom.Length : 0;
        var content = Encoding.Latin1.GetString(bytes, offset, bytes.Length - offset);
        var start = BackgroundStartPattern.Match(content);
        executableName = start.Success ? start.Groups["exe"].Value : null;
        return "@set NO_UPDATE_CHECK=1\r\n" + BackgroundStartPattern.Replace(content, "start $1 /b $2");
    }
}
