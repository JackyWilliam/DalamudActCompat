namespace DalamudActCompat.Infrastructure.Storage;

/// <summary>
/// Cloud backup refuses to go through links, so that no link can lead it to other files. When the
/// player moved DACT's settings folder, the link at its old place is DACT's own. Instead of letting
/// that link pass, the backup is told where the files really are, and every other link is still refused.
/// </summary>
internal static class MovedConfigScopes
{
    /// <param name="scopes">Everything a backup holds, as paths below Dalamud's settings folder.</param>
    /// <param name="chosen">Places the player chose for single scopes; these win.</param>
    public static IReadOnlyDictionary<string, string> Resolve(
        string configDirectory,
        IReadOnlyList<string> scopes,
        IReadOnlyDictionary<string, string> chosen)
    {
        if (DirectoryJunction.TargetOf(configDirectory) is not { } target) return chosen;

        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var prefix = Path.GetFileName(configDirectory) + "/";
        foreach (var scope in scopes.Where(scope => scope.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            paths[scope] = Path.Combine(target, scope[prefix.Length..].Replace('/', Path.DirectorySeparatorChar));
        }

        foreach (var (scope, path) in chosen)
        {
            // A choice can itself point into the settings folder by its usual path.
            var inside = configDirectory + Path.DirectorySeparatorChar;
            paths[scope] = path.StartsWith(inside, StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(target, path[inside.Length..])
                : path;
        }

        return paths;
    }
}
