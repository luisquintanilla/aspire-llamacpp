namespace CommunityToolkit.Aspire.Hosting.LlamaCpp;

/// <summary>
/// Chooses the command for a local llama.cpp server: an explicit path, then <c>llama-server</c>, then the
/// <c>llama</c> CLI (<c>llama serve</c>, shipped by llama.app).
/// </summary>
internal static class LlamaCppExecutableResolver
{
    public const string ServerCommand = "llama-server";
    public const string CliCommand = "llama";
    public const string ServeSubcommand = "serve";

    public static (string Command, bool UseServe) Resolve(string? explicitCommand, Func<string, string?> findOnPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitCommand))
        {
            return (explicitCommand, IsLlamaCli(explicitCommand));
        }

        if (findOnPath(ServerCommand) is not null)
        {
            return (ServerCommand, false);
        }

        if (findOnPath(CliCommand) is not null)
        {
            return (CliCommand, true);
        }

        return (ServerCommand, false);
    }

    public static bool IsLlamaCli(string command) =>
        string.Equals(Path.GetFileNameWithoutExtension(command), CliCommand, StringComparison.OrdinalIgnoreCase);

    public static string? FindOnPath(string name) =>
        FindOnPath(name, Environment.GetEnvironmentVariable("PATH"), OperatingSystem.IsWindows() ? Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD" : null);

    /// <param name="name">The command name.</param>
    /// <param name="pathVariable">The value of <c>PATH</c>.</param>
    /// <param name="pathExtensions">The value of <c>PATHEXT</c> on Windows, or <see langword="null"/> to match the name exactly.</param>
    public static string? FindOnPath(string name, string? pathVariable, string? pathExtensions)
    {
        if (string.IsNullOrEmpty(pathVariable))
        {
            return null;
        }

        string[] candidates = pathExtensions is null || Path.HasExtension(name)
            ? [name]
            : [.. pathExtensions.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(ext => name + ext)];

        foreach (var directory in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var candidate in candidates)
            {
                var full = Path.Combine(directory.Trim('"'), candidate);
                if (File.Exists(full))
                {
                    return full;
                }
            }
        }

        return null;
    }
}
