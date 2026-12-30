using System.Collections.Generic;
using System.Text;
using FlaxEngine;

namespace Game;

/// <summary>
/// 一个机娘的设定 (给生成剧情的小模型看)。在 Content 窗口右键 → New → Json Asset → 选 Game.CharacterSheet。
/// 例子：Content/Story/Characters/MapleQ。
/// 模型只会照这里写的来，没写的东西它会自己编，所以越详细越好；不想让它碰的写进「禁止」。
/// </summary>
public class CharacterSheet
{
    [Tooltip("名字 (中文)，也是剧情里说话的人")]
    public string NameZh;

    [Tooltip("型号 / 全名")]
    public string Model;

    [Tooltip("一句话概括，例如：速度型，极度高速但不稳定")]
    public string Summary;

    [Tooltip("性格")]
    [MultilineText]
    public string Personality;

    [Tooltip("说话方式：语气、口头禅、怎么称呼玩家、用不用敬语…")]
    [MultilineText]
    public string SpeechStyle;

    [Tooltip("和玩家 (车手) 的关系")]
    [MultilineText]
    public string Relationship;

    [Tooltip("背景故事 (可以不写)")]
    [MultilineText]
    public string Background;

    [Tooltip("能力 / 技能 (游戏里的，用她自己的话怎么说)")]
    [MultilineText]
    public string Abilities;

    [Tooltip("台词例子，每格一句。模型会模仿这些的语气，3~8 句效果最好")]
    public string[] ExampleLines;

    [Tooltip("绝对不能写的东西 (例如：不要写她的过去、不要让她哭…)")]
    [MultilineText]
    public string Forbidden;

    /// <summary>给模型看的设定文字，没填的项不写。</summary>
    public string ToPromptZh()
    {
        var sb = new StringBuilder();
        Add(sb, "名字", NameZh);
        Add(sb, "型号", Model);
        Add(sb, "概括", Summary);
        Add(sb, "性格", Personality);
        Add(sb, "说话方式", SpeechStyle);
        Add(sb, "和车手的关系", Relationship);
        Add(sb, "背景", Background);
        Add(sb, "能力", Abilities);

        var lines = new List<string>();
        if (ExampleLines != null)
        {
            foreach (var line in ExampleLines)
            {
                if (!string.IsNullOrWhiteSpace(line))
                    lines.Add(line.Trim());
            }
        }
        if (lines.Count > 0)
        {
            sb.AppendLine("台词例子 (照这个语气说话)：");
            foreach (var line in lines)
                sb.Append("- ").AppendLine(line);
        }
        Add(sb, "禁止", Forbidden);
        return sb.ToString();
    }

    private static void Add(StringBuilder sb, string label, string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            sb.Append(label).Append("：").AppendLine(value.Trim());
    }
}
