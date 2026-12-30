using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using FlaxEngine;

namespace Game;

/// <summary>
/// 用本地小模型 (LocalLlm) 写比赛后的小剧情，变成 StoryPlayer 能放的页。
/// 模型只负责“怎么说”：角色设定 (CharacterSheet) 和发生了什么 (RaceSummary) 都是游戏给的。
/// 输出被 JSON Schema 锁住：3~6 句，每句 60 字以内，说话的人只能是这个机娘 / 玩家 / 旁白。
/// 模型没装、太慢、出错时，用手写的备用台词，游戏不会卡住。
/// </summary>
public static class StoryGenerator
{
    private const string PlayerSpeaker = "车手";
    private const string NarratorSpeaker = "旁白";
    private const int MaxLineLength = 60;
    private const int MaxAttempts = 2;
    private const int MinLinesAfterFilter = 2;

    /// <summary>可以在后台线程调用。永远不会抛异常，最差返回备用台词。</summary>
    public static async Task<StorySlide[]> GenerateAsync(CharacterSheet character, RaceSummary race)
    {
        if (character == null || string.IsNullOrWhiteSpace(character.NameZh))
        {
            Debug.LogWarning("StoryGenerator: 没有角色设定 (CharacterSheet)，用备用台词");
            return Fallback(character, race);
        }

        // 有 AI 味就再写一次 (每次约 20 秒，所以最多 2 次)，取 AI 味最少的那次
        StorySlide[] best = null;
        string bestReply = null;
        int bestBad = int.MaxValue;
        for (int attempt = 1; attempt <= MaxAttempts && bestBad > 0; attempt++)
        {
            try
            {
                var reply = await LocalLlm.ChatAsync(BuildSystemPrompt(character), BuildUserPrompt(race), BuildSchema(character));
                var slides = Parse(reply, character);
                if (slides.Length == 0)
                {
                    Debug.LogWarning("StoryGenerator: 模型的回答没法用: " + reply);
                    continue;
                }
                int bad = AiStyleFilter.CountBad(slides);
                if (bad > 0)
                    Debug.Log($"StoryGenerator: 第 {attempt} 次有 {bad} 句 AI 味");
                if (bad < bestBad)
                {
                    best = slides;
                    bestReply = reply;
                    bestBad = bad;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("StoryGenerator: 生成失败: " + e.Message);
                break; // 模型没启动 / 出错，再试也没用
            }
        }

        if (best == null)
            return Fallback(character, race);

        SaveForReview(character, race, bestReply);
        if (bestBad == 0)
            return best;

        // 还是有 AI 味：把那几句删掉，剩下的够用就用
        var clean = new List<StorySlide>();
        foreach (var slide in best)
        {
            var problems = AiStyleFilter.Check(slide.TextZh);
            if (problems.Count == 0)
                clean.Add(slide);
            else
                Debug.Log($"StoryGenerator: 删掉 ({string.Join("、", problems)})：{slide.TextZh}");
        }
        return clean.Count >= MinLinesAfterFilter ? clean.ToArray() : Fallback(character, race);
    }

    private static string BuildSystemPrompt(CharacterSheet c)
    {
        return
            "你是一个赛车游戏的剧情作者。游戏里的赛车是「机娘」：能变成少女形态的赛车，有自己的性格，和车手 (玩家) 一起比赛。\n" +
            "下面是这个机娘的设定。只能按设定写，设定里没有的过去、家人、组织、能力都不要编。\n\n" +
            c.ToPromptZh() + "\n" +
            "写作要求：\n" +
            "- 写一段比赛刚结束时的短场景，3 到 6 句。\n" +
            $"- 说话的人只能是「{c.NameZh}」「{PlayerSpeaker}」「{NarratorSpeaker}」。{c.NameZh}至少说两句。\n" +
            $"- 每句不超过 {MaxLineLength} 个字。用简体中文。\n" +
            "- 需要叫车手名字的时候写 {name}，游戏会换成玩家的名字。\n" +
            "- 只写比赛记录里真的发生的事。没有记录的输赢、名次、对手、观众都不要写。\n" +
            "- 技能只有记录里写了名字才能提。撞车多就不要夸稳，撞车少才可以。\n" +
            "- 用她的性格和说话方式反应这场比赛，不要写成报告。\n\n" +
            AiStyleFilter.PromptRules;
    }

    private static string BuildUserPrompt(RaceSummary race)
    {
        // /no_think：Qwen3 的开关，不要先“思考” (LocalLlm 里也关了，这里再保险一次)
        return race.ToPromptZh() + "\n写这场比赛结束后的场景。/no_think";
    }

    private static JsonObject BuildSchema(CharacterSheet c)
    {
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["lines"] = new JsonObject
                {
                    ["type"] = "array",
                    ["minItems"] = 3,
                    ["maxItems"] = 6,
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["speaker"] = new JsonObject { ["enum"] = new JsonArray(c.NameZh, PlayerSpeaker, NarratorSpeaker) },
                            ["text"] = new JsonObject { ["type"] = "string", ["minLength"] = 2, ["maxLength"] = MaxLineLength },
                        },
                        ["required"] = new JsonArray("speaker", "text"),
                    },
                },
            },
            ["required"] = new JsonArray("lines"),
        };
    }

    private static StorySlide[] Parse(string reply, CharacterSheet c)
    {
        var slides = new List<StorySlide>();
        var lines = JsonNode.Parse(reply)?["lines"] as JsonArray;
        if (lines == null)
            return slides.ToArray();

        foreach (var line in lines)
        {
            var speaker = line?["speaker"]?.GetValue<string>() ?? NarratorSpeaker;
            var text = line?["text"]?.GetValue<string>()?.Trim();
            if (string.IsNullOrEmpty(text))
                continue;

            string shownSpeaker;
            if (speaker == c.NameZh)
                shownSpeaker = c.NameZh;
            else if (speaker == PlayerSpeaker)
                shownSpeaker = "{name}"; // StoryPlayer 会换成玩家名字
            else
                shownSpeaker = string.Empty; // 旁白：不显示名字

            slides.Add(new StorySlide { SpeakerZh = shownSpeaker, TextZh = text });
        }
        return slides.ToArray();
    }

    // 手写的备用台词 (没装模型 / 出错时)。TODO: 请写设定的朋友换成她真正会说的话
    private static StorySlide[] Fallback(CharacterSheet c, RaceSummary race)
    {
        string name = c != null && !string.IsNullOrWhiteSpace(c.NameZh) ? c.NameZh : string.Empty;
        var result = race != null && race.Crashes == 0 ? "一次都没撞。" : "比赛结束了。";
        return new[]
        {
            new StorySlide { SpeakerZh = string.Empty, TextZh = result, TextEn = "The race is over." },
            new StorySlide { SpeakerZh = name, TextZh = "……下一场，再来。", TextEn = "...Next race. Again." },
        };
    }

    // 每段生成的剧情都存一份，方便你和写设定的朋友检查模型写得怎么样
    private static void SaveForReview(CharacterSheet c, RaceSummary race, string reply)
    {
        try
        {
            var folder = Path.Combine(Path.GetDirectoryName(SaveGame.GetSavePath()) ?? Globals.ProductLocalFolder, "generated_stories");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, $"{DateTime.Now:yyyyMMdd_HHmmss}_{c.NameZh}.txt");
            File.WriteAllText(file, race.ToPromptZh() + "\n" + reply);
            Debug.Log("StoryGenerator: 已保存 " + file);
        }
        catch (Exception e)
        {
            Debug.LogWarning("StoryGenerator: 保存失败: " + e.Message);
        }
    }
}
