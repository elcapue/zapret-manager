using ZapretManager.App.Core;

namespace ZapretManager.App.Services;

public enum UpdateApplyStatus
{
    Applied,
    NoZipAsset,
    HashMismatch,
    InvalidPackage,
    Failed
}

public sealed record UpdateApplyResult(UpdateApplyStatus Status, string Message)
{
    public bool IsSuccess => Status == UpdateApplyStatus.Applied;
}

public sealed record UpdatePrepareResult(
    UpdateApplyStatus Status,
    string Message,
    PreparedUpdate? PreparedUpdate)
{
    public bool IsSuccess => PreparedUpdate is not null;
}

public sealed class PreparedUpdate : IDisposable
{
    private readonly string _workDirectory;

    internal PreparedUpdate(string workDirectory, string packageRoot, GitHubReleaseInfo release)
    {
        _workDirectory = workDirectory;
        PackageRoot = packageRoot;
        Release = release;
    }

    internal string PackageRoot { get; }

    internal GitHubReleaseInfo Release { get; }

    public void Dispose()
    {
        UpdateService.TryDeleteDirectoryIfExists(_workDirectory);
    }
}
