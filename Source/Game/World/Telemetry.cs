using System.Text;
using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>
/// 调参面板：开车时在左上角显示车的实际数据，用来对照真车调 WheeledVehicle 的参数。
/// 挂在场景里任意一个 Actor 上 (或者直接挂在车上)。F3 显示 / 隐藏，F4 清空纪录。
///
/// 车速、距离、g 值都是「显示世界」的 (物理值 × 比例尺，见 <see cref="WorldScale"/>)，可以直接和真车的数字比：
///   起步加速 0.3–0.5 g，刹车约 0.9–1.0 g，过弯 0.9–1.1 g (跑车 1.3 g)。
/// 最大值只在四个轮子都着地、而且不是撞车 (超过 4 g) 时记录。
/// </summary>
public class Telemetry : Script
{
    [Tooltip("要看的车。留空 = 自动找场景里开着的玩家车 (Drive)")]
    public Drive Car;

    [Tooltip("显示 / 隐藏面板")]
    public KeyboardKeys ToggleKey = KeyboardKeys.F3;

    [Tooltip("清空纪录 (最大 g 值、0→100、100→0)")]
    public KeyboardKeys ResetKey = KeyboardKeys.F4;

    [Tooltip("开局就显示。默认关，按 F3 打开")]
    public bool ShowOnStart = false;

    [Limit(8, 48)]
    public float FontSize = 15.0f;

    [Tooltip("g 值平滑时间 (秒)。越大数字越稳，越小反应越快")]
    [Limit(0.01f, 1.0f)]
    public float Smoothing = 0.15f;

    private const float CrashG = 4.0f;   // 超过这个 g 值算撞车，不记最大值
    private const float LineHeight = 1.4f;
    private const float PanelWidth = 720.0f;

    private Panel _panel;
    private Label _label;
    private readonly StringBuilder _sb = new StringBuilder(1024);
    private float _textTimer;

    // g 值 (OnFixedUpdate 里算，显示世界的 g)
    private Vector3 _lastVelocity;
    private bool _hasLast;
    private float _longG, _latG;
    private float _peakAccelG, _peakBrakeG, _peakLatG;

    // 0 -> 100 km/h
    private bool _accelArmed, _accelRunning;
    private float _accelTime;
    private float _lastAccel = -1.0f, _bestAccel = -1.0f;

    // 100 -> 0 km/h
    private bool _brakeRunning;
    private float _brakeTime, _brakeDistanceCm;
    private float _lastBrakeTime = -1.0f, _lastBrakeMeters = -1.0f, _bestBrakeMeters = -1.0f;
    private float _lastKmh;

    /// <inheritdoc/>
    public override void OnEnable()
    {
        if (ShowOnStart)
            Show(true);
    }

    /// <inheritdoc/>
    public override void OnDisable()
    {
        Show(false);
    }

    /// <inheritdoc/>
    public override void OnUpdate()
    {
        if (Input.GetKeyDown(ToggleKey))
            Show(_panel == null);
        if (Input.GetKeyDown(ResetKey))
            ResetRecords();

        if (_panel == null)
            return;

        _textTimer -= Time.UnscaledDeltaTime;
        if (_textTimer > 0.0f)
            return;
        _textTimer = 0.1f; // 一秒刷新 10 次，数字不会乱跳
        _label.Text = BuildText();
        _label.Height = FontSize * LineHeight * CountLines(_label.Text) + 8.0f;
        _panel.Size = new Float2(PanelWidth, _label.Height + 12.0f);
    }

    /// <inheritdoc/>
    public override void OnFixedUpdate()
    {
        var vehicle = FindVehicle();
        float dt = Time.DeltaTime;
        if (vehicle == null || dt <= 0.0f)
        {
            _hasLast = false;
            return;
        }

        // ---- g 值：速度变化 ÷ 时间，分到车头方向 (纵向) 和车身右边 (侧向) ----
        var velocity = vehicle.LinearVelocity;
        var transform = vehicle.Transform;
        if (_hasLast)
        {
            var accel = (velocity - _lastVelocity) / dt;
            float lon = WorldScale.ToDisplayG((float)Vector3.Dot(accel, transform.Forward));
            float lat = WorldScale.ToDisplayG((float)Vector3.Dot(accel, transform.Right));
            float k = Mathf.Saturate(dt / Smoothing);
            _longG = Mathf.Lerp(_longG, lon, k);
            _latG = Mathf.Lerp(_latG, lat, k);

            if (AllWheelsGrounded(vehicle) && Mathf.Abs(lon) < CrashG && Mathf.Abs(lat) < CrashG)
            {
                _peakAccelG = Mathf.Max(_peakAccelG, _longG);
                _peakBrakeG = Mathf.Max(_peakBrakeG, -_longG);
                _peakLatG = Mathf.Max(_peakLatG, Mathf.Abs(_latG));
            }
        }
        _lastVelocity = velocity;
        _hasLast = true;

        // ---- 0 -> 100：停稳后踩油门开始计时，显示车速到 100 停 ----
        float kmh = WorldScale.ToDisplayKmh(vehicle.ForwardSpeed);
        float speed = Mathf.Abs(kmh);
        float throttle = vehicle.GetThrottle();
        float brake = vehicle.GetBrake();

        if (!_accelRunning && speed < 1.0f)
            _accelArmed = true;
        if (_accelArmed && throttle > 0.05f)
        {
            _accelArmed = false;
            _accelRunning = true;
            _accelTime = 0.0f;
        }
        if (_accelRunning)
        {
            _accelTime += dt;
            if (kmh >= 100.0f)
            {
                _accelRunning = false;
                _lastAccel = _accelTime;
                if (_bestAccel < 0.0f || _accelTime < _bestAccel)
                    _bestAccel = _accelTime;
            }
            else if (brake > 0.1f || _accelTime > 60.0f)
            {
                _accelRunning = false; // 中途刹车 / 太久：这次不算
            }
        }

        // ---- 100 -> 0：从 100 以上踩刹车开始，停下来结束 ----
        if (!_brakeRunning && _lastKmh >= 100.0f && kmh < 100.0f && brake > 0.1f)
        {
            _brakeRunning = true;
            _brakeTime = 0.0f;
            _brakeDistanceCm = 0.0f;
        }
        if (_brakeRunning)
        {
            _brakeTime += dt;
            _brakeDistanceCm += Mathf.Abs(vehicle.ForwardSpeed) * dt;
            if (speed < 1.0f)
            {
                _brakeRunning = false;
                _lastBrakeTime = _brakeTime;
                _lastBrakeMeters = WorldScale.ToDisplayMeters(_brakeDistanceCm);
                if (_bestBrakeMeters < 0.0f || _lastBrakeMeters < _bestBrakeMeters)
                    _bestBrakeMeters = _lastBrakeMeters;
            }
            else if (throttle > 0.05f)
            {
                _brakeRunning = false; // 中途松刹车踩油门：这次不算
            }
        }
        _lastKmh = kmh;
    }

    // ---------------- 面板 ----------------

    private void Show(bool show)
    {
        if (!show)
        {
            _panel?.Dispose();
            _panel = null;
            _label = null;
            return;
        }
        if (_panel != null)
            return;

        _panel = new Panel
        {
            AnchorPreset = AnchorPresets.TopLeft,
            BackgroundColor = new Color(0.0f, 0.0f, 0.0f, 0.65f),
            Location = new Float2(10.0f, 10.0f),
            Size = new Float2(PanelWidth, 100.0f),
            Parent = RootControl.GameRoot,
        };
        _label = new Label
        {
            AnchorPreset = AnchorPresets.TopLeft,
            HorizontalAlignment = TextAlignment.Near,
            VerticalAlignment = TextAlignment.Near,
            TextColor = Color.White,
            Location = new Float2(8.0f, 6.0f),
            Size = new Float2(PanelWidth - 16.0f, 100.0f),
            Parent = _panel,
        };
        _label.Font = new FontReference(_label.Font.Font, FontSize);
        _textTimer = 0.0f;
    }

    private string BuildText()
    {
        var sb = _sb;
        sb.Clear();
        var vehicle = FindVehicle();
        float scale = WorldScale.Scale;
        float gravity = Mathf.Abs(Physics.Gravity.Y);

        sb.Append("【调参面板】 F3 隐藏  F4 清空纪录    比例尺 1:").Append(scale.ToString("0.0#"))
          .Append("    重力 ").Append(gravity.ToString("0")).Append(" cm/s²")
          .Append(gravity < 900.0f ? " (已按比例缩小)" : " (正常)").Append('\n');

        if (vehicle == null)
        {
            sb.Append("没有找到玩家车 (带 Drive 脚本、开着的 WheeledVehicle)");
            return sb.ToString();
        }

        var car = Car;
        sb.Append("裸车模式 ").Append(car != null && car.BareCar ? "开" : "关")
          .Append("    面板分数 ").Append(car != null && car.UsePanelPoints ? "开" : "关")
          .Append("    穿透上限 ").Append(car != null ? car.MaxDepenetrationVelocity.ToString("0") : "-").Append(" cm/s\n");

        float kmh = WorldScale.ToDisplayKmh(vehicle.ForwardSpeed);
        int gear = vehicle.CurrentGear;
        sb.Append("车速 ").Append(kmh.ToString("0")).Append(" km/h  (物理 ")
          .Append((vehicle.ForwardSpeed / WorldScale.KmhToCms).ToString("0")).Append(")")
          .Append("    挡位 ").Append(gear < 0 ? "R" : gear == 0 ? "N" : gear.ToString())
          .Append(" / ").Append(vehicle.Gearbox.ForwardGearsRatios)
          .Append(car != null && car.ManualGearbox ? " 手动" : " 自动")
          .Append("    转速 ").Append(vehicle.EngineRotationSpeed.ToString("0"))
          .Append(" / ").Append(vehicle.Engine.MaxRotationSpeed.ToString("0"))
          .Append("    油门 ").Append(vehicle.GetThrottle().ToString("0.00"))
          .Append("  刹车 ").Append(vehicle.GetBrake().ToString("0.00")).Append('\n');

        // 面板分数的加速辅助：往这个车速推 (物理车速)。没开面板分数 = 只靠引擎。裸车模式也有
        if (car != null && car.UsePanelPoints)
            sb.Append("加速辅助目标 ").Append((car.GetTopSpeedKmh() * car.GetSpeedCapMultiplier() / WorldScale.Scale).ToString("0"))
              .Append(" km/h (物理)    着地 ").Append(AllWheelsGrounded(vehicle) ? "四轮" : "不全").Append('\n');
        else
            sb.Append("加速辅助：关 (只靠引擎和变速箱)\n");

        sb.Append("0→100   上次 ").Append(Seconds(_lastAccel)).Append("   最好 ").Append(Seconds(_bestAccel));
        if (_accelRunning)
            sb.Append("   [计时中 ").Append(_accelTime.ToString("0.0")).Append(" s]");
        else if (_accelArmed)
            sb.Append("   [停稳了，踩油门开始计时]");
        sb.Append('\n');

        sb.Append("100→0   上次 ").Append(Seconds(_lastBrakeTime)).Append(" / ").Append(Meters(_lastBrakeMeters))
          .Append("   最短 ").Append(Meters(_bestBrakeMeters));
        if (_brakeRunning)
            sb.Append("   [计时中 ").Append(_brakeTime.ToString("0.0")).Append(" s]");
        sb.Append('\n');

        sb.Append("纵向 ").Append(G(_longG)).Append("    最大加速 ").Append(_peakAccelG.ToString("0.00"))
          .Append(" g   最大刹车 ").Append(_peakBrakeG.ToString("0.00")).Append(" g\n");
        sb.Append("侧向 ").Append(G(_latG)).Append("    最大 ").Append(_peakLatG.ToString("0.00")).Append(" g\n");

        var com = vehicle.CenterOfMassOffset;
        sb.Append("车重 ").Append(vehicle.Mass.ToString("0")).Append(" kg")
          .Append("   重心偏移 (").Append(com.X.ToString("0")).Append(", ").Append(com.Y.ToString("0")).Append(", ").Append(com.Z.ToString("0")).Append(")")
          .Append("   角阻尼 ").Append(vehicle.AngularDamping.ToString("0.###"))
          .Append("   扭矩 ").Append(vehicle.Engine.MaxTorque.ToString("0"))
          .Append("   最高转速 ").Append(vehicle.Engine.MaxRotationSpeed.ToString("0")).Append('\n');

        // 实际重心 (引擎按碰撞体算出来的 + 重心偏移)，和四个车轮的中间比：左右偏了车就会自己往一边拐
        var center = vehicle.CenterOfMass;
        float wheelMidX = 0.0f, wheelMidZ = 0.0f;
        int wheelCount = 0;
        foreach (var wheel in vehicle.Wheels)
        {
            if (wheel.Collider == null)
                continue;
            wheelMidX += (float)wheel.Collider.LocalPosition.X;
            wheelMidZ += (float)wheel.Collider.LocalPosition.Z;
            wheelCount++;
        }
        if (wheelCount > 0)
        {
            wheelMidX /= wheelCount;
            wheelMidZ /= wheelCount;
            float sideways = (float)center.X - wheelMidX;
            sb.Append("实际重心 (").Append(center.X.ToString("0.0")).Append(", ").Append(center.Y.ToString("0.0")).Append(", ").Append(center.Z.ToString("0.0")).Append(")")
              .Append("   比车轮中间偏").Append(sideways >= 0.0f ? "右 " : "左 ").Append(Mathf.Abs(sideways).ToString("0.0")).Append(" cm")
              .Append("、偏").Append(center.Z >= wheelMidZ ? "前 " : "后 ").Append(Mathf.Abs((float)center.Z - wheelMidZ).ToString("0.0")).Append(" cm");
            if (Mathf.Abs(sideways) >= 0.5f)
                sb.Append("   → 左右居中：重心偏移 X 设成 ").Append((com.X - sideways).ToString("0.0"));
            sb.Append('\n');
        }

        sb.Append("车轮        离地   纵向打滑   侧向打滑   转向角   悬挂\n");
        var wheels = vehicle.Wheels;
        for (int i = 0; i < wheels.Length; i++)
        {
            vehicle.GetWheelState(i, out var state);
            string name = wheels[i].Collider != null ? wheels[i].Collider.Name : "车轮 " + i;
            sb.Append(name.PadRight(12))
              .Append(state.IsInAir ? "  是   " : "  否   ")
              .Append(state.LongitudinalSlip.ToString("+0.00;-0.00").PadLeft(8))
              .Append(state.LateralSlip.ToString("+0.00;-0.00").PadLeft(11))
              .Append((state.SteerAngle).ToString("0").PadLeft(9)).Append('°')
              .Append(state.SuspensionOffset.ToString("+0.0;-0.0").PadLeft(9)).Append(" cm\n");
        }
        return sb.ToString().TrimEnd('\n');
    }

    // ---------------- 工具 ----------------

    private WheeledVehicle FindVehicle()
    {
        if (Car == null || !Car.Actor || !Car.Actor.IsActiveInHierarchy)
        {
            Car = null;
            foreach (var drive in Level.GetScripts<Drive>())
            {
                if (drive.Enabled && drive.Actor != null && drive.Actor.IsActiveInHierarchy && drive.Actor is WheeledVehicle)
                {
                    Car = drive;
                    _hasLast = false;
                    break;
                }
            }
        }
        return Car?.Actor as WheeledVehicle;
    }

    private static bool AllWheelsGrounded(WheeledVehicle vehicle)
    {
        int count = vehicle.Wheels.Length;
        for (int i = 0; i < count; i++)
        {
            vehicle.GetWheelState(i, out var state);
            if (state.IsInAir)
                return false;
        }
        return count > 0;
    }

    private void ResetRecords()
    {
        _peakAccelG = _peakBrakeG = _peakLatG = 0.0f;
        _lastAccel = _bestAccel = -1.0f;
        _lastBrakeTime = _lastBrakeMeters = _bestBrakeMeters = -1.0f;
        _accelRunning = _brakeRunning = false;
    }

    private static string Seconds(float s) => s < 0.0f ? "-" : s.ToString("0.00") + " s";

    private static string Meters(float m) => m < 0.0f ? "-" : m.ToString("0.0") + " m";

    private static string G(float g) => g.ToString("+0.00;-0.00") + " g";

    private static int CountLines(string text)
    {
        int lines = 1;
        foreach (char c in text)
        {
            if (c == '\n')
                lines++;
        }
        return lines;
    }
}
