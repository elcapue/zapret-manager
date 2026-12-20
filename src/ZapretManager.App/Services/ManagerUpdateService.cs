using System.Text.RegularExpressions;
using ZapretManager.App.Core;

namespace ZapretManager.App.Services;

public sealed record ManagerUpdateCheck(
    bool IsAvailable,
    string CurrentVersion,
    string LatestVersion,
    ReleaseAssetInfo? Asset);

/// <summary>
/// Обновление самого Zapret Manager из релизов его репозитория. Новый exe скачивается рядом,
/// проверяется по обязательному SHA-256 из релиза и подменяет текущий через <see cref="ExecutableReplacer"/>.
/// </summary>
public sealed class ManagerUpdateService
{
    public const string LatestReleaseUrl = "https://api.github.com/repos/elcapue/zapret-manager/releases/latest";

    // Имя ассета задаёт workflow релиза: ZapretManager-<версия>-win-x64.exe.
    private static readonly Regex AssetNamePattern = new(
        "^ZapretManager-[0-9A-Za-z.\\-]+-win-x64\\.exe$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly HttpClient _httpClient;

    public ManagerUpdateService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public static string CurrentVersion { get; } =
        FormatVersion(typeof(ManagerUpdateService).Assembly.GetName().Version ?? new Version(0, 0, 0));

    // У обычных выпусков тег из трёх чисел, у исправлений есть ещё и номер ревизии.
    internal static string FormatVersion(Version version) =>
        version.Revision == 0 ? version.ToString(3) : version.ToString();

    public async Task<ManagerUpdateCheck> CheckAsync(CancellationToken cancellationToken)
    {
        var release = await new GitHubReleaseClient(_httpClient, LatestReleaseUrl)
            .GetLatestReleaseAsync(cancellationToken)
            .ConfigureAwait(false);
        return Evaluate(release, CurrentVersion);
    }

    internal static ManagerUpdateCheck Evaluate(GitHubReleaseInfo release, string currentVersion)
    {
        var latestVersion = release.TagName.Trim().TrimStart('v', 'V');
        var asset = release.Assets.FirstOrDefault(candidate => AssetNamePattern.IsMatch(candidate.Name));
        var isAvailable = asset is not null
            && Version.TryParse(latestVersion, out _)
            && UpdateCheckService.IsNewer(latestVersion, currentVersion);
        return new ManagerUpdateCheck(isAvailable, currentVersion, latestVersion, asset);
    }

    /// <summary>Скачивает новый exe во временную папку. Без совпадающего SHA-256 файл не сохраняется.</summary>
    public async Task<string> DownloadAsync(
        ReleaseAssetInfo asset, string temporaryDirectory, CancellationToken cancellationToken,
        IProgress<UpdatePreparationProgress>? progress = null)
    {
        Directory.CreateDirectory(temporaryDirectory);
        var path = Path.Combine(temporaryDirectory, "zapret-manager-update-" + Guid.NewGuid().ToString("N") + ".exe");
        try
        {
            await UpdateAssetDownload.SaveAsync(_httpClient, asset.DownloadUrl, path, progress, cancellationToken)
                .ConfigureAwait(false);
            progress?.Report(new(UpdatePreparationStage.Verifying));
            if (!await ReleaseDigest.MatchesFileAsync(path, asset.Digest, cancellationToken, required: true)
                    .ConfigureAwait(false))
            {
                throw new InvalidDataException("Контрольная сумма скачанного файла не совпала с релизом — обновление отменено.");
            }

            return path;
        }
        catch
        {
            UpdateAssetDownload.TryDelete(path);
            throw;
        }
    }
}
