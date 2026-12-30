using System;
using System.Collections.Generic;
using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>
/// 比赛按钮用的图片。设置文件：Content/Settings/Race HUD，在 Game Settings → Custom Settings 里用名字 "RaceHud" 登记。
/// 想换图：把 PNG 拖进 Content 变成纹理，再拖到这里。
/// </summary>
public class RaceHudSkin
{
    public Texture TurnLeft, TurnRight, HandBrake, Brake, Throttle;

    [Tooltip("没有图标的按钮的底 (重新开始、退出、技能)")]
    public Texture ButtonBase;

    [Tooltip("换挡杆：中间 / 拨到上面 (降挡) / 拨到下面 (升挡)")]
    public Texture Gear, GearDown, GearUp;
}

/// <summary>
/// 比赛界面：转向、换挡杆、手刹、刹车、油门、重新开始、退出、技能，还有用时和仪表盘。
/// 不用自己挂，<see cref="CarSelector"/> 会自动加。玩家车是运行时找的，所以哪辆车都能用。
///
/// 摆法照设计图 (2576 x 1030)：左边的贴左下角，右边的贴右下角。屏幕更宽 = 中间空得更多，更窄 = 整体缩小。
/// 支持多点触控 (一边转向一边踩油门)，电脑上可以用鼠标点。键盘照旧。
/// </summary>
public class RaceHud : Script
{
    /// <summary>Game Settings → Custom Settings 里登记的名字。</summary>
    public const string SettingsName = "RaceHud";

    // 设计图的大小，和左右两组按钮 + 仪表盘最少要占的宽度
    private const float DesignWidth = 2576.0f;
    private const float DesignHeight = 1030.0f;
    private const float MinWidth = 1780.0f;

    private static readonly Color Fill = new Color(0, 74, 127, 128);
    private static readonly Color Dark = new Color(0.03f, 0.06f, 0.16f, 0.6f);
    private static readonly Color PressedTint = new Color(1.0f, 1.0f, 1.0f, 0.3f);

    // 场景里以前摆的按钮和占位文字 (翻译表的 key)，用这个界面代替
    private static readonly string[] OldTexts =
    {
        "race.left", "race.right", "race.drift", "race.forward", "race.back", "race.brake", "race.speed", "race.endurance",
    };

    private sealed class Key
    {
        public Rectangle Rect;
        public bool Visible = true;
        public Texture Image;
        public string Text;
        public string Info;      // 第二行小字 (技能状态)
        public bool On;          // 技能开着：画白框
        public Action Hold;      // 按住时每帧调用
        public Action Press;     // 按下时调用一次
        public Action Click;     // 松开时手指还在上面才调用 (重新开始、退出：防止误触)
        public bool Down;
    }

    private struct Pointer
    {
        public Float2 Position;
        public Key Start;
    }

    // 只负责画和收触摸。GUI 事件用它的坐标，所以不用管屏幕缩放
    private sealed class View : Control
    {
        public RaceHud Hud;

        public override void Draw() => Hud.DrawAll();

        public override bool OnTouchDown(Float2 location, int pointerId)
        {
            Hud._touched = true;
            return Hud.PointerDown(pointerId, location);
        }

        public override void OnTouchMove(Float2 location, int pointerId) => Hud.PointerMove(pointerId, location);

        public override bool OnTouchUp(Float2 location, int pointerId) => Hud.PointerUp(pointerId, location);

        public override void OnTouchLeave(int pointerId)
        {
            // 一定要调用 base：隐藏控件时引擎会一直调用这个函数，直到它自己的手指列表清空。
            // 不调用的话，按着油门过线 (HUD 隐藏) 就是死循环，手机上卡死闪退
            base.OnTouchLeave(pointerId);
            Hud._pointers.Remove(pointerId);
        }
    }

    private const int MouseId = -1;

    private View _view;
    private readonly Dictionary<int, Pointer> _pointers = new Dictionary<int, Pointer>();
    private readonly List<Action> _pending = new List<Action>();
    private bool _touched, _mouseDown;

    private Drive _drive;
    private RaceManager _race;
    private FinishLine _line;
    private RaceHudSkin _skin;
    private FontAsset _font;
    private bool _leaving;

    private readonly List<Key> _keys = new List<Key>();
    private Key _shiftDown, _shiftUp, _mode, _nextTarget;
    private readonly Key[] _turnGears = new Key[3];
    private readonly Key[] _skills = new Key[4];
    private readonly Key[] _stats = new Key[Tr.StatCount];
    private Rectangle _shifter, _timer, _dash, _overwrite;
    private float _unit;

    private CarController Maple => _drive as CarController;
    private bool Selecting => Maple != null && Maple.GetOverwriteState() == OverwriteState.Selecting;

    /// <inheritdoc/>
    public override void OnStart()
    {
        _skin = Engine.GetCustomSettings(SettingsName)?.GetInstance<RaceHudSkin>()
                ?? Content.Load<JsonAsset>(Globals.ProjectContentFolder + "/Settings/Race HUD.json")?.GetInstance<RaceHudSkin>()
                ?? new RaceHudSkin();
        _font = new Label().Font.Font;
        HideOldControls();
        CreateKeys();
        _view = new View { Hud = this, AutoFocus = false, Parent = RootControl.GameRoot };
        _view.IndexInParent = 0; // 结算页面、选车面板画在它上面
    }

    /// <inheritdoc/>
    public override void OnDestroy()
    {
        _view?.Dispose();
        _view = null;
    }

    private static void HideOldControls()
    {
        foreach (var ui in Level.GetActors<UIControl>(true))
        {
            string id = ui.Control is Button button ? button.Text?.Id : ui.Control is Label label ? label.Text?.Id : null;
            if (id != null && Array.IndexOf(OldTexts, id) >= 0)
                ui.Control.Visible = false;
        }
    }

    private void CreateKeys()
    {
        Add(new Key { Image = _skin.TurnLeft, Text = "<", Hold = () => _drive.OnTurnLeftKeyPressed() });
        Add(new Key { Image = _skin.TurnRight, Text = ">", Hold = () => _drive.OnTurnRightKeyPressed() });
        Add(new Key { Image = _skin.HandBrake, Text = "P", Hold = () => _drive.OnDriftKeyPressed() });
        Add(new Key { Image = _skin.Brake, Text = "B", Hold = () => _drive.OnBrakePedalPressed() });
        Add(new Key { Image = _skin.Throttle, Text = "W", Hold = () => _drive.OnForwardKeyPressed() });
        Add(new Key { Click = Restart });
        Add(new Key { Click = Exit });
        // 换挡杆：点上半边 = 降挡，下半边 = 升挡。图是整根一起画的
        _shiftDown = Add(new Key { Press = () => _drive.ShiftDown() });
        _shiftUp = Add(new Key { Press = () => _drive.ShiftUp() });

        for (int i = 0; i < _turnGears.Length; i++)
        {
            int gear = i + 1;
            _turnGears[i] = Add(new Key { Text = gear.ToString(), Press = () => _drive.SetTurningGear(gear) });
        }

        _skills[0] = Add(new Key { Press = () => Maple?.PressKey(Maple.OverwriteKey) });
        _skills[1] = Add(new Key { Press = () => Maple?.PressKey(Maple.VectorGeometryKey) });
        _skills[2] = Add(new Key { Press = () => Maple?.PressKey(Maple.TopologyKey) });
        _skills[3] = Add(new Key { Press = () => Maple?.PressKey(Maple.GhostRoamKey) });
        for (int i = 0; i < _stats.Length; i++)
        {
            var key = KeyboardKeys.Alpha1 + i;
            _stats[i] = Add(new Key { Press = () => Maple?.PressKey(key) });
        }
        _mode = Add(new Key { Press = () => Maple?.PressKey(Maple.OverwriteModeKey) });
        _nextTarget = Add(new Key { Press = () => Maple?.PressKey(Maple.OverwriteNextTargetKey) });
    }

    private Key Add(Key key)
    {
        _keys.Add(key);
        return key;
    }

    // ---------------- 每帧 ----------------

    /// <inheritdoc/>
    public override void OnUpdate()
    {
        if (_drive == null || !_drive.Actor)
            _drive = FindDrive();
        if (_race == null)
            _race = Level.FindScript<RaceManager>();
        if (_line == null)
            _line = Level.FindScript<FinishLine>();

        _view.Bounds = new Rectangle(Float2.Zero, RootControl.GameRoot.Size);
        _view.Visible = !StageResult.Finished || _line == null;
        if (!_view.Visible)
        {
            _pointers.Clear();
            _pending.Clear();
            return;
        }

        Refresh();
        Layout();
        UpdateMouse();

        foreach (var action in _pending)
            action();
        _pending.Clear();

        // 倒计时时 Drive 是关着的，车不能动
        bool canDrive = _drive != null && _drive.Enabled;
        foreach (var key in _keys)
        {
            key.Down = false;
            if (!key.Visible)
                continue;
            foreach (var pointer in _pointers.Values)
            {
                // 按住的按钮可以滑过去 (左 → 右)，点一下的按钮只认按下时的那个
                bool held = key.Hold != null ? pointer.Start == null || pointer.Start.Hold != null : pointer.Start == key;
                key.Down |= held && key.Rect.Contains(pointer.Position);
            }
            if (key.Down && canDrive)
                key.Hold?.Invoke();
        }
    }

    private static Drive FindDrive()
    {
        foreach (var drive in Level.GetScripts<Drive>())
        {
            if (drive.Actor is WheeledVehicle && drive.Actor.IsActiveInHierarchy)
                return drive;
        }
        return null;
    }

    private void Refresh()
    {
        _keys[5].Text = Tr.Get("hud.restart", "Restart");
        _keys[6].Text = Tr.Get("hud.exit", "Exit");
        _shiftDown.Visible = _shiftUp.Visible = _drive != null && _drive.ManualGearbox;
        for (int i = 0; i < _turnGears.Length; i++)
        {
            _turnGears[i].Visible = _drive != null && _drive.TurningGearsEnabled;
            _turnGears[i].On = _drive != null && _drive.TurningGear == i + 1;
        }

        // 没有技能的车：不显示技能
        var maple = Maple;
        _skills[0].Visible = maple != null;
        for (int i = 1; i < _skills.Length; i++)
            _skills[i].Visible = maple != null && maple.HasUltimate((MapleUltimate)(i - 1));
        bool selecting = Selecting;
        foreach (var stat in _stats)
            stat.Visible = selecting;
        _mode.Visible = _nextTarget.Visible = selecting;
        if (maple == null)
            return;

        _skills[0].Text = Tr.Get("hud.overwrite", "Parameter Overwrite");
        _skills[0].On = maple.GetOverwriteState() != OverwriteState.Idle;
        _skills[0].Info = _skills[0].On ? Tr.Get("hud.cancel", "Cancel") : null;
        _skills[1].Text = Tr.Get("ultimate.vector_geometry", "Vector Geometry");
        _skills[1].On = maple.IsDodgeArmed();
        _skills[1].Info = maple.GetDodgeCharges() + " / " + maple.DodgeMaxCharges;
        _skills[2].Text = Tr.Get("ultimate.local_topology", "Local Topology");
        _skills[2].On = maple.IsTopologyActive();
        _skills[3].Text = Tr.Get("ultimate.ghost_roam", "Ghost Roam");
        _skills[3].On = maple.IsGhostRoamUsed();
        _skills[3].Info = maple.IsGhostRoamUsed() ? Tr.Get("hud.used", "Used") : null;

        if (!selecting)
            return;
        int first = maple.GetOverwriteFirstStat();
        bool withSelf = maple.GetOverwriteMode() == OverwriteMode.SwapWithSelf;
        Racer shown = withSelf && first >= 0 ? maple : maple.GetOverwriteTarget();
        for (int i = 0; i < _stats.Length; i++)
        {
            _stats[i].Text = Tr.Stat(i);
            _stats[i].Info = shown != null ? shown.GetPanelPoints((PanelStat)i).ToString("0") : null;
            _stats[i].On = !withSelf && first == i;
        }
        _mode.Text = withSelf ? Tr.Get("hud.mode_self", "Swap with mine") : Tr.Get("hud.mode_target", "Swap two of theirs");
        _nextTarget.Text = Tr.Get("hud.next_target", "Next target");
    }

    // ---------------- 摆放 ----------------

    private void Layout()
    {
        var s = _view.Size;
        float u = _unit = Mathf.Min(s.Y / DesignHeight, s.X / MinWidth);
        // 很宽的手机两边有刘海 / 圆角，往里让一点
        float inset = Mathf.Clamp((s.X / Mathf.Max(u, 0.001f) - 2000.0f) * 0.1f, 0.0f, 40.0f) * u;

        // x、y、宽、高都是设计图上的数字
        Rectangle LeftBottom(float x, float y, float w, float h) => new Rectangle(inset + x * u, s.Y - (DesignHeight - y) * u, w * u, h * u);
        Rectangle RightBottom(float x, float y, float w, float h) => new Rectangle(s.X - inset - (DesignWidth - x) * u, s.Y - (DesignHeight - y) * u, w * u, h * u);
        Rectangle LeftTop(float x, float y, float w, float h) => new Rectangle(inset + x * u, y * u, w * u, h * u);

        _keys[0].Rect = LeftBottom(24, 467, 240, 421);
        _keys[1].Rect = LeftBottom(290, 467, 240, 421);
        _keys[2].Rect = RightBottom(1950, 421, 246, 250);
        _keys[3].Rect = RightBottom(1950, 716, 246, 250);
        _keys[4].Rect = RightBottom(2255, 459, 268, 469);
        _keys[5].Rect = RightBottom(2229, 189, 295, 168);
        _keys[6].Rect = LeftTop(24, 24, 190, 84);

        _shifter = LeftBottom(591, 517, 260, 482);
        _shiftDown.Rect = new Rectangle(_shifter.X, _shifter.Y, _shifter.Width, _shifter.Height * 0.5f);
        _shiftUp.Rect = new Rectangle(_shifter.X, _shifter.Y + _shifter.Height * 0.5f, _shifter.Width, _shifter.Height * 0.5f);

        for (int i = 0; i < _turnGears.Length; i++)
            _turnGears[i].Rect = LeftBottom(24 + i * 172, 376, 162, 74);
        for (int i = 0; i < _skills.Length; i++)
            _skills[i].Rect = LeftTop(24 + i * 162, 128, 152, 112);

        float center = s.X * 0.5f;
        _timer = new Rectangle(center - 230 * u, 16 * u, 460 * u, 112 * u);

        // 仪表盘：在换挡杆和刹车中间，尽量放在屏幕正中
        float left = _shifter.Right + 20 * u;
        float right = _keys[3].Rect.Left - 20 * u;
        float width = Mathf.Min(right - left, 560 * u);
        float x0 = Mathf.Clamp(center - width * 0.5f, left, right - width);
        _dash = new Rectangle(x0, s.Y - 206 * u, width, 176 * u);

        _overwrite = new Rectangle(center - 370 * u, 262 * u, 740 * u, 236 * u);
        for (int i = 0; i < _stats.Length; i++)
            _stats[i].Rect = new Rectangle(_overwrite.X + (12 + i * 103) * u, _overwrite.Y + 58 * u, 97 * u, 88 * u);
        _mode.Rect = new Rectangle(_overwrite.X + 12 * u, _overwrite.Y + 156 * u, 440 * u, 68 * u);
        _nextTarget.Rect = new Rectangle(_overwrite.X + 462 * u, _overwrite.Y + 156 * u, 263 * u, 68 * u);
    }

    /// <summary>比赛场景里的选车面板 (大约 390 x 110) 放在右上角：不碰到中间的计时和下面的「重新开始」。</summary>
    public static float PickerScale
    {
        get
        {
            var s = RootControl.GameRoot.Size;
            float u = Mathf.Min(s.Y / DesignHeight, s.X / MinWidth);
            return Mathf.Min((s.X * 0.5f - 240 * u) / 390.0f, 178 * u / 110.0f);
        }
    }

    // ---------------- 手指 / 鼠标 ----------------

    private void UpdateMouse()
    {
        // 有触摸屏时引擎可能同时模拟鼠标：用过触摸就不再看鼠标，免得换挡按一下跳两挡
        if (_touched)
        {
            _pointers.Remove(MouseId);
            return;
        }
        var position = _view.PointFromWindow(_view.Root.MousePosition);
        bool down = Input.GetMouseButton(MouseButton.Left);
        if (down && !_mouseDown)
            PointerDown(MouseId, position);
        else if (down)
            PointerMove(MouseId, position);
        else if (_mouseDown)
            PointerUp(MouseId, position);
        _mouseDown = down;
    }

    private Key Find(Float2 position)
    {
        foreach (var key in _keys)
        {
            if (key.Visible && key.Rect.Contains(position))
                return key;
        }
        return null;
    }

    private bool PointerDown(int id, Float2 position)
    {
        var key = Find(position);
        _pointers[id] = new Pointer { Position = position, Start = key };
        if (key?.Press != null && _drive != null && _drive.Enabled)
            _pending.Add(key.Press);
        return key != null;
    }

    private void PointerMove(int id, Float2 position)
    {
        if (!_pointers.TryGetValue(id, out var pointer))
            return;
        pointer.Position = position;
        _pointers[id] = pointer;
    }

    private bool PointerUp(int id, Float2 position)
    {
        if (!_pointers.Remove(id, out var pointer) || pointer.Start == null)
            return false;
        if (pointer.Start.Click != null && pointer.Start.Rect.Contains(position))
            _pending.Add(pointer.Start.Click);
        return true;
    }

    private void Restart() => Go(Actor.Scene.ID);

    private void Exit()
    {
        var menu = _line != null ? _line.MenuScene : _race != null ? _race.MenuScene : default;
        if (menu.ID == Guid.Empty)
            Debug.LogWarning("RaceHud: 终点 (FinishLine) 上没有设置 MenuScene，「退出」不知道去哪", this);
        else
            Go(menu.ID);
    }

    private void Go(Guid scene)
    {
        if (_leaving)
            return;
        _leaving = true;
        Level.ChangeSceneAsync(scene);
    }

    // ---------------- 画 ----------------

    private void DrawAll()
    {
        if (_unit <= 0.0f)
            return;
        if (Selecting)
            DrawOverwrite();
        foreach (var key in _keys)
        {
            if (key.Visible && key != _shiftDown && key != _shiftUp)
                DrawKey(key);
        }
        if (_shiftDown.Visible)
            DrawShifter();
        DrawTimer();
        if (_drive != null)
            DrawDash();
        DrawNotice();
    }

    private void DrawKey(Key key)
    {
        var rect = key.Rect;
        if (key.Image != null)
            Render2D.DrawTexture(key.Image, rect, Color.White);
        else
        {
            if (_skin.ButtonBase != null)
                DrawBase(rect);
            else
                Render2D.FillRectangle(rect, Fill);
            if (string.IsNullOrEmpty(key.Info))
                DrawText(key.Text, Inner(rect), 44, Color.White);
            else
            {
                float split = rect.Height * 0.58f;
                DrawText(key.Text, Inner(new Rectangle(rect.X, rect.Y, rect.Width, split)), 34, Color.White);
                DrawText(key.Info, Inner(new Rectangle(rect.X, rect.Y + split, rect.Width, rect.Height - split)), 28, Color.White);
            }
        }
        if (key.On)
            Render2D.DrawRectangle(rect, Color.White, 5 * _unit);
        if (key.Down)
            Render2D.FillRectangle(rect, PressedTint);
    }

    // buttonBase 的黑边不跟着拉伸：中间和四条边分开画
    private void DrawBase(Rectangle rect)
    {
        var brush = new Texture9SlicingBrush(_skin.ButtonBase) { Border = new Margin(0.02f, 0.02f, 0.0115f, 0.0115f), BorderSize = 4 * _unit };
        brush.Draw(rect, Color.White);
    }

    private void DrawShifter()
    {
        var image = _shiftDown.Down ? _skin.GearDown : _shiftUp.Down ? _skin.GearUp : _skin.Gear;
        if (image != null)
            Render2D.DrawTexture(image, _shifter, Color.White);
        else
        {
            Render2D.FillRectangle(_shifter, Fill);
            DrawText("-", _shiftDown.Rect, 120, Color.White);
            DrawText("+", _shiftUp.Rect, 120, Color.White);
        }
    }

    private void DrawTimer()
    {
        if (_race == null)
            return;
        Render2D.FillRectangle(_timer, Dark);
        bool alone = _race.RacerCount <= 1;
        var top = new Rectangle(_timer.X, _timer.Y, _timer.Width, _timer.Height * (alone ? 1.0f : 0.6f));
        DrawText(Tr.Format("hud.time", "Time {0}", RaceManager.FormatTime(_race.RaceTime)), Inner(top), 52, Color.White);
        if (!alone)
        {
            var bottom = new Rectangle(_timer.X, top.Bottom, _timer.Width, _timer.Bottom - top.Bottom);
            DrawText(Tr.Format("hud.position", "Position {0} / {1}", _race.PlayerPosition, _race.RacerCount), Inner(bottom), 34, Color.White);
        }
    }

    private void DrawDash()
    {
        Render2D.FillRectangle(_dash, Dark);
        float u = _unit;

        // 显示车速 = 车实际在路面上跑多快 (漂移时车身是斜的，不能只算车头方向)
        float cms = Mathf.Abs(_drive.SpeedKmh) * WorldScale.KmhToCms;
        if (_drive.Actor is RigidBody body)
        {
            var velocity = body.LinearVelocity;
            var up = body.Transform.Up;
            cms = (float)(velocity - up * Vector3.Dot(velocity, up)).Length;
        }
        int speed = Mathf.RoundToInt(WorldScale.ToSpeedometerKmh(cms));
        int gear = _drive.Gear;
        string gearText = gear < 0 ? "R" : gear == 0 ? "N" : gear.ToString();
        int rpm = Mathf.RoundToInt(_drive.EngineRpm / 100.0f) * 100;

        float half = _dash.Width * 0.62f;
        DrawText(speed + " km/h", Inner(new Rectangle(_dash.X, _dash.Y, half, 108 * u)), 76, Color.White);
        DrawText(gearText, new Rectangle(_dash.X + half, _dash.Y + 4 * u, _dash.Width - half, 66 * u), 60, Color.White);
        DrawText(rpm + " rpm", Inner(new Rectangle(_dash.X + half, _dash.Y + 68 * u, _dash.Width - half, 40 * u)), 28, Color.White);

        // 灵能条 (纯净赛车模式叫续航)
        float max = _drive.MaxEnergy;
        string name = MechaGirlContent.MechaGirlsVisible ? Tr.Get("hud.energy", "Energy") : Tr.Stat((int)PanelStat.Endurance);
        var bar = new Rectangle(_dash.X + 14 * u, _dash.Y + 118 * u, _dash.Width - 28 * u, 44 * u);
        Render2D.FillRectangle(bar, new Color(1.0f, 1.0f, 1.0f, 0.12f));
        if (max > 0.0f)
            Render2D.FillRectangle(new Rectangle(bar.X, bar.Y, bar.Width * Mathf.Saturate(_drive.Energy / max), bar.Height), new Color(0, 110, 180, 230));
        DrawText(name + "  " + _drive.Energy.ToString("0") + " / " + max.ToString("0"), Inner(bar), 30, Color.White);
    }

    private void DrawOverwrite()
    {
        Render2D.FillRectangle(_overwrite, Dark);
        var maple = Maple;
        var target = maple.GetOverwriteTarget();
        string name = target == null ? "?" : _race != null ? _race.DriverName(target) : target.Actor.Name;
        string hint = maple.GetOverwriteFirstStat() < 0 ? Tr.Get("hud.pick_first", "pick one of their stats")
            : maple.GetOverwriteMode() == OverwriteMode.SwapWithSelf ? Tr.Get("hud.pick_mine", "pick one of your stats")
            : Tr.Get("hud.pick_second", "pick another of their stats");
        DrawText(name + "：" + hint, Inner(new Rectangle(_overwrite.X, _overwrite.Y, _overwrite.Width, 58 * _unit)), 34, Color.White);
    }

    // 技能用不了的原因，显示在技能按钮下面
    private void DrawNotice()
    {
        int notice = Maple != null ? Maple.GetOverwriteNotice() : 0;
        if (notice <= 0)
            return;
        string text = notice switch
        {
            1 => Tr.Get("hud.notice_immune", "Target is immune"),
            2 => Tr.Get("hud.notice_energy", "Not enough energy"),
            3 => Tr.Get("hud.notice_range", "No car in range"),
            _ => Tr.Get("hud.notice_silenced", "Silenced"),
        };
        var rect = new Rectangle(_skills[0].Rect.X, _skills[0].Rect.Bottom + 10 * _unit, 476 * _unit, 56 * _unit);
        Render2D.FillRectangle(rect, Dark);
        DrawText(text, Inner(rect), 34, Color.White);
    }

    private Rectangle Inner(Rectangle rect)
    {
        float pad = 8 * _unit;
        return new Rectangle(rect.X + pad, rect.Y, Mathf.Max(rect.Width - pad * 2.0f, 1.0f), rect.Height);
    }

    // 居中写字。放不下时：在中间的空格换行，或者缩小，哪种字更大用哪种。size 是设计图上的字高
    private void DrawText(string text, Rectangle rect, float size, Color color)
    {
        if (string.IsNullOrEmpty(text))
            return;
        // 字号是磅，1 磅 ≈ 1.33 像素
        float points = size * _unit * 0.75f;
        var font = GetFont(points);
        float fit = Fit(font, text, rect);
        if (fit < 1.0f)
        {
            int space = -1;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == ' ' && (space < 0 || Math.Abs(i * 2 - text.Length) < Math.Abs(space * 2 - text.Length)))
                    space = i;
            }
            if (space > 0)
            {
                string lines = text.Substring(0, space) + "\n" + text.Substring(space + 1);
                float fitLines = Fit(font, lines, rect);
                if (fitLines > fit)
                {
                    text = lines;
                    fit = fitLines;
                }
            }
            if (fit < 1.0f)
                font = GetFont(points * fit);
        }
        Render2D.DrawText(font, text, rect, color, TextAlignment.Center, TextAlignment.Center);
    }

    private static float Fit(Font font, string text, Rectangle rect)
    {
        var size = font.MeasureText(text);
        return Mathf.Min(rect.Width / Mathf.Max(size.X, 1.0f), rect.Height / Mathf.Max(size.Y, 1.0f));
    }

    // 只用整数字号，免得每一帧生成新的字体贴图
    private Font GetFont(float points) => new FontReference(_font, Mathf.Clamp(Mathf.Floor(points), 5.0f, 160.0f)).GetFont();
}
