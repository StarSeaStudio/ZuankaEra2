using System;
using System.Text;
using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>
/// 升级界面。运行时自己在屏幕右边生成面板：药剂 / 金钱 / 升级等级 + 训练 (七项属性，自己选) + 升级 / 重置 按钮。
/// 只需要把 <see cref="Upgrade"/> 拖进来。场景里自己摆的按钮 (UpgradeButton 等) 也会照样生效。
///
/// 训练：选一项属性 → 等 <see cref="TrainSeconds"/> 秒 (现实时间，关掉游戏也照样算) → 自动 +<see cref="TrainPoints"/>。
/// 同一时间每辆车只能训练一项。纯净赛车模式叫「驾驶员训练」，关闭纯净赛车模式后叫「同步训练」。
/// </summary>
public class UpgradeUI : Script
{
    public Upgrade Upgrade;

    [Tooltip("可选：场景里自己摆的按钮，也会绑定同样的功能 (TrainButton = 随机训练一项)")]
    public UIControl UpgradeButton;
    public UIControl ResetButton;
    public UIControl TrainButton;

    [Tooltip("运行时自动生成面板。不想要就关掉，只用自己摆的按钮")]
    public bool BuildPanel = true;

    [Limit(8, 64)]
    public float FontSize = 20.0f;

    [Tooltip("训练一次要多少秒 (现实时间)。3600 = 1 小时。测试时可以改成 5")]
    [Limit(1, 86400)]
    public int TrainSeconds = 3600;

    [Tooltip("训练一次加多少分")]
    [Limit(0.1f, 50)]
    public float TrainPoints = 1.0f;

    // 升华技能名字的翻译 key / 中文后备 / 快捷键
    private static readonly string[] UltimateKeys = { "ultimate.vector_geometry", "ultimate.local_topology", "ultimate.ghost_roam" };
    private static readonly string[] UltimateFallbacks = { "Vector Geometry", "Local Topology", "Ghost Roam" };
    private static readonly string[] UltimateHotkeys = { "E", "F", "G" };

    public static int UltimateCount => UltimateKeys.Length;

    public static string UltimateName(int index)
    {
        return Tr.Get(UltimateKeys[index], UltimateFallbacks[index]) + " [" + UltimateHotkeys[index] + "]";
    }

    /// <summary>训练的名字：纯净赛车模式 = 驾驶员训练；关闭后 = 同步训练。</summary>
    public static string TrainingName => MechaGirlContent.MechaGirlsVisible
        ? Tr.Get("upgrade.training_sync", "Sync Training")
        : Tr.Get("upgrade.training_driver", "Driver Training");

    // 场景里有好几个 UpgradeUI 时只生成一个面板
    private static UpgradeUI _panelOwner;
    private static readonly System.Random Rng = new System.Random();

    private Panel _panel;
    private Label _info;
    private Label _trainingTitle;
    private Label _status;
    private Label[] _statLabels;
    private Button[] _statButtons;
    private Label _message;
    private float _messageTimer;

    /// <summary>最近一条提示 (3 秒后变空)。自己做界面 (<see cref="GaragePage"/>) 时用。</summary>
    public string Message { get; private set; } = string.Empty;

    private float _resetConfirmTimer;
    private readonly StringBuilder _sb = new StringBuilder(256);

    // ---------------- 训练存档 (每辆车一个) ----------------

    // 时间存成 "2025 年以来的秒数"，存档只能存 int
    private static readonly DateTime Epoch = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static int NowSeconds => (int)(DateTime.UtcNow - Epoch).TotalSeconds;

    private static string StatKey(Racer car) => "train_stat:" + car.GetSaveKey();
    private static string EndKey(Racer car) => "train_end:" + car.GetSaveKey();

    /// <summary>这辆车正在训练哪一项，-1 = 没在训练。</summary>
    public static int GetTrainingStat(Racer car)
    {
        if (car == null)
            return -1;
        int stat = -1;
        SaveGame.LoadValue(StatKey(car), ref stat);
        return stat >= 0 && stat < Tr.StatCount ? stat : -1;
    }

    /// <summary>还剩多少秒训练完成。</summary>
    public static int GetTrainingSecondsLeft(Racer car)
    {
        if (car == null)
            return 0;
        int end = 0;
        SaveGame.LoadValue(EndKey(car), ref end);
        return Mathf.Max(end - NowSeconds, 0);
    }

    private static void SetTraining(Racer car, int stat, int endSeconds)
    {
        SaveGame.SaveValue(StatKey(car), stat);
        SaveGame.SaveValue(EndKey(car), endSeconds);
    }

    // ---------------- 生命周期 ----------------

    /// <inheritdoc/>
    public override void OnEnable()
    {
        Bind(UpgradeButton, UpgradeCar, true);
        Bind(ResetButton, ResetCar, true);
        Bind(TrainButton, OnRandomTrainClicked, true);
        if (BuildPanel && _panelOwner == null)
        {
            _panelOwner = this;
            CreatePanel();
        }
        Localization.LocalizationChanged += RebuildPanel;
        GameMode.Changed += RebuildPanel;
        Refresh();
    }

    /// <inheritdoc/>
    public override void OnDisable()
    {
        Bind(UpgradeButton, UpgradeCar, false);
        Bind(ResetButton, ResetCar, false);
        Bind(TrainButton, OnRandomTrainClicked, false);
        Localization.LocalizationChanged -= RebuildPanel;
        GameMode.Changed -= RebuildPanel;
        if (_panelOwner == this)
            _panelOwner = null;
        DestroyPanel();
    }

    /// <inheritdoc/>
    public override void OnUpdate()
    {
        float dt = Time.UnscaledDeltaTime;
        if (_messageTimer > 0.0f)
        {
            _messageTimer -= dt;
            if (_messageTimer <= 0.0f)
            {
                Message = string.Empty;
                if (_message != null)
                    _message.Text = string.Empty;
            }
        }
        if (_resetConfirmTimer > 0.0f)
            _resetConfirmTimer -= dt;

        CheckTrainingDone();
        PlacePanel();
        Refresh();
    }

    // 场景里没有 CarSelector 就自己加一个：自动把选中的车交给 Upgrade，不用手动设置
    /// <inheritdoc/>
    public override void OnStart()
    {
        if (Upgrade == null)
            Upgrade = Actor.GetScript<Upgrade>() ?? Level.FindScript<Upgrade>();
        if (Upgrade != null && Level.FindScript<CarSelector>() == null)
        {
            var selector = Actor.AddScript<CarSelector>();
            selector.Upgrade = Upgrade;
            selector.Apply();
        }
    }

    // 换语言 / 换模式：重建面板，让标题和按钮文字也跟着变
    private void RebuildPanel()
    {
        if (_panel == null)
            return;
        string message = _message?.Text.ToString();
        DestroyPanel();
        CreatePanel();
        if (_message != null && !string.IsNullOrEmpty(message))
            _message.Text = message;
        Refresh();
    }

    private void DestroyPanel()
    {
        _panel?.Dispose();
        _panel = null;
        _info = null;
        _trainingTitle = null;
        _status = null;
        _statLabels = null;
        _statButtons = null;
        _message = null;
    }

    // ---------------- 训练 ----------------

    /// <summary>开始训练这一项；正在训练这一项就取消。</summary>
    public void ToggleTraining(int stat)
    {
        var car = Upgrade?.GetCar();
        if (car == null)
        {
            Show(Tr.Get("upgrade.no_car", "No car found"));
            return;
        }

        int current = GetTrainingStat(car);
        if (current == stat)
        {
            // 再点一次正在训练的那项 = 取消
            SetTraining(car, -1, 0);
            Show(Tr.Get("upgrade.train_cancelled", "Training cancelled"));
            return;
        }
        if (current >= 0)
            return; // 正在训练别的，按钮本来就是灰的

        SetTraining(car, stat, NowSeconds + TrainSeconds);
        Show(Tr.Format("upgrade.train_started", "Training started: {0}", Tr.Stat(stat)));
    }

    // 场景里的旧 TrainButton：随机选一项开始训练
    private void OnRandomTrainClicked()
    {
        var car = Upgrade?.GetCar();
        if (car == null || GetTrainingStat(car) >= 0)
            return;
        ToggleTraining(Rng.Next(Tr.StatCount));
    }

    // 时间到了就自动加分
    private void CheckTrainingDone()
    {
        var car = Upgrade?.GetCar();
        int stat = GetTrainingStat(car);
        if (stat < 0 || GetTrainingSecondsLeft(car) > 0)
            return;

        car.AddBasePoints((PanelStat)stat, TrainPoints);
        SaveGame.SaveCar(car);
        SetTraining(car, -1, 0);
        Show(Tr.Format("upgrade.trained_points", "Training done: {0} +{1}", Tr.Stat(stat), TrainPoints.ToString("0.##")));
    }

    public static string FormatTime(int seconds)
    {
        int h = seconds / 3600;
        int m = seconds / 60 % 60;
        int s = seconds % 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m:00}:{s:00}";
    }

    // ---------------- 升级 / 重置 ----------------

    /// <summary>消耗 1 瓶药剂，解锁下一个升华技能。</summary>
    public void UpgradeCar()
    {
        if (Upgrade == null)
            return;
        var car = Upgrade.GetCar();
        if (car == null)
            Show(Tr.Get("upgrade.no_car", "No car found"));
        else if (Upgrade.SodiumFiber_Omega <= 0)
            Show(Tr.Get("upgrade.no_potion", "Not enough Sodium Fiber Ω"));
        else if (Upgrade.OnUpgrade())
        {
            var maple = car as CarController;
            int grade = maple != null ? maple.UpgradeGrade : 0;
            Show(grade >= 1 && grade <= UltimateKeys.Length ? Tr.Format("upgrade.unlocked", "Unlocked ultimate: {0}", UltimateName(grade - 1)) : Tr.Get("upgrade.success", "Upgrade successful"));
        }
        else
            Show(Tr.Get("upgrade.max", "Already max level (or this car has no ultimates)"));
    }

    // 重置 = 清空这辆车的训练分数 (要在 3 秒内按两次，防止手滑)
    public void ResetCar()
    {
        var car = Upgrade?.GetCar();
        if (car == null)
        {
            Show(Tr.Get("upgrade.no_car", "No car found"));
            return;
        }
        if (_resetConfirmTimer <= 0.0f)
        {
            _resetConfirmTimer = 3.0f;
            Show(Tr.Get("upgrade.reset_confirm", "Press again to clear this car's training points"));
            return;
        }

        _resetConfirmTimer = 0.0f;
        for (int i = 0; i < Tr.StatCount; i++)
            car.SetTrainedPoints((PanelStat)i, 0.0f);
        SetTraining(car, -1, 0);
        SaveGame.SaveCar(car);
        Upgrade.OnReset();
        Show(Tr.Get("upgrade.reset_done", "Reset done"));
    }

    private void Show(string text)
    {
        Message = text;
        if (_message != null)
            _message.Text = text;
        _messageTimer = 3.0f;
    }

    // ---------------- 显示 ----------------

    private void Refresh()
    {
        if (_info == null)
            return;
        _sb.Clear();
        var car = Upgrade != null ? Upgrade.GetCar() : null;
        if (Upgrade == null || car == null)
        {
            _info.Text = Upgrade == null ? "请把 Upgrade 脚本拖进 UpgradeUI" : "请给 Upgrade 指定 Car";
            FitInfo();
            return;
        }

        int carIndex = CarChoice.IndexOf(car.Actor);
        _sb.Append(Tr.Get("car.label", "Car")).Append(": ").Append(carIndex >= 0 ? CarChoice.Name(carIndex) : car.Actor?.Name).Append('\n');
        _sb.Append(Tr.Get("upgrade.potion", "Sodium Fiber Ω")).Append(": ").Append(Upgrade.SodiumFiber_Omega).Append('\n');
        _sb.Append(Tr.Get("upgrade.money", "Money")).Append(": ").Append(Upgrade.money).Append('\n');

        if (car is CarController maple)
        {
            int grade = maple.UpgradeGrade;
            _sb.Append(Tr.Get("upgrade.level", "Upgrade")).Append(": ").Append(grade).Append(" / 3\n");
            for (int i = 0; i < UltimateKeys.Length; i++)
                _sb.Append(i < grade ? "  ● " : "  ○ ").Append(UltimateName(i)).Append('\n');
        }
        _info.Text = _sb.ToString().TrimEnd('\n');
        FitInfo();

        // 训练状态
        int training = GetTrainingStat(car);
        _status.Text = training >= 0
            ? Tr.Format("upgrade.training_now", "Training: {0}    {1} left", Tr.Stat(training), FormatTime(GetTrainingSecondsLeft(car)))
            : Tr.Get("upgrade.train_pick", "Choose a stat to train:");

        string trainText = Tr.Get("upgrade.train", "Train");
        string cancelText = Tr.Get("upgrade.cancel", "Cancel");
        for (int i = 0; i < Tr.StatCount; i++)
        {
            float trained = car.GetTrainedPoints((PanelStat)i);
            string value = car.GetBasePanelPoints((PanelStat)i).ToString("0.##");
            if (trained > 0.0f)
                value += "  (+" + trained.ToString("0.##") + ")";
            _statLabels[i].Text = Tr.Stat(i) + ": " + value;

            var button = _statButtons[i];
            button.Text = training == i ? cancelText : trainText;
            button.Enabled = training < 0 || training == i;
        }
    }

    private void CreatePanel()
    {
        if (_panel != null)
            return;

        const float width = 340.0f;
        const float margin = 16.0f;
        float line = FontSize * 1.35f;

        _panel = new Panel
        {
            AnchorPreset = AnchorPresets.TopLeft,
            BackgroundColor = new Color(0.05f, 0.07f, 0.12f, 0.85f),
            // 屏幕放不下时可以用鼠标滚轮 / 拖动滚动条上下滚动
            ScrollBars = ScrollBars.Vertical,
            ScrollMargin = new Margin(0.0f, 0.0f, 0.0f, margin),
            Parent = RootControl.GameRoot,
        };

        float y = margin;
        var title = AddLabel(Tr.Get("upgrade.panel_title", "Upgrade"), FontSize * 1.3f, ref y, line * 1.4f);
        title.HorizontalAlignment = TextAlignment.Center;

        // 信息的高度跟着文字自动变 (不同的车行数不一样)，下面的东西会跟着往下挪 (见 FitInfo)
        _info = AddLabel(string.Empty, FontSize, ref y, line * 3.0f);
        _info.VerticalAlignment = TextAlignment.Near;
        _info.AutoHeight = true;
        _infoHeight = _info.Height;
        y += line * 0.4f;
        _firstBelowInfo = _panel.Children.Count;

        // 训练
        _trainingTitle = AddLabel(TrainingName, FontSize * 1.15f, ref y, line * 1.3f);
        _trainingTitle.TextColor = new Color(1.0f, 0.85f, 0.3f);
        _status = AddLabel(string.Empty, FontSize * 0.9f, ref y, line * 1.2f);

        const float buttonWidth = 90.0f;
        _statLabels = new Label[Tr.StatCount];
        _statButtons = new Button[Tr.StatCount];
        for (int i = 0; i < Tr.StatCount; i++)
        {
            int stat = i;
            float rowHeight = line * 1.25f;
            _statLabels[i] = new Label
            {
                TextColor = Color.White,
                HorizontalAlignment = TextAlignment.Near,
                Bounds = new Rectangle(margin, y, width - buttonWidth - 8.0f, rowHeight),
                Parent = _panel,
            };
            _statLabels[i].Font = new FontReference(_statLabels[i].Font.Font, FontSize);

            var button = new Button
            {
                Bounds = new Rectangle(margin + width - buttonWidth, y + 3.0f, buttonWidth, rowHeight - 6.0f),
                Parent = _panel,
            };
            button.Font = new FontReference(button.Font.Font, FontSize * 0.85f);
            button.Clicked += () => ToggleTraining(stat);
            _statButtons[i] = button;
            y += rowHeight;
        }

        y += line * 0.4f;
        AddButton(Tr.Get("upgrade.upgrade_btn", "Upgrade (costs 1 Sodium Fiber Ω)"), UpgradeCar, ref y, line * 1.6f);
        AddButton(Tr.Get("upgrade.reset_btn", "Reset"), ResetCar, ref y, line * 1.6f);

        _message = AddLabel(string.Empty, FontSize * 0.9f, ref y, line * 1.4f);
        _message.TextColor = new Color(1.0f, 0.85f, 0.3f);
        _message.HorizontalAlignment = TextAlignment.Center;

        y += margin;
        _contentHeight = y;
        // 右边多留出滚动条的宽度，免得挡住按钮
        _panel.Size = new Float2(width + margin * 2.0f + _panel.ScrollBarsSize, y);
        PlacePanel();
    }

    // 信息区现在的高度，和它下面第一个控件的序号
    private float _infoHeight;
    private int _firstBelowInfo;

    // 信息区的文字变高 / 变矮了：把它下面的所有东西一起往下 / 往上挪
    private void FitInfo()
    {
        if (_info == null || _panel == null)
            return;
        float delta = _info.Height - _infoHeight;
        if (Mathf.Abs(delta) < 0.5f)
            return;
        _infoHeight = _info.Height;
        var children = _panel.Children;
        for (int i = _firstBelowInfo; i < children.Count; i++)
        {
            if (!(children[i] is ScrollBar))
                children[i].Y += delta;
        }
        _contentHeight += delta;
    }

    // 面板内容的总高度 (可能比屏幕高，多出来的部分靠滚动)
    private float _contentHeight;

    // Location 是相对父控件左上角的，不是相对锚点，所以每帧按屏幕大小摆到右边中间
    private void PlacePanel()
    {
        var parent = _panel?.Parent;
        if (parent == null)
            return;
        // 高度最多到屏幕上下各留 24，再多就滚动
        float height = Mathf.Min(_contentHeight, Mathf.Max(parent.Height - 48.0f, 100.0f));
        if (!Mathf.NearEqual(_panel.Height, height))
            _panel.Height = height;
        float x = Mathf.Max(parent.Width - _panel.Width - 24.0f, 0.0f);
        float y = Mathf.Max((parent.Height - _panel.Height) * 0.5f, 0.0f);
        _panel.Location = new Float2(x, y);
    }

    private Label AddLabel(string text, float size, ref float y, float height)
    {
        var label = new Label
        {
            Text = text,
            TextColor = Color.White,
            HorizontalAlignment = TextAlignment.Near,
            Bounds = new Rectangle(16.0f, y, 340.0f, height),
            Parent = _panel,
        };
        label.Font = new FontReference(label.Font.Font, size);
        y += height;
        return label;
    }

    private void AddButton(string text, Action onClick, ref float y, float height)
    {
        var button = new Button
        {
            Text = text,
            Bounds = new Rectangle(16.0f, y + 4.0f, 340.0f, height - 8.0f),
            Parent = _panel,
        };
        button.Font = new FontReference(button.Font.Font, FontSize);
        button.Clicked += onClick;
        y += height;
    }

    private static void Bind(UIControl control, Action onClick, bool bind)
    {
        if (control == null || !(control.Control is Button button))
            return;
        if (bind)
            button.Clicked += onClick;
        else
            button.Clicked -= onClick;
    }
}
