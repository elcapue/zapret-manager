namespace ZapretManager.App.Services;

internal static class ZapretExecutable
{
    public const string CurrentName = "winws2.exe";

    // Удалить когда станет неактуально: поддержка установленных пакетов Flowseal 1.x.
    public static IReadOnlyList<string> Names { get; } = [CurrentName, "winws.exe"];

    public static string? FindInRuntime(string runtimeDirectory)
    {
        return GetRuntimePaths(runtimeDirectory).FirstOrDefault(File.Exists);
    }

    public static IEnumerable<string> GetRuntimePaths(string runtimeDirectory)
    {
        return Names.Select(name => GetRuntimePath(runtimeDirectory, name));
    }

    public static string GetRuntimePath(string runtimeDirectory, string executableName)
    {
        return Path.Combine(runtimeDirectory, "bin", executableName);
    }
}
