namespace DalamudActCompat.UI.Kit;

// The "raw JSON" views draw their text with ImGui every frame. A history file with skill
// breakdowns runs to megabytes, and wrapping that much text each frame freezes the game, so
// the views show only the start of the file (computed once when it is loaded).
internal static class RawJsonPreview
{
    internal const int MaxCharacters = 64 * 1024;

    public static string Limit(string json)
    {
        if (json.Length <= MaxCharacters)
        {
            return json;
        }

        return json[..MaxCharacters] +
               $"\n\n… ({json.Length / 1024:N0} KiB in total; only the first {MaxCharacters / 1024} KiB are shown)";
    }
}
