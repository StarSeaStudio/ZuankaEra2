#pragma once

#include "Engine/Scripting/Plugins/GamePlugin.h"

/// <summary>
/// 安卓上把字体的放大倍数改回 1。不用自己挂，启动游戏时自动运行。
///
/// 引擎按 "屏幕 DPI / 96" 放大每个字，再缩小画出来。手机的 DPI 很高 (iQOO 11S 报 771，就是 8 倍)，
/// 一个标题字会变成 900x900 像素，塞不进字体贴图，又卡又费内存。
/// 我们的界面在手机上本来就按真实像素摆，所以 1 倍正好清楚。
/// </summary>
API_CLASS() class GAME_API PhoneFontPlugin : public GamePlugin
{
    DECLARE_SCRIPTING_TYPE(PhoneFontPlugin);

public:
    // [GamePlugin]
    void Initialize() override;
};
