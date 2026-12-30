using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>游戏支持的语言 (顺序要和 LanguageDropdown 里的 Codes 一致)。</summary>
public enum GameLanguage
{
    English = 0,
    Spanish = 1,
    SimplifiedChinese = 2,
    French = 3,
    Japanese = 4,
    Russian = 5,
    Indonesian = 6,
}

/// <summary>
/// 语言按钮。挂在控件是 Button 的 UIControl 上，在属性面板里选好 Language，点击就切换到那个语言。
/// 可以把几个这样的按钮放进一个 DropPanel 里当作语言菜单。
/// </summary>
public class LanguageButton : Script
{
    [Tooltip("点击这个按钮切换到的语言")]
    public GameLanguage Language = GameLanguage.SimplifiedChinese;

    [Tooltip("点击后自动收起所在的 DropPanel")]
    public bool CloseParentPanel = true;

    private Button _button;

    /// <inheritdoc/>
    public override void OnEnable()
    {
        _button = (Actor as UIControl)?.Control as Button;
        if (_button == null)
        {
            Debug.LogError("LanguageButton 必须挂在控件类型为 Button 的 UIControl 上。", this);
            return;
        }
        _button.Clicked += OnClicked;
    }

    /// <inheritdoc/>
    public override void OnDisable()
    {
        if (_button != null)
        {
            _button.Clicked -= OnClicked;
            _button = null;
        }
    }

    private void OnClicked()
    {
        LanguageDropdown.SetLanguage((int)Language);
        if (CloseParentPanel && _button?.Parent is DropPanel panel)
            panel.Close();
    }
}
