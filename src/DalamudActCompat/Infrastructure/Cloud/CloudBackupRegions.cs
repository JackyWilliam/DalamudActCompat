using DalamudActCompat.Protocol;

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

    // The plugin installs a provider at start and removes it on unload. Null means "not known
    // yet": an upload is then stored untagged, exactly like a client older than this feature.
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
                // Region detection must never break an account request; treat it as unknown.
                return null;
            }
        }
    }

    public static string? Code(HostGameRegion? region) => region switch
    {
        HostGameRegion.Chinese => Chinese,
        HostGameRegion.Global => Global,
        _ => null,
    };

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
}
