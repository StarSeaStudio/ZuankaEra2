using System;
using System.Text;
using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>
/// Attach this script to the car (e.g. Maple-Q), then drag the UIControl that holds a Label into <see cref="Label"/>.
/// Shows the car's level (CarController only) and the 7 panel properties from the design sheet, each converted to points with the <see cref="Attr"/> curves:
/// 漂移 Drift, 加速度 Top Speed, 弯道 Cornering, 集气 Collect Gas, 稳定性 Stability, 抗撞 Resistance, 续航 Endurance.
/// Top Speed is measured (best reached); Cornering shows the tire grip from its points plus the best measured lateral g;
/// the others are read from the car's fields.
/// </summary>
public class CarStatsLabel : Script
{
    [Tooltip("Drag the UIControl with a Label control here.")]
    public UIControl Label;

    [Tooltip("The car to show. Leave empty to use the Drive / CarController on this actor.")]
    public Drive Car;

    [Tooltip("How many times per second the text is refreshed.")]
    [Limit(1, 60)]
    public float RefreshRate = 10.0f;

    [Tooltip("Smoothing time (seconds) for measured speed and lateral g. 0 = no smoothing.")]
    [Limit(0, 5)]
    public float SmoothTime = 0.25f;

    [Tooltip("After a collision, ignore measurements for this many seconds so crashes don't count as a record.")]
    [Limit(0, 5)]
    public float IgnoreAfterHitSeconds = 0.5f;

    [Tooltip("Also show the current (live) value next to the best one.")]
    public bool ShowCurrentValue = true;

    private Label _label;
    private Drive _drive;
    private float _refreshTimer;
    private readonly StringBuilder _sb = new StringBuilder(256);

    // Measurements (sampled in OnFixedUpdate)
    private float _speedKmh;
    private float _latG;
    private Vector3 _lastVelocity;
    private bool _hasLastVelocity;

    // Best values reached (what the car is able to do)
    private float _bestSpeedKmh;
    private float _bestLatG;

    // Collision filter
    private Vector3 _lastHitVelocity;
    private float _ignoreTimer;

    /// <summary>
    /// Forgets the best values (e.g. call it from a button to start a new test run).
    /// </summary>
    public void ResetBest()
    {
        _bestSpeedKmh = _bestLatG = 0.0f;
    }

    /// <inheritdoc />
    public override void OnEnable()
    {
        _refreshTimer = 0.0f;
    }

    /// <inheritdoc />
    public override void OnDisable()
    {
        _label = null;
        _drive = null;
    }

    /// <inheritdoc />
    public override void OnFixedUpdate()
    {
        var vehicle = _drive ? _drive.Actor as WheeledVehicle : null;
        float dt = Time.DeltaTime;
        if (!vehicle || dt <= 0.0f)
            return;

        float speedKmh = WorldScale.ToDisplayKmh(Mathf.Abs(vehicle.ForwardSpeed)); // 显示车速 (面板最高速度也是显示车速)
        // Sideways acceleration in the car's own right axis = how hard it is cornering (display g, like the telemetry panel)
        var velocity = vehicle.LinearVelocity;
        float latG = _hasLastVelocity ? Mathf.Abs(WorldScale.ToDisplayG((float)Vector3.Dot((velocity - _lastVelocity) / dt, vehicle.Transform.Right))) : 0.0f;
        _lastVelocity = velocity;
        _hasLastVelocity = true;
        if (latG > 4.0f)
            latG = 0.0f; // a crash, not cornering

        // A new hit changes LastHitVelocity: freeze the values for a moment
        var hitVelocity = _drive.LastHitVelocity;
        if (hitVelocity != _lastHitVelocity)
        {
            _lastHitVelocity = hitVelocity;
            _ignoreTimer = IgnoreAfterHitSeconds;
        }
        if (_ignoreTimer > 0.0f)
        {
            _ignoreTimer -= dt;
            return;
        }

        float t = SmoothTime <= 0.0f ? 1.0f : 1.0f - MathF.Exp(-dt / SmoothTime);
        _speedKmh = Mathf.Lerp(_speedKmh, speedKmh, t);
        _latG = Mathf.Lerp(_latG, latG, t);

        _bestSpeedKmh = Mathf.Max(_bestSpeedKmh, _speedKmh);
        _bestLatG = Mathf.Max(_bestLatG, _latG);
    }

    /// <inheritdoc />
    public override void OnUpdate()
    {
        _label = Label ? Label.Control as FlaxEngine.GUI.Label : null;
        if (_label == null)
            return;

        _refreshTimer -= Time.UnscaledDeltaTime;
        if (_refreshTimer > 0.0f)
            return;
        _refreshTimer = 1.0f / Mathf.Max(RefreshRate, 1.0f);

        ResolveCar();
        _label.Text = BuildText();
    }

    private void ResolveCar()
    {
        Drive drive = Car ? Car : Actor.FindScript<Drive>();

        if (drive != _drive)
        {
            // Car switched: reset measurements
            _drive = drive;
            _speedKmh = _latG = 0.0f;
            _hasLastVelocity = false;
            _lastHitVelocity = drive ? drive.LastHitVelocity : Vector3.Zero;
            _ignoreTimer = 0.0f;
            ResetBest();
        }
    }

    private string BuildText()
    {
        if (!_drive)
            return "没有车";

        var sb = _sb;
        sb.Clear();

        // 标题: 名字 + 完美驾驶层数
        sb.Append(_drive.Actor.Name);
        if (_drive is CarController controller)
        {
            sb.Append("   完美驾驶 ").Append(CarController.GetLevel()).Append(" / ").Append(controller.MaxLevel).Append(" 层");
            if (CarController.GetIsEnergyCostReduced())
                sb.Append("   (技能灵能消耗减半)");
            if (controller.IsImmuneToSkills())
                sb.Append("   技能免疫");
            if (controller.IsBursting())
                sb.Append("   爆发加速!");
        }
        if (_drive.IsPhased())
            sb.Append("   虚化中");
        if (_drive.IsSilenced())
            sb.Append("   沉默");
        sb.AppendLine();

        // 漂移 — DriftMaxYawRate field (rad/s) -> DriftMaxYawRate curve (deg/s)
        float driftDegS = _drive.DriftMaxYawRate * Mathf.RadiansToDegrees;
        AppendStat(sb, "漂移", driftDegS, float.NaN, "deg/s", Attr.DriftMaxYawRate.EffectivePointsFromValue(driftDegS), Attr.DriftMaxYawRate.MaxEffectivePoints);

        // 加速度 — top speed: measured best -> Speed curve
        AppendStat(sb, "加速度", _bestSpeedKmh, _speedKmh, "km/h", Attr.Speed.EffectivePointsFromValue(_bestSpeedKmh), Attr.Speed.MaxEffectivePoints, TargetPoints(PanelStat.Speed));

        // 弯道 — tire grip from the points (x friction); the measured best lateral g depends on the surface too, so it is info only
        float cornerPts = AttrMath.EffectivePoints(_drive.GetPanelPoints(PanelStat.Cornering), Attr.CorneringGrip.SoftCap);
        AppendStat(sb, "弯道", Attr.CorneringGrip.ValueFromPoints(cornerPts) * 100.0f, float.NaN, "% 抓地", cornerPts, Attr.CorneringGrip.MaxEffectivePoints);
        sb.Append("    最大侧向 ").Append(_bestLatG.ToString("0.00")).Append(" g   当前 ").Append(_latG.ToString("0.00")).AppendLine(" g");

        // 集气 — collectGas field (energy per second while drifting) -> CollectGas curve
        AppendStat(sb, "集气", _drive.collectGas, float.NaN, "/s", Attr.CollectGas.EffectivePointsFromValue(_drive.collectGas), Attr.CollectGas.MaxEffectivePoints);

        // 稳定性 — recovery time after losing control (seconds, lower is better). The curve falls, so read points directly
        float stabPts = AttrMath.EffectivePoints(_drive.GetPanelPoints(PanelStat.Stability), Attr.StabilityRecovery.SoftCap);
        AppendStat(sb, "稳定性", _drive.GetRecoveryTime(), float.NaN, "秒恢复", stabPts, Attr.StabilityRecovery.MaxEffectivePoints);

        // 抗撞 — CollisionResistance field IS the points; show how much speed loss it blocks
        float resistPts = Mathf.Max(_drive.CollisionResistance, 0.0f);
        AppendStat(sb, "抗撞", Attr.Resistance.ValueFromPoints(resistPts) * 100.0f, float.NaN, "% 减免", resistPts, float.NaN); // no ceiling: diminishing returns

        // 续航 — Endurance field (max energy) -> Endurance curve
        AppendStat(sb, "续航", _drive.Endurance, float.NaN, "", Attr.Endurance.EffectivePointsFromValue(_drive.Endurance), Attr.Endurance.MaxEffectivePoints);

        // 灵能
        sb.Append("灵能：").Append(_drive.Energy.ToString("0")).Append(" / ").Append(_drive.MaxEnergy.ToString("0"));
        if (_drive.IsDrifting)
            sb.Append("   集气中");
        sb.AppendLine();

        if (_drive is CarController maple)
            AppendMapleSkills(sb, maple);

        return sb.ToString();
    }

    private static readonly string[] StatNames = { "漂移", "加速度", "弯道", "集气", "稳定性", "抗撞", "续航" };

    private static string StatName(int index)
    {
        return index >= 0 && index < StatNames.Length ? StatNames[index] : "?";
    }

    // "1漂移 99  2加速度 99  ..."
    private static void AppendPanel(StringBuilder sb, Racer racer)
    {
        for (int i = 0; i < StatNames.Length; i++)
        {
            sb.Append(i + 1).Append(StatNames[i]).Append(' ').Append(racer.GetPanelPoints((PanelStat)i).ToString("0")).Append("  ");
        }
        if (!racer.UsePanelPoints)
            sb.Append("(没开面板分数，覆写无效)");
        sb.AppendLine();
    }

    // 枫浅: 参数覆写 + 升华技能
    private static void AppendMapleSkills(StringBuilder sb, CarController maple)
    {
        // ---- 参数覆写 ----
        var mode = maple.GetOverwriteMode();
        var target = maple.GetOverwriteTarget();
        int first = maple.GetOverwriteFirstStat();
        int second = maple.GetOverwriteSecondStat();
        string targetName = target ? target.Actor.Name : "?";

        sb.Append("参数覆写 [").Append(maple.OverwriteKey).Append("]：");
        switch (maple.GetOverwriteState())
        {
        case OverwriteState.Idle:
            sb.Append("待机 (按 ").Append(maple.OverwriteKey).Append(" 扫描最近的赛车)");
            break;
        case OverwriteState.Selecting:
            sb.Append("扫描 ").Append(targetName);
            sb.Append("   模式 [").Append(maple.OverwriteModeKey).Append("]：")
              .Append(mode == OverwriteMode.SwapTargetStats ? "对方两项互换" : "对方一项 <-> 自己一项");
            sb.Append("   换目标 [").Append(maple.OverwriteNextTargetKey).Append("]");
            sb.AppendLine();
            if (target)
            {
                sb.Append("对方：");
                AppendPanel(sb, target);
            }
            if (mode == OverwriteMode.SwapTargetStats)
            {
                sb.Append(first < 0 ? "按 1~7 选对方第一项" : "已选对方 " + StatName(first) + "，按 1~7 选对方第二项");
            }
            else
            {
                if (first >= 0)
                {
                    sb.Append("自己：");
                    AppendPanel(sb, maple);
                }
                sb.Append(first < 0 ? "按 1~7 选对方的一项" : "已选对方 " + StatName(first) + "，按 1~7 选自己的一项");
            }
            sb.Append("   (再按 ").Append(maple.OverwriteKey).Append(" 取消)");
            break;
        case OverwriteState.Active:
            sb.Append("生效中  ");
            if (mode == OverwriteMode.SwapTargetStats)
                sb.Append(targetName).Append(" 的 ").Append(StatName(first)).Append(" <-> ").Append(StatName(second));
            else
                sb.Append(targetName).Append(" 的 ").Append(StatName(first)).Append(" <-> 自己的 ").Append(StatName(second));
            sb.Append("   (再按 ").Append(maple.OverwriteKey).Append(" 结束)");
            break;
        }

        switch (maple.GetOverwriteNotice())
        {
        case 1: sb.Append("   目标技能免疫!"); break;
        case 2: sb.Append("   灵能不足!"); break;
        case 3: sb.Append("   范围内没有赛车"); break;
        case 4: sb.Append("   被沉默，不能使用技能"); break;
        }
        sb.AppendLine();

        // ---- 升华技能 (每升一级解锁一个) ----
        sb.Append("升级 ").Append(maple.UpgradeGrade).Append(" / 3");
        if (maple.UpgradeGrade <= 0)
            sb.Append("   还没有升华技能");
        sb.AppendLine();

        if (maple.HasUltimate(MapleUltimate.VectorGeometry))
        {
            sb.Append("矢量几何 [").Append(maple.VectorGeometryKey).Append("]：躲避 ")
              .Append(maple.GetDodgeCharges()).Append(" / ").Append(maple.DodgeMaxCharges);
            if (maple.IsDodgeArmed())
                sb.Append("   已准备虚化");
            float stolen = maple.GetVectorStolenPoints();
            if (stolen > 0.0f)
                sb.Append("   夺取全属性 +").Append(stolen.ToString("0"));
            sb.AppendLine();
        }
        if (maple.HasUltimate(MapleUltimate.LocalTopology))
        {
            sb.Append("局部拓扑 [").Append(maple.TopologyKey).Append("]：")
              .Append(maple.IsTopologyActive() ? "开启 (消耗灵能)" : "关闭").AppendLine();
        }
        if (maple.HasUltimate(MapleUltimate.GhostRoam))
        {
            sb.Append("幽灵漫游 [").Append(maple.GhostRoamKey).Append("]：")
              .Append(maple.IsGhostRoamUsed() ? "已开启 (基础属性 x" + maple.GhostRoamMultiplier.ToString("0.#") + ")" : "未使用").AppendLine();
        }
    }

    // Measured stats: the points typed on the car (with soft cap), NaN when the car doesn't use panel points
    private float TargetPoints(PanelStat stat)
    {
        if (!_drive || !_drive.UsePanelPoints)
            return float.NaN;
        return AttrMath.EffectivePoints(_drive.GetPanelPoints(stat), Attr.Speed.SoftCap);
    }

    // "加速度：312.4 km/h   【71.40 / 110 分】   目标 99 分   当前 280.1"
    // points = effective points (soft cap applied), maxPoints = highest the stat can reach (NaN = no ceiling)
    // target = points typed on the car for measured stats (NaN = don't show)
    private void AppendStat(StringBuilder sb, string title, float value, float current, string unit, float points, float maxPoints, float target = float.NaN)
    {
        sb.Append(title).Append("：").Append(value.ToString("0.#"));
        if (unit.Length != 0)
            sb.Append(' ').Append(unit);

        sb.Append("   【").Append(points.ToString("0.00"));
        if (!float.IsNaN(maxPoints))
            sb.Append(" / ").Append(maxPoints.ToString("0.##"));
        sb.Append(" 分】");
        if (!float.IsNaN(maxPoints) && points >= maxPoints - 0.005f)
            sb.Append(" 已达上限");
        if (!float.IsNaN(target))
            sb.Append("   目标 ").Append(target.ToString("0.##")).Append(" 分");

        if (ShowCurrentValue && !float.IsNaN(current))
            sb.Append("   当前 ").Append(current.ToString("0.#"));
        sb.AppendLine();
    }
}
