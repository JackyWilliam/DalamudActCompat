using System.Reflection;
using System.Windows.Forms;

namespace DalamudActCompat.Host;

public static partial class HostPluginBridge
{
    private static TriggernometryPartyOrder? triggernometryPartyOrder;

    internal static void KeepTriggernometryPartyOrderIn(string path) => triggernometryPartyOrder = new TriggernometryPartyOrder(path);

    /// <summary>Runs before TN's party panel reads the order of this session, which still wins.</summary>
    public static void RestoreTriggernometryPartyOrder(object panel)
        => UseTriggernometryPartyPanel(panel, "restored", (memory, labels, names, setOrder) =>
        {
            if (memory.Recall(names) is not { } order) return;
            setOrder(order.Select(name => labels[Array.IndexOf(names, name)]).ToArray());
        });

    /// <summary>Runs when the player saves the settings window of a trigger pack.</summary>
    public static void RememberTriggernometryPartyOrder(object panel)
        => UseTriggernometryPartyPanel(panel, "remembered", (memory, _, names, _) => memory.Remember(names));

    private static void UseTriggernometryPartyPanel(
        object panel,
        string what,
        Action<TriggernometryPartyOrder, Label[], string[], Action<Label[]>> use)
    {
        if (triggernometryPartyOrder is not { } memory) return;
        try
        {
            const BindingFlags members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var type = panel.GetType();
            var labels = (Label[])type.GetMethod("GetLabels", members, Type.EmptyTypes)!.Invoke(panel, null)!;
            var names = labels.Select(label => (string?)label.GetType().GetField("PlayerName", members)!.GetValue(label) ?? string.Empty).ToArray();
            use(memory, labels, names, order => type.GetMethod("SetOrder", members, [typeof(IEnumerable<Label>)])!.Invoke(panel, [order]));
        }
        catch (Exception ex)
        {
            // The window has to open and save as it always did even when this convenience fails.
            Console.Error.WriteLine($"Triggernometry party order was not {what}: {ex.GetBaseException().Message}");
        }
    }
}
