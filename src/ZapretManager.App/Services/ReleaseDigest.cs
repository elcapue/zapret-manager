using System.Security.Cryptography;

namespace ZapretManager.App.Services;

/// <summary>Проверка SHA-256 скачанного файла по полю <c>digest</c> из GitHub Releases API («sha256:…»).</summary>
public static class ReleaseDigest
{
    private const string Sha256Prefix = "sha256:";

    /// <param name="required">
    /// true — релиз без sha256-digest отклоняется. Так проверяется сам менеджер: он заменяет свой exe.
    /// </param>
    public static async Task<bool> MatchesFileAsync(
        string path, string? digest, CancellationToken cancellationToken, bool required = false)
    {
        if (string.IsNullOrWhiteSpace(digest) || !digest.StartsWith(Sha256Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return !required;
        }

        var expected = digest[Sha256Prefix.Length..].Trim();
        await using var file = File.OpenRead(path);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false));
        return string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase);
    }
}
