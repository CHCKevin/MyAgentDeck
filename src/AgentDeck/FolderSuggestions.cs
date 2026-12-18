using System.IO;

namespace AgentDeck;

static class FolderSuggestions
{
    public static string[] Find(string input, string profileFolder, CancellationToken ct)
    {
        try
        {
            var path = Environment.ExpandEnvironmentVariables(input.TrimStart()).Replace('/', '\\');
            if (path.Length == 0 || path.StartsWith(@"\\") || path.IndexOfAny(['*', '?']) >= 0) return [];
            var parent = Path.GetDirectoryName(path) ?? Path.GetPathRoot(path);
            var prefix = Path.GetFileName(path);
            var bases = string.IsNullOrEmpty(parent)
                ? new[] { profileFolder, Path.GetPathRoot(profileFolder), Environment.CurrentDirectory }
                : new[] { Path.GetFullPath(parent) };
            var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in bases.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(dir) || dir.StartsWith(@"\\") || !Directory.Exists(dir)) continue;
                foreach (var folder in Directory.EnumerateDirectories(dir, "*", new EnumerationOptions { IgnoreInaccessible = true }))
                {
                    ct.ThrowIfCancellationRequested();
                    if (Path.GetFileName(folder).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        matches.Add(Path.GetFullPath(folder) + '\\');
                }
            }
            return matches.OrderBy(x => Path.GetFileName(x.TrimEnd('\\')), StringComparer.OrdinalIgnoreCase)
                .Take(50).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return [];
        }
    }
}
