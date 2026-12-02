namespace DalamudActCompat.Infrastructure.Cloud;

// One DACT account can be used on both the CN and the international client, with different
// overlays, triggers and extensions on each. Cloud versions therefore belong to the region
// they were uploaded from: the server tags them, keeps two per region, and this client shows
// and compares only its own region's versions unless the player asks for the others.
internal static class CloudBackupRegions
{
    public const string Chinese = "CN";
    public const string Global = "GLOBAL";

    private static volatile Func<string?>? provider;

    // The game region belongs to the process (one game client), not to an API client
    // instance, and request headers are built in static code. The plugin installs a provider
    // at start and removes it on unload. Null means "not known yet": requests then carry no
    // region and an upload is stored untagged, exactly like a client older than this feature.
    public static Func<string?>? Provider
    {
        get => provider;
        set => provider = value;
    }

    public static string? Current
    {
        get
        {
            try
            {
                return Normalize(provider?.Invoke());
            }
            catch
            {
                // Region detection must never break a cloud request; treat it as unknown.
                return null;
            }
        }
    }

    public static string? Normalize(string? region)
        => region is Chinese or Global or "TW" or "KR" ? region : null;

    // Versions without a tag come from clients that did not report a region. Their origin is
    // unknown, so every region may see and restore them.
    public static bool BelongsTo(CloudBackupVersion backup, string? region)
        => region is null || backup.GameRegion is null ||
           string.Equals(backup.GameRegion, region, StringComparison.Ordinal);

    public static IReadOnlyList<CloudBackupVersion> ForRegion(
        IReadOnlyList<CloudBackupVersion> backups,
        string? region)
        => region is null ? backups : backups.Where(backup => BelongsTo(backup, region)).ToArray();

    public static bool HasOtherRegions(IReadOnlyList<CloudBackupVersion> backups, string? region)
        => region is not null && backups.Any(backup => !BelongsTo(backup, region));

    // Automatic sync skips the upload when this region already holds the same content: either
    // as its own newest tagged version, or as the newest version it can see at all. The second
    // case covers untagged versions, which is every version while the server does not tag yet;
    // without it each sync would upload the whole archive only to be told it is a duplicate.
    public static bool HasUnchangedVersion(
        IReadOnlyList<CloudBackupVersion> backups,
        string? region,
        string contentId)
    {
        bool Same(CloudBackupVersion? backup)
            => backup?.ContentId is { } stored && stored.Equals(contentId, StringComparison.Ordinal);

        return Same(backups.FirstOrDefault(backup =>
                   string.Equals(backup.GameRegion, region, StringComparison.Ordinal))) ||
               Same(backups.FirstOrDefault(backup => BelongsTo(backup, region)));
    }
}
