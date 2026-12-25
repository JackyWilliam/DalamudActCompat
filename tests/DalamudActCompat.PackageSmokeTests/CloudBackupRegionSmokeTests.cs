using DalamudActCompat.Infrastructure.Cloud;

internal static class CloudBackupRegionSmokeTests
{
    public static void Run()
    {
        var previousProvider = CloudBackupRegions.Provider;
        try
        {
            var now = DateTimeOffset.UtcNow;
            // Newest first, as the server lists them.
            var global = new CloudBackupVersion("global-1", now, 10, "sha", "content-global", "GLOBAL");
            var chinese = new CloudBackupVersion("cn-1", now.AddMinutes(-1), 10, "sha", "content-cn", "CN");
            var untagged = new CloudBackupVersion("old-1", now.AddMinutes(-2), 10, "sha", "content-old");
            CloudBackupVersion[] all = [global, chinese, untagged];

            // Region unknown (not detected yet, or a client before this feature): nothing is hidden.
            CloudBackupRegions.Provider = null;
            Check(CloudBackupRegions.Current is null &&
                  CloudBackupRegions.ForRegion(all, CloudBackupRegions.Current).SequenceEqual(all) &&
                  !CloudBackupRegions.HasOtherRegions(all, CloudBackupRegions.Current),
                "An unknown game region hid cloud versions.");

            CloudBackupRegions.Provider = () => CloudBackupRegions.Chinese;
            var visible = CloudBackupRegions.ForRegion(all, CloudBackupRegions.Current);
            Check(CloudBackupRegions.Current == "CN" && visible.SequenceEqual([chinese, untagged]) &&
                  CloudBackupRegions.HasOtherRegions(all, "CN") &&
                  !CloudBackupRegions.HasOtherRegions([chinese, untagged], "CN"),
                "The CN client did not see exactly its own and the untagged versions.");
            Check(CloudBackupRegions.ForRegion(all, "GLOBAL").SequenceEqual([global, untagged]),
                "The international client did not see exactly its own and the untagged versions.");

            // Unknown, malformed or failing detection sends no region instead of a wrong one.
            foreach (var broken in new Func<string?>[] { () => null, () => "MARS", () => throw new InvalidOperationException("not ready") })
            {
                CloudBackupRegions.Provider = broken;
                Check(CloudBackupRegions.Current is null,
                    "An unknown or failing region detection still sent a region.");
            }
            Console.WriteLine("Cloud backup regions: per-region visibility, untagged versions and failing detection passed.");
        }
        finally
        {
            CloudBackupRegions.Provider = previousProvider;
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
