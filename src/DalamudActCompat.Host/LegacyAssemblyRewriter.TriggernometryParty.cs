using Mono.Cecil;
using Mono.Cecil.Cil;

namespace DalamudActCompat.Host;

public static partial class LegacyAssemblyRewriter
{
    // See TriggernometryPartyOrder. Both calls go to the start of the panel's own methods: the
    // remembered order is then overridden by the one of this session, if there is one, and the
    // labels are still in the order the player saved.
    private static void KeepTriggernometryPartyOrder(ModuleDefinition module)
    {
        var panel = module.Types.SelectMany(EnumerateTypes)
            .SingleOrDefault(type => type.FullName == "Triggernometry.UI.CustomControls.PartyListPanel");
        MethodDefinition? Find(string name) => panel?.Methods.SingleOrDefault(method =>
            method.Name == name && method.Parameters.Count == 0 && !method.IsStatic && method.HasBody);
        if (Find("LoadFromConfig") is not { } load || Find("SaveToConfig") is not { } save)
        {
            // Older TN builds have no such panel. Everything else works without it.
            Console.WriteLine("Triggernometry party order is not kept: this version has no party panel.");
            return;
        }

        CallFirst(load, nameof(HostPluginBridge.RestoreTriggernometryPartyOrder));
        CallFirst(save, nameof(HostPluginBridge.RememberTriggernometryPartyOrder));
        Console.WriteLine("Triggernometry party order is kept across Host restarts.");

        void CallFirst(MethodDefinition method, string bridge)
        {
            var il = method.Body.GetILProcessor();
            var first = method.Body.Instructions[0];
            il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(first, il.Create(OpCodes.Call, module.ImportReference(typeof(HostPluginBridge).GetMethod(bridge, [typeof(object)])!)));
        }
    }
}
