using ZapretManager.App.Core;

namespace ZapretManager.App.Services;

public sealed record RuntimeUpdateOutcome(bool IsSuccess, string Message);

/// <summary>Применяет обновление и подтверждает его после запуска, если Zapret до обновления работал.</summary>
public sealed class RuntimeUpdateCoordinator(
    UpdateService updateService,
    AppConfig config,
    ConfigService configService,
    Func<bool> isManagedProcessRunning,
    Func<bool> hasRuntimeProcesses,
    Func<ZapretActionKind, Task<ZapretActionResponse>> executeActionAsync)
{
    public async Task<RuntimeUpdateOutcome> ApplyAsync(PreparedUpdate update)
    {
        var comparison = UpdateCheckService.Compare(config.LastKnownVersion, update.Release);
        if (comparison.Availability == UpdateAvailability.UpToDate)
        {
            return new RuntimeUpdateOutcome(true, "Обновление уже не требуется. Установлена такая же или более новая версия.");
        }

        var wasRunning = isManagedProcessRunning();
        if (!wasRunning && hasRuntimeProcesses())
        {
            return Failed("Обновление остановлено: текущий runtime использует внешний процесс zapret. Закройте его и повторите обновление.");
        }

        var previousStrategy = config.SelectedStrategy;
        var hasSelectedStrategy = StrategyService.DiscoverStrategies(update.PackageRoot, previousStrategy)
            .Any(strategy => strategy.IsSelected);
        if (wasRunning && !hasSelectedStrategy)
        {
            var reason = previousStrategy is null
                ? "Текущая стратегия не выбрана."
                : $"В Flowseal {update.Release.TagName} нет стратегии «{previousStrategy}».";
            return Failed(
                reason + " Текущий Zapret продолжает работать. Выберите другую стратегию или выключите Zapret и повторите обновление.");
        }

        RuntimeReplacement replacement;
        try
        {
            replacement = await Task.Run(() => updateService.StageReplacement(update));
        }
        catch (Exception ex)
        {
            return Failed("Не удалось подготовить обновление Zapret. " + ex.Message);
        }

        if (wasRunning)
        {
            var stop = await ExecuteAsync(ZapretActionKind.Stop);
            if (!stop.IsSuccess)
            {
                var message = "Не удалось остановить Zapret перед обновлением. " + stop.Message;
                return isManagedProcessRunning() ? Failed(message) : await RestartPreviousAsync(message);
            }
        }

        // Процессы могли измениться, пока подготавливался пакет или останавливался Zapret.
        if (hasRuntimeProcesses())
        {
            return Failed("Обновление отменено: файлы Zapret используются запущенным процессом. Закройте его и повторите обновление.");
        }

        try
        {
            await Task.Run(replacement.Activate);
        }
        catch (Exception ex)
        {
            var message = "Не удалось заменить пакет Zapret. " + ex.Message;
            return wasRunning ? await RestartPreviousAsync(message) : Failed(message);
        }

        ZapretActionResponse? start = null;
        if (wasRunning)
        {
            start = await ExecuteAsync(ZapretActionKind.Start);
            if (!start.IsSuccess)
            {
                return await RollBackAsync(replacement, wasRunning, "Новый Zapret не запустился. " + start.Message);
            }
        }

        var previousVersion = config.LastKnownVersion;
        var strategyRemoved = previousStrategy is not null && !hasSelectedStrategy;
        config.LastKnownVersion = update.Release.TagName;
        if (strategyRemoved)
        {
            config.SelectedStrategy = null;
        }

        try
        {
            await Task.Run(() => configService.Save(config));
        }
        catch (Exception ex)
        {
            config.LastKnownVersion = previousVersion;
            config.SelectedStrategy = previousStrategy;
            return await RollBackAsync(replacement, wasRunning, "Не удалось сохранить настройки обновления. " + ex.Message);
        }

        var backupWarning = await Task.Run(replacement.SaveBackup);
        var appliedMessage = UpdateService.AppliedMessage(update, backupWarning);
        if (strategyRemoved)
        {
            appliedMessage += $"\nСтратегии «{previousStrategy}» больше нет. Выберите новую в менеджере.";
        }
        else if (start is not null)
        {
            appliedMessage += "\n" + start.Message;
        }

        return new RuntimeUpdateOutcome(true, appliedMessage);
    }

    private async Task<RuntimeUpdateOutcome> RollBackAsync(RuntimeReplacement replacement, bool wasRunning, string reason)
    {
        if (isManagedProcessRunning())
        {
            var stop = await ExecuteAsync(ZapretActionKind.Stop);
            if (!stop.IsSuccess && isManagedProcessRunning())
            {
                return Failed(reason + "\nНе удалось остановить Zapret для отката. " + stop.Message +
                    "\nСтарая копия сохранена в папке backups.");
            }
        }

        if (hasRuntimeProcesses())
        {
            return Failed(reason + "\nОткат остановлен: файлы используются запущенным процессом." +
                "\nСтарая копия сохранена в папке backups.");
        }

        try
        {
            await Task.Run(replacement.RollBack);
        }
        catch (Exception ex)
        {
            return Failed(reason + "\n" + ex.Message);
        }

        var message = reason + "\nПредыдущий пакет Zapret восстановлен.";
        return wasRunning ? await RestartPreviousAsync(message) : Failed(message);
    }

    private async Task<RuntimeUpdateOutcome> RestartPreviousAsync(string message)
    {
        var restart = await ExecuteAsync(ZapretActionKind.Start);
        return Failed(message + (restart.IsSuccess
            ? "\nПредыдущий Zapret снова работает."
            : "\nНе удалось запустить предыдущий Zapret. " + restart.Message));
    }

    private async Task<ZapretActionResponse> ExecuteAsync(ZapretActionKind action)
    {
        try
        {
            return await executeActionAsync(action);
        }
        catch (Exception ex)
        {
            return new ZapretActionResponse(ZapretActionOutcome.Failed, ex.Message);
        }
    }

    private static RuntimeUpdateOutcome Failed(string message) => new(false, message);
}
