#include "PhoneFontPlugin.h"
#include "Engine/Core/Log.h"
#include "Engine/Render2D/FontManager.h"

PhoneFontPlugin::PhoneFontPlugin(const SpawnParams& params)
    : GamePlugin(params)
{
}

void PhoneFontPlugin::Initialize()
{
    GamePlugin::Initialize();
#if PLATFORM_ANDROID
    // 要在画第一个字之前改：已经生成的字不会跟着变
    LOG(Info, "PhoneFontPlugin: 字体倍数 {0} -> 1", FontManager::FontScale);
    FontManager::FontScale = 1.0f;
#endif
}
