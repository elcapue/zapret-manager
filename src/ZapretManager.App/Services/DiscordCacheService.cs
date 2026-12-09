using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ZapretManager.App.Services;

public sealed record DiscordCacheClearResult(
    IReadOnlyList<string> Cleared,
    IReadOnlyList<string> Launching,
    IReadOnlyList<string> Failures)
{
    public bool FoundAny => Cleared.Count + Failures.Count > 0;

    public bool IsSuccess => FoundAny && Failures.Count == 0;

    public string Message
    {
        get
        {
            if (!FoundAny)
            {
                return "Discord не найден.";
            }

            var lines = new List<string>();
            if (Cleared.Count > 0)
            {
                lines.Add($"Кеш очищен: {string.Join(", ", Cleared)}.");
            }

            if (Launching.Count > 0)
            {
                lines.Add($"Запускается: {string.Join(", ", Launching)}.");
            }

            lines.AddRange(Failures);
            return string.Join("\n", lines);
        }
    }
}

/// <summary>
/// Очистка кеша Discord — то же, что делает Flowseal service.bat: закрыть клиент и удалить
/// Cache, Code Cache и GPUCache. Настройки, вход в аккаунт и локальные данные не затрагиваются.
/// После смены стратегии это помогает Discord, который «завис» на старых ответах.
/// </summary>
public sealed class DiscordCacheService
{
    internal static readonly IReadOnlyList<DiscordInstallation> Installations =
    [
        new("discord", "Discord", "Discord"),
        new("discordptb", "DiscordPTB", "Discord PTB"),
        new("discordcanary", "DiscordCanary", "Discord Canary"),
        new("discorddevelopment", "DiscordDevelopment", "Discord Development")
    ];

    internal static readonly IReadOnlyList<string> CacheFolders = ["Cache", "Code Cache", "GPUCache"];

    private readonly string _appDataDirectory;
    private readonly string _localAppDataDirectory;
    private readonly Func<string, CloseResult> _closeProcesses;
    private readonly Action<string, string> _launchClient;
    private readonly TimeSpan _retryDelay;

    public DiscordCacheService()
        : this(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            CloseProcesses,
            LaunchFromDesktop,
            TimeSpan.FromMilliseconds(500))
    {
    }

    internal DiscordCacheService(
        string appDataDirectory,
        string localAppDataDirectory,
        Func<string, CloseResult> closeProcesses,
        Action<string, string> launchClient,
        TimeSpan retryDelay)
    {
        _appDataDirectory = appDataDirectory;
        _localAppDataDirectory = localAppDataDirectory;
        _closeProcesses = closeProcesses;
        _launchClient = launchClient;
        _retryDelay = retryDelay;
    }

    public DiscordCacheClearResult Clear()
    {
        var cleared = new List<string>();
        var launching = new List<string>();
        var failures = new List<string>();
        var restart = new List<DiscordInstallation>();
        DiscordInstallation? preferred = null;
        var clientWasRunning = false;

        foreach (var installation in Installations)
        {
            var dataDirectory = Path.Combine(_appDataDirectory, installation.DataFolder);
            var installed = File.Exists(GetUpdaterPath(installation));
            if (!installed && !Directory.Exists(dataDirectory))
            {
                continue;
            }

            var closeResult = _closeProcesses(installation.ProcessName);
            clientWasRunning |= closeResult != CloseResult.NotRunning;
            if (closeResult == CloseResult.Failed)
            {
                failures.Add($"{installation.DisplayName}: не удалось закрыть клиент.");
                continue;
            }

            if (closeResult == CloseResult.Closed)
            {
                restart.Add(installation);
            }

            var failedFolders = CacheFolders
                .Select(folder => Path.Combine(dataDirectory, folder))
                .Where(path => !TryDeleteDirectory(path))
                .Select(Path.GetFileName)
                .ToArray();
            if (failedFolders.Length == 0)
            {
                cleared.Add(installation.DisplayName);
                if (installed)
                {
                    preferred ??= installation;
                }
            }
            else
            {
                failures.Add($"{installation.DisplayName}: не удалось удалить {string.Join(", ", failedFolders)}.");
            }
        }

        if (!clientWasRunning && preferred is not null)
        {
            restart.Add(preferred);
        }
        else if (!clientWasRunning && cleared.Count > 0)
        {
            failures.Add("Не найден установленный клиент Discord для запуска.");
        }

        foreach (var installation in restart)
        {
            try
            {
                var updater = GetUpdaterPath(installation);
                if (!File.Exists(updater))
                {
                    throw new FileNotFoundException("Не найден Update.exe.");
                }

                _launchClient(updater, $"--processStart {installation.ProcessName}.exe");
                launching.Add(installation.DisplayName);
            }
            catch (Exception ex)
            {
                failures.Add($"{installation.DisplayName}: не удалось запустить клиент. {ex.Message}");
            }
        }

        return new DiscordCacheClearResult(cleared, launching, failures);
    }

    private string GetUpdaterPath(DiscordInstallation installation)
    {
        return Path.Combine(_localAppDataDirectory, installation.ProcessName, "Update.exe");
    }

    private static void LaunchFromDesktop(string executable, string arguments)
    {
        // Запуск через рабочий стол Explorer, чтобы клиент не наследовал права менеджера.
        var shellWindowsType = Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"))!;
        dynamic windows = Activator.CreateInstance(shellWindowsType)!;
        try
        {
            const int desktopWindow = 8; // SWC_DESKTOP
            const int needDispatch = 1; // SWFO_NEEDDISPATCH
            object location = 0;
            object root = 0;
            dynamic? desktop = windows.FindWindowSW(ref location, ref root, desktopWindow, out int _, needDispatch);
            if (desktop is null)
            {
                throw new InvalidOperationException("Не найден рабочий стол Windows.");
            }

            desktop.Document.Application.ShellExecute(executable, arguments, Path.GetDirectoryName(executable), "open", 1);
        }
        finally
        {
            Marshal.ReleaseComObject(windows);
        }
    }

    /// <summary>После закрытия Discord файлы кеша освобождаются не мгновенно — несколько попыток.</summary>
    private bool TryDeleteDirectory(string path)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (!Directory.Exists(path))
            {
                return true;
            }

            try
            {
                Directory.Delete(path, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (_retryDelay > TimeSpan.Zero)
                {
                    Thread.Sleep(_retryDelay);
                }
            }
        }

        return !Directory.Exists(path);
    }

    private static CloseResult CloseProcesses(string processName)
    {
        using var currentProcess = Process.GetCurrentProcess();
        var sessionId = currentProcess.SessionId;
        var result = CloseResult.NotRunning;
        foreach (var process in Process.GetProcessesByName(processName))
        {
            using (process)
            {
                try
                {
                    if (process.SessionId != sessionId)
                    {
                        continue;
                    }

                    process.Kill(entireProcessTree: true);
                    if (!process.WaitForExit(10_000))
                    {
                        result = CloseResult.Failed;
                    }
                    else if (result != CloseResult.Failed)
                    {
                        result = CloseResult.Closed;
                    }
                }
                catch (InvalidOperationException)
                {
                    // Процесс уже завершился.
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    result = CloseResult.Failed;
                }
            }
        }

        return result;
    }

    internal enum CloseResult
    {
        NotRunning,
        Closed,
        Failed
    }

    internal sealed record DiscordInstallation(string DataFolder, string ProcessName, string DisplayName);
}
