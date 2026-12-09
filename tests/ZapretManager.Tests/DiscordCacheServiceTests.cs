using ZapretManager.App.Services;
using CloseResult = ZapretManager.App.Services.DiscordCacheService.CloseResult;

namespace ZapretManager.Tests;

public sealed class DiscordCacheServiceTests
{
    [Fact]
    public void Clear_DeletesOnlyCacheFoldersAndRestartsPreviouslyRunningClient()
    {
        var appData = Directory.CreateTempSubdirectory("zapret-discord-test-").FullName;
        var stable = CreateInstallation(appData, "discord");
        var canary = CreateInstallation(appData, "discordcanary");
        CreateUpdater(appData, "Discord");
        var canaryUpdater = CreateUpdater(appData, "DiscordCanary");
        var closed = new List<string>();
        var launches = new List<(string, string)>();
        var service = new DiscordCacheService(appData, appData, name =>
        {
            closed.Add(name);
            return name == "DiscordCanary" ? CloseResult.Closed : CloseResult.NotRunning;
        }, (path, args) =>
        {
            Assert.False(Directory.Exists(Path.Combine(canary, "Cache")));
            launches.Add((path, args));
        }, TimeSpan.Zero);

        var result = service.Clear();

        Assert.True(result.IsSuccess);
        Assert.Equal(["Discord", "Discord Canary"], result.Cleared);
        Assert.Equal(["Discord", "DiscordCanary"], closed);
        Assert.Equal(["Discord Canary"], result.Launching);
        Assert.Equal([(canaryUpdater, "--processStart DiscordCanary.exe")], launches);
        foreach (var dataDirectory in new[] { stable, canary })
        {
            Assert.False(Directory.Exists(Path.Combine(dataDirectory, "Cache")));
            Assert.False(Directory.Exists(Path.Combine(dataDirectory, "Code Cache")));
            Assert.False(Directory.Exists(Path.Combine(dataDirectory, "GPUCache")));
            Assert.True(File.Exists(Path.Combine(dataDirectory, "settings.json")));
            Assert.True(Directory.Exists(Path.Combine(dataDirectory, "Local Storage")));
        }
    }

    [Fact]
    public void Clear_WhenNoClientWasRunning_OpensOnlyStableDiscord()
    {
        var appData = Directory.CreateTempSubdirectory("zapret-discord-test-").FullName;
        var stable = CreateUpdater(appData, "Discord");
        CreateUpdater(appData, "DiscordPTB");
        var launches = new List<string>();
        var service = new DiscordCacheService(appData, appData, _ => CloseResult.NotRunning,
            (path, _) => launches.Add(path), TimeSpan.Zero);

        var result = service.Clear();

        Assert.True(result.IsSuccess);
        Assert.Equal(["Discord"], result.Launching);
        Assert.Equal([stable], launches);
    }

    [Fact]
    public void Clear_WhenLaunchFails_ReportsItSeparatelyFromCleanup()
    {
        var appData = Directory.CreateTempSubdirectory("zapret-discord-test-").FullName;
        CreateInstallation(appData, "discord");
        CreateUpdater(appData, "Discord");
        var service = new DiscordCacheService(appData, appData, _ => CloseResult.Closed,
            (_, _) => throw new InvalidOperationException("Explorer недоступен."), TimeSpan.Zero);

        var result = service.Clear();

        Assert.Equal(["Discord"], result.Cleared);
        Assert.Empty(result.Launching);
        Assert.Contains("не удалось запустить", Assert.Single(result.Failures));
    }

    [Fact]
    public void Clear_WhenClientCannotBeClosed_KeepsItsCacheAndReportsFailure()
    {
        var appData = Directory.CreateTempSubdirectory("zapret-discord-test-").FullName;
        var stable = CreateInstallation(appData, "discord");
        var service = new DiscordCacheService(appData, appData, _ => CloseResult.Failed,
            (_, _) => throw new InvalidOperationException(), TimeSpan.Zero);

        var result = service.Clear();

        Assert.False(result.IsSuccess);
        Assert.Single(result.Failures);
        Assert.Contains("не удалось закрыть", result.Message);
        Assert.True(Directory.Exists(Path.Combine(stable, "Cache")));
    }

    [Fact]
    public void Clear_WhenDiscordIsMissing_DoesNothing()
    {
        var appData = Directory.CreateTempSubdirectory("zapret-discord-test-").FullName;
        var service = new DiscordCacheService(appData, appData, _ => throw new InvalidOperationException(),
            (_, _) => throw new InvalidOperationException(), TimeSpan.Zero);

        var result = service.Clear();
        Assert.False(result.FoundAny);
        Assert.Equal("Discord не найден.", result.Message);
    }

    private static string CreateUpdater(string appData, string installation)
    {
        var directory = Directory.CreateDirectory(Path.Combine(appData, installation));
        var path = Path.Combine(directory.FullName, "Update.exe");
        File.WriteAllText(path, string.Empty);
        return path;
    }

    private static string CreateInstallation(string appData, string folder)
    {
        var dataDirectory = Path.Combine(appData, folder);
        foreach (var cacheFolder in new[] { "Cache", "Code Cache", "GPUCache" })
        {
            Directory.CreateDirectory(Path.Combine(dataDirectory, cacheFolder, "nested"));
            File.WriteAllText(Path.Combine(dataDirectory, cacheFolder, "nested", "data_0"), "cache");
        }

        Directory.CreateDirectory(Path.Combine(dataDirectory, "Local Storage"));
        File.WriteAllText(Path.Combine(dataDirectory, "settings.json"), "{}");
        return dataDirectory;
    }
}
