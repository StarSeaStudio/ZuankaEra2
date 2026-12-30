using FlaxEngine;

namespace Game;

/// <summary>
/// 玩家设置：音量 + 帧率。保存在存档 (SaveGame) 里，启动游戏和打开设置界面时应用。
/// </summary>
public static class PlayerSettings
{
    private const string VolumeKey = "volume";
    private const string FpsKey = "fps";

    public const int VolumeStep = 10;
    public const int DefaultVolume = 100;

    /// <summary>可选的帧率。0 = 不限制。</summary>
    public static readonly int[] FpsOptions = { 30, 60, 120, 144, 0 };
    public const int DefaultFpsIndex = 1; // 60

    private static bool _loaded;
    private static int _volume = DefaultVolume;
    private static int _fpsIndex = DefaultFpsIndex;

    /// <summary>音量 0~100。</summary>
    public static int Volume
    {
        get
        {
            Load();
            return _volume;
        }
        set
        {
            Load();
            _volume = Mathf.Clamp(value, 0, 100);
            ApplyVolume();
            SaveGame.SaveValue(VolumeKey, _volume);
        }
    }

    /// <summary>当前帧率选项的序号 (对应 <see cref="FpsOptions"/>)。</summary>
    public static int FpsIndex
    {
        get
        {
            Load();
            return _fpsIndex;
        }
        set
        {
            Load();
            _fpsIndex = Mathf.Clamp(value, 0, FpsOptions.Length - 1);
            ApplyFps();
            SaveGame.SaveValue(FpsKey, _fpsIndex);
        }
    }

    /// <summary>当前帧率上限。0 = 不限制。</summary>
    public static int Fps => FpsOptions[FpsIndex];

    /// <summary>从存档读取并应用全部设置 (包括语言)。</summary>
    public static void ApplySaved()
    {
        _loaded = false;
        Load();
        ApplyVolume();
        ApplyFps();
        LanguageDropdown.ApplySaved();
    }

    /// <summary>只读取并应用存档里的音量 (编辑器里每次按 Play 用)。</summary>
    public static void ApplySavedVolume()
    {
        _loaded = false;
        Load();
        ApplyVolume();
    }

    private static void Load()
    {
        if (_loaded)
            return;
        _loaded = true;

        int volume = DefaultVolume;
        SaveGame.LoadValue(VolumeKey, ref volume);
        _volume = Mathf.Clamp(volume, 0, 100);

        int fps = DefaultFpsIndex;
        SaveGame.LoadValue(FpsKey, ref fps);
        _fpsIndex = fps >= 0 && fps < FpsOptions.Length ? fps : DefaultFpsIndex;
    }

    private static void ApplyVolume()
    {
        Audio.MasterVolume = _volume / 100.0f;
    }

    private static void ApplyFps()
    {
        float fps = FpsOptions[_fpsIndex];
        Time.DrawFPS = fps;
        Time.UpdateFPS = fps;
    }
}

/// <summary>
/// 打包后的游戏启动时应用存档里的设置。
/// 编辑器里：帧率只在进入设置界面时应用 (免得改到编辑器自己的)；
/// 语言和音量在 Play 模式每次加载场景时应用，所以从任何场景开始 Play 都是存档里的设置。
/// 退出 Play 时把编辑器的音量还原成 100%。
/// </summary>
public class PlayerSettingsPlugin : GamePlugin
{
    /// <inheritdoc/>
    public override void Initialize()
    {
        base.Initialize();
        if (!Engine.IsEditor)
            PlayerSettings.ApplySaved();
        Level.SceneLoading += OnSceneLoading;
    }

    /// <inheritdoc/>
    public override void Deinitialize()
    {
        Level.SceneLoading -= OnSceneLoading;
        // 编辑器：退出 Play 后别让编辑器一直静音
        if (Engine.IsEditor)
            Audio.MasterVolume = 1.0f;
        base.Deinitialize();
    }

    private static void OnSceneLoading(Scene scene, System.Guid id)
    {
        if (Engine.IsPlayMode)
        {
            LanguageDropdown.ApplySaved();
            PlayerSettings.ApplySavedVolume();
        }
    }
}
