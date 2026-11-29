using Dalamud.Game;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace DalamudActCompat.Meter;

internal sealed class ZoneNameLocalizer(
    IDataManager dataManager,
    IPluginLog log)
{
    private IReadOnlyDictionary<uint, string>? localizedTerritories;
    private IReadOnlyDictionary<string, string>? localizedNames;
    private IReadOnlyDictionary<uint, string>? actTerritories;

    // The name ACT itself shows for this client: a duty's own name where the territory is a
    // duty ("禁地优雷卡 丰水之地"), the place name everywhere else. The parser names zones the
    // same way but always in English, and overlays written for the Chinese ACT print the zone
    // as it arrives (feedback a50f567d). Localize below keeps the place name for every
    // territory; the meter, history and the trigger zone already rely on that, so it stays.
    public string LocalizeAsAct(uint? territoryId, string zoneName)
    {
        try
        {
            actTerritories ??= BuildActNames();
            return ResolveActName(territoryId, zoneName, actTerritories);
        }
        catch (Exception ex)
        {
            log.Warning($"Overlay zone-name localization was unavailable: {ex.Message}");
            actTerritories = new Dictionary<uint, string>();
            return zoneName;
        }
    }

    // Only the territory can be trusted here: the Chinese client carries no English names to
    // look the parser's name up by, so an unknown territory keeps the name it came with.
    internal static string ResolveActName(
        uint? territoryId,
        string zoneName,
        IReadOnlyDictionary<uint, string> actTerritories)
        => territoryId is > 0 &&
           actTerritories.TryGetValue(territoryId.Value, out var localized) &&
           !string.IsNullOrWhiteSpace(localized)
            ? localized
            : zoneName;

    internal static string ChooseActName(string? dutyName, string? placeName)
        => !string.IsNullOrWhiteSpace(dutyName) ? dutyName : placeName ?? string.Empty;

    private IReadOnlyDictionary<uint, string> BuildActNames()
    {
        var territories = new Dictionary<uint, string>();
        foreach (var territory in dataManager.GetExcelSheet<TerritoryType>())
        {
            var name = ChooseActName(
                territory.ContentFinderCondition.ValueNullable?.Name.ToString(),
                territory.PlaceName.ValueNullable?.Name.ToString());
            if (!string.IsNullOrWhiteSpace(name))
            {
                territories.TryAdd(territory.RowId, name);
            }
        }

        return territories;
    }

    public string Localize(uint? territoryId, string zoneName)
    {
        try
        {
            if (localizedTerritories is null || localizedNames is null)
            {
                (localizedTerritories, localizedNames) = BuildLocalizedNames();
            }

            return ResolveByTerritory(
                territoryId,
                zoneName,
                localizedTerritories,
                localizedNames);
        }
        catch (Exception ex)
        {
            log.Warning($"Meter zone-name localization was unavailable: {ex.Message}");
            localizedTerritories = new Dictionary<uint, string>();
            localizedNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            return zoneName;
        }
    }

    internal static string Resolve(
        string zoneName,
        IReadOnlyDictionary<string, string> localizedNames)
        => localizedNames.TryGetValue(zoneName, out var localized) &&
           !string.IsNullOrWhiteSpace(localized)
            ? localized
            : zoneName;

    internal static string ResolveByTerritory(
        uint? territoryId,
        string zoneName,
        IReadOnlyDictionary<uint, string> localizedTerritories,
        IReadOnlyDictionary<string, string> localizedNames)
    {
        if (territoryId is > 0 &&
            localizedTerritories.TryGetValue(territoryId.Value, out var localized) &&
            !string.IsNullOrWhiteSpace(localized))
        {
            return localized;
        }

        return Resolve(zoneName, localizedNames);
    }

    private (
        IReadOnlyDictionary<uint, string> Territories,
        IReadOnlyDictionary<string, string> Names) BuildLocalizedNames()
    {
        var territories = new Dictionary<uint, string>();
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var localizedSheet = dataManager.GetExcelSheet<TerritoryType>();
        var englishSheet = dataManager.GetExcelSheet<TerritoryType>(ClientLanguage.English);
        foreach (var localizedTerritory in localizedSheet)
        {
            var localized = localizedTerritory.PlaceName.ValueNullable?.Name.ToString();
            if (string.IsNullOrWhiteSpace(localized))
            {
                continue;
            }

            territories.TryAdd(localizedTerritory.RowId, localized);
            var englishTerritory = englishSheet.GetRow(localizedTerritory.RowId);
            var english = englishTerritory.PlaceName.ValueNullable?.Name.ToString();
            if (!string.IsNullOrWhiteSpace(english))
            {
                names.TryAdd(english, localized);
            }
        }

        return (territories, names);
    }
}
