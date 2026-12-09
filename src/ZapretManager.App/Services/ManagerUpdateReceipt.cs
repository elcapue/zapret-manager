namespace ZapretManager.App.Services;

internal sealed class ManagerUpdateReceipt(RuntimeLayout layout, IAppLogger logger)
{
    private readonly string _path = Path.Combine(layout.TempDirectory, "manager-update.pending");

    public void Begin(string targetVersion)
    {
        Directory.CreateDirectory(layout.TempDirectory);
        var stagingPath = _path + ".tmp";
        try
        {
            File.WriteAllText(stagingPath, targetVersion);
            File.Move(stagingPath, _path, overwrite: true);
        }
        finally
        {
            UpdateAssetDownload.TryDelete(stagingPath);
        }
    }

    public string? ReadTarget()
    {
        try
        {
            var targetVersion = File.ReadAllText(_path).Trim();
            return Version.TryParse(targetVersion, out _) ? targetVersion : null;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.Error("Could not read the pending manager update.", ex);
            return null;
        }
    }

    public void Clear() => UpdateAssetDownload.TryDelete(_path);

    public static bool IsTargetVersion(string targetVersion, string runningVersion) =>
        string.Equals(targetVersion, runningVersion, StringComparison.OrdinalIgnoreCase);
}
