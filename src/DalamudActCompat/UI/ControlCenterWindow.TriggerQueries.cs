using Dalamud.Bindings.ImGui;
using DalamudActCompat.Compatibility.PluginHost;
using DalamudActCompat.UI.Kit;

namespace DalamudActCompat.UI;

// 扩展页：只属于某个扩展的设置，画在它那一行的正下方。
public sealed partial class ControlCenterWindow
{
    private const string TriggernometryId = "triggernometry";

    // 和扩展的名字左对齐，看得出是它底下的一项。
    private const float ExtensionNameLeft = 50;

    private bool DrawExtensionSettings(IReadOnlyList<InstalledActPlugin> installedPlugins, string extensionId)
    {
        var isInstalled = installedPlugins.Any(plugin => plugin.Manifest.Id == extensionId);
        if (!isInstalled || extensionId != TriggernometryId)
        {
            return false;
        }

        var indent = ExtensionNameLeft * DactUi.S;
        ImGui.Indent(indent);
        var changed = DrawTriggerUserQuerySetting();
        ImGui.Unindent(indent);
        return changed;
    }

    // 队友能不能用默语查到你在用宝宝椅。
    private bool DrawTriggerUserQuerySetting()
    {
        var answers = configuration.AnswerTriggerUserQueries;
        var changed = DactUi.ToggleRow(
            text.Get("让队友查得到我在用宝宝椅", "Let party members see that I use trigger packs"),
            ref answers,
            text.Get(
                "队友打 /e ?user 时，你会自动回应。关掉就不回应；你自己去查别人时，对方还是看得到你。",
                "You answer automatically when a party member types /e ?user. Turn this off to stay silent. Members you ask yourself can still see you."));
        configuration.AnswerTriggerUserQueries = answers;
        return changed;
    }
}
