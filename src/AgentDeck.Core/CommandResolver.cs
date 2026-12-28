namespace AgentDeck.Core;

public record Launch(string App, string[] Args, string Directory, bool Verbatim = false)
{
    public bool RunAsAdministrator { get; init; }
    public IDictionary<string, string>? ChildEnvironment { get; init; }
}

public static class CommandResolver
{
    public static Launch Resolve(string command, string directory, params string[] args)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
        directory = Path.GetFullPath(directory);
        var path = Find(command, directory);
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".exe": return new(path, args, directory);
            case ".ps1": return new(Find("pwsh.exe", directory), ["-NoProfile", "-File", path, .. args], directory);
            case ".cmd":
            case ".bat":
                // cmd expands %variables% even in quotes. Refuse ambiguous input.
                var tokens = args.Prepend(path).ToArray();
                if (tokens.Any(t => t.IndexOfAny(['"', '%', '\r', '\n', '\0']) >= 0))
                    throw new ArgumentException("Unsupported batch argument");
                var line = string.Join(" ", tokens.Select(t => $"\"{t}\""));
                return new(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                    ["/d", "/v:off", "/s", "/c", $"\"{line}\""], directory, true);
            default: throw new NotSupportedException(path);
        }
    }

    static string Find(string command, string directory)
    {
        var paths = Path.GetFileName(command) != command
            ? new[] { Path.GetFullPath(command, directory) }
            : (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
                .Select(p => p.Trim('"')).Where(Path.IsPathFullyQualified)
                .Select(p => Path.Combine(p, command));
        string[] allowed = [".exe", ".cmd", ".bat", ".ps1"];
        var extensions = (Environment.GetEnvironmentVariable("PATHEXT") ?? "").Split(';')
            .Concat(allowed).Where(e => allowed.Contains(e, StringComparer.OrdinalIgnoreCase));
        foreach (var path in paths)
        {
            if (Path.HasExtension(command) && File.Exists(path)) return path;
            foreach (var ext in extensions)
                if (File.Exists(path + ext)) return path + ext;
        }
        throw new FileNotFoundException("CLI not found", command);
    }
}
