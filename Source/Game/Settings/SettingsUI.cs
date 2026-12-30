using System;
using FlaxEngine;
using FlaxEngine.GUI;

namespace Game;

/// <summary>
/// 设置界面：音量 +/-、帧率 +/-、ACGN 模式开关。把场景里的控件拖进对应的格子。
/// ACGN 开关：勾上 = 关闭纯赛车模式 (显示机娘)。把这个勾选框从场景里删掉，玩家就只能玩纯赛车模式。
/// </summary>
public class SettingsUI : Script
{
    [Header("音量")]
    public UIControl VolumeLabel;
    public UIControl VolumePlus;
    public UIControl VolumeMinus;

    [Header("帧率")]
    public UIControl FpsLabel;
    public UIControl FpsPlus;
    public UIControl FpsMinus;

    [Header("ACGN 模式")]
    [Tooltip("控件类型为 CheckBox 的 UIControl。留空 / 删掉 = 不能切换，永远是纯赛车模式")]
    public UIControl AcgnCheckBox;

    private CheckBox _acgn;
    private bool _syncing;

    /// <inheritdoc/>
    public override void OnEnable()
    {
        PlayerSettings.ApplySaved();

        Bind(VolumePlus, OnVolumePlus, true);
        Bind(VolumeMinus, OnVolumeMinus, true);
        Bind(FpsPlus, OnFpsPlus, true);
        Bind(FpsMinus, OnFpsMinus, true);

        _acgn = AcgnCheckBox?.Control as CheckBox;
        if (_acgn != null)
            _acgn.StateChanged += OnAcgnChanged;
        GameMode.Changed += SyncAcgn;
        Localization.LocalizationChanged += Refresh;

        SyncAcgn();
        Refresh();
    }

    /// <inheritdoc/>
    public override void OnDisable()
    {
        Bind(VolumePlus, OnVolumePlus, false);
        Bind(VolumeMinus, OnVolumeMinus, false);
        Bind(FpsPlus, OnFpsPlus, false);
        Bind(FpsMinus, OnFpsMinus, false);

        if (_acgn != null)
            _acgn.StateChanged -= OnAcgnChanged;
        _acgn = null;
        GameMode.Changed -= SyncAcgn;
        Localization.LocalizationChanged -= Refresh;
    }

    private void OnVolumePlus()
    {
        PlayerSettings.Volume += PlayerSettings.VolumeStep;
        Refresh();
    }

    private void OnVolumeMinus()
    {
        PlayerSettings.Volume -= PlayerSettings.VolumeStep;
        Refresh();
    }

    private void OnFpsPlus()
    {
        PlayerSettings.FpsIndex++;
        Refresh();
    }

    private void OnFpsMinus()
    {
        PlayerSettings.FpsIndex--;
        Refresh();
    }

    private void OnAcgnChanged(CheckBox box)
    {
        if (_syncing)
            return;
        GameMode.PureRacing = !box.Checked;
    }

    // 切换模式后，让勾选框跟着变
    private void SyncAcgn()
    {
        SetChecked(!GameMode.PureRacing);
    }

    private void SetChecked(bool value)
    {
        if (_acgn == null || _acgn.Checked == value)
            return;
        _syncing = true;
        _acgn.Checked = value;
        _syncing = false;
    }

    private void Refresh()
    {
        SetText(VolumeLabel, PlayerSettings.Volume.ToString());
        int fps = PlayerSettings.Fps;
        SetText(FpsLabel, fps > 0 ? fps.ToString() : Localization.GetString("settings.fps_unlimited", "Unlimited"));
    }

    private static void SetText(UIControl control, string text)
    {
        if (control?.Control is Label label)
            label.Text = text;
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
