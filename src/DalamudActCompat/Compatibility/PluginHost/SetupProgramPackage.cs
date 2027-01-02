using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using DalamudActCompat.Infrastructure.Diagnostics;

namespace DalamudActCompat.Compatibility.PluginHost;

/// <summary>
/// Takes the plugin out of a setup program made for the original ACT. Such a program looks for
/// ACT's own folders and edits ACT's settings, so running it would do nothing for DACT and would
/// hand it administrator rights. The files it installs sit inside it as .NET resources, so they are
/// read from there and the program itself never runs.
/// </summary>
internal static class SetupProgramPackage
{
    private const string DllExtension = ".dll";

    // Windows Forms and WPF keep their own pictures and texts in these; no plugin asks for them.
    private const string FrameworkResourceExtension = ".resources";

    public static void Unpack(Stream setupProgram, string destination)
    {
        var resources = ReadResources(setupProgram);

        // The compiler stores a file as "<project>.<folder>.<file name>", and both halves may hold
        // dots. A managed DLL knows its own name, which tells where the file name starts.
        var assemblyNames = resources
            .Where(static resource => resource.Name.EndsWith(DllExtension, StringComparison.OrdinalIgnoreCase))
            .Select(static resource => (resource.Name, FileName: ReadAssemblyFileName(resource.Content)))
            .Where(static resource => resource.FileName is not null)
            .ToDictionary(static resource => resource.Name, static resource => resource.FileName!, StringComparer.Ordinal);

        // Nothing to load: packed by another tool, or downloaded only when the program runs.
        if (assemblyNames.Count == 0) throw new InvalidDataException(FailureText.SetupProgramNotSupported);

        var prefixes = assemblyNames
            .Where(static entry => entry.Key.EndsWith("." + entry.Value, StringComparison.OrdinalIgnoreCase))
            .Select(static entry => entry.Key[..^entry.Value.Length])
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(static prefix => prefix.Length)
            .ToArray();

        foreach (var (name, content) in resources)
        {
            var fileName = assemblyNames.GetValueOrDefault(name) ?? WithoutPrefix(name, prefixes);
            if (!IsPlainFileName(fileName)) continue;

            foreach (var folder in FoldersFor(fileName, content, isManaged: assemblyNames.ContainsKey(name)))
            {
                var directory = Path.Combine(destination, folder);
                Directory.CreateDirectory(directory);

                var target = Path.Combine(directory, fileName);
                if (!File.Exists(target)) File.WriteAllBytes(target, content);
            }
        }
    }

    private static List<(string Name, byte[] Content)> ReadResources(Stream setupProgram)
    {
        try
        {
            using var program = new PEReader(setupProgram, PEStreamOptions.LeaveOpen);
            if (!program.HasMetadata || program.PEHeaders.CorHeader is not { } header)
                throw new InvalidDataException(FailureText.SetupProgramNotSupported);

            var metadata = program.GetMetadataReader();
            var section = program.GetSectionData(header.ResourcesDirectory.RelativeVirtualAddress);
            var resources = new List<(string, byte[])>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            var totalBytes = 0L;
            foreach (var handle in metadata.ManifestResources)
            {
                var resource = metadata.GetManifestResource(handle);
                var name = metadata.GetString(resource.Name);

                // One with an implementation lives in another file, which is not here.
                if (!resource.Implementation.IsNil ||
                    name.EndsWith(FrameworkResourceExtension, StringComparison.OrdinalIgnoreCase) ||
                    !names.Add(name)) continue;

                // Each resource is its length followed by its bytes.
                var offset = checked((int)resource.Offset);
                var length = section.GetReader(offset, sizeof(int)).ReadInt32();
                totalBytes += length;
                if (resources.Count >= ActPluginPackageInstaller.MaximumEntryCount ||
                    totalBytes > ActPluginPackageInstaller.MaximumExpandedBytes)
                    throw new InvalidDataException(FailureText.SetupProgramNotSupported);

                resources.Add((name, section.GetReader(offset + sizeof(int), length).ReadBytes(length)));
            }

            return resources;
        }
        catch (Exception ex) when (ex is BadImageFormatException or ArgumentException or OverflowException or InvalidOperationException)
        {
            throw new InvalidDataException(FailureText.SetupProgramNotSupported, ex);
        }
    }

    private static string? ReadAssemblyFileName(byte[] content)
    {
        try
        {
            using var library = new PEReader(new MemoryStream(content));
            if (!library.HasMetadata) return null;

            var metadata = library.GetMetadataReader();
            return metadata.IsAssembly
                ? metadata.GetString(metadata.GetAssemblyDefinition().Name) + DllExtension
                : null;
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    // A native library is looked for next to the DLL that calls it, but some callers, SQLite for
    // one, look in a folder named after the processor first. Both places cost one small copy.
    private static string[] FoldersFor(string fileName, byte[] content, bool isManaged)
        => !isManaged && fileName.EndsWith(DllExtension, StringComparison.OrdinalIgnoreCase)
            ? MachineOf(content) switch
            {
                Machine.Amd64 => [string.Empty, "x64"],

                // The Host is a 64-bit program. A 32-bit library beside the plugin could only get
                // in the way of the right one.
                Machine.I386 => ["x86"],
                _ => [string.Empty],
            }
            : [string.Empty];

    private static Machine MachineOf(byte[] content)
    {
        try
        {
            using var library = new PEReader(new MemoryStream(content));
            return library.PEHeaders.CoffHeader.Machine;
        }
        catch (BadImageFormatException)
        {
            return Machine.Unknown;
        }
    }

    private static string WithoutPrefix(string resourceName, string[] prefixes)
    {
        var prefix = prefixes.FirstOrDefault(prefix => resourceName.StartsWith(prefix, StringComparison.Ordinal));
        return prefix is null ? resourceName : resourceName[prefix.Length..];
    }

    // The name comes from somebody else's file and must not point outside the install folder.
    private static bool IsPlainFileName(string name)
        => name.Trim(' ', '.').Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
}
