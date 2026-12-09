using System.Diagnostics;
using ZapretManager.App.Services;

namespace ZapretManager.App.UI;

public sealed partial class TrayApplicationContext
{
    private enum ManagerUpdateOutcome
    {
        /// <summary>Проверить не удалось (нет сети, у репозитория ещё нет релизов) — это не повод беспокоить пользователя.</summary>
        Unknown,
        UpToDate,
        /// <summary>Об обновлении сообщено или оно установлено — проверку Flowseal откладываем, чтобы не сыпать окнами.</summary>
        Offered
    }

    private async Task<ManagerUpdateOutcome> CheckManagerUpdateAsync(
        HttpClient httpClient, bool isAutomaticStartupCheck, CancellationToken cancellationToken)
    {
        var service = new ManagerUpdateService(httpClient);
        ManagerUpdateCheck check;
        try
        {
            check = await service.CheckAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (Exception ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _logger.Error("Manager update check failed.", ex);
            return ManagerUpdateOutcome.Unknown;
        }

        if (!check.IsAvailable)
        {
            return ManagerUpdateOutcome.UpToDate;
        }

        _logger.Info($"Manager update available: {check.CurrentVersion} -> {check.LatestVersion}.");
        if (isAutomaticStartupCheck)
        {
            _notifications.ShowInformation(
                $"Доступна новая версия Zapret Manager {check.LatestVersion}. Нажмите, чтобы обновить.",
                () => _ = CheckUpdatesAsync());
            return ManagerUpdateOutcome.Offered;
        }

        var confirmation = ThemedMessageBox.ShowAction(
            "Доступна новая версия Zapret Manager.\n\n" +
            $"Текущая версия: {check.CurrentVersion}\nНовая версия: {check.LatestVersion}\n\n" +
            "Менеджер сам перезапустится. zapret продолжит работать.",
            "Zapret Manager",
            "Обновить",
            "Позже",
            MessageBoxIcon.Question);
        if (confirmation == DialogResult.Yes)
        {
            await InstallManagerUpdateAsync(service, check, cancellationToken);
        }

        return ManagerUpdateOutcome.Offered;
    }

    private async Task InstallManagerUpdateAsync(
        ManagerUpdateService service, ManagerUpdateCheck check, CancellationToken cancellationToken)
    {
        string? downloaded = null;
        try
        {
            downloaded = await service.DownloadAsync(check.Asset!, _runtimeLayout.TempDirectory, cancellationToken,
                CreatePreparationProgress("Zapret Manager", cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            if (_exitInProgress)
            {
                return;
            }

            if (!await _zapretActionGate.WaitAsync(0))
            {
                _notifications.ShowInformation("Сейчас выполняется действие с zapret. Обновите менеджер чуть позже.");
                return;
            }

            ApplyManagerUpdate(downloaded, check.LatestVersion);
        }
        catch (Exception ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _logger.Error("Manager update install failed.", ex);
            ThemedMessageBox.Show(
                $"Не удалось обновить Zapret Manager.\n\n{ex.Message}",
                "Zapret Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
        finally
        {
            if (downloaded is not null)
            {
                UpdateAssetDownload.TryDelete(downloaded);
            }
        }
    }

    private void ApplyManagerUpdate(string downloaded, string targetVersion)
    {
        var receipt = new ManagerUpdateReceipt(_runtimeLayout, _logger);
        var started = false;
        try
        {
            var executablePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, InstallPaths.ExecutableName);
            _mainForm.SetUpdateProgress("Устанавливаем Zapret Manager…");
            _mainForm.Update();
            receipt.Begin(targetVersion);
            var previous = ExecutableReplacer.Replace(downloaded, executablePath);

            _mainForm.SetUpdateProgress("Перезапускаем Zapret Manager…");
            _mainForm.Update();
            started = TryStartUpdatedInstance(executablePath);
            if (!started)
            {
                ExecutableReplacer.RollBack(executablePath, previous);
                throw new InvalidOperationException("Не удалось запустить новую версию. Восстановлена текущая версия.");
            }

            _logger.Info($"Manager update {targetVersion}: waiting for the new instance to finish starting.");
            ExitForManagerUpdate();
        }
        finally
        {
            if (!started)
            {
                receipt.Clear();
            }

            _zapretActionGate.Release();
        }
    }

    internal void NotifyManagerUpdateResult(string targetVersion, string runningVersion, bool installed)
    {
        var message = installed
            ? $"Zapret Manager обновлён до версии {runningVersion}."
            : $"Не удалось подтвердить обновление Zapret Manager до {targetVersion}. Запущена версия {runningVersion}.";
        _logger.Info(message);
        _notifications.ShowInformation(message);
    }

    /// <summary>
    /// Новый процесс наследует права администратора и ждёт, пока этот освободит single-instance mutex
    /// (тот же механизм, что при повышении прав на старте).
    /// </summary>
    private bool TryStartUpdatedInstance(string executablePath)
    {
        try
        {
            var startInfo = new ProcessStartInfo(executablePath)
            {
                UseShellExecute = false,
                WorkingDirectory = AppContext.BaseDirectory
            };
            startInfo.ArgumentList.Add(SingleInstanceService.ElevationHandoffArgument);
            using var process = Process.Start(startInfo);
            return process is not null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            _logger.Error("Updated instance failed to start.", ex);
            return false;
        }
    }

    /// <summary>Выход без остановки zapret: новая версия подхватит запущенный winws.exe.</summary>
    private void ExitForManagerUpdate()
    {
        _exitInProgress = true;
        _strategyAutoSelectionCancellation?.Cancel();
        CompleteExit();
    }
}
