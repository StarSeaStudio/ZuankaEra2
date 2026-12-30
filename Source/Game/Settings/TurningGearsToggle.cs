using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>
/// 调整界面的「开启转向档位系统」勾选框。挂在 CheckBox 上 (或者把 CheckBox 拖进 <see cref="CheckBox"/>)。
/// 保存在存档 "turning_gears"，下一场比赛开始时生效。
/// 开启后比赛中按 1 / 2 / 3 换档：1 档 33%、2 档 66%、3 档 100% 转向。
/// </summary>
public class TurningGearsToggle : Script
{
    /// <summary>存档里的名字 (和 C++ Drive::TurningGearsSaveKey 一样)。</summary>
    public const string SaveKey = "turning_gears";

    [Tooltip("勾选框。留空 = 用这个脚本所在的 UIControl")]
    public UIControl CheckBox;

    private CheckBox _box;

    /// <summary>转向档位系统开了没有。</summary>
    public static bool Enabled
    {
        get
        {
            int value = 0;
            SaveGame.LoadValue(SaveKey, ref value);
            return value != 0;
        }
        set => SaveGame.SaveValue(SaveKey, value ? 1 : 0);
    }

    /// <inheritdoc/>
    public override void OnEnable()
    {
        var control = CheckBox != null ? CheckBox : Actor as UIControl;
        _box = control?.Control as CheckBox;
        if (_box == null)
        {
            Debug.LogWarning("TurningGearsToggle: 没找到 CheckBox");
            return;
        }
        _box.Checked = Enabled;
        _box.StateChanged += OnStateChanged;
    }

    /// <inheritdoc/>
    public override void OnDisable()
    {
        if (_box != null)
            _box.StateChanged -= OnStateChanged;
        _box = null;
    }

    private void OnStateChanged(CheckBox box)
    {
        Enabled = box.Checked;
    }
}
