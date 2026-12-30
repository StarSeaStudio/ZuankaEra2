using System.Collections.Generic;
using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>
/// 让场景里自己摆的 UI 适应任何屏幕。不用自己挂，<see cref="ScreenFitPlugin"/> 会给每个 UICanvas 自动加上。
///
/// 编辑器里照常用像素摆就行，运行时按屏幕大小整体放大 / 缩小 (位置、大小、字号一起变，所以字是清楚的)：
///   所有控件都贴着左上角 (Anchor = Top Left) → 当成一个面板：放大到差不多占满屏幕、居中，后面垫一块深蓝底。
///     「返回」按钮 (文字用翻译表的 settings.back) 不算在面板里，固定在屏幕左上角；
///   有控件贴着别的边 (例如主页的按钮贴着下边) → 各自留在原来那一边，只放大。
/// </summary>
public class ScreenFit : Script
{
    // 摆 UI 时编辑器预览窗口大概的大小
    private const float DesignWidth = 900.0f;
    private const float DesignHeight = 520.0f;
    private static readonly Color Back = new Color(0.03f, 0.06f, 0.16f, 0.8f);

    private const string BackText = "settings.back";

    private struct Item
    {
        public Control Control;
        public Margin Offsets;
        public float Font;
        public float Extra; // 勾选框的格子大小 / 按钮的边框
        public bool Top;    // 直接放在画布上的 (居中时要平移)
    }

    /// <summary>按屏幕大小算的放大倍数。代码生成的小面板也用它。</summary>
    public static float Scale
    {
        get
        {
            var s = RootControl.GameRoot.Size;
            return Mathf.Clamp(Mathf.Min(s.X / DesignWidth, s.Y / DesignHeight), 0.3f, 8.0f);
        }
    }

    private readonly List<Item> _items = new List<Item>();
    private Control _backButton;
    private Rectangle _bounds;
    private bool _centered;
    private ContainerControl _back;
    private Float2 _size;

    /// <inheritdoc/>
    public override void OnStart()
    {
        bool any = false;
        _centered = true;
        foreach (var child in Actor.Children)
        {
            if (child is not UIControl ui || ui.Control == null || !ui.IsActive)
                continue;
            // 空的 CanvasScaler 什么也没有，不用管
            if (ui.Control is CanvasScaler scaler && scaler.ChildrenCount == 0)
                continue;
            Collect(ui, true);
            if (_backButton == null && ui.Control is Button button && button.Text?.Id == BackText)
            {
                _backButton = button;
                continue;
            }
            _centered &= ui.Control.AnchorMin == Float2.Zero && ui.Control.AnchorMax == Float2.Zero;
            _bounds = any ? Rectangle.Union(_bounds, ui.Control.Bounds) : ui.Control.Bounds;
            any = true;
        }
        if (!any)
        {
            Enabled = false;
            return;
        }
        if (_centered)
        {
            _back = new ContainerControl { BackgroundColor = Back, AutoFocus = false, Parent = _items[0].Control.Parent };
            _back.IndexInParent = 0;
            // 勾选框默认是深灰色的边，在深蓝底上看不见
            foreach (var item in _items)
            {
                if (item.Control is CheckBox box)
                    box.BorderColor = Color.White;
            }
        }
        OnUpdate();
    }

    /// <inheritdoc/>
    public override void OnUpdate()
    {
        var size = RootControl.GameRoot.Size;
        if (size == _size || size.X < 1.0f || size.Y < 1.0f)
            return;
        _size = size;

        float scale = Scale;
        var move = Float2.Zero;
        if (_centered)
        {
            float pad = size.Y * 0.03f;
            var area = new Rectangle(pad * 2.0f, pad * 2.0f, size.X - pad * 4.0f, size.Y - pad * 4.0f);
            if (_backButton != null)
            {
                // 给「返回」让位：两边各空一条，或者上面空一条，哪种放得更大用哪种
                var o = _items.Find(i => i.Control == _backButton).Offsets;
                float side = (o.Left + o.Right) * scale + pad * 2.0f;
                float top = (o.Top + o.Bottom) * scale + pad * 2.0f;
                var beside = new Rectangle(side, area.Y, size.X - side * 2.0f, area.Height);
                var below = new Rectangle(area.X, top, area.Width, area.Bottom - top);
                area = Fit(beside) >= Fit(below) ? beside : below;
            }
            scale = Fit(area);
            move = area.Center - _bounds.Center * scale;
            _back.Bounds = new Rectangle(_bounds.Location * scale + move - pad, _bounds.Size * scale + pad * 2.0f);
        }
        foreach (var item in _items)
        {
            if (item.Control == _backButton)
                Apply(item, Scale, Float2.Zero);
            else
                Apply(item, scale, item.Top ? move : Float2.Zero);
        }
    }

    private float Fit(Rectangle area) => Mathf.Max(Mathf.Min(area.Width / _bounds.Width, area.Height / _bounds.Height), 0.05f);

    /// <inheritdoc/>
    public override void OnDestroy()
    {
        _back?.Dispose();
        _back = null;
    }

    private void Collect(UIControl ui, bool top)
    {
        var control = ui.Control;
        _items.Add(new Item
        {
            Control = control,
            Offsets = control.Offsets,
            Font = GetFont(control)?.Size ?? 0.0f,
            Extra = control is CheckBox box ? box.BoxSize : control is Button button ? button.BorderThickness : 0.0f,
            Top = top,
        });
        foreach (var child in ui.Children)
        {
            if (child is UIControl childUI && childUI.Control != null)
                Collect(childUI, false);
        }
    }

    private static void Apply(Item item, float scale, Float2 move)
    {
        var control = item.Control;
        if (item.Font > 0.0f)
            SetFont(control, new FontReference(GetFont(control).Font, item.Font * scale));
        if (control is CheckBox box)
            box.BoxSize = item.Extra * scale;
        else if (control is Button button)
            button.BorderThickness = Mathf.Max(item.Extra * scale, 1.0f);

        // Offsets：单点锚定时 = 位置 + 大小，拉伸锚定时 = 四边的距离。两种都是整体乘倍数
        var o = item.Offsets;
        control.Offsets = new Margin(o.Left * scale + move.X, o.Right * scale, o.Top * scale + move.Y, o.Bottom * scale);
    }

    private static FontReference GetFont(Control control) => control switch
    {
        Label label => label.Font, // Button 也是 Label
        Dropdown dropdown => dropdown.Font,
        TextBox text => text.Font,
        _ => null,
    };

    private static void SetFont(Control control, FontReference font)
    {
        switch (control)
        {
        case Label label: label.Font = font; break;
        case Dropdown dropdown: dropdown.Font = font; break;
        case TextBox text: text.Font = font; break;
        }
    }
}

/// <summary>每次加载场景后，给里面的 UICanvas 挂上 <see cref="ScreenFit"/>。</summary>
public class ScreenFitPlugin : GamePlugin
{
    /// <inheritdoc/>
    public override void Initialize()
    {
        base.Initialize();
        Level.SceneLoaded += OnSceneLoaded;
    }

    /// <inheritdoc/>
    public override void Deinitialize()
    {
        Level.SceneLoaded -= OnSceneLoaded;
        base.Deinitialize();
    }

    private static void OnSceneLoaded(Scene scene, System.Guid id)
    {
        if (!Engine.IsPlayMode)
            return;
        // 车库和比赛场景的界面是代码生成的，自己会适应屏幕
        if (Level.FindScript<GaragePage>() != null || Level.FindScript<CarSelector>() != null)
            return;
        foreach (var canvas in Level.GetActors<UICanvas>(true))
        {
            if (canvas.Scene == scene && canvas.GetScript<ScreenFit>() == null)
                canvas.AddScript<ScreenFit>();
        }
    }
}
