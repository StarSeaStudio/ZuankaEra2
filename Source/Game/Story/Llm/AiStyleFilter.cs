using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Game;

/// <summary>
/// 找出“AI 味”的句子。模型写完以后检查每一句，有问题的重写或者删掉。
///   AI 味：这不是他的害怕——而是灵魂的震颤。他站在那里，指尖掐进肉里，指节发白。
///   人写的：他浑身发抖，露出恐惧的神色。
/// 发现新的 AI 味写法，加到 Patterns 里就行 (每条：正则, 说明)。
/// </summary>
public static class AiStyleFilter
{
    private static readonly (Regex Regex, string Why)[] Patterns =
    {
        // 句式
        (new Regex("不是.{0,12}[，,——-]*\\s*而是"), "不是……而是……"),
        (new Regex("与其说.{0,12}不如说"), "与其说……不如说……"),
        (new Regex("——|—|--"), "破折号"),
        (new Regex("(……|\\.\\.\\.).*(……|\\.\\.\\.)"), "一句里两个省略号"),

        // 身体特写 (直接写情绪就好)
        (new Regex("指节|指尖|掐进|喉结|嘴角(勾|上扬|微微)|眼底|瞳孔|呼吸一滞|心脏(漏跳|猛地)"), "身体特写"),

        // 空洞的大词
        (new Regex("灵魂|宿命|命运的|仿佛|宛如|如同.{0,6}般|一丝|某种|无声地|深处"), "空洞的大词 / 比喻"),
    };

    /// <summary>这一句有哪些 AI 味 (空 = 没问题)。</summary>
    public static List<string> Check(string text)
    {
        var problems = new List<string>();
        if (string.IsNullOrEmpty(text))
            return problems;
        foreach (var (regex, why) in Patterns)
        {
            if (regex.IsMatch(text))
                problems.Add(why);
        }
        return problems;
    }

    /// <summary>有 AI 味的句子数。</summary>
    public static int CountBad(StorySlide[] slides)
    {
        int bad = 0;
        foreach (var slide in slides)
        {
            if (Check(slide.TextZh).Count > 0)
                bad++;
        }
        return bad;
    }

    /// <summary>
    /// 给模型看的写法要求。只说“怎么写”，少列禁用词 (小模型看到词反而容易照抄)，剩下的交给 Check。
    /// </summary>
    public const string PromptRules =
        "Writing style (very important):\n" +
        "- Write plainly, the way ordinary people talk. Say emotions directly, e.g. 'He was so scared he was shaking.'\n" +
        "- No metaphors, no parallel structures, no 'not X, but Y', no dashes.\n" +
        "- No close-ups of the body such as fingers, eyes, or breathing.\n" +
        "- Dialogue should sound like something actually said out loud: short and casual. Each line no more than 20 characters, no metaphors.\n" + 
        "- write them in English first,then translate to {name}.\n" +
        "- Avoid empty words like 'soul', 'fate', 'as if', 'somehow', 'deep inside'.\n" +
        "- Avoid repeating the same word or phrase in the same line.\n" +
        "- Avoid using ellipses '...' or dashes '--' in the same line.\n" +
        "- Avoid using '...' or '--' at the beginning or end of a line.\n" +
        "- Avoid using '...' or '--' in the middle of a line.\n" +
        "- Avoid using '...' or '--' in the same line as a dialogue tag (e.g. 'he said', 'she asked').\n" +
        "- Avoid using '...' or '--' in the same line as a description of a character's thoughts or feelings.\n" +
        "- Avoid using '...' or '--' in the same line as a description of a character's actions.\n" +
        "- Avoid using '...' or '--' in the same line as a description of a character's appearance.\n" + 
        "- Avoid using '...' or '--' in the same line as a description of a character's surroundings.\n" +
        "- Avoid using '...' or '--' in the same line as a description of a character's environment.\n" +
        "- Avoid using '...' or '--' in the same line as a description of a character's situation.\n" +
        "- Avoid using '...' or '--' in the same line as a description of a character's context.\n" +
        "- Avoid! Avoid! Avoid! using . and 。 too many times in a line.\n" +
        "Describe emotions through direct feelings or simple everyday actions (e.g., sitting down, slamming a door, stepping back), but don't use it too many times in a line,only 1 time in 10 lines.\n" + 
        "About 6-20 words per line, 1-2 lines per slide, 1-2 slides per scene. Avoid using too many words in a line, only 1 time in 10 lines.\n" ;
}
