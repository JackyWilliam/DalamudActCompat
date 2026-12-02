using System.Net;
using System.Text;
using DalamudActCompat.Infrastructure.Cloud;

internal static class CloudBackupRegionSmokeTests
{
    public static async Task RunAsync()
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

            // Automatic sync: the other region's newest version never counts as "unchanged",
            // this region's own version does, and so does an untagged one it can see.
            Check(!CloudBackupRegions.HasUnchangedVersion(all, "CN", "content-global") &&
                  CloudBackupRegions.HasUnchangedVersion(all, "CN", "content-cn") &&
                  CloudBackupRegions.HasUnchangedVersion([global, untagged], "CN", "content-old") &&
                  !CloudBackupRegions.HasUnchangedVersion([global, chinese], "CN", "content-new"),
                "The unchanged check crossed regions or ignored this region's own version.");
            // A server that does not tag yet lists only untagged versions: the newest one must
            // still stop a repeated upload, as before this feature.
            var legacyNewest = new CloudBackupVersion("old-2", now, 10, "sha", "content-same");
            Check(CloudBackupRegions.HasUnchangedVersion([legacyNewest, untagged], "CN", "content-same") &&
                  CloudBackupRegions.HasUnchangedVersion([legacyNewest, untagged], null, "content-same") &&
                  !CloudBackupRegions.HasUnchangedVersion([legacyNewest, untagged], "CN", "content-old"),
                "An untagged server list no longer stops a repeated upload.");

            using var handler = new RecordingHandler();
            using var http = new HttpClient(handler) { BaseAddress = new Uri("https://cloud.invalid/") };
            using var api = new CloudApiClient(http);
            var listed = await api.ListBackupsAsync("fixture-token", default);
            Check(handler.LastRegion == "CN" && listed.Count == 2 &&
                  listed[0].GameRegion == "GLOBAL" && listed[1].GameRegion is null,
                "The region header was not sent or the listed region was not read.");

            CloudBackupRegions.Provider = () => CloudBackupRegions.Global;
            await api.ListBackupsAsync("fixture-token", default);
            Check(handler.LastRegion == "GLOBAL", "The international client did not report GLOBAL.");

            // Unknown, malformed or failing detection sends no region instead of a wrong one.
            foreach (var broken in new Func<string?>[] { () => null, () => "MARS", () => throw new InvalidOperationException("not ready") })
            {
                CloudBackupRegions.Provider = broken;
                await api.ListBackupsAsync("fixture-token", default);
                Check(handler.LastRegion is null && CloudBackupRegions.Current is null,
                    "An unknown or failing region detection still sent a region.");
            }
            Console.WriteLine("Cloud backup regions: per-region visibility, unchanged check, untagged versions and the region header passed.");
        }
        finally
        {
            CloudBackupRegions.Provider = previousProvider;
        }
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public string? LastRegion { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRegion = request.Headers.TryGetValues("X-DACT-Region", out var values) ? values.Single() : null;
            const string body = """
                {"backups":[
                  {"id":"g","createdAt":"2026-12-01T00:00:00.000Z","sizeBytes":10,"sha256":"a","contentId":"c1","gameRegion":"GLOBAL"},
                  {"id":"o","createdAt":"2026-11-01T00:00:00.000Z","sizeBytes":10,"sha256":"b","contentId":null,"gameRegion":null}
                ]}
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
