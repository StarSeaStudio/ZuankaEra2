using FlaxEngine;

namespace Game;

/// <summary>
/// 终点。用法：在赛段终点的路中间放一个空 Actor，起名 "Goal" (AI 也会朝它开)，挂上这个脚本，
/// 填赛段编号、下一赛段、主页。不用碰撞体：车进入 <see cref="Radius"/> 就算撞到。
///
/// 场景里没有 RaceManager 会自动加一个 (计时、名次)，结算页面 (<see cref="ResultPage"/>) 也是自动加的。
/// 赛段的名字和两句话在翻译表里：stage.1.name、stage.1.quote、stage.2.name…
/// </summary>
public class FinishLine : Script
{
    [Tooltip("第几赛段：1 = SS1，2 = SS2…")]
    [Limit(1, 99)]
    public int Stage = 1;

    [Tooltip("离这个点多近 (cm) 算到终点。要盖住整条路，20 米 = 2000")]
    [Limit(100, 100000)]
    public float Radius = 2000.0f;

    [Tooltip("「继续」去的场景 (下一赛段)。留空 = 不显示「继续」")]
    public SceneReference NextScene;

    [Tooltip("「返回」去的场景 (主页)")]
    public SceneReference MenuScene;

    [Tooltip("第一名的奖金。第二名 60%，第三名 40%，之后 20%")]
    public int FirstPrizeMoney = 10000;

    [Tooltip("第一名得到的钠纤-Omega。没有对手的赛段要破纪录才给")]
    public int FirstPrizeOmega = 1;

    /// <inheritdoc/>
    public override void OnStart()
    {
        StageResult.Begin(Stage);

        // 先填好再挂上去，这样 RaceManager 的 OnStart 一定能看到这些值
        if (Level.FindScript<RaceManager>() == null)
        {
            var race = new RaceManager { Finish = Actor, CountdownSeconds = 0 };
            // 没有检查点时，"上一个检查点" 一直是起点：下坡超过 FallDepth 会被误判成掉出赛道、传回起点，所以关掉
            if (Level.FindActor("Checkpoints") == null)
                race.FallDepth = float.MaxValue;
            race.Parent = Actor;
        }
        new ResultPage { Line = this }.Parent = Actor;
    }

    /// <summary>这个名次的奖金。</summary>
    public int MoneyFor(int position)
    {
        int percent = position <= 1 ? 100 : position == 2 ? 60 : position == 3 ? 40 : 20;
        return FirstPrizeMoney * percent / 100;
    }

#if FLAX_EDITOR
    /// <inheritdoc/>
    public override void OnDebugDraw()
    {
        DebugDraw.DrawWireSphere(new BoundingSphere(Actor.Position, Radius), Color.Red, 0, true);
    }
#endif
}
