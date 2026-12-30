using FlaxEngine;

namespace Game;

/// <summary>
/// 一页剧情 (像 PPT 的一页)：一张图 + 谁在说话 + 一句话。
/// 文字里写 {name} 会换成玩家起的名字。西班牙语留空 = 用英语。
/// </summary>
public class StorySlide
{
    [Tooltip("这一页的图 (CG)。留空 = 用 StoryPlayer 上的占位图")]
    public Texture Image;

    [Tooltip("说话的人 (中文)。留空 = 旁白，不显示名字")]
    public string SpeakerZh;
    public string SpeakerEn;
    public string SpeakerEs;

    [Tooltip("这一页的文字 (中文)。{name} = 玩家名字")]
    [MultilineText]
    public string TextZh;
    [MultilineText]
    public string TextEn;
    [MultilineText]
    public string TextEs;

    public string Speaker => Pick(SpeakerZh, SpeakerEn, SpeakerEs);
    public string Text => Pick(TextZh, TextEn, TextEs);

    private static string Pick(string zh, string en, string es)
    {
        switch (Tr.Language)
        {
        case TextLanguage.Chinese:
            return string.IsNullOrEmpty(zh) ? en : zh;
        case TextLanguage.Spanish:
            return string.IsNullOrEmpty(es) ? en : es;
        default:
            return string.IsNullOrEmpty(en) ? zh : en;
        }
    }
}

/// <summary>
/// 一段剧情 = 很多页。在 Content 窗口右键 → New → Json Asset → 选 Game.StoryScene 新建，
/// 然后在 Slides 里点 + 加页。例子：Content/Story/Intro。
/// </summary>
public class StoryScene
{
    public StorySlide[] Slides;
}
