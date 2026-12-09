using System.IO.Compression;
using System.Net;
using ZapretManager.App.Core;
using ZapretManager.App.Services;

namespace ZapretManager.Tests;

public sealed class RuntimeUpdateCoordinatorTests
{
    [Fact]
    public async Task ApplyAsync_WhenStopped_ReplacesPackageWithoutStartingZapret()
    {
        using var fixture = new Fixture();

        var outcome = await fixture.ApplyAsync();

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Empty(fixture.Actions);
        Assert.Equal("2.0.0", fixture.SavedConfig.LastKnownVersion);
        Assert.Equal("general.bat", fixture.SavedConfig.SelectedStrategy);
        Assert.Equal("new", fixture.ActivePackage);
        Assert.Equal("old", fixture.BackupPackage);
    }

    [Fact]
    public async Task ApplyAsync_WhenRunning_RecordsVersionAfterNewProcessStarts()
    {
        using var fixture = new Fixture { Running = true };
        fixture.CreatePriorBackup();
        fixture.OnStart = () =>
        {
            Assert.Equal("1.10.4", fixture.SavedConfig.LastKnownVersion);
            Assert.Equal("new", fixture.ActivePackage);
            return Ok();
        };

        var outcome = await fixture.ApplyAsync();

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal([ZapretActionKind.Stop, ZapretActionKind.Start], fixture.Actions);
        Assert.Equal("2.0.0", fixture.SavedConfig.LastKnownVersion);
        Assert.Equal("old", fixture.BackupPackage);
        Assert.Single(Directory.GetDirectories(fixture.Layout.BackupsDirectory));
        Assert.True(fixture.Running);
    }

    [Fact]
    public async Task ApplyAsync_WhenStrategyMissingAndRunning_LeavesOldProcessAndFiles()
    {
        using var fixture = new Fixture { Running = true };
        fixture.CreatePriorBackup();

        var outcome = await fixture.ApplyAsync(releaseStrategy: "general (NEW).bat");

        Assert.False(outcome.IsSuccess);
        Assert.Contains("general.bat", outcome.Message);
        Assert.Empty(fixture.Actions);
        Assert.True(fixture.Running);
        Assert.Equal("old", fixture.ActivePackage);
        Assert.Equal("older", fixture.BackupPackage);
        Assert.Equal("1.10.4", fixture.SavedConfig.LastKnownVersion);
        Assert.Equal("general.bat", fixture.SavedConfig.SelectedStrategy);
    }

    [Fact]
    public async Task ApplyAsync_WhenStrategyMissingAndStopped_AsksForNewStrategy()
    {
        using var fixture = new Fixture();

        var outcome = await fixture.ApplyAsync(releaseStrategy: "general (NEW).bat");

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Contains("Выберите новую", outcome.Message);
        Assert.Equal("2.0.0", fixture.SavedConfig.LastKnownVersion);
        Assert.Null(fixture.SavedConfig.SelectedStrategy);
        Assert.Equal("new", fixture.ActivePackage);
        Assert.Empty(fixture.Actions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplyAsync_WhenNewProcessFails_RestoresAndStartsOldPackage(bool throws)
    {
        using var fixture = new Fixture { Running = true };
        fixture.CreatePriorBackup();
        fixture.OnStart = () =>
        {
            if (fixture.ActivePackage == "old")
            {
                return Ok();
            }

            if (throws)
            {
                throw new IOException("start failed");
            }

            return Failure("start failed");
        };

        var outcome = await fixture.ApplyAsync();

        Assert.False(outcome.IsSuccess);
        Assert.Contains("start failed", outcome.Message);
        Assert.Contains("Предыдущий Zapret снова работает", outcome.Message);
        Assert.Equal([ZapretActionKind.Stop, ZapretActionKind.Start, ZapretActionKind.Start], fixture.Actions);
        Assert.True(fixture.Running);
        Assert.Equal("old", fixture.ActivePackage);
        Assert.Equal("older", fixture.BackupPackage);
        Assert.Equal("1.10.4", fixture.SavedConfig.LastKnownVersion);
        Assert.Equal("general.bat", fixture.SavedConfig.SelectedStrategy);
        Assert.Empty(Directory.GetDirectories(fixture.Layout.BackupsDirectory, "runtime-pending-*"));
    }

    [Fact]
    public async Task ApplyAsync_WhenExternalProcessUsesRuntime_RefusesToUpdate()
    {
        using var fixture = new Fixture { External = true };

        var outcome = await fixture.ApplyAsync();

        Assert.False(outcome.IsSuccess);
        Assert.Contains("внешний процесс zapret", outcome.Message);
        Assert.Empty(fixture.Actions);
        Assert.Equal("old", fixture.ActivePackage);
    }

    [Fact]
    public async Task ApplyAsync_WhenStopFails_LeavesExistingPackage()
    {
        using var fixture = new Fixture { Running = true, StopResult = Failure("busy") };

        var outcome = await fixture.ApplyAsync();

        Assert.False(outcome.IsSuccess);
        Assert.Contains("busy", outcome.Message);
        Assert.Equal([ZapretActionKind.Stop], fixture.Actions);
        Assert.Equal("old", fixture.ActivePackage);
        Assert.Equal("1.10.4", fixture.SavedConfig.LastKnownVersion);
    }

    [Fact]
    public async Task ApplyAsync_WhenUserFilesCannotBeStaged_LeavesOldProcessRunning()
    {
        using var fixture = new Fixture { Running = true };
        var lists = Directory.CreateDirectory(Path.Combine(fixture.Layout.RuntimeDirectory, "lists"));
        var userList = Path.Combine(lists.FullName, "list-general-user.txt");
        File.WriteAllText(userList, "example.org");

        var outcome = await fixture.ApplyAsync(packageFile: "lists");

        Assert.False(outcome.IsSuccess);
        Assert.Contains("Не удалось подготовить обновление", outcome.Message);
        Assert.Empty(fixture.Actions);
        Assert.True(fixture.Running);
        Assert.Equal("old", fixture.ActivePackage);
        Assert.Equal("example.org", File.ReadAllText(userList));
        Assert.Equal("1.10.4", fixture.SavedConfig.LastKnownVersion);
    }

    [Fact]
    public async Task ApplyAsync_WhenPackageAlreadyInstalled_DoesNotReplaceBackup()
    {
        using var fixture = new Fixture { Running = true };
        fixture.Config.LastKnownVersion = "2.0.0";
        fixture.CreatePriorBackup();

        var outcome = await fixture.ApplyAsync();

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Empty(fixture.Actions);
        Assert.Equal("old", fixture.ActivePackage);
        Assert.Equal("older", fixture.BackupPackage);
    }

    [Fact]
    public async Task ApplyAsync_WhenConfigSaveFails_StopsNewProcessAndStartsPreviousPackage()
    {
        using var fixture = new Fixture { Running = true };
        var blockedPath = Path.Combine(fixture.Layout.BaseDirectory, "blocked");
        File.WriteAllText(blockedPath, string.Empty);
        var failingConfig = new ConfigService(Path.Combine(blockedPath, "config.json"));

        var outcome = await fixture.ApplyAsync(configService: failingConfig);

        Assert.False(outcome.IsSuccess);
        Assert.Contains("Не удалось сохранить настройки обновления", outcome.Message);
        Assert.Equal(
            [ZapretActionKind.Stop, ZapretActionKind.Start, ZapretActionKind.Stop, ZapretActionKind.Start],
            fixture.Actions);
        Assert.Equal("old", fixture.ActivePackage);
        Assert.True(fixture.Running);
        Assert.Equal("1.10.4", fixture.Config.LastKnownVersion);
        Assert.Equal("1.10.4", fixture.SavedConfig.LastKnownVersion);
    }

    private static ZapretActionResponse Ok() => new(ZapretActionOutcome.Succeeded, "ok");

    private static ZapretActionResponse Failure(string message) => new(ZapretActionOutcome.Failed, message);

    private sealed class Fixture : IDisposable
    {
        private readonly ConfigService _configService;
        public RuntimeLayout Layout { get; }
        public AppConfig Config { get; } = new() { LastKnownVersion = "1.10.4", SelectedStrategy = "general.bat" };
        public AppConfig SavedConfig => _configService.LoadOrCreate();
        public bool Running { get; set; }
        public bool External { get; init; }
        public ZapretActionResponse StopResult { get; init; } = Ok();
        public Func<ZapretActionResponse> OnStart { get; set; } = Ok;
        public List<ZapretActionKind> Actions { get; } = [];
        public string ActivePackage => File.ReadAllText(Path.Combine(Layout.RuntimeDirectory, "marker.txt"));
        public string BackupPackage => File.ReadAllText(Path.Combine(Layout.BackupsDirectory, "runtime-previous", "marker.txt"));

        public Fixture()
        {
            Layout = RuntimeLayout.ForDirectory(Directory.CreateTempSubdirectory("zapret-coordinator-test-").FullName);
            Layout.EnsureDirectories();
            File.WriteAllText(Path.Combine(Layout.RuntimeDirectory, "marker.txt"), "old");
            File.WriteAllText(Path.Combine(Layout.RuntimeDirectory, "general.bat"), "previous strategy");
            _configService = new ConfigService(Layout.ConfigPath);
            _configService.Save(Config);
        }

        public void CreatePriorBackup()
        {
            var backup = Directory.CreateDirectory(Path.Combine(Layout.BackupsDirectory, "runtime-previous"));
            File.WriteAllText(Path.Combine(backup.FullName, "marker.txt"), "older");
        }

        public async Task<RuntimeUpdateOutcome> ApplyAsync(
            string releaseStrategy = "general.bat",
            ConfigService? configService = null,
            string? packageFile = null)
        {
            using var client = new HttpClient(new PackageHandler(BuildPackage(releaseStrategy, packageFile)));
            var service = new UpdateService(client, Layout);
            var release = new GitHubReleaseInfo("2.0.0", new ReleaseAssetInfo("zapret.zip", "https://example.test/update.zip", null));
            var prepared = await service.PrepareUpdateAsync(release, CancellationToken.None);
            using var package = prepared.PreparedUpdate;
            Assert.NotNull(package);
            var coordinator = new RuntimeUpdateCoordinator(service, Config, configService ?? _configService,
                () => Running, () => Running || External, ExecuteAsync);

            return await coordinator.ApplyAsync(package);
        }

        private Task<ZapretActionResponse> ExecuteAsync(ZapretActionKind action)
        {
            Actions.Add(action);
            var response = action == ZapretActionKind.Stop ? StopResult : OnStart();
            if (response.IsSuccess)
            {
                Running = action == ZapretActionKind.Start;
            }

            return Task.FromResult(response);
        }

        private static byte[] BuildPackage(string strategy, string? packageFile)
        {
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                string[] files = ["bin/winws.exe", "bin/WinDivert64.sys", "bin/WinDivert.dll", "service.bat", strategy, "marker.txt"];
                foreach (var name in packageFile is null ? files : [.. files, packageFile])
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                    writer.Write("new");
                }
            }

            return stream.ToArray();
        }

        public void Dispose() => Directory.Delete(Layout.BaseDirectory, recursive: true);
    }

    private sealed class PackageHandler(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }
}
