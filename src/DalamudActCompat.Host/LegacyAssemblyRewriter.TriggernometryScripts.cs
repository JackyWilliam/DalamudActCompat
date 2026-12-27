using Mono.Cecil;

namespace DalamudActCompat.Host;

public static partial class LegacyAssemblyRewriter
{
    private static void SkipRepeatedTriggernometryScriptFailures(ModuleDefinition module)
    {
        // Matched by shape: players keep their own TN builds, and older ones have another interpreter.
        // Those run as they are, only without this protection.
        var original = module.Types
            .SelectMany(EnumerateTypes)
            .Where(type => type.Name == "Interpreter")
            .SelectMany(type => type.Methods)
            .SingleOrDefault(method => method.Name == "Evaluate" && !method.IsStatic && method.HasBody &&
                method.ReturnType.MetadataType == MetadataType.Void && method.Parameters.Count == 3 &&
                method.Parameters[0].ParameterType.MetadataType == MetadataType.String &&
                method.Parameters[1].ParameterType.MetadataType == MetadataType.String &&
                method.Parameters[2].ParameterType.Name == "Context");
        if (original is null)
        {
            Console.WriteLine("Triggernometry script evaluation has another shape; repeated compile errors are not limited.");
            return;
        }

        var wrapper = new MethodDefinition(original.Name, original.Attributes, original.ReturnType);
        foreach (var parameter in original.Parameters)
            wrapper.Parameters.Add(new(parameter.Name, parameter.Attributes, parameter.ParameterType));
        original.Name = HostPluginBridge.UnguardedScriptMethod;
        foreach (var caller in module.Types.SelectMany(EnumerateTypes).SelectMany(type => type.Methods).Where(method => method.HasBody))
        foreach (var instruction in caller.Body.Instructions)
            if (instruction.Operand is MethodReference called && called.Module == module &&
                called.MetadataToken == original.MetadataToken)
                instruction.Operand = wrapper;

        original.DeclaringType.Methods.Add(wrapper);
        ReplaceWithBridge(wrapper, module.ImportReference(typeof(HostPluginBridge).GetMethod(
            nameof(HostPluginBridge.EvaluateTriggernometryScript))!), loadInstance: true, loadParameters: true);
        Console.WriteLine("Triggernometry scripts that do not compile are not compiled again on every match.");
    }
}
