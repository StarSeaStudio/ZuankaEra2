using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>
/// Calls the Drive handlers every frame while the matching UI button is held down.
/// Keyboard input (W/S/A/D/Space) is handled in Drive itself.
/// Releasing is handled by Drive too: if a handler isn't called for a frame, it counts as released.
/// </summary>
public class DriveUI : Script
{
    [Tooltip("The Drive script on the vehicle")]
    public Drive Drive;

    public UIControl ForwardButton;
    public UIControl BackwardButton;
    public UIControl LeftButton;
    public UIControl RightButton;
    public UIControl BrakeButton;
    public UIControl DriftButton;

    [Tooltip("可选：显示转向档位的 Label。转向档位系统没开时自动隐藏")]
    public UIControl GearLabel;

    [Tooltip("可选：手机按钮，按一下换到 1 / 2 / 3 档")]
    public UIControl Gear1Button;
    public UIControl Gear2Button;
    public UIControl Gear3Button;

    [Tooltip("可选：速度表 Label，显示 车速 / 挡位 / 转速。留空 = 自动找场景里的速度 Label " +
             "(名字叫 SpeedLabel，或者文字是本地化 race.speed 的 Label)。玩家车是从预制体生成的，连不到场景里的东西，所以靠自动找")]
    public UIControl SpeedLabel;

    // 场景里的速度 Label 叫这个名字，或者文字用这个本地化 key (摆着的 "速度：666 MPH")
    private const string SpeedLabelName = "SpeedLabel";
    private const string SpeedLabelTextId = "race.speed";
    private float _findLabelTimer;

    [Tooltip("可选：手机按钮，升挡 / 降挡 (手动挡时才显示)")]
    public UIControl ShiftUpButton;
    public UIControl ShiftDownButton;

    private int _shownGear = -1;
    private int _shownSpeed = int.MinValue, _shownShift = int.MinValue, _shownRpm = int.MinValue;
    private Button _shiftUp, _shiftDown;
    private Button _gear1, _gear2, _gear3;

    /// <inheritdoc />
    public override void OnEnable()
    {
        _gear1 = Hook(Gear1Button, Gear1);
        _gear2 = Hook(Gear2Button, Gear2);
        _gear3 = Hook(Gear3Button, Gear3);
        _shiftUp = Hook(ShiftUpButton, ShiftUp);
        _shiftDown = Hook(ShiftDownButton, ShiftDown);
        Localization.LocalizationChanged += OnLanguageChanged;
    }

    /// <inheritdoc />
    public override void OnDisable()
    {
        Localization.LocalizationChanged -= OnLanguageChanged;
        if (_gear1 != null) _gear1.Clicked -= Gear1;
        if (_gear2 != null) _gear2.Clicked -= Gear2;
        if (_gear3 != null) _gear3.Clicked -= Gear3;
        if (_shiftUp != null) _shiftUp.Clicked -= ShiftUp;
        if (_shiftDown != null) _shiftDown.Clicked -= ShiftDown;
        _gear1 = _gear2 = _gear3 = null;
        _shiftUp = _shiftDown = null;
    }

    private static Button Hook(UIControl control, System.Action onClick)
    {
        if (control?.Control is not Button button)
            return null;
        button.Clicked += onClick;
        return button;
    }

    private void Gear1() => Drive?.SetTurningGear(1);
    private void Gear2() => Drive?.SetTurningGear(2);
    private void Gear3() => Drive?.SetTurningGear(3);

    private void ShiftUp() => Drive?.ShiftUp();
    private void ShiftDown() => Drive?.ShiftDown();

    private void OnLanguageChanged()
    {
        _shownGear = -1;
        _shownSpeed = int.MinValue;
    }

    private void UpdateSpeedLabel()
    {
        bool manual = Drive.ManualGearbox;
        if (ShiftUpButton != null) ShiftUpButton.IsActive = manual;
        if (ShiftDownButton != null) ShiftDownButton.IsActive = manual;

        if (SpeedLabel == null)
            FindSpeedLabel();
        if (SpeedLabel?.Control is not Label label)
            return;

        // 显示车速 = 车实际在路面上跑多快 (不是车头方向的速度：漂移时车身是斜的，只算车头方向会少很多)
        float cms = Drive.Actor is RigidBody body
            ? (float)(body.LinearVelocity - body.Transform.Up * Vector3.Dot(body.LinearVelocity, body.Transform.Up)).Length
            : Mathf.Abs(Drive.SpeedKmh) * WorldScale.KmhToCms;
        int speed = Mathf.RoundToInt(WorldScale.ToSpeedometerKmh(cms));
        int gear = Drive.Gear;
        int rpm = Mathf.RoundToInt(Drive.EngineRpm / 100.0f) * 100; // 取整到 100，免得数字乱跳
        if (speed == _shownSpeed && gear == _shownShift && rpm == _shownRpm)
            return;
        _shownSpeed = speed;
        _shownShift = gear;
        _shownRpm = rpm;

        string gearText = gear < 0 ? "R" : gear == 0 ? "N" : gear.ToString();
        // 不能用 race.speed：那是场景里摆着的占位文字 ("速度：666 MPH")，没有 {0} {1} {2}，填进去永远是 666
        label.Text = Tr.Format("race.speedometer", "{0} km/h   {1}   {2} rpm", speed, gearText, rpm);
    }

    // 每秒找一次 (UI 可能比车晚出现)，找到就不再找
    private void FindSpeedLabel()
    {
        _findLabelTimer -= Time.UnscaledDeltaTime;
        if (_findLabelTimer > 0.0f)
            return;
        _findLabelTimer = 1.0f;

        foreach (var control in Level.GetActors<UIControl>(true))
        {
            if (control.Control is not Label label)
                continue;
            if (control.Name == SpeedLabelName || label.Text?.Id == SpeedLabelTextId)
            {
                SpeedLabel = control;
                _shownSpeed = int.MinValue; // 马上刷新
                return;
            }
        }
    }

    private void UpdateGearLabel()
    {
        bool on = Drive.TurningGearsEnabled;
        if (GearLabel != null)
            GearLabel.IsActive = on;
        if (Gear1Button != null) Gear1Button.IsActive = on;
        if (Gear2Button != null) Gear2Button.IsActive = on;
        if (Gear3Button != null) Gear3Button.IsActive = on;
        if (!on || GearLabel?.Control is not Label label)
            return;

        int gear = Drive.TurningGear;
        if (gear == _shownGear)
            return;
        _shownGear = gear;
        label.Text = Tr.Format("race.gear", "Turning gear: {0} ({1}%)", gear, Mathf.RoundToInt(Drive.SteerScale * 100));
    }

    /// <inheritdoc />
    public override void OnUpdate()
    {
        // 没连 Drive：先找自己车上的 (DriveUI 挂在车上)，再找场景里的玩家车 (DriveUI 挂在场景里、车是生成的)
        if (Drive == null)
        {
            Drive = Actor.GetScript<Drive>() ?? Actor.Parent?.GetScript<Drive>() ?? Level.FindScript<Drive>();
            if (Drive == null)
                return;
        }

        UpdateGearLabel();
        UpdateSpeedLabel();

        if (IsHeld(ForwardButton))
            Call("OnForwardKeyPressed");
        if (IsHeld(BackwardButton))
            Call("OnBackwardKeyPressed");
        if (IsHeld(LeftButton))
            Call("OnTurnLeftKeyPressed");
        if (IsHeld(RightButton))
            Call("OnTurnRightKeyPressed");
        if (IsHeld(BrakeButton))
            Call("OnBrakeKeyPressed");
        if (IsHeld(DriftButton))
            Call("OnDriftKeyPressed");
    }

    private void Call(string method)
    {
        Drive.GetType().GetMethod(method, System.Type.EmptyTypes)?.Invoke(Drive, null);
    }

    private static bool IsHeld(UIControl control)
    {
        return control != null && control.Control is Button button && button.IsPressed;
    }
}