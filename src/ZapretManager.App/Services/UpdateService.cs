using System.IO.Compression;
using ZapretManager.App.Core;

namespace ZapretManager.App.Services;

public sealed class UpdateService
{
    private static readonly string[] PreservedRelativePaths =
    [
        "lists/list-general-user.txt",
        "lists/list-exclude-user.txt",
        "lists/ipset-exclude-user.txt",
        "utils/game_filter.enabled",
        "utils/check_updates.enabled",
        "utils/youtube_ws.enabled",
        "bin/ACTIVE_DISCORD_UDP.bin",
        "bin/ACTIVE_GAME_UDP.bin"
    ];

    private readonly HttpClient _httpClient;
    private readonly RuntimeLayout _layout;

    public UpdateService(HttpClient httpClient, RuntimeLayout layout)
    {
        _httpClient = httpClient;
        _layout = layout;
    }

    public async Task<UpdateApplyResult> ApplyUpdateAsync(
        GitHubReleaseInfo release,
        AppConfig config,
        CancellationToken cancellationToken)
    {
        var prepareResult = await PrepareUpdateAsync(release, cancellationToken).ConfigureAwait(false);
        using var preparedUpdate = prepareResult.PreparedUpdate;
        return preparedUpdate is null
            ? new UpdateApplyResult(prepareResult.Status, prepareResult.Message)
            : ApplyPreparedUpdate(preparedUpdate, config);
    }

    public async Task<UpdatePrepareResult> PrepareUpdateAsync(
        GitHubReleaseInfo release,
        CancellationToken cancellationToken,
        IProgress<UpdatePreparationProgress>? progress = null)
    {
        if (release.ZipAsset is null)
        {
            return new UpdatePrepareResult(
                UpdateApplyStatus.NoZipAsset,
                "В релизе не найден ZIP asset.",
                null);
        }

        string? workDirectory = null;
        try
        {
            _layout.EnsureDirectories();
            workDirectory = Path.Combine(_layout.TempDirectory, "update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(workDirectory);
            var zipPath = Path.Combine(workDirectory, "release.zip");
            await UpdateAssetDownload.SaveAsync(_httpClient, release.ZipAsset.DownloadUrl, zipPath, progress, cancellationToken)
                .ConfigureAwait(false);

            progress?.Report(new(UpdatePreparationStage.Verifying));
            if (!await ReleaseDigest.MatchesFileAsync(zipPath, release.ZipAsset.Digest, cancellationToken).ConfigureAwait(false))
            {
                return new UpdatePrepareResult(
                    UpdateApplyStatus.HashMismatch,
                    "SHA256 скачанного архива не совпал с digest релиза.",
                    null);
            }

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new(UpdatePreparationStage.Extracting));
            var extractDirectory = Path.Combine(workDirectory, "package");
            Directory.CreateDirectory(extractDirectory);
            ZipFile.ExtractToDirectory(zipPath, extractDirectory);

            var packageRoot = FindValidPackageRoot(extractDirectory, out var missingItems);
            if (packageRoot is null)
            {
                return new UpdatePrepareResult(
                    UpdateApplyStatus.InvalidPackage,
                    $"Архив Flowseal {release.TagName} несовместим с менеджером.\n\n" +
                    $"Не найдены обязательные файлы: {string.Join(", ", missingItems)}.\n\n" +
                    "Обновление не установлено.",
                    null);
            }

            var preparedUpdate = new PreparedUpdate(workDirectory, packageRoot, release);
            workDirectory = null;
            return new UpdatePrepareResult(
                UpdateApplyStatus.Applied,
                $"Обновление до {release.TagName} скачано и проверено.",
                preparedUpdate);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Отмена — не ошибка скачивания: вызывающий код сам решает, как её показать.
            throw;
        }
        catch (Exception ex)
        {
            return new UpdatePrepareResult(UpdateApplyStatus.Failed, ex.Message, null);
        }
        finally
        {
            if (workDirectory is not null)
            {
                TryDeleteDirectoryIfExists(workDirectory);
            }
        }
    }

    public UpdateApplyResult ApplyPreparedUpdate(PreparedUpdate preparedUpdate, AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(preparedUpdate);

        try
        {
            var replacement = StageReplacement(preparedUpdate);
            replacement.Activate();
            var backupWarning = replacement.SaveBackup();
            config.LastKnownVersion = preparedUpdate.Release.TagName;
            return new UpdateApplyResult(
                UpdateApplyStatus.Applied,
                AppliedMessage(preparedUpdate, backupWarning));
        }
        catch (Exception ex)
        {
            return new UpdateApplyResult(UpdateApplyStatus.Failed, ex.Message);
        }
    }

    internal RuntimeReplacement StageReplacement(PreparedUpdate preparedUpdate)
    {
        PreserveUserFiles(preparedUpdate.PackageRoot);
        if (IpsetListMode.Detect(_layout.RuntimeDirectory) is { } mode)
        {
            IpsetListMode.Apply(preparedUpdate.PackageRoot, mode);
        }

        return new RuntimeReplacement(_layout, preparedUpdate.PackageRoot);
    }

    internal static string AppliedMessage(PreparedUpdate preparedUpdate, string? backupWarning) =>
        $"Обновление до {preparedUpdate.Release.TagName} установлено." +
        (backupWarning is null ? string.Empty : "\n" + backupWarning);

    private static string? FindValidPackageRoot(string extractDirectory, out IReadOnlyList<string> missingItems)
    {
        missingItems = RuntimeValidator.Validate(extractDirectory).MissingItems;
        if (missingItems.Count == 0)
        {
            return extractDirectory;
        }

        foreach (var directory in Directory.EnumerateDirectories(extractDirectory))
        {
            var validation = RuntimeValidator.Validate(directory);
            if (validation.IsComplete)
            {
                return directory;
            }

            if (validation.MissingItems.Count < missingItems.Count)
            {
                missingItems = validation.MissingItems;
            }
        }

        return null;
    }

    private void PreserveUserFiles(string stagedDirectory)
    {
        foreach (var relativePath in PreservedRelativePaths)
        {
            var source = CombineRelative(_layout.RuntimeDirectory, relativePath);
            if (!File.Exists(source))
            {
                continue;
            }

            var target = CombineRelative(stagedDirectory, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, overwrite: true);
        }
    }

    private static string CombineRelative(string root, string relativePath)
    {
        return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
    }

    internal static void TryDeleteDirectoryIfExists(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Очистка temp не должна отменять уже применённое обновление или rollback.
        }
    }
}
