using System.Text.Json;

namespace ZapretManager.App.UI;

internal sealed record AppearanceSettings
{
    public bool UseAscii { get; init; }
    public bool AnimateAscii { get; init; } = SystemInformation.IsMenuAnimationEnabled;

    public static AppearanceSettings Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<AppearanceSettings>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Отсутствие или повреждение файла оформления не должно мешать запуску.
            return new();
        }
    }

    public bool TrySave(string path)
    {
        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(this));
                File.Move(temporary, path, overwrite: true);
                return true;
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
