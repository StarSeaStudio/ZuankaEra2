#pragma once

#include "Engine/Scripting/Script.h"
#include "Engine/Content/AssetReference.h"
#include "Engine/Audio/AudioClip.h"
#include "Engine/Core/Collections/Array.h"

class AudioSource;

// 播放音乐 / 声音。挂在任意 Actor 上，把音频拖进 Clips 就行。
// 一首 = 单曲 (勾 Loop 就循环)；好几首 = 歌单，一首播完自动下一首。
// 总音量由设置里的音量控制，这里的 Volume 只是这个播放器自己的大小。
API_CLASS() class GAME_API AudioPlayer : public Script
{
API_AUTO_SERIALIZATION();
DECLARE_SCRIPTING_TYPE(AudioPlayer);

public:
    // 要播放的音频 (按顺序)。把 Content 里的音频拖进来
    API_FIELD(Attributes="EditorOrder(0), EditorDisplay(\"声音\")")
    Array<AssetReference<AudioClip>> Clips;

    // 音量 (0~1)
    API_FIELD(Attributes="EditorOrder(1), EditorDisplay(\"声音\"), Limit(0, 1, 0.01f)")
    float Volume = 1.0f;

    // 脚本一开启 (场景一加载) 就开始播
    API_FIELD(Attributes="EditorOrder(2), EditorDisplay(\"声音\")")
    bool PlayOnEnable = true;

    // 播完从头再来 (一首 = 单曲循环，好几首 = 歌单循环)
    API_FIELD(Attributes="EditorOrder(3), EditorDisplay(\"声音\")")
    bool Loop = true;

    // 随机顺序 (好几首时才有用)
    API_FIELD(Attributes="EditorOrder(4), EditorDisplay(\"声音\")")
    bool Shuffle = false;

    // 开始播的时候用几秒慢慢变大声 (0 = 直接最大声)
    API_FIELD(Attributes="EditorOrder(5), EditorDisplay(\"声音\"), Limit(0, 10, 0.1f)")
    float FadeInSeconds = 1.0f;

    // 3D 声音：从这个 Actor 的位置发出，离远了变小 (例如路边的音箱)。
    // 背景音乐千万别勾！不勾 = 在哪都一样大。只有单声道、导入时勾了 Is 3D 的音频才会有 3D 效果
    API_FIELD(Attributes="EditorOrder(6), EditorDisplay(\"声音\")")
    bool Is3D = false;

    // 播放 (暂停了就从暂停的地方继续)
    API_FUNCTION() void Play();

    // 暂停
    API_FUNCTION() void Pause();

    // 停止 (下次 Play 从这首的开头播)
    API_FUNCTION() void Stop();

    // 下一首
    API_FUNCTION() void Next();

    // 播第几首 (0 开始)
    API_FUNCTION() void PlayTrack(int32 index);

    // 正在播放吗
    API_PROPERTY() bool GetIsPlaying() const { return _playing; }

    // 现在是第几首 (0 开始)
    API_PROPERTY() int32 GetTrackIndex() const { return _track; }

    // [Script]
    void OnStart() override;
    void OnEnable() override;
    void OnDisable() override;
    void OnUpdate() override;

private:
    void EnsureSource();
    void StartTrack(int32 index);
    int32 NextIndex() const;
    bool HasClip(int32 index) const;

    AudioSource* _source = nullptr;
    int32 _track = 0;
    bool _playing = false;
    bool _paused = false;
    float _fade = 1.0f;
    bool _started = false;
    bool _heard = false;      // 这首真的开始出声了
    float _waitTime = 0.0f;   // 按了播放以后等了多久还没出声
    bool _warned = false;
};
