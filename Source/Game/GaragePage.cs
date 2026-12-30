using System;
using System.Collections.Generic;
using System.Globalization;
using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>
/// 车库页面 (选车 + 升级)。挂在升级场景里任意一个 Actor 上就行 (现在挂在 Upgrade 场景的根节点)。
///
/// 左边选车，中间是可以转的 3D 车，右边是七项属性 + 训练 + 升华技能，下面是返回 / 开始比赛。
/// 这里只负责显示：训练和升级的规则都在 <see cref="UpgradeUI"/> 和 <see cref="Upgrade"/> 里。
/// 按键：← → 换车，Enter 开始比赛，Esc 返回。鼠标按住中间左右拖动 = 转车。
/// </summary>
public class GaragePage : Script
{
    [Tooltip("「返回」去哪个场景")]
    public SceneReference BackScene;

    [Tooltip("「开始比赛」去哪个场景")]
    public SceneReference RaceScene;

    [Tooltip("把场景里自己摆的旧按钮 / 文字藏起来 (不会删掉，上面的脚本照样运行)")]
    public bool HideOldControls = true;

    [Tooltip("展示车的位置 (车轮底部)")]
    public Vector3 CarPosition = new Vector3(0, 25, 0);

    [Tooltip("展示车的长度 (cm)。每辆车都会缩放到这个长度")]
    [Limit(10, 2000)]
    public float CarLength = 260.0f;

    [Tooltip("自动转的速度 (度/秒)。0 = 不转")]
    public float SpinSpeed = 14.0f;

    [Tooltip("运行时摆好相机。关掉 = 用场景里相机自己的位置")]
    public bool PlaceCamera = true;

    // 属性条满格是多少分
    private const float BarMax = 120.0f;

    // 整页只用白字 + 深蓝底。选中的车用白框表示
    private static readonly Color Back = new Color(0.03f, 0.06f, 0.16f, 0.9f);
    private static readonly Color Box = new Color(0.07f, 0.13f, 0.29f);
    private static readonly Color BoxBorder = new Color(0.14f, 0.22f, 0.42f);

    private sealed class CarCard
    {
        public Button Button;
        public Label Name, Info;
    }

    private sealed class StatRow
    {
        public Label Name, Value;
        public ContainerControl Track, Trained, Base;
        public Button Train;
    }

    private UpgradeUI _logic;
    private Upgrade _upgrade;

    private ContainerControl _root;
    private Panel _left, _right;
    private Label _title, _wallet, _carName, _message, _trainTitle, _status, _ultimateTitle, _ultimates;
    private readonly List<CarCard> _cards = new List<CarCard>();
    private StatRow[] _stats;
    private Button _upgradeButton, _reset, _back, _race;
    private float _refresh;
    private bool _leaving;

    private Actor _stand;
    private Racer _shown;
    private float _yaw = 215.0f;
    private float _spinPause;
    private bool _dragging;

    /// <inheritdoc/>
    public override void OnEnable()
    {
        Localization.LocalizationChanged += Rebuild;
        GameMode.Changed += Rebuild;
    }

    /// <inheritdoc/>
    public override void OnDisable()
    {
        Localization.LocalizationChanged -= Rebuild;
        GameMode.Changed -= Rebuild;
        _root?.Dispose();
        _root = null;
        if (_stand != null)
            Destroy(_stand);
        _stand = null;
        _shown = null;
    }

    /// <inheritdoc/>
    public override void OnStart()
    {
        Screen.CursorLock = CursorLockMode.None;
        Screen.CursorVisible = true;

        if (HideOldControls)
        {
            foreach (var old in Level.GetActors<UIControl>(true))
            {
                if (old.Control != null)
                    old.Control.Visible = false;
            }
        }

        var camera = Camera.MainCamera;
        if (PlaceCamera && camera != null)
        {
            // 右边面板比左边宽，相机往右挪一点，车就在两个面板正中间
            camera.Position = CarPosition + new Vector3(40, 120, -430);
            camera.LookAt(CarPosition + new Vector3(40, 35, 0));
        }
    }

    /// <inheritdoc/>
    public override void OnUpdate()
    {
        if (_logic == null)
            _logic = Level.FindScript<UpgradeUI>();
        if (_upgrade == null)
            _upgrade = _logic?.Upgrade ?? Level.FindScript<Upgrade>();
        if (_logic == null || _upgrade == null)
            return;

        if (_root == null)
            BuildUI();
        Layout();

        // 换车以后 CarSelector 会把新的车交给 Upgrade
        var car = _upgrade.GetCar();
        if (car != _shown)
        {
            _shown = car;
            ShowCar(car);
            _refresh = 0.0f;
        }

        // 存档每次都读文件，不用每帧刷新
        _refresh -= Time.UnscaledDeltaTime;
        if (_refresh <= 0.0f)
            Refresh();
        _message.Text = _logic.Message;
        _message.Visible = _logic.Message.Length > 0;

        TurnCar();
        if (Input.GetKeyDown(KeyboardKeys.ArrowLeft))
            CarChoice.Previous();
        else if (Input.GetKeyDown(KeyboardKeys.ArrowRight))
            CarChoice.Next();
        else if (Input.GetKeyDown(KeyboardKeys.Return))
            Go(RaceScene, nameof(RaceScene));
        else if (Input.GetKeyDown(KeyboardKeys.Escape))
            Go(BackScene, nameof(BackScene));
    }

    private void Go(SceneReference scene, string field)
    {
        if (_leaving)
            return;
        if (scene.ID == Guid.Empty)
        {
            Debug.LogWarning("GaragePage: 没有设置 " + field, this);
            return;
        }
        _leaving = true;
        Level.ChangeSceneAsync(scene.ID);
    }

    // ---------------- 3D 车 ----------------

    // 只复制车的模型，不生成 WheeledVehicle：没有物理，不会跑，也碰不到引擎的车辆 bug (见 CarSelector)
    private void ShowCar(Racer car)
    {
        if (_stand != null)
            Destroy(_stand);
        _stand = null;
        if (car == null)
            return;

        var models = new List<(StaticModel Source, Transform Place)>();
        FindModels(car.Actor, Transform.Identity, models);
        var bounds = BoundingBox.Empty;
        bool any = false;
        foreach (var (source, place) in models)
        {
            source.Model.WaitForLoaded();
            var box = source.Model.GetBox(place);
            bounds = any ? BoundingBox.Merge(bounds, box) : box;
            any = true;
        }
        if (!any)
            return;

        var size = bounds.Size;
        float scale = CarLength / Mathf.Max((float)Math.Max(size.X, size.Z), 1.0f);
        var center = new Vector3(bounds.Center.X, bounds.Minimum.Y, bounds.Center.Z);

        _stand = new EmptyActor { Name = "Garage Car", StaticFlags = StaticFlags.None };
        foreach (var (source, place) in models)
        {
            var part = new StaticModel
            {
                Name = source.Name,
                StaticFlags = StaticFlags.None,
                Model = source.Model,
                Parent = _stand,
                LocalTransform = new Transform(place.Translation - center, place.Orientation, place.Scale),
            };
            for (int i = 0; i < source.Model.MaterialSlots.Length; i++)
                part.SetMaterial(i, source.GetMaterial(i));
        }
        _stand.Position = CarPosition;
        _stand.Scale = new Float3(scale);
        _stand.Orientation = Quaternion.Euler(0, _yaw, 0);
        _stand.Parent = Actor;
    }

    private static void FindModels(Actor actor, Transform place, List<(StaticModel, Transform)> result)
    {
        if (actor is StaticModel model && model.Model != null)
            result.Add((model, place));
        foreach (var child in actor.Children)
        {
            if (child.IsActive)
                FindModels(child, place.LocalToWorld(child.LocalTransform), result);
        }
    }

    private void TurnCar()
    {
        var mouse = _root.PointFromWindow(_root.Root.MousePosition);
        bool free = mouse.X > _left.Right && mouse.X < _right.Left && mouse.Y > _left.Top && mouse.Y < _left.Bottom;
        if (Input.GetMouseButtonDown(MouseButton.Left) && free)
            _dragging = true;
        if (!Input.GetMouseButton(MouseButton.Left))
            _dragging = false;

        if (_dragging)
        {
            _yaw -= Input.MousePositionDelta.X * 0.4f;
            _spinPause = 2.0f;
        }
        else if (_spinPause > 0.0f)
            _spinPause -= Time.UnscaledDeltaTime;
        else
            _yaw += SpinSpeed * Time.UnscaledDeltaTime;
        _yaw %= 360.0f;
        if (_stand != null)
            _stand.Orientation = Quaternion.Euler(0, _yaw, 0);
    }

    // ---------------- 界面 ----------------

    // 换语言 / 换模式：下一帧重新生成
    private void Rebuild()
    {
        _root?.Dispose();
        _root = null;
    }

    private void BuildUI()
    {
        _cards.Clear();
        _refresh = 0.0f;
        _root = new ContainerControl { AutoFocus = false, Parent = RootControl.GameRoot };

        _title = AddLabel(_root, Tr.Get("garage.title", "Garage"));
        _wallet = AddLabel(_root, "", TextAlignment.Far);
        _carName = AddLabel(_root, "", TextAlignment.Center);
        _message = AddLabel(_root, "", TextAlignment.Center);
        _message.BackgroundColor = Back;

        // 车太多时左边可以滚动
        _left = new Panel(ScrollBars.Vertical) { BackgroundColor = Back, Parent = _root };
        for (int i = 0; i < CarChoice.Count; i++)
        {
            int index = i;
            var card = new CarCard { Button = AddButton(_left, "", () => CarChoice.Index = index) };
            card.Name = AddLabel(card.Button, CarChoice.Name(i));
            card.Info = AddLabel(card.Button, CarChoice.Description(i));
            card.Info.Wrapping = Wrap;
            _cards.Add(card);
        }

        _right = new Panel { BackgroundColor = Back, Parent = _root };
        _trainTitle = AddLabel(_right, UpgradeUI.TrainingName);
        _status = AddLabel(_right, "");
        _stats = new StatRow[Tr.StatCount];
        for (int i = 0; i < _stats.Length; i++)
        {
            int stat = i;
            var row = _stats[i] = new StatRow
            {
                Name = AddLabel(_right, Tr.Stat(i)),
                Value = AddLabel(_right, "", TextAlignment.Far),
                Track = AddBar(_right, new Color(1, 1, 1, 0.12f)),
                Train = AddButton(_right, "", () => Do(() => _logic.ToggleTraining(stat))),
            };
            // 半透明的一段 = 训练加的分
            row.Trained = AddBar(row.Track, new Color(1, 1, 1, 0.45f));
            row.Base = AddBar(row.Track, Color.White);
        }

        _ultimateTitle = AddLabel(_right, Tr.Get("garage.ultimates", "Ultimates"));
        _ultimates = AddLabel(_right, "");
        _upgradeButton = AddButton(_right, Tr.Get("upgrade.upgrade_btn", "Upgrade (costs 1 Sodium Fiber Ω)"), () => Do(_logic.UpgradeCar));
        _reset = AddButton(_right, Tr.Get("garage.reset", "Reset training"), () => Do(_logic.ResetCar));

        _back = AddButton(_root, Tr.Get("settings.back", "Back"), () => Go(BackScene, nameof(BackScene)));
        _race = AddButton(_root, Tr.Get("garage.race", "Start race"), () => Go(RaceScene, nameof(RaceScene)));
    }

    private void Do(Action action)
    {
        action();
        _refresh = 0.0f;
    }

    private void Refresh()
    {
        _refresh = 0.25f;
        _wallet.Text = "¥" + _upgrade.money.ToString("N0", CultureInfo.InvariantCulture)
                       + "      " + Tr.Get("upgrade.potion", "Sodium Fiber Ω") + "  " + _upgrade.SodiumFiber_Omega;

        int selected = CarChoice.Index;
        _carName.Text = CarChoice.Name(selected);
        for (int i = 0; i < _cards.Count; i++)
        {
            var button = _cards[i].Button;
            button.BorderThickness = i == selected ? 3.0f : 1.0f;
            button.BorderColor = button.BorderColorHighlighted = button.BorderColorSelected = i == selected ? Color.White : BoxBorder;
        }

        var car = _shown;
        _right.Visible = car != null;
        if (car == null)
            return;

        int training = UpgradeUI.GetTrainingStat(car);
        _status.Text = training >= 0
            ? Tr.Format("upgrade.training_now", "Training: {0}    {1} left", Tr.Stat(training), UpgradeUI.FormatTime(UpgradeUI.GetTrainingSecondsLeft(car)))
            : Tr.Get("upgrade.train_pick", "Choose a stat to train:");
        for (int i = 0; i < _stats.Length; i++)
        {
            var row = _stats[i];
            float total = car.GetBasePanelPoints((PanelStat)i);
            float trained = car.GetTrainedPoints((PanelStat)i);
            row.Value.Text = total.ToString("0.#") + (trained > 0.0f ? "  (+" + trained.ToString("0.#") + ")" : "");
            row.Trained.Tag = total;
            row.Base.Tag = total - Mathf.Max(trained, 0.0f);
            row.Train.Text = training == i ? Tr.Get("upgrade.cancel", "Cancel") : Tr.Get("upgrade.train", "Train");
            row.Train.Enabled = training < 0 || training == i;
        }

        int grade = car.GetSkillGrade();
        if (grade < 0)
            _ultimates.Text = Tr.Get("garage.no_ultimates", "This car has no ultimates");
        else
        {
            string text = "";
            for (int i = 0; i < UpgradeUI.UltimateCount; i++)
                text += (i > 0 ? "\n" : "") + (i < grade ? "● " : "○ ") + UpgradeUI.UltimateName(i);
            _ultimates.Text = text;
        }
        _upgradeButton.Enabled = grade >= 0 && grade < UpgradeUI.UltimateCount && _upgrade.SodiumFiber_Omega > 0;
    }

    private static TextWrapping Wrap => Tr.Language == TextLanguage.Chinese ? TextWrapping.WrapChars : TextWrapping.WrapWords;

    private static Label AddLabel(ContainerControl parent, string text, TextAlignment align = TextAlignment.Near)
    {
        return new Label
        {
            Text = text,
            TextColor = Color.White,
            TextColorHighlighted = Color.White,
            HorizontalAlignment = align,
            VerticalAlignment = TextAlignment.Center,
            Parent = parent,
        };
    }

    private static Button AddButton(ContainerControl parent, string text, Action clicked)
    {
        var button = new Button { Text = text, Parent = parent };
        button.SetColors(Box);
        button.Clicked += clicked;
        return button;
    }

    private static ContainerControl AddBar(ContainerControl parent, Color color)
    {
        return new ContainerControl { BackgroundColor = color, AutoFocus = false, Parent = parent };
    }

    // 每帧按屏幕大小摆放
    private void Layout()
    {
        var s = RootControl.GameRoot.Size;
        _root.Bounds = new Rectangle(Float2.Zero, s);
        float font = Mathf.Clamp(Mathf.Min(s.Y / 44.0f, s.X / 78.0f), 8.0f, 48.0f);
        float line = font * 1.9f;
        float pad = font * 1.1f;
        float top = pad + line * 1.5f;
        float bottom = s.Y - pad * 2.0f - line * 1.5f;

        Place(_title, pad, pad * 0.7f, s.X * 0.4f, line * 1.4f, font * 1.6f);
        Place(_wallet, s.X * 0.45f, pad * 0.7f, s.X * 0.55f - pad, line * 1.4f, font * 1.1f);

        // 左：选车
        float leftWidth = s.X * 0.22f;
        _left.Bounds = new Rectangle(pad, top, leftWidth, bottom - top);
        float cardHeight = line * 3.1f;
        bool scroll = _cards.Count * (cardHeight + pad * 0.5f) + pad * 0.5f > _left.Height;
        float cardWidth = leftWidth - pad - (scroll ? _left.ScrollBarsSize : 0.0f);
        for (int i = 0; i < _cards.Count; i++)
        {
            var card = _cards[i];
            card.Button.Bounds = new Rectangle(pad * 0.5f, pad * 0.5f + i * (cardHeight + pad * 0.5f), cardWidth, cardHeight);
            Place(card.Name, pad * 0.6f, line * 0.15f, cardWidth - pad * 1.2f, line * 1.1f, font * 1.15f);
            Place(card.Info, pad * 0.6f, line * 1.25f, cardWidth - pad * 1.2f, line * 1.7f, font * 0.8f);
        }

        // 右：属性 + 升华技能
        float width = s.X * 0.31f;
        _right.Bounds = new Rectangle(s.X - pad - width, top, width, bottom - top);
        // 内容一共约 17 行，屏幕矮的时候压扁一点
        float row = Mathf.Min(line, (_right.Height - pad * 1.5f) / 17.4f);
        float text = Mathf.Min(font, row * 0.56f);
        float inner = width - pad * 2.0f;
        float y = pad * 0.5f;
        Place(_trainTitle, pad, y, inner, row * 1.2f, text * 1.15f);
        y += row * 1.2f;
        Place(_status, pad, y, inner, row, text * 0.9f);
        y += row * 1.1f;
        float buttonWidth = inner * 0.2f;
        float barWidth = inner - buttonWidth - pad;
        foreach (var stat in _stats)
        {
            Place(stat.Name, pad, y, barWidth * 0.6f, row * 0.8f, text * 0.95f);
            Place(stat.Value, pad + barWidth * 0.45f, y, barWidth * 0.55f, row * 0.8f, text * 0.95f);
            stat.Track.Bounds = new Rectangle(pad, y + row * 0.85f, barWidth, row * 0.2f);
            SizeBar(stat.Trained, stat.Track);
            SizeBar(stat.Base, stat.Track);
            Place(stat.Train, pad + inner - buttonWidth, y + row * 0.1f, buttonWidth, row, text * 0.9f);
            y += row * 1.27f;
        }
        y += row * 0.15f;
        Place(_ultimateTitle, pad, y, inner, row, text * 1.15f);
        y += row;
        Place(_ultimates, pad, y, inner, row * 2.5f, text * 0.95f);
        y += row * 2.6f;
        Place(_upgradeButton, pad, y, inner, row * 1.15f, text * 0.9f);
        y += row * 1.3f;
        Place(_reset, pad, y, inner, row * 1.0f, text * 0.8f);

        // 中间和底部
        float middle = _right.Left - _left.Right;
        Place(_carName, _left.Right, top, middle, line * 1.6f, font * 1.7f);
        Place(_message, _left.Right + pad, bottom - line * 1.4f, middle - pad * 2.0f, line * 1.4f, font);
        float height = line * 1.5f;
        Place(_back, pad, s.Y - pad - height, leftWidth * 0.6f, height, font);
        Place(_race, s.X - pad - width * 0.6f, s.Y - pad - height, width * 0.6f, height, font * 1.2f);
    }

    private static void SizeBar(ContainerControl bar, ContainerControl track)
    {
        float points = bar.Tag is float value ? value : 0.0f;
        bar.Bounds = new Rectangle(0, 0, track.Width * Mathf.Saturate(points / BarMax), track.Height);
    }

    private static void Place(Label label, float x, float y, float width, float height, float size)
    {
        label.Bounds = new Rectangle(x, y, width, height);
        if (!Mathf.NearEqual(label.Font.Size, size))
            label.Font = new FontReference(label.Font.Font, size);
    }

    private static void Place(Button button, float x, float y, float width, float height, float size)
    {
        button.Bounds = new Rectangle(x, y, width, height);
        if (!Mathf.NearEqual(button.Font.Size, size))
            button.Font = new FontReference(button.Font.Font, size);
    }
}
