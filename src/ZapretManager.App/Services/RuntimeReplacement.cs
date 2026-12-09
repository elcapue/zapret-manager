namespace ZapretManager.App.Services;

/// <summary>Заменяет подготовленный пакет переименованием каталогов. Старая копия живёт до подтверждения.</summary>
internal sealed class RuntimeReplacement
{
    private readonly string _runtime;
    private readonly string _staged;
    private readonly string _pendingBackup;
    private readonly string _previousBackup;
    private readonly string _retiredBackup;
    private bool _hasBackup;

    public RuntimeReplacement(RuntimeLayout layout, string staged)
    {
        _runtime = layout.RuntimeDirectory;
        _staged = staged;
        var id = Guid.NewGuid().ToString("N");
        _pendingBackup = Path.Combine(layout.BackupsDirectory, "runtime-pending-" + id);
        _previousBackup = Path.Combine(layout.BackupsDirectory, "runtime-previous");
        _retiredBackup = Path.Combine(layout.BackupsDirectory, "runtime-older-" + id);
    }

    public void Activate()
    {
        if (Directory.Exists(_runtime))
        {
            if (Directory.EnumerateFileSystemEntries(_runtime).Any())
            {
                Directory.Move(_runtime, _pendingBackup);
                _hasBackup = true;
            }
            else
            {
                Directory.Delete(_runtime);
            }
        }

        try
        {
            Directory.Move(_staged, _runtime);
        }
        catch (Exception ex) when (_hasBackup)
        {
            try
            {
                Directory.Move(_pendingBackup, _runtime);
            }
            catch (Exception restoreError)
            {
                throw RestoreFailed(ex.Message, restoreError);
            }

            throw;
        }
    }

    public void RollBack()
    {
        // Перемещение быстрее удаления и сохраняет данные пакета до восстановления старой копии.
        try
        {
            Directory.Move(_runtime, _staged);
            if (_hasBackup)
            {
                Directory.Move(_pendingBackup, _runtime);
            }
        }
        catch (Exception ex)
        {
            throw RestoreFailed("Не удалось вернуть предыдущий runtime.", ex);
        }
    }

    public string? SaveBackup()
    {
        if (!_hasBackup)
        {
            return null;
        }

        try
        {
            if (Directory.Exists(_previousBackup))
            {
                Directory.Move(_previousBackup, _retiredBackup);
            }

            try
            {
                Directory.Move(_pendingBackup, _previousBackup);
            }
            catch
            {
                if (Directory.Exists(_retiredBackup))
                {
                    Directory.Move(_retiredBackup, _previousBackup);
                }

                throw;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Резервная копия сохранена в «{_pendingBackup}». Не удалось переместить её в runtime-previous.";
        }

        UpdateService.TryDeleteDirectoryIfExists(_retiredBackup);
        return null;
    }

    private IOException RestoreFailed(string message, Exception cause)
    {
        var backupMessage = _hasBackup ? $" Старая копия находится в «{_pendingBackup}»." : string.Empty;
        return new IOException($"{message}{backupMessage} {cause.Message}", cause);
    }
}
