using System.Security.Cryptography;

namespace DalamudActCompat.Protocol;

// DACT no longer ships SilverDasher; players import their own copy. The importer and the Host
// share this check so an unsupported version is refused with a reason a player can act on,
// instead of being installed and then failing deep inside the Host's rewriter.
public static class SilverDasherCompatibility
{
    public const string PluginId = "silverdasher";
    public const string SupportedVersion = "0.7.0.1";
    public const string WeaverFileName = "SilverDasher.Weaver.dll";

    // The Host's compatibility layer was verified against this exact native library, and it
    // changes with every SilverDasher release, so it identifies the version more reliably than
    // the version text, which a repackaged ZIP can carry unchanged.
    public const string WeaverSha256 =
        "6DDE51EAF00369F9419F928216CFDCF4F7B055AB647F9A2987FAE614E0B6E074";

    public const string UnsupportedMessage =
        $"这份银山雀儿不是 DACT 适配过的版本。目前支持 {SupportedVersion}，请从银山雀儿官方渠道下载这个版本的完整 ZIP 后重新导入。";

    public const string IncompletePackageMessage =
        "银山雀儿需要完整的 ZIP（SilverDasher.dll 旁边要有 libs 和 data 文件夹）。如果只有解压后的文件夹，请把整个文件夹压缩成 ZIP 再导入。";

    public static bool IsSupported(string loaderAssemblyPath)
    {
        var weaver = Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(loaderAssemblyPath))!, "libs", WeaverFileName);
        if (!File.Exists(weaver)) return false;
        using var stream = File.OpenRead(weaver);
        return Convert.ToHexString(SHA256.HashData(stream)).Equals(WeaverSha256, StringComparison.Ordinal);
    }
}
