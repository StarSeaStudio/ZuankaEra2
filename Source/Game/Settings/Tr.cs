using FlaxEngine;

namespace Game;

/// <summary>剧情等三语文字用哪一种：中文以外的语言 (包括法语、日语等) 用英语。</summary>
public enum TextLanguage
{
    Chinese,
    English,
    Spanish,
}

/// <summary>
/// 代码里的文字翻译。key 对应 Content/Localization 里的字符串表；找不到就用 fallback。
/// 例：Tr.Get("upgrade.money", "Money")，Tr.Format("upgrade.trained", "Training done: {0} +1", name)
/// </summary>
public static class Tr
{
    /// <summary>现在用的语言。</summary>
    public static TextLanguage Language
    {
        get
        {
            var name = Localization.CurrentLanguage?.Name ?? string.Empty;
            if (name.StartsWith("zh"))
                return TextLanguage.Chinese;
            if (name.StartsWith("es"))
                return TextLanguage.Spanish;
            return TextLanguage.English;
        }
    }

    public static string Get(string key, string fallback)
    {
        var text = Localization.GetString(key, fallback);
        return string.IsNullOrEmpty(text) ? fallback : text;
    }

    public static string Format(string key, string fallback, params object[] args)
    {
        return string.Format(Get(key, fallback), args);
    }

    // 七项属性 (顺序和 PanelStat 一致)
    private static readonly string[] StatKeys = { "stat.drift", "stat.acceleration", "stat.cornering", "stat.charge", "stat.stability", "stat.resistance", "stat.endurance" };
    private static readonly string[] StatFallbacks = { "Drift", "Acceleration", "Cornering", "Charge", "Stability", "Impact resistance", "Endurance" };

    public static int StatCount => StatKeys.Length;

    public static string Stat(int index)
    {
        return index >= 0 && index < StatKeys.Length ? Get(StatKeys[index], StatFallbacks[index]) : "?";
    }
}
