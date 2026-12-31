namespace DalamudActCompat.UI;

// 每款节日皮肤自己的说法。以后加节日皮肤只在这里添一条，提示和皮肤页不用改。
internal static class SeasonalSkinTexts
{
    // 刚收到时，主窗口里的提示。
    public static string Received(SkinDefinition skin, UiText text)
    {
        var name = text.Get(skin.ChineseName, skin.EnglishName);
        return skin.Id switch
        {
            SkinCatalog.MidnightFireworks => text.Format($"收到元旦皮肤「{skin.ChineseName}」！可在设置中使用。", $"New Year's gift: the {name} skin! Apply it in Settings."),
            _ => text.Format($"收到星芒节皮肤「{skin.ChineseName}」！可在设置中使用。", $"Starlight gift: the {name} skin! Apply it in Settings."),
        };
    }

    // 皮肤页里，已经拥有时的说明。
    public static string Owned(SkinDefinition skin, UiText text) => skin.Id switch
    {
        SkinCatalog.MidnightFireworks => text.Get("元旦限定外观，已永久解锁。", "A New Year's gift, yours to keep."),
        _ => text.Get("星芒节限定外观，已永久解锁。", "A Starlight Celebration gift, yours to keep."),
    };
}
