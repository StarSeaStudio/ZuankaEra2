using System.Text;

namespace Game;

/// <summary>
/// 一场比赛里真的发生了什么 (RaceStoryRecorder 记下来)。
/// 模型只能写这里有的事，所以它不会编出名次或对手。
/// 以后有了终点 / 名次 / 对手名字，加在这里和 ToPromptZh 里就行。
/// </summary>
public class RaceSummary
{
    public float Seconds;
    public float TopSpeedKmh;
    public float DistanceKm;
    public int Crashes;
    public int CrashesWithRacers;
    public float DriftSeconds;

    /// <summary>枫浅的完美驾驶层数，-1 = 这台车没有。</summary>
    public int PerfectDriveLevel = -1;
    public int PerfectDriveMax;

    public bool UsedSkill;

    public string ToPromptZh()
    {
        var sb = new StringBuilder();
        sb.AppendLine("这场比赛的记录：");
        sb.AppendLine($"- 用时 {Seconds:0} 秒，跑了 {DistanceKm:0.0} 公里");
        sb.AppendLine($"- 最高速度 {TopSpeedKmh:0} km/h");
        sb.AppendLine($"- 漂移了 {DriftSeconds:0} 秒");
        if (Crashes == 0)
            sb.AppendLine("- 一次都没撞");
        else
            sb.AppendLine($"- 撞了 {Crashes} 次，其中撞到别的赛车 {CrashesWithRacers} 次");
        if (PerfectDriveLevel >= 0)
        {
            // 小模型不会比较数字，由游戏先算好结论
            string verdict = PerfectDriveLevel >= PerfectDriveMax ? "满层了" : PerfectDriveLevel >= PerfectDriveMax / 2 ? "叠得不错，但还没满层" : "叠得很少";
            sb.AppendLine($"- 完美驾驶 (连续不撞车叠的层数) 最高叠到 {PerfectDriveLevel} 层，满层是 {PerfectDriveMax} 层：{verdict}");
        }
        if (UsedSkill)
            sb.AppendLine("- 用了技能 (不知道是哪个技能，不要说技能名字)");
        sb.AppendLine("- 没有输赢和名次的记录：不要说赢了、输了、第几名");
        sb.AppendLine("- 没有以前比赛的记录：不要和“上次”比");
        sb.AppendLine("- 没有对手的记录：不要提对手是谁、强不强");
        return sb.ToString();
    }
}
