using ZapretManager.App.Services;

namespace ZapretManager.Tests;

public sealed class ManagerUpdateReceiptTests
{
    [Fact]
    public void PendingVersionSurvivesRestartUntilStartupReportsTheResult()
    {
        var directory = Directory.CreateTempSubdirectory("zapret-manager-restart-");
        try
        {
            var layout = RuntimeLayout.ForDirectory(directory.FullName);
            var logger = new FileLogger(layout);
            new ManagerUpdateReceipt(layout, logger).Begin("0.2.0");

            var restartedManager = new ManagerUpdateReceipt(layout, logger);
            var targetVersion = Assert.IsType<string>(restartedManager.ReadTarget());
            Assert.False(ManagerUpdateReceipt.IsTargetVersion(targetVersion, "0.1.9"));
            Assert.True(ManagerUpdateReceipt.IsTargetVersion(targetVersion, "0.2.0"));

            restartedManager.Clear();
            Assert.Null(new ManagerUpdateReceipt(layout, logger).ReadTarget());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
