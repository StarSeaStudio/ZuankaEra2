using System;
using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>
/// 选车界面。选的车存进存档，比赛 / 升级场景里的 <see cref="CarSelector"/> 会用它。
/// 挂在主页任意一个 Actor 上 (例如 UICanvas)。也可以放进升级场景，在那里直接换要训练的车。
///
/// 用你自己摆的 &lt; &gt; 按钮：留空会自动找文字是 "&lt;" 和 "&gt;" 的按钮。
/// 运行时 (按 Play 以后) 会在按钮上面生成一个小面板，显示车名和一句介绍。
/// 找不到按钮的话，面板自己带 &lt; &gt;，放在右下角。
/// </summary>
public class CarPicker : Script
{
    public enum Corner
    {
        AboveMyButtons,
        BottomCenter,
        BottomLeft,
        BottomRight,
        TopLeft,
        TopRight,
    }

    [Tooltip("你自己摆的 < 按钮。留空 = 自动找文字是 \"<\" 的按钮")]
    public UIControl PreviousButton;

    [Tooltip("你自己摆的 > 按钮。留空 = 自动找文字是 \">\" 的按钮")]
    public UIControl NextButton;

    [Tooltip("你自己摆的 Label，用来显示车名 (可选)")]
    public UIControl NameLabel;

    [Tooltip("运行时 (按 Play 以后) 生成显示车名的小面板")]
    public bool BuildPanel = true;

    [Tooltip("面板放在哪里。AboveMyButtons = 你的 < > 按钮正上方")]
    public Corner Position = Corner.AboveMyButtons;

    [Tooltip("离屏幕边缘多远 (像素)。AboveMyButtons 时 = 离按钮多远 (只用 Y)")]
    public Float2 Offset = new Float2(24.0f, 8.0f);

    [Limit(8, 64)]
    public float FontSize = 16.0f;

    [Tooltip("可选：这个页面上用来展示的车，顺序和车的列表一样 (默认车、Maple-Q、XC-99)。只显示选中的那辆")]
    public Actor[] ShowcaseCars;

    private float _scale = 1.0f; // 按屏幕大小放大
    private static bool InRace => Level.FindScript<RaceHud>() != null;
    private static float ScreenScale => InRace ? RaceHud.PickerScale : ScreenFit.Scale;
    private Button _prev;
    private Button _next;
    private Panel _panel;
    private Label _name;
    private Label _desc;
    private Label _count;

    private bool HasOwnButtons => _prev != null && _next != null;

    /// <inheritdoc/>
    public override void OnEnable()
    {
        if (PreviousButton == null)
            PreviousButton = FindButton("<");
        if (NextButton == null)
            NextButton = FindButton(">");
        _prev = Bind(PreviousButton, CarChoice.Previous);
        _next = Bind(NextButton, CarChoice.Next);

        if (BuildPanel)
            CreatePanel();
        CarChoice.Changed += Refresh;
        Localization.LocalizationChanged += Rebuild;
        GameMode.Changed += Rebuild;
        Refresh();
    }

    /// <inheritdoc/>
    public override void OnDisable()
    {
        if (_prev != null)
            _prev.Clicked -= CarChoice.Previous;
        if (_next != null)
            _next.Clicked -= CarChoice.Next;
        _prev = null;
        _next = null;
        CarChoice.Changed -= Refresh;
        Localization.LocalizationChanged -= Rebuild;
        GameMode.Changed -= Rebuild;
        _panel?.Dispose();
        _panel = null;
    }

    /// <inheritdoc/>
    public override void OnUpdate()
    {
        if (_panel != null && Mathf.Abs(ScreenScale - _scale) > 0.01f)
            Rebuild();
        PlacePanel();
    }

    // ---------------- 按钮 ----------------

    // 场景里找文字是 text 的按钮 (例如 "<")
    private static UIControl FindButton(string text)
    {
        foreach (var control in Level.GetActors<UIControl>(true))
        {
            if (control.Control is Button button && button.Text.ToString().Trim() == text)
                return control;
        }
        return null;
    }

    private Button Bind(UIControl control, Action onClick)
    {
        if (control == null || !(control.Control is Button button))
            return null;

        // 旧的 < > 按钮上挂着 SceneTransporter，一按就会进比赛：关掉它
        var transporter = control.GetScript<SceneTransporter>();
        if (transporter != null && transporter.Enabled)
        {
            transporter.Enabled = false;
            Debug.LogWarning("CarPicker: 已关闭 " + control.Name + " 上的 SceneTransporter (选车按钮不应该切换场景)。可以在编辑器里把它删掉", this);
        }

        button.Clicked += onClick;
        return button;
    }

    // ---------------- 面板 ----------------

    private void Rebuild()
    {
        _panel?.Dispose();
        _panel = null;
        if (BuildPanel)
            CreatePanel();
        Refresh();
    }

    private void Refresh()
    {
        int index = CarChoice.Index;
        if (_panel != null)
        {
            _name.Text = CarChoice.Name(index);
            _desc.Text = CarChoice.Description(index);
            _count.Text = (index + 1) + " / " + CarChoice.Count;
        }
        if (NameLabel != null && NameLabel.Control is Label label)
            label.Text = CarChoice.Name(index);

        if (ShowcaseCars != null)
        {
            for (int i = 0; i < ShowcaseCars.Length; i++)
            {
                if (ShowcaseCars[i] != null)
                    ShowcaseCars[i].IsActive = i == index;
            }
        }
    }

    private void CreatePanel()
    {
        if (_panel != null)
            return;

        // 有自己的按钮：小面板，只显示文字；没有：面板自己带 < >
        _scale = ScreenScale;
        bool arrows = !HasOwnButtons;
        float width = (arrows ? 340.0f : 260.0f) * _scale;
        float margin = 8.0f * _scale;
        float arrowWidth = 40.0f * _scale;
        float font = FontSize * _scale;
        float line = font * 1.3f;

        _panel = new Panel
        {
            AnchorPreset = AnchorPresets.TopLeft,
            BackgroundColor = new Color(0.03f, 0.06f, 0.16f, 0.8f),
            Parent = RootControl.GameRoot,
        };

        float y = margin;
        AddLabel(Tr.Get("car.choose", "Choose your car"), font * 0.85f, new Rectangle(margin, y, width, line));
        _count = AddLabel(string.Empty, font * 0.75f, new Rectangle(margin, y, width, line));
        _count.HorizontalAlignment = TextAlignment.Far;
        y += line;

        float nameHeight = line * 1.3f;
        if (arrows)
        {
            AddButton("<", CarChoice.Previous, new Rectangle(margin, y, arrowWidth, nameHeight));
            AddButton(">", CarChoice.Next, new Rectangle(margin + width - arrowWidth, y, arrowWidth, nameHeight));
            _name = AddLabel(string.Empty, font * 1.3f, new Rectangle(margin + arrowWidth, y, width - arrowWidth * 2.0f, nameHeight));
        }
        else
        {
            _name = AddLabel(string.Empty, font * 1.3f, new Rectangle(margin, y, width, nameHeight));
        }
        _name.HorizontalAlignment = TextAlignment.Center;
        y += nameHeight;

        // 介绍最多两行
        _desc = AddLabel(string.Empty, font * 0.8f, new Rectangle(margin, y, width, line * 1.7f));
        _desc.HorizontalAlignment = TextAlignment.Center;
        _desc.VerticalAlignment = TextAlignment.Near;
        _desc.Wrapping = TextWrapping.WrapWords;
        y += line * 1.7f;

        _panel.Size = new Float2(width + margin * 2.0f, y + margin * 0.5f);
        PlacePanel();
    }

    // Location 是相对父控件左上角的，所以每帧按屏幕大小 / 按钮位置摆
    private void PlacePanel()
    {
        var parent = _panel?.Parent;
        if (parent == null)
            return;

        Float2 location;
        var offset = Offset * _scale;
        if (Position == Corner.AboveMyButtons && TryGetButtonsRect(parent, out var buttons))
        {
            // 右边和 > 按钮对齐，底边在按钮上面
            location = new Float2(buttons.Right - _panel.Width, buttons.Top - _panel.Height - offset.Y);
        }
        else
        {
            float left = offset.X;
            float right = parent.Width - _panel.Width - offset.X;
            float top = offset.Y;
            float bottom = parent.Height - _panel.Height - offset.Y;
            // 比赛时左下、右下都是驾驶按钮，放到右上角
            switch (InRace ? Corner.TopRight : Position)
            {
            case Corner.BottomCenter: location = new Float2((parent.Width - _panel.Width) * 0.5f, bottom); break;
            case Corner.BottomLeft: location = new Float2(left, bottom); break;
            case Corner.TopLeft: location = new Float2(left, top); break;
            case Corner.TopRight: location = new Float2(right, top); break;
            default: location = new Float2(right, bottom); break;
            }
        }

        // 别跑出屏幕
        location.X = Mathf.Clamp(location.X, 0.0f, Mathf.Max(parent.Width - _panel.Width, 0.0f));
        location.Y = Mathf.Clamp(location.Y, 0.0f, Mathf.Max(parent.Height - _panel.Height, 0.0f));
        _panel.Location = location;
    }

    // 你的 < > 两个按钮合起来占的区域 (换算到面板父控件的坐标)
    private bool TryGetButtonsRect(ContainerControl parent, out Rectangle rect)
    {
        rect = Rectangle.Empty;
        bool any = false;
        foreach (var button in new Control[] { _prev, _next })
        {
            if (button == null || !button.Visible || button.Root == null)
                continue;
            var a = parent.PointFromWindow(button.PointToWindow(Float2.Zero));
            var b = parent.PointFromWindow(button.PointToWindow(button.Size));
            var r = new Rectangle(Float2.Min(a, b), Float2.Abs(b - a));
            rect = any ? Rectangle.Union(rect, r) : r;
            any = true;
        }
        return any;
    }

    private Label AddLabel(string text, float size, Rectangle bounds)
    {
        var label = new Label
        {
            Text = text,
            TextColor = Color.White,
            HorizontalAlignment = TextAlignment.Near,
            Bounds = bounds,
            Parent = _panel,
        };
        label.Font = new FontReference(label.Font.Font, size);
        return label;
    }

    private void AddButton(string text, Action onClick, Rectangle bounds)
    {
        var button = new Button
        {
            Text = text,
            Bounds = bounds,
            Parent = _panel,
        };
        button.Font = new FontReference(button.Font.Font, FontSize * _scale * 1.2f);
        button.Clicked += onClick;
    }
}
