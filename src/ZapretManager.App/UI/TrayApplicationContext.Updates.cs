using ZapretManager.App.Core;
using ZapretManager.App.Services;

namespace ZapretManager.App.UI;

public sealed partial class TrayApplicationContext
{
    private static readonly TimeSpan AutostartUpdateCheckDelay = TimeSpan.FromMinutes(1);
    private CancellationTokenSource? _updateCancellation;
    private bool _manualUpdate;

    private async void ScheduleAutomaticUpdateCheck(TimeSpan delay)
    {
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay);
        }

        if (_exitInProgress)
        {
            return;
        }

        await CheckUpdatesAsync(isAutomaticStartupCheck: true);
    }

    /// <summary>
    /// Ручная проверка ведёт диалогами до установки. Автоматическая ничего не спрашивает модально:
    /// о новой версии сообщает уведомление, клик по которому запускает ручной сценарий.
    /// Сначала проверяется сам менеджер, затем zapret (Flowseal).
    /// </summary>
    private async Task CheckUpdatesAsync(bool isAutomaticStartupCheck = false)
    {
        if (_exitInProgress)
        {
            return;
        }

        if (_updateCancellation is not null)
        {
            if (isAutomaticStartupCheck)
            {
                return;
            }

            if (_manualUpdate)
            {
                ShowWindow();
                return;
            }

            // Ручному запросу нужен собственный результат и подтверждение установки.
            _updateCancellation.Cancel();
        }

        using var operation = new CancellationTokenSource();
        _updateCancellation = operation;
        _manualUpdate = !isAutomaticStartupCheck;
        try
        {
            if (_manualUpdate)
            {
                ShowWindow();
                _mainForm.SetUpdateProgress("Проверяем обновления…");
            }

            await CheckAvailableUpdatesAsync(isAutomaticStartupCheck, operation.Token);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
        }
        finally
        {
            if (_updateCancellation == operation)
            {
                _updateCancellation = null;
                if (_manualUpdate && !_isExiting)
                {
                    _mainForm.ClearUpdateProgress();
                }
            }
        }
    }

    private async Task CheckAvailableUpdatesAsync(bool isAutomaticStartupCheck, CancellationToken cancellationToken)
    {
        using var httpClient = new HttpClient();
        var managerOutcome = await CheckManagerUpdateAsync(httpClient, isAutomaticStartupCheck, cancellationToken);
        if (managerOutcome == ManagerUpdateOutcome.Offered)
        {
            return;
        }

        GitHubReleaseInfo release;
        UpdateCheckResult result;
        try
        {
            release = await new GitHubReleaseClient(httpClient).GetLatestReleaseAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            result = UpdateCheckService.Compare(_config.LastKnownVersion, release);
        }
        catch (Exception ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _logger.Error("Update check failed.", ex);
            if (!isAutomaticStartupCheck)
            {
                var target = managerOutcome == ManagerUpdateOutcome.Unknown ? "обновления" : "обновление zapret (Flowseal)";
                ThemedMessageBox.Show($"Не удалось проверить {target}.\n\n{ex.Message}", "Zapret Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            return;
        }

        if (result.Availability == UpdateAvailability.UpToDate)
        {
            if (UpdateNotificationPolicy.ShouldShowMessage(result.Availability, isAutomaticStartupCheck))
            {
                _notifications.ShowInformation(managerOutcome == ManagerUpdateOutcome.Unknown
                    ? "Для Flowseal обновлений нет. Не удалось проверить версию Zapret Manager."
                    : "Обновлений не найдено.");
            }

            return;
        }

        if (isAutomaticStartupCheck)
        {
            _logger.Info($"Update available: {result.CurrentVersion} -> {result.LatestVersion}.");
            _notifications.ShowInformation(
                $"Доступна версия zapret (Flowseal) {result.LatestVersion}. Нажмите, чтобы обновить.",
                () => _ = CheckUpdatesAsync());
            return;
        }

        await InstallUpdateAsync(httpClient, release, result, cancellationToken);
    }

    private async Task InstallUpdateAsync(
        HttpClient httpClient, GitHubReleaseInfo release, UpdateCheckResult result, CancellationToken cancellationToken)
    {
        try
        {
            if (result.ZipAsset is null)
            {
                ThemedMessageBox.Show(
                    BuildUpdateMessage(result) + "\n\nВ релизе нет ZIP-файла для установки.",
                    "Zapret Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            var confirmation = ThemedMessageBox.Show(
                BuildUpdateMessage(result) + "\n\nСкачать и установить это обновление?",
                "Zapret Manager",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirmation != DialogResult.Yes)
            {
                return;
            }

            var updateService = new UpdateService(httpClient, _runtimeLayout);
            var prepareResult = await updateService.PrepareUpdateAsync(
                release, cancellationToken, CreatePreparationProgress("Flowseal", cancellationToken));
            using var preparedUpdate = prepareResult.PreparedUpdate;
            cancellationToken.ThrowIfCancellationRequested();
            if (preparedUpdate is null)
            {
                ThemedMessageBox.Show(prepareResult.Message, "Zapret Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (_exitInProgress)
            {
                return;
            }

            if (!await _zapretActionGate.WaitAsync(0))
            {
                _notifications.ShowInformation("Другое действие с zapret уже выполняется.");
                return;
            }

            RuntimeUpdateOutcome outcome;
            try
            {
                _mainForm.SetUpdateProgress("Устанавливаем Flowseal…");
                var coordinator = new RuntimeUpdateCoordinator(
                    updateService,
                    _config,
                    _configService,
                    IsManagedProcessRunning,
                    () => CreateExistingZapretStopService().GetCurrentRuntimeProcesses().Count > 0,
                    action => ExecuteZapretActionAsync(action));
                outcome = await coordinator.ApplyAsync(preparedUpdate);
                _logger.Info("Update: " + outcome.Message.Replace('\n', ' '));
                RefreshUi();
            }
            finally
            {
                _zapretActionGate.Release();
            }

            if (outcome.IsSuccess)
            {
                _notifications.ShowInformation(outcome.Message);
                return;
            }

            ThemedMessageBox.Show(outcome.Message, "Zapret Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _logger.Error("Update install failed.", ex);
            ThemedMessageBox.Show($"Не удалось установить обновление.\n\n{ex.Message}", "Zapret Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private IProgress<UpdatePreparationProgress> CreatePreparationProgress(string product, CancellationToken cancellationToken)
    {
        return new Progress<UpdatePreparationProgress>(progress =>
        {
            if (cancellationToken.IsCancellationRequested || _updateCancellation?.Token != cancellationToken)
            {
                return;
            }

            switch (progress.Stage)
            {
                case UpdatePreparationStage.Downloading when progress.TotalBytes is > 0:
                    var percent = (int)Math.Clamp(100.0 * progress.DownloadedBytes / progress.TotalBytes.Value, 0, 100);
                    _mainForm.SetUpdateProgress($"Скачиваем {product}…", percent);
                    break;
                case UpdatePreparationStage.Downloading when progress.DownloadedBytes > 0:
                    var megabytes = progress.DownloadedBytes / (1024.0 * 1024);
                    _mainForm.SetUpdateProgress($"Скачиваем {product}… {megabytes:0.0} МБ");
                    break;
                case UpdatePreparationStage.Downloading:
                    _mainForm.SetUpdateProgress($"Скачиваем {product}…");
                    break;
                case UpdatePreparationStage.Verifying:
                    _mainForm.SetUpdateProgress($"Проверяем файл {product}…");
                    break;
                case UpdatePreparationStage.Extracting:
                    _mainForm.SetUpdateProgress($"Распаковываем {product}…");
                    break;
            }
        });
    }

    private static string BuildUpdateMessage(UpdateCheckResult result)
    {
        var status = result.Availability switch
        {
            UpdateAvailability.UpToDate => "Установлена последняя версия zapret (Flowseal).",
            UpdateAvailability.UpdateAvailable => "Доступна новая версия zapret (Flowseal).",
            UpdateAvailability.UnknownCurrentVersion => "Текущая версия zapret (Flowseal) неизвестна.",
            _ => "Статус обновления zapret (Flowseal) неизвестен."
        };

        return result.Availability == UpdateAvailability.UpToDate
            ? status
            : $"{status}\nОбновятся ядро zapret и стратегии Flowseal.\n\n" +
              $"Текущая версия: {result.CurrentVersion}\nНовая версия: {result.LatestVersion}";
    }
}
