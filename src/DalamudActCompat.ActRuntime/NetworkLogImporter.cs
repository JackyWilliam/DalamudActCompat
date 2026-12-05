using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DalamudActCompat.ActRuntime;

public enum ImportedLogOutcome
{
    Unknown = 0,
    Cleared = 1,
    Wipe = 2,
}

public sealed record ImportedLogEncounter(
    int Index,
    ActEncounterSnapshot Snapshot,
    ImportedLogOutcome Outcome,
    int StartLineNumber,
    int EndLineNumber,
    int LineCount,
    IReadOnlyList<string> ContextHeaderLines);

public sealed record ImportedLogSession(
    string FilePath,
    string FileName,
    long FileSizeBytes,
    int TotalLines,
    IReadOnlyList<ImportedLogEncounter> Encounters);

/// <summary>
/// Streams standard FFXIV ACT Network_*.log files offline, splits them into individual
/// encounters, and reconstructs full combatant totals, rDPS estimates, per-skill drill-down
/// summaries, and death recaps without touching live parser state.
/// </summary>
public static class NetworkLogImporter
{
    private static readonly TimeSpan IdleEncounterSplitGap = TimeSpan.FromSeconds(30);
    private const int MaxContextActors = 48;

    private static readonly IReadOnlyDictionary<byte, string> JobCodesById = new Dictionary<byte, string>
    {
        [1] = "GLA", [2] = "PGL", [3] = "MRD", [4] = "LNC", [5] = "ARC", [6] = "CNJ", [7] = "THM",
        [19] = "PLD", [20] = "MNK", [21] = "WAR", [22] = "DRG", [23] = "BRD", [24] = "WHM", [25] = "BLM",
        [26] = "ACN", [27] = "SMN", [28] = "SCH", [29] = "ROG", [30] = "NIN", [31] = "MCH", [32] = "DRK",
        [33] = "AST", [34] = "SAM", [35] = "RDM", [36] = "BLU", [37] = "GNB", [38] = "DNC", [39] = "RPR",
        [40] = "SGE", [41] = "VPR", [42] = "PCT",
    };

    public static async Task<ImportedLogSession> ImportFileAsync(
        string filePath,
        Func<uint, string?>? resolveStatusName = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("ACT network log file was not found.", fullPath);
        }

        var fileInfo = new FileInfo(fullPath);
        var totalBytes = Math.Max(1L, fileInfo.Length);
        return await Task.Run(() =>
        {
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 65536);
            var parser = new LogStreamParser(fullPath, resolveStatusName);
            var lineNumber = 0;
            var lastReportedPct = -1;
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                parser.ProcessLine(lineNumber++, line);
                if (progress is not null && (lineNumber & 0x3FF) == 0)
                {
                    var pct = (int)Math.Clamp(stream.Position * 100L / totalBytes, 0, 100);
                    if (pct != lastReportedPct)
                    {
                        lastReportedPct = pct;
                        progress.Report(pct / 100.0);
                    }
                }
            }

            progress?.Report(1.0);
            var encounters = parser.Finish();
            return new ImportedLogSession(
                fullPath,
                fileInfo.Name,
                fileInfo.Length,
                lineNumber,
                encounters);
        }, cancellationToken).ConfigureAwait(false);
    }

    public static ImportedLogSession ImportLines(
        IEnumerable<string> lines,
        string virtualName = "imported.log",
        Func<uint, string?>? resolveStatusName = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var parser = new LogStreamParser(virtualName, resolveStatusName);
        var lineNumber = 0;
        long bytes = 0;
        foreach (var line in lines)
        {
            if (line is null) continue;
            bytes += Encoding.UTF8.GetByteCount(line) + 2;
            parser.ProcessLine(lineNumber++, line);
        }

        return new ImportedLogSession(
            virtualName,
            Path.GetFileName(virtualName),
            bytes,
            lineNumber,
            parser.Finish());
    }

    /// <summary>
    /// Extracts a single imported encounter together with its context header lines
    /// into a standalone ACT Network_*.log file.
    /// </summary>
    public static async Task ExportEncounterLogAsync(
        string sourceFilePath,
        ImportedLogEncounter encounter,
        string destinationFilePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFilePath);
        ArgumentNullException.ThrowIfNull(encounter);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFilePath);

        await Task.Run(() =>
        {
            var destDir = Path.GetDirectoryName(destinationFilePath);
            if (!string.IsNullOrWhiteSpace(destDir))
            {
                Directory.CreateDirectory(destDir);
            }

            using var readStream = new FileStream(sourceFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(readStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 65536);
            using var writer = new StreamWriter(destinationFilePath, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            foreach (var header in encounter.ContextHeaderLines)
            {
                cancellationToken.ThrowIfCancellationRequested();
                writer.WriteLine(header);
            }

            var lineIndex = 0;
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (lineIndex >= encounter.StartLineNumber && lineIndex <= encounter.EndLineNumber)
                {
                    writer.WriteLine(line);
                }

                lineIndex++;
                if (lineIndex > encounter.EndLineNumber)
                {
                    break;
                }
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    internal static bool TryParseLogLineHeader(
        string line,
        out string lineType,
        out DateTimeOffset timestamp,
        out string[] fields)
    {
        lineType = string.Empty;
        timestamp = default;
        fields = [];
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        var trimmed = line.TrimEnd('\r', '\n');
        var split = trimmed.Split('|');
        if (split.Length < 2)
        {
            return false;
        }

        if (!DateTimeOffset.TryParse(
                split[1],
                CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces,
                out timestamp))
        {
            return false;
        }

        lineType = split[0].Trim();
        fields = split;
        return lineType.Length > 0;
    }

    internal static string RebaseLogLineTimestamp(string line, DateTimeOffset newTimestamp)
    {
        var first = line.IndexOf('|');
        if (first < 0)
        {
            return line;
        }

        var second = line.IndexOf('|', first + 1);
        if (second < 0)
        {
            return line;
        }

        var formatted = newTimestamp.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffffzzz", CultureInfo.InvariantCulture);
        return string.Concat(line.AsSpan(0, first + 1), formatted, line.AsSpan(second));
    }

    private sealed class LogStreamParser
    {
        private readonly string sourceIdentity;
        private readonly Func<uint, string?>? resolveStatusName;
        private readonly List<ImportedLogEncounter> completed = [];

        // Rolling session context across the file
        private uint currentTerritoryId;
        private string currentZoneName = string.Empty;
        private string? lastZoneLine;
        private string primaryPlayerId = string.Empty;
        private string primaryPlayerName = string.Empty;
        private string? lastPrimaryPlayerLine;
        private string? lastPartyListLine;
        private readonly HashSet<string> partyMemberIds = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ActorInfo> actorsById = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> actorAddLineById = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> ownerByActorId = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> actorNameById = new(StringComparer.OrdinalIgnoreCase);

        // Active fight builder
        private ActiveEncounterBuilder? active;
        private int nextEncounterIndex = 1;

        public LogStreamParser(string sourceIdentity, Func<uint, string?>? resolveStatusName)
        {
            this.sourceIdentity = sourceIdentity;
            this.resolveStatusName = resolveStatusName;
        }

        public void ProcessLine(int lineNumber, string rawLine)
        {
            if (!TryParseLogLineHeader(rawLine, out var type, out var timestamp, out var fields))
            {
                return;
            }

            switch (type)
            {
                case "01":
                    FinalizeActive(timestamp, lineNumber - 1, ImportedLogOutcome.Unknown);
                    if (fields.Length >= 4)
                    {
                        uint.TryParse(fields[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out currentTerritoryId);
                        currentZoneName = fields[3].Trim();
                    }
                    lastZoneLine = rawLine;
                    actorsById.Clear();
                    actorAddLineById.Clear();
                    ownerByActorId.Clear();
                    break;

                case "02":
                    if (fields.Length >= 4)
                    {
                        primaryPlayerId = NormalizeActorId(fields[2]);
                        primaryPlayerName = fields[3].Trim();
                        if (!string.IsNullOrEmpty(primaryPlayerId) && !string.IsNullOrEmpty(primaryPlayerName))
                        {
                            actorNameById[primaryPlayerId] = primaryPlayerName;
                        }
                    }
                    lastPrimaryPlayerLine = rawLine;
                    break;

                case "03":
                    ObserveAddCombatant(fields, rawLine);
                    active?.ObserveRawLine(timestamp, rawLine, fields, lineNumber);
                    break;

                case "11":
                    ObservePartyList(fields, rawLine);
                    active?.ObserveRawLine(timestamp, rawLine, fields, lineNumber);
                    break;

                case "33":
                    if (fields.Length >= 4)
                    {
                        var command = fields[3].Trim();
                        if (string.Equals(command, "40000003", StringComparison.OrdinalIgnoreCase))
                        {
                            active?.ObserveRawLine(timestamp, rawLine, fields, lineNumber);
                            FinalizeActive(timestamp, lineNumber, ImportedLogOutcome.Cleared);
                            return;
                        }
                        if (string.Equals(command, "40000005", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(command, "40000010", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(command, "40000006", StringComparison.OrdinalIgnoreCase))
                        {
                            active?.ObserveRawLine(timestamp, rawLine, fields, lineNumber);
                            FinalizeActive(timestamp, lineNumber, ImportedLogOutcome.Wipe);
                            return;
                        }
                        if (string.Equals(command, "40000001", StringComparison.OrdinalIgnoreCase))
                        {
                            FinalizeActive(timestamp, lineNumber - 1, ImportedLogOutcome.Unknown);
                        }
                    }
                    active?.ObserveRawLine(timestamp, rawLine, fields, lineNumber);
                    break;

                case "260":
                    if (fields.Length >= 4 &&
                        fields[2].Trim() == "0" &&
                        fields[3].Trim() == "0")
                    {
                        active?.ObserveRawLine(timestamp, rawLine, fields, lineNumber);
                        FinalizeActive(timestamp, lineNumber, ImportedLogOutcome.Unknown);
                        return;
                    }
                    active?.ObserveRawLine(timestamp, rawLine, fields, lineNumber);
                    break;

                case "21":
                case "22":
                case "24":
                case "25":
                case "26":
                case "30":
                case "37":
                case "20":
                    HandleCombatLine(lineNumber, type, timestamp, rawLine, fields);
                    break;

                default:
                    active?.ObserveNonCombatLine(lineNumber);
                    break;
            }
        }

        public IReadOnlyList<ImportedLogEncounter> Finish()
        {
            if (active is not null)
            {
                FinalizeActive(active.LastCombatTime, active.LastLineNumber, ImportedLogOutcome.Unknown);
            }

            return completed;
        }

        private void HandleCombatLine(int lineNumber, string type, DateTimeOffset timestamp, string rawLine, string[] fields)
        {
            if (active is not null &&
                active.HasMeaningfulCombat &&
                timestamp - active.LastCombatTime > IdleEncounterSplitGap)
            {
                FinalizeActive(active.LastCombatTime, active.LastCombatLineNumber, ImportedLogOutcome.Unknown);
            }

            var startsFight = type is "21" or "22" or "24" or "25" && IsMeaningfulCombatTrigger(type, fields);
            if (active is null)
            {
                if (!startsFight)
                {
                    return;
                }

                active = new ActiveEncounterBuilder(
                    sourceIdentity,
                    nextEncounterIndex,
                    currentTerritoryId,
                    currentZoneName,
                    timestamp,
                    lineNumber,
                    CaptureContextHeaderLines(),
                    BuildPlayerIdentities(),
                    ownerByActorId,
                    actorNameById,
                    actorsById,
                    resolveStatusName);
            }

            active.RefreshContext(BuildPlayerIdentities(), ownerByActorId, actorNameById, actorsById);
            active.ObserveRawLine(timestamp, rawLine, fields, lineNumber);
        }

        private bool IsMeaningfulCombatTrigger(string type, string[] fields)
        {
            if (type is "21" or "22")
            {
                if (fields.Length < 10)
                {
                    return false;
                }

                var sourceId = NormalizeActorId(fields[2]);
                var targetId = NormalizeActorId(fields[6]);
                var sourceOwned = IsPlayerOrOwnedPet(sourceId);
                var targetOwned = IsPlayerOrOwnedPet(targetId);
                if (!sourceOwned && !targetOwned)
                {
                    return false;
                }

                if (FfxivActionEffectDecoder.TryDecodeDamage(fields[8], fields[9], out var dmg, out _, out _) && dmg > 0)
                {
                    return true;
                }

                return false;
            }

            if (type == "24" && fields.Length >= 19)
            {
                var kind = fields[4].Trim();
                if (!string.Equals(kind, "DoT", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                var targetId = NormalizeActorId(fields[2]);
                var sourceId = NormalizeActorId(fields[17]);
                return IsPlayerOrOwnedPet(sourceId) || IsPlayerOrOwnedPet(targetId);
            }

            return false;
        }

        private bool IsPlayerOrOwnedPet(string actorId)
        {
            if (string.IsNullOrEmpty(actorId))
            {
                return false;
            }

            if (IsPlayerActorId(actorId))
            {
                return true;
            }

            if (ownerByActorId.TryGetValue(actorId, out var ownerId) && IsPlayerActorId(ownerId))
            {
                return true;
            }

            return false;
        }

        private void ObserveAddCombatant(string[] fields, string rawLine)
        {
            if (fields.Length < 7)
            {
                return;
            }

            var actorId = NormalizeActorId(fields[2]);
            if (string.IsNullOrEmpty(actorId))
            {
                return;
            }

            var name = fields[3].Trim();
            byte.TryParse(fields[4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var jobId);
            var ownerId = NormalizeActorId(fields[6]);
            if (!string.IsNullOrEmpty(ownerId) && ownerId != "0" && ownerId != "00000000")
            {
                ownerByActorId[actorId] = ownerId;
            }

            if (!string.IsNullOrEmpty(name))
            {
                actorNameById[actorId] = name;
            }

            var jobCode = JobCodesById.GetValueOrDefault(jobId, string.Empty);
            actorsById[actorId] = new ActorInfo(actorId, name, jobId, jobCode, ownerId);
            actorAddLineById[actorId] = rawLine;
        }

        private void ObservePartyList(string[] fields, string rawLine)
        {
            lastPartyListLine = rawLine;
            partyMemberIds.Clear();
            if (fields.Length < 4)
            {
                return;
            }

            if (!int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count <= 0)
            {
                return;
            }

            for (var i = 0; i < count && i + 3 < fields.Length; i++)
            {
                var id = NormalizeActorId(fields[i + 3]);
                if (!string.IsNullOrEmpty(id))
                {
                    partyMemberIds.Add(id);
                }
            }
        }

        private IReadOnlyList<ActPlayerIdentity> BuildPlayerIdentities()
        {
            var result = new List<ActPlayerIdentity>();
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void TryAdd(string actorId)
            {
                if (string.IsNullOrEmpty(actorId) || !IsPlayerActorId(actorId) || !added.Add(actorId))
                {
                    return;
                }

                if (!uint.TryParse(actorId, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var entityId))
                {
                    return;
                }

                actorsById.TryGetValue(actorId, out var info);
                var name = info?.Name;
                if (string.IsNullOrWhiteSpace(name))
                {
                    actorNameById.TryGetValue(actorId, out name);
                }
                if (string.IsNullOrWhiteSpace(name) && string.Equals(actorId, primaryPlayerId, StringComparison.OrdinalIgnoreCase))
                {
                    name = primaryPlayerName;
                }
                if (string.IsNullOrWhiteSpace(name))
                {
                    name = actorId;
                }

                var isLocal = string.Equals(actorId, primaryPlayerId, StringComparison.OrdinalIgnoreCase);
                result.Add(new ActPlayerIdentity(
                    name,
                    string.Empty,
                    info?.JobCode ?? string.Empty,
                    isLocal,
                    IsDead: false)
                {
                    EntityId = entityId,
                    PartyGroup = partyMemberIds.Contains(actorId) ? 1 : 0,
                });
            }

            if (!string.IsNullOrEmpty(primaryPlayerId))
            {
                TryAdd(primaryPlayerId);
            }

            foreach (var partyId in partyMemberIds)
            {
                TryAdd(partyId);
            }

            foreach (var actorId in actorsById.Keys)
            {
                TryAdd(actorId);
            }

            return result;
        }

        private IReadOnlyList<string> CaptureContextHeaderLines()
        {
            var headers = new List<string>();
            if (!string.IsNullOrEmpty(lastZoneLine))
            {
                headers.Add(lastZoneLine);
            }
            if (!string.IsNullOrEmpty(lastPrimaryPlayerLine))
            {
                headers.Add(lastPrimaryPlayerLine);
            }

            var includedActors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(primaryPlayerId) && actorAddLineById.TryGetValue(primaryPlayerId, out var selfLine))
            {
                headers.Add(selfLine);
                includedActors.Add(primaryPlayerId);
            }

            foreach (var memberId in partyMemberIds)
            {
                if (includedActors.Add(memberId) && actorAddLineById.TryGetValue(memberId, out var line))
                {
                    headers.Add(line);
                }
            }

            foreach (var (actorId, line) in actorAddLineById)
            {
                if (includedActors.Count >= MaxContextActors)
                {
                    break;
                }
                if (IsPlayerActorId(actorId) && includedActors.Add(actorId))
                {
                    headers.Add(line);
                }
            }

            if (!string.IsNullOrEmpty(lastPartyListLine))
            {
                headers.Add(lastPartyListLine);
            }

            return headers;
        }

        private void FinalizeActive(DateTimeOffset endTime, int endLineNumber, ImportedLogOutcome outcome)
        {
            if (active is null)
            {
                return;
            }

            var built = active.Build(endTime, Math.Max(active.StartLineNumber, endLineNumber), outcome);
            active = null;
            if (built is not null)
            {
                completed.Add(built);
                nextEncounterIndex++;
            }
        }
    }

    internal sealed class ActiveEncounterBuilder
    {
        private readonly string sourceIdentity;
        private readonly int encounterIndex;
        private readonly uint territoryId;
        private readonly string zoneName;
        private readonly DateTimeOffset startTime;
        private readonly int startLineNumber;
        private readonly IReadOnlyList<string> contextHeaderLines;
        private readonly EncounterDetailTracker detailTracker;
        private readonly RaidDpsEstimator raidDpsEstimator;
        private readonly Dictionary<string, PlayerAccumulator> players = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> enemyDamageReceived = new(StringComparer.OrdinalIgnoreCase);
        private IReadOnlyList<ActPlayerIdentity> identities;
        private IReadOnlyDictionary<string, string> ownerByActorId;
        private IReadOnlyDictionary<string, string> actorNameById;
        private IReadOnlyDictionary<string, ActorInfo> actorsById;
        private readonly Dictionary<string, ActPlayerIdentity> identityByActorId = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ActPlayerIdentity> identityByName = new(StringComparer.OrdinalIgnoreCase);
        private DateTimeOffset firstCombatTime;
        private DateTimeOffset lastCombatTime;
        private int lastCombatLineNumber;
        private int lastLineNumber;
        private bool hasMeaningfulCombat;

        public ActiveEncounterBuilder(
            string sourceIdentity,
            int encounterIndex,
            uint territoryId,
            string zoneName,
            DateTimeOffset startTime,
            int startLineNumber,
            IReadOnlyList<string> contextHeaderLines,
            IReadOnlyList<ActPlayerIdentity> initialIdentities,
            IReadOnlyDictionary<string, string> ownerByActorId,
            IReadOnlyDictionary<string, string> actorNameById,
            IReadOnlyDictionary<string, ActorInfo> actorsById,
            Func<uint, string?>? resolveStatusName)
        {
            this.sourceIdentity = sourceIdentity;
            this.encounterIndex = encounterIndex;
            this.territoryId = territoryId;
            this.zoneName = zoneName;
            this.startTime = startTime;
            firstCombatTime = startTime;
            lastCombatTime = startTime;
            this.startLineNumber = startLineNumber;
            lastCombatLineNumber = startLineNumber;
            lastLineNumber = startLineNumber;
            this.contextHeaderLines = contextHeaderLines;
            identities = initialIdentities;
            this.ownerByActorId = ownerByActorId;
            this.actorNameById = actorNameById;
            this.actorsById = actorsById;
            RebuildIdentityLookup();

            detailTracker = new EncounterDetailTracker(resolveStatusName: resolveStatusName);
            detailTracker.StartEncounter(identities);
            raidDpsEstimator = new RaidDpsEstimator();
            raidDpsEstimator.StartEncounter(startTime);
        }

        public int StartLineNumber => startLineNumber;
        public DateTimeOffset LastCombatTime => lastCombatTime;
        public int LastCombatLineNumber => lastCombatLineNumber;
        public int LastLineNumber => lastLineNumber;
        public bool HasMeaningfulCombat => hasMeaningfulCombat;

        public void RefreshContext(
            IReadOnlyList<ActPlayerIdentity> updatedIdentities,
            IReadOnlyDictionary<string, string> updatedOwners,
            IReadOnlyDictionary<string, string> updatedNames,
            IReadOnlyDictionary<string, ActorInfo> updatedActors)
        {
            identities = updatedIdentities;
            ownerByActorId = updatedOwners;
            actorNameById = updatedNames;
            actorsById = updatedActors;
            RebuildIdentityLookup();
        }

        public void ObserveNonCombatLine(int lineNumber)
        {
            if (lineNumber > lastLineNumber)
            {
                lastLineNumber = lineNumber;
            }
        }

        public void ObserveRawLine(DateTimeOffset timestamp, string rawLine, string[] fields, int lineNumber)
        {
            if (lineNumber > lastLineNumber)
            {
                lastLineNumber = lineNumber;
            }

            detailTracker.ObserveRawLine(timestamp, rawLine, identities);
            raidDpsEstimator.ObserveNetworkLine(timestamp, rawLine);

            if (fields.Length < 2)
            {
                return;
            }

            var type = fields[0].Trim();
            switch (type)
            {
                case "21":
                case "22":
                    ObserveAbility(timestamp, fields, lineNumber);
                    break;
                case "24":
                    ObservePeriodic(timestamp, fields, lineNumber);
                    break;
                case "25":
                    ObserveDeath(timestamp, fields, lineNumber);
                    break;
            }
        }

        private void ObserveAbility(DateTimeOffset timestamp, string[] fields, int lineNumber)
        {
            if (fields.Length < 10)
            {
                return;
            }

            var sourceId = NormalizeActorId(fields[2]);
            var sourceName = fields[3].Trim();
            uint.TryParse(fields[4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var actionId);
            var actionName = fields[5].Trim();
            var targetId = NormalizeActorId(fields[6]);
            var targetName = fields[7].Trim();
            var owner = ResolvePlayerOwner(sourceId, sourceName);
            var targetPlayer = ResolvePlayerOwner(targetId, targetName);
            var isLimitBreak = string.Equals(sourceName, ChineseCombatChatContext.LimitBreakActorName, StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(sourceId, "E0000000", StringComparison.OrdinalIgnoreCase) &&
                               actionName.Contains("Limit", StringComparison.OrdinalIgnoreCase);

            // Inspect all 8 effect slots (pairs starting at field index 8: flags, value).
            var maxSlotPairs = Math.Min(8, (fields.Length - 8) / 2);
            for (var slot = 0; slot < maxSlotPairs; slot++)
            {
                var flagsText = fields[8 + (slot * 2)];
                var valueText = fields[9 + (slot * 2)];
                if (string.IsNullOrEmpty(flagsText) || string.IsNullOrEmpty(valueText) || flagsText == "0")
                {
                    continue;
                }

                if (FfxivActionEffectDecoder.TryDecodeDamage(flagsText, valueText, out var amount, out var crit, out var dh) &&
                    amount > 0)
                {
                    if ((owner is not null || isLimitBreak) && targetPlayer is null)
                    {
                        MarkCombatActivity(timestamp, lineNumber);
                        var key = isLimitBreak ? ChineseCombatChatContext.LimitBreakActorName : owner!.DisplayName;
                        var acc = GetOrCreatePlayer(key, owner, isLimitBreak);
                        acc.TotalDamage += amount;
                        acc.DamageHits++;
                        if (crit) acc.CriticalHits++;
                        if (dh) acc.DirectHits++;
                        if (crit && dh) acc.CriticalDirectHits++;
                        if (amount > acc.HighestDamage)
                        {
                            acc.HighestDamage = amount;
                            acc.HighestDamageAction = string.IsNullOrWhiteSpace(actionName) ? "Attack" : actionName;
                        }

                        if (!string.IsNullOrWhiteSpace(targetName) && !IsPlayerActorId(targetId))
                        {
                            enemyDamageReceived[targetName] = enemyDamageReceived.GetValueOrDefault(targetName) + amount;
                        }

                        if (owner is not null)
                        {
                            var effective = new EffectiveDamageEvent(
                                timestamp,
                                sourceId,
                                string.IsNullOrWhiteSpace(sourceName) ? owner.DisplayName : sourceName,
                                FormatActorId(owner.EntityId),
                                targetId,
                                targetName,
                                string.IsNullOrWhiteSpace(actionName) ? "Attack" : actionName,
                                amount,
                                Critical: crit,
                                DirectHit: dh,
                                IsPeriodic: false);
                            detailTracker.ObserveEffectiveDamage(effective, owner);
                            raidDpsEstimator.ObserveEffectiveDamage(effective, owner.DisplayName);
                        }
                        else
                        {
                            detailTracker.ObserveFallbackDamage(key, actionName, amount, crit, dh);
                        }
                    }
                    else if (targetPlayer is not null && owner is null)
                    {
                        MarkCombatActivity(timestamp, lineNumber);
                        GetOrCreatePlayer(targetPlayer.DisplayName, targetPlayer, false);
                    }
                }
                else if (FfxivActionEffectDecoder.TryDecodeHealing(flagsText, valueText, out var healAmount, out _) &&
                         healAmount > 0 && owner is not null)
                {
                    MarkCombatActivity(timestamp, lineNumber);
                    var acc = GetOrCreatePlayer(owner.DisplayName, owner, false);
                    acc.TotalHealing += healAmount;
                }
            }
        }

        private void ObservePeriodic(DateTimeOffset timestamp, string[] fields, int lineNumber)
        {
            if (fields.Length < 19)
            {
                return;
            }

            var targetId = NormalizeActorId(fields[2]);
            var targetName = fields[3].Trim();
            var kind = fields[4].Trim();
            if (!long.TryParse(fields[6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var amount) || amount <= 0)
            {
                return;
            }

            var sourceId = NormalizeActorId(fields[17]);
            var sourceName = fields[18].Trim();
            var owner = ResolvePlayerOwner(sourceId, sourceName);
            var targetPlayer = ResolvePlayerOwner(targetId, targetName);

            if (string.Equals(kind, "DoT", StringComparison.OrdinalIgnoreCase))
            {
                if (owner is not null && targetPlayer is null)
                {
                    MarkCombatActivity(timestamp, lineNumber);
                    var acc = GetOrCreatePlayer(owner.DisplayName, owner, false);
                    acc.TotalDamage += amount;
                    acc.DamageHits++;
                    if (!string.IsNullOrWhiteSpace(targetName) && !IsPlayerActorId(targetId))
                    {
                        enemyDamageReceived[targetName] = enemyDamageReceived.GetValueOrDefault(targetName) + amount;
                    }

                    var effective = new EffectiveDamageEvent(
                        timestamp,
                        sourceId,
                        string.IsNullOrWhiteSpace(sourceName) ? owner.DisplayName : sourceName,
                        FormatActorId(owner.EntityId),
                        targetId,
                        targetName,
                        "DoT",
                        amount,
                        Critical: false,
                        DirectHit: false,
                        IsPeriodic: true);
                    detailTracker.ObserveEffectiveDamage(effective, owner);
                    raidDpsEstimator.ObserveEffectiveDamage(effective, owner.DisplayName);
                }
            }
            else if (string.Equals(kind, "HoT", StringComparison.OrdinalIgnoreCase) && owner is not null)
            {
                MarkCombatActivity(timestamp, lineNumber);
                var acc = GetOrCreatePlayer(owner.DisplayName, owner, false);
                acc.TotalHealing += amount;
            }
        }

        private void ObserveDeath(DateTimeOffset timestamp, string[] fields, int lineNumber)
        {
            if (fields.Length < 4)
            {
                return;
            }

            var victimId = NormalizeActorId(fields[2]);
            var victimName = fields[3].Trim();
            var victim = ResolvePlayerOwner(victimId, victimName);
            if (victim is null)
            {
                return;
            }

            MarkCombatActivity(timestamp, lineNumber);
            var acc = GetOrCreatePlayer(victim.DisplayName, victim, false);
            acc.Deaths++;
        }

        public ActEncounterSnapshot BuildLivePreviewSnapshot(DateTimeOffset currentTime, bool isActive)
            => BuildSnapshotCore(currentTime, isActive);

        public ImportedLogEncounter? Build(DateTimeOffset endTime, int endLineNumber, ImportedLogOutcome outcome)
        {
            if (!hasMeaningfulCombat || players.Count == 0)
            {
                return null;
            }

            var effectiveEnd = endTime < firstCombatTime ? lastCombatTime : endTime;
            var snapshot = BuildSnapshotCore(effectiveEnd, isActive: false);
            if (snapshot.Combatants.Count == 0)
            {
                return null;
            }

            return new ImportedLogEncounter(
                encounterIndex,
                snapshot,
                outcome,
                startLineNumber,
                Math.Max(startLineNumber, endLineNumber),
                Math.Max(1, endLineNumber - startLineNumber + 1),
                contextHeaderLines);
        }

        private ActEncounterSnapshot BuildSnapshotCore(DateTimeOffset endTime, bool isActive)
        {
            var duration = endTime - firstCombatTime;
            if (duration < TimeSpan.FromSeconds(1))
            {
                duration = TimeSpan.FromSeconds(1);
            }

            var seconds = duration.TotalSeconds;
            var detail = detailTracker.BuildSnapshot(EncounterMode.DutyAttempt);
            var statsByPlayer = detail.TotalsByCombatant;

            var combatants = new List<ActCombatantSnapshot>(players.Count);
            foreach (var acc in players.Values)
            {
                var dps = acc.TotalDamage / seconds;
                var rdps = acc.IsLimitBreak
                    ? dps
                    : raidDpsEstimator.ResolveRate(acc.DisplayName, acc.TotalDamage, seconds) is > 0 and var estimatedRdps
                        ? estimatedRdps
                        : dps;
                statsByPlayer.TryGetValue(acc.DisplayName, out var extraStats);
                var totalHealing = acc.TotalHealing;
                var totalOverheal = extraStats.TotalOverheal;
                var totalDamageTaken = extraStats.TotalDamageTaken;
                var totalHealingTaken = extraStats.TotalHealingTaken;
                var job = !string.IsNullOrWhiteSpace(acc.Job)
                    ? acc.Job
                    : acc.Identity is not null && actorsById.TryGetValue(FormatActorId(acc.Identity.EntityId), out var actor)
                        ? actor.JobCode
                        : string.Empty;

                combatants.Add(new ActCombatantSnapshot(
                    acc.DisplayName,
                    acc.DisplayName,
                    acc.IsLimitBreak ? string.Empty : job,
                    acc.IsLocalPlayer,
                    acc.TotalDamage,
                    totalHealing,
                    acc.Deaths,
                    Dps: dps,
                    EncDps: dps,
                    ExtDps: dps,
                    DamageHits: acc.DamageHits,
                    CriticalHits: acc.CriticalHits,
                    CriticalDirectHits: acc.CriticalDirectHits,
                    Rdps: rdps,
                    DirectHits: acc.DirectHits,
                    HighestDamageAction: acc.HighestDamageAction,
                    HighestDamage: acc.HighestDamage,
                    PartyGroup: acc.PartyGroup,
                    TotalDamageTaken: totalDamageTaken,
                    TotalHealingTaken: totalHealingTaken,
                    TotalOverheal: totalOverheal,
                    HealHits: extraStats.HealHits,
                    CriticalHeals: extraStats.CriticalHeals));
            }

            var enemyName = enemyDamageReceived.Count > 0
                ? enemyDamageReceived.OrderByDescending(static pair => pair.Value).First().Key
                : string.IsNullOrWhiteSpace(zoneName) ? "Imported Encounter" : zoneName;

            var stableId = CreateStableEncounterId(sourceIdentity, encounterIndex, firstCombatTime);
            return new ActEncounterSnapshot(
                stableId,
                firstCombatTime,
                isActive ? null : endTime,
                string.IsNullOrWhiteSpace(zoneName) ? enemyName : zoneName,
                enemyName,
                combatants)
            {
                CombatDuration = duration,
                EncounterMode = territoryId > 0 ? EncounterMode.DutyAttempt : EncounterMode.OpenWorld,
                TerritoryId = territoryId,
                PartyCapacity = Math.Max(combatants.Count(static c => !string.Equals(c.Name, ChineseCombatChatContext.LimitBreakActorName, StringComparison.OrdinalIgnoreCase)), 0),
                ActionSummaries = detail.ActionSummaries,
                DeathEvents = detail.DeathEvents,
            };
        }

        private void MarkCombatActivity(DateTimeOffset timestamp, int lineNumber)
        {
            if (!hasMeaningfulCombat)
            {
                firstCombatTime = timestamp;
                hasMeaningfulCombat = true;
            }
            if (timestamp > lastCombatTime)
            {
                lastCombatTime = timestamp;
            }
            if (lineNumber > lastCombatLineNumber)
            {
                lastCombatLineNumber = lineNumber;
            }
        }

        private PlayerAccumulator GetOrCreatePlayer(string key, ActPlayerIdentity? identity, bool isLimitBreak)
        {
            if (!players.TryGetValue(key, out var acc))
            {
                acc = new PlayerAccumulator(
                    key,
                    identity,
                    isLimitBreak ? string.Empty : identity?.Job ?? string.Empty,
                    identity?.IsLocalPlayer == true,
                    identity?.PartyGroup ?? 0,
                    isLimitBreak);
                players[key] = acc;
            }
            else if (string.IsNullOrEmpty(acc.Job) && !string.IsNullOrEmpty(identity?.Job))
            {
                acc.Job = identity.Job;
            }

            return acc;
        }

        private ActPlayerIdentity? ResolvePlayerOwner(string actorId, string actorName)
        {
            var resolvedId = actorId;
            if (!string.IsNullOrEmpty(actorId) && ownerByActorId.TryGetValue(actorId, out var ownerId) && !string.IsNullOrEmpty(ownerId))
            {
                resolvedId = ownerId;
            }

            if (!string.IsNullOrEmpty(resolvedId) && identityByActorId.TryGetValue(resolvedId, out var byId))
            {
                return byId;
            }

            if (!string.IsNullOrEmpty(resolvedId) && IsPlayerActorId(resolvedId) &&
                uint.TryParse(resolvedId, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var entityId))
            {
                var name = !string.IsNullOrWhiteSpace(actorName)
                    ? actorName
                    : actorNameById.GetValueOrDefault(resolvedId, resolvedId);
                var job = actorsById.TryGetValue(resolvedId, out var info) ? info.JobCode : string.Empty;
                var synthetic = new ActPlayerIdentity(name, string.Empty, job, IsLocalPlayer: false, IsDead: false)
                {
                    EntityId = entityId,
                };
                identityByActorId[resolvedId] = synthetic;
                identityByName.TryAdd(name, synthetic);
                return synthetic;
            }

            if (!string.IsNullOrWhiteSpace(actorName) && identityByName.TryGetValue(actorName, out var byName))
            {
                return byName;
            }

            return null;
        }

        private void RebuildIdentityLookup()
        {
            identityByActorId.Clear();
            identityByName.Clear();
            foreach (var identity in identities)
            {
                var hexId = FormatActorId(identity.EntityId);
                identityByActorId[hexId] = identity;
                if (!string.IsNullOrWhiteSpace(identity.DisplayName))
                {
                    identityByName[identity.DisplayName] = identity;
                }
                if (!string.IsNullOrWhiteSpace(identity.Name))
                {
                    identityByName[identity.Name] = identity;
                }
            }
        }
    }

    internal sealed record ActorInfo(string Id, string Name, byte JobId, string JobCode, string OwnerId);

    private sealed class PlayerAccumulator(
        string displayName,
        ActPlayerIdentity? identity,
        string job,
        bool isLocalPlayer,
        int partyGroup,
        bool isLimitBreak)
    {
        public string DisplayName { get; } = displayName;
        public ActPlayerIdentity? Identity { get; } = identity;
        public string Job { get; set; } = job;
        public bool IsLocalPlayer { get; } = isLocalPlayer;
        public int PartyGroup { get; } = partyGroup;
        public bool IsLimitBreak { get; } = isLimitBreak;
        public long TotalDamage { get; set; }
        public long TotalHealing { get; set; }
        public int DamageHits { get; set; }
        public int CriticalHits { get; set; }
        public int DirectHits { get; set; }
        public int CriticalDirectHits { get; set; }
        public long HighestDamage { get; set; }
        public string HighestDamageAction { get; set; } = string.Empty;
        public int Deaths { get; set; }
    }

    internal static bool IsPlayerActorId(string actorId)
        => uint.TryParse(actorId, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) &&
           value >= 0x10000000 &&
           value < 0x20000000;

    internal static string NormalizeActorId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var trimmed = value.Trim();
        return uint.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed)
            ? parsed.ToString("X8", CultureInfo.InvariantCulture)
            : trimmed.ToUpperInvariant();
    }

    private static string FormatActorId(uint entityId)
        => entityId.ToString("X8", CultureInfo.InvariantCulture);

    private static Guid CreateStableEncounterId(string sourceIdentity, int index, DateTimeOffset startTime)
    {
        var input = $"{sourceIdentity}|{index}|{startTime.UtcTicks}";
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(input));
        return new Guid(hash);
    }
}
