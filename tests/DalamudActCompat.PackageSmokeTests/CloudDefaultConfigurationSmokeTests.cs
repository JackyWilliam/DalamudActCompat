using DalamudActCompat.Infrastructure.Storage;
using DalamudActCompat.Plugin;
using DalamudActCompat.Protocol;
using DalamudActCompat.UI;
using Newtonsoft.Json;

// 默认配置不上传：否则重装后的第一次自动同步会把用户原来的备份挤掉。是否默认由打包时判断。
internal static class CloudDefaultConfigurationSmokeTests
{
    public static async Task RunAsync(string root)
    {
        var configRoot = Path.Combine(root, "cloud-defaults");
        var paths = new PluginPaths(Path.Combine(configRoot, "DalamudActCompat"));
        paths.EnsureCreated();
        var mainFile = Path.Combine(configRoot, "DalamudActCompat.json");
        var backups = new PortableConfigurationBackupService();
        var exports = 0;

        async Task Save(PluginConfiguration value) => await File.WriteAllTextAsync(mainFile,
            JsonConvert.SerializeObject(value, new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.Objects }));
        async Task Expect(bool isDefault, string scenario)
        {
            var exported = await backups.ExportAsync(paths.ConfigDirectory, Path.Combine(root, $"cloud-default-{++exports}.zip"), default);
            Check(exported.IsDefaultConfiguration == isDefault, $"{scenario} was classified as {(isDefault ? "custom" : "default")}.");
        }

        await Save(new());
        await Expect(true, "Fresh defaults with generated slot IDs");
        var config = new PluginConfiguration();
        config.ApplyMigrations();
        config.LogDirectory = @"D:\AnotherMachine\CombatLogs";
        config.ActPluginDirectory = @"D:\AnotherMachine\ACT";
        await Save(config);
        await Expect(true, "Initialized defaults with local machine paths");
        await File.WriteAllTextAsync(mainFile, "{\"Version\":16}");
        await Expect(true, "Older sparse defaults");
        await Save(config);
        FoxTtsConfigurationDefaults.Ensure(paths.ConfigDirectory);
        await Expect(true, "First-start FoxTTS configuration");

        config.Appearance.UnlockedEasterEggs.Add(SkinCatalog.NeonPink);
        await Save(config);
        await Expect(false, "An unlock-only change");
        config.Appearance.SelectedSkin = SkinCatalog.NeonPink;
        await Save(config);
        await Expect(false, "A selected skin");
        config.ResetToDefaults(config.LogDirectory);
        await Save(config);
        await Expect(true, "A configuration reset to defaults");
        config.Meter.ClassicWindow.ItemWidth += 12;
        await Save(config);
        await Expect(false, "A customized meter");
        await Save(new());
        var triggers = Path.Combine(paths.ConfigDirectory, "Config", "Triggernometry.config.xml");
        await File.WriteAllTextAsync(triggers, "<Triggernometry><Trigger Name=\"custom fixture\" /></Triggernometry>");
        await Expect(false, "Default main configuration with custom triggers");
        File.Delete(triggers);
        await File.WriteAllTextAsync(mainFile, "{\"FutureCustomField\":\"keep-me\"}");
        await Expect(false, "A configuration with unknown fields");
        Console.WriteLine("Cloud defaults: fresh/reset/local paths/generated IDs/legacy/FoxTTS are defaults; unlocks, skins, meter, extensions and unknown data are not.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
