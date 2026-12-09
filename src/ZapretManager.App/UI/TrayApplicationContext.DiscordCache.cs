using ZapretManager.App.Services;

namespace ZapretManager.App.UI;

public sealed partial class TrayApplicationContext
{
    private bool _discordCacheClearing;

    public async void ClearDiscordCache()
    {
        if (_exitInProgress || _discordCacheClearing)
        {
            return;
        }

        _discordCacheClearing = true;
        try
        {
            var result = await Task.Run(() => new DiscordCacheService().Clear());
            _logger.Info("Discord cache clear: " + result.Message.Replace('\n', ' '));
            _notifications.ShowInformation(result.Message);
        }
        catch (Exception ex)
        {
            _logger.Error("Discord cache clear failed.", ex);
            _notifications.ShowInformation("Не удалось очистить кеш Discord. Подробности в журнале.");
        }
        finally
        {
            _discordCacheClearing = false;
        }
    }
}
