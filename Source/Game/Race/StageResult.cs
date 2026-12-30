using System.Collections.Generic;

namespace Game;

/// <summary>排行榜的一行。</summary>
public class StageRow
{
    public string Driver;
    public string Car;
    public bool IsPlayer;
    public bool Finished;
    public float Time;
}

/// <summary>
/// 赛段结果 (全局变量)。玩家的车撞到终点 → <see cref="Finished"/> = true →
/// <see cref="ResultPage"/> 每帧检查它，看到 true 就进入结算页面。
/// </summary>
public static class StageResult
{
    /// <summary>玩家到终点了。每次进赛段都会先变回 false (全局变量切场景不会自己清空)。</summary>
    public static bool Finished;

    /// <summary>玩家这次的用时 (毫秒) 和名次。</summary>
    public static int TimeMs;
    public static int Position;

    /// <summary>这个赛段的最佳成绩 (毫秒)，以及这次是不是新纪录。</summary>
    public static int BestMs;
    public static bool NewBest;

    // 这一轮每个赛段的用时，用来算总成绩。只在内存里，关掉游戏就没了
    private static readonly Dictionary<int, int> _stageTimes = new Dictionary<int, int>();

    /// <summary>进入赛段时调用。从 SS1 开始 = 新的一轮，总成绩清零。</summary>
    public static void Begin(int stage)
    {
        Finished = false;
        if (stage <= 1)
            _stageTimes.Clear();
        else
            _stageTimes.Remove(stage);
    }

    /// <summary>玩家撞到终点时调用。</summary>
    public static void Finish(int stage, int timeMs, int position, int bestMs, bool newBest)
    {
        TimeMs = timeMs;
        Position = position;
        BestMs = bestMs;
        NewBest = newBest;
        _stageTimes[stage] = timeMs;
        Finished = true;
    }

    /// <summary>SS1 到这个赛段的总用时 (毫秒)。中间有赛段没跑 (例如直接从 SS2 开始) = -1。</summary>
    public static int TotalMs(int stage)
    {
        int total = 0;
        for (int i = 1; i <= stage; i++)
        {
            if (!_stageTimes.TryGetValue(i, out int ms))
                return -1;
            total += ms;
        }
        return total;
    }
}
