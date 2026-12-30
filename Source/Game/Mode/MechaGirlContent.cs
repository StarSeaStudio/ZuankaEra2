using FlaxEngine;

namespace Game;

/// <summary>什么时候显示。</summary>
public enum ContentMode
{
    /// <summary>只在关闭纯净赛车模式后显示 (机娘立绘、模型、台词…)。</summary>
    MechaGirlOnly,

    /// <summary>只在纯净赛车模式显示 (机体版本，用来替换机娘)。</summary>
    PureRacingOnly,
}

/// <summary>
/// 把机娘相关的东西藏起来，纯赛车模式下看不到。
/// 用法：建一个空 Actor 挂这个脚本，把机娘的东西 (模型、UIControl、立绘…) 放在它下面当子物体。
/// 脚本会根据 <see cref="GameMode"/> 打开 / 关闭所有子物体，切换模式时马上更新。
/// 也可以不用子物体，直接把要控制的 Actor 拖进 <see cref="Targets"/>。
/// </summary>
public class MechaGirlContent : Script
{
    [Tooltip("MechaGirlOnly = 只在关闭纯净赛车模式时显示；PureRacingOnly = 只在纯净赛车模式显示")]
    public ContentMode Mode = ContentMode.MechaGirlOnly;

    [Tooltip("要控制的 Actor。留空 = 控制这个 Actor 下面的所有子物体")]
    public Actor[] Targets;

    /// <summary>现在机娘内容能不能显示。</summary>
    public static bool MechaGirlsVisible => !GameMode.PureRacing;

    /// <inheritdoc/>
    public override void OnAwake()
    {
        // 场景一加载就先藏起来，避免第一帧闪一下
        Apply();
    }

    /// <inheritdoc/>
    public override void OnEnable()
    {
        GameMode.Changed += Apply;
        Apply();
    }

    /// <inheritdoc/>
    public override void OnDisable()
    {
        GameMode.Changed -= Apply;
    }

    private void Apply()
    {
        bool show = Mode == ContentMode.MechaGirlOnly ? MechaGirlsVisible : !MechaGirlsVisible;

        if (Targets != null && Targets.Length > 0)
        {
            foreach (var target in Targets)
            {
                if (target != null && target != Actor)
                    SetShown(target, show);
            }
            return;
        }

        // 控制子物体，不关自己 (关掉自己的话脚本就停了，以后没法再打开)
        for (int i = 0; i < Actor.ChildrenCount; i++)
            SetShown(Actor.GetChild(i), show);
    }

    private bool _warnedVehicle;

    private void SetShown(Actor target, bool show)
    {
        // 关着的车 (WheeledVehicle) 会让 Flax 1.12 的车辆物理崩溃，见 CarSelector 的说明。
        // 车要换机娘 / 机体外观的话，只切换车下面的模型，不要把整辆车放在这里
        if (!show && !_warnedVehicle && (target is WheeledVehicle || target.FindActor<WheeledVehicle>() != null))
        {
            _warnedVehicle = true;
            Debug.LogWarning("MechaGirlContent: " + target.Name + " 是 / 包含一辆车。关掉整辆车会让 Flax 崩溃，只切换车上的模型就好", this);
        }
        target.IsActive = show;
    }
}
