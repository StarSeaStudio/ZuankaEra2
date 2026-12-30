using System.Globalization;
using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>
/// 语言下拉框。挂在一个控件是 Dropdown 的 UIControl 上。
/// 可以在编辑器里自己填 Items (顺序要和下面的 Names / Codes 对上)，不填就自动填。
/// 选择后切换 Flax 的 Localization 语言，并保存到存档。
/// </summary>
public class LanguageDropdown : Script
{
    // 显示名 和 对应的语言代码 (要和 Localization Settings 里字符串表的语言一致)
    // 顺序必须和编辑器里 Dropdown 的 Items 一致！发布后不要再改顺序 (存档存的是序号)
    private static readonly string[] Names = { "English", "Español", "中文", "Français", "日本語", "Русский", "Bahasa Indonesia" };
    private static readonly string[] Codes = { "en", "es", "zh-CN", "fr", "ja", "ru", "id" };

    // 没有存档时：电脑是中文 → 中文，西班牙语 → Español，其他 → English
    // 默认语言 = English (和 Localization Settings 的 DefaultFallbackLanguage 一样，翻译缺了也是补英文)
    private const int DefaultIndex = 0;
    private const int ChineseIndex = 2;
    private const int SpanishIndex = 1;

    private const string SaveKey = "language";

    private Dropdown _dropdown;

    /// <summary>启动时应用存档里的语言。可以在别的脚本里调用 (例如主菜单的 OnStart)。</summary>
    public static void ApplySaved()
    {
        Apply(LoadIndex());
    }

    /// <inheritdoc/>
    public override void OnEnable()
    {
        _dropdown = (Actor as UIControl)?.Control as Dropdown;
        if (_dropdown == null)
        {
            Debug.LogError("LanguageDropdown 必须挂在控件类型为 Dropdown 的 UIControl 上。", this);
            return;
        }

        // 编辑器里已经填了 Items 就用你的；没填才自动填
        if (_dropdown.Items == null || _dropdown.Items.Count == 0)
            _dropdown.AddItems(Names);
        int index = LoadIndex();
        _dropdown.SelectedIndex = index;
        Apply(index); // 进入场景时就用存档里的语言
        _dropdown.SelectedIndexChanged += OnChanged;
    }

    /// <inheritdoc/>
    public override void OnDisable()
    {
        if (_dropdown != null)
        {
            _dropdown.SelectedIndexChanged -= OnChanged;
            _dropdown = null;
        }
    }

    private void OnChanged(Dropdown dropdown)
    {
        SetLanguage(dropdown.SelectedIndex);
    }

    /// <summary>切换语言并保存。index 对应 <see cref="GameLanguage"/>。</summary>
    public static void SetLanguage(int index)
    {
        if (index < 0 || index >= Codes.Length)
            return;
        Apply(index);
        SaveGame.SaveValue(SaveKey, index);
    }

    private static int LoadIndex()
    {
        int index = SystemLanguageIndex();
        SaveGame.LoadValue(SaveKey, ref index);
        return index >= 0 && index < Codes.Length ? index : DefaultIndex;
    }

    // 第一次玩 (存档里还没有语言)：跟电脑系统的语言走。只认有翻译的语言，其他都用英文
    private static int SystemLanguageIndex()
    {
        string name = CultureInfo.InstalledUICulture.Name;
        if (name.StartsWith("zh"))
            return ChineseIndex;
        if (name.StartsWith("es"))
            return SpanishIndex;
        return DefaultIndex;
    }

    private static void Apply(int index)
    {
        Localization.SetCurrentLanguageCulture(new CultureInfo(Codes[index]));
    }
}
