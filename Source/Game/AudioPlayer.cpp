#include "AudioPlayer.h"
#include "Engine/Audio/AudioSource.h"
#include "Engine/Audio/Audio.h"
#include "Engine/Core/Log.h"
#include "Engine/Core/Math/Math.h"
#include "Engine/Core/Random.h"
#include "Engine/Engine/Time.h"
#include "Engine/Level/Actor.h"

AudioPlayer::AudioPlayer(const SpawnParams& params)
    : Script(params)
{
    // Enable ticking OnUpdate function
    _tickUpdate = true;
}

// 场景加载完以后才开始播 (在加载途中按播放，音源还没准备好，会没声音)
void AudioPlayer::OnStart()
{
    _started = true;
    _track = Shuffle && Clips.Count() > 1 ? NextIndex() : 0;
    if (PlayOnEnable)
        StartTrack(_track);
}

void AudioPlayer::OnEnable()
{
    // 关掉再打开这个脚本：重新播
    if (_started && PlayOnEnable)
        StartTrack(_track);
}

void AudioPlayer::OnDisable()
{
    _playing = false;
    _paused = false;
    if (_source)
    {
        _source->Stop();
        _source->DeleteObject();
        _source = nullptr;
    }
}

void AudioPlayer::OnUpdate()
{
    if (!_source || !_playing)
        return;

    // 慢慢变大声
    if (_fade < 1.0f)
        _fade = FadeInSeconds > 0.0f ? Math::Min(_fade + Time::GetUnscaledDeltaTime() / FadeInSeconds, 1.0f) : 1.0f;
    _source->SetVolume(Math::Saturate(Volume) * _fade);

    if (!_heard && _source->IsActuallyPlaying())
    {
        _heard = true;
        LOG(Info, "AudioPlayer: 开始出声了 (这首的音量 {0}，设置里的总音量 {1}，实际总音量 {2})", _source->GetVolume(), Audio::GetMasterVolume(), Audio::GetVolume());
    }

    // 等了 3 秒还没出声：在 Output Log 里说一声
    if (!_heard && !_warned)
    {
        _waitTime += Time::GetUnscaledDeltaTime();
        if (_waitTime > 3.0f)
        {
            _warned = true;
            LOG(Warning, "AudioPlayer: 按了播放 3 秒了还没有声音 (状态 {0}，音频 {1})", (int32)_source->GetState(), _source->Clip ? _source->Clip->GetPath() : StringView(TEXT("空")));
        }
    }

    // 这首播完了 (单曲循环的不会停，所以不会走到这里)。还没真的出过声的不算 (可能还在加载)
    if (_heard && _source->GetState() == AudioSource::States::Stopped)
    {
        const int32 next = NextIndex();
        // 不循环的歌单：最后一首播完就停
        if (!Loop && !Shuffle && next <= _track)
        {
            _playing = false;
            return;
        }
        if (!Loop && Shuffle)
        {
            _playing = false;
            return;
        }
        StartTrack(next);
    }
}

void AudioPlayer::Play()
{
    if (_paused && _source)
    {
        _paused = false;
        _playing = true;
        _source->Play();
        return;
    }
    StartTrack(_track);
}

void AudioPlayer::Pause()
{
    if (!_source || !_playing)
        return;
    _source->Pause();
    _playing = false;
    _paused = true;
}

void AudioPlayer::Stop()
{
    if (_source)
        _source->Stop();
    _playing = false;
    _paused = false;
}

void AudioPlayer::Next()
{
    StartTrack(NextIndex());
}

void AudioPlayer::PlayTrack(int32 index)
{
    StartTrack(index);
}

bool AudioPlayer::HasClip(int32 index) const
{
    return index >= 0 && index < Clips.Count() && Clips[index].Get() != nullptr;
}

int32 AudioPlayer::NextIndex() const
{
    const int32 count = Clips.Count();
    if (count <= 1)
        return 0;
    if (Shuffle)
    {
        // 随机，但不会连续两次同一首
        int32 index = Math::Min((int32)Random::RandRange(0.0f, (float)(count - 1)), count - 2);
        return index >= _track ? index + 1 : index;
    }
    return (_track + 1) % count;
}

void AudioPlayer::EnsureSource()
{
    if (_source || !GetActor())
        return;
    _source = New<AudioSource>();
    _source->SetName(StringView(TEXT("AudioPlayer Source")));
    _source->SetParent(GetActor(), false);
}

void AudioPlayer::StartTrack(int32 index)
{
    const int32 count = Clips.Count();
    if (count <= 0)
    {
        LOG(Warning, "AudioPlayer: Clips 是空的，请把音频拖进来");
        return;
    }

    // 跳过空的格子
    index = Math::Clamp(index, 0, count - 1);
    int32 tries = 0;
    while (!HasClip(index) && tries < count)
    {
        index = (index + 1) % count;
        tries++;
    }
    if (!HasClip(index))
    {
        LOG(Warning, "AudioPlayer: Clips 里没有能播的音频");
        return;
    }

    EnsureSource();
    if (!_source)
        return;

    _track = index;
    _source->Stop();
    _source->Clip = Clips[index];
    // 只有一首又要循环：让音源自己循环，不会有空隙
    _source->SetIsLooping(Loop && count == 1);
    _source->SetAllowSpatialization(Is3D);
    _fade = FadeInSeconds > 0.0f ? 0.0f : 1.0f;
    _source->SetVolume(Math::Saturate(Volume) * _fade);
    _source->Play();
    _playing = true;
    _paused = false;
    _heard = false;
    _waitTime = 0.0f;
    LOG(Info, "AudioPlayer: 播放 {0}", Clips[index]->GetPath());
}
