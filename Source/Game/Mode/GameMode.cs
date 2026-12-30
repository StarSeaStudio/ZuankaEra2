using System;

namespace Game;

/// <summary>
/// 纯赛车模式开关。默认开启：所有机娘内容都隐藏，只显示机体。
/// 在设置界面点勾选框就能切换 (SettingsUI)。把那个勾选框删掉，玩家就永远只能看到纯赛车模式。
/// 存在存档里 (SaveGame)，存的是编码后的数字，不是明文 true/false。
/// </summary>
public static class GameMode
{
    private const string SaveKey = "zk_sync";
    // 存档里 = 这个数字才算关闭纯赛车模式；其他任何数字 (包括没存过) = 纯赛车模式
    private const int CodePureOff = 0x51C7B04F;

    private static bool _loaded;
    private static bool _pureRacing = true;

    /// <summary>纯赛车模式改变时触发。界面可以监听它来切换机体 / 机娘显示。</summary>
    public static event Action Changed;

    /// <summary>纯赛车模式。true = 只显示机体 (默认)。</summary>
    public static bool PureRacing
    {
        get
        {
            Load();
            return _pureRacing;
        }
        set
        {
            Load();
            if (_pureRacing == value)
                return;
            _pureRacing = value;
            SaveGame.SaveValue(SaveKey, _pureRacing ? 0 : CodePureOff);
            Changed?.Invoke();
        }
    }

    /// <summary>重新从存档读取 (例如手动删除存档之后)。</summary>
    public static void Reload()
    {
        _loaded = false;
        Load();
        Changed?.Invoke();
    }

    private static void Load()
    {
        if (_loaded)
            return;
        _loaded = true;
        int code = 0;
        SaveGame.LoadValue(SaveKey, ref code);
        _pureRacing = code != CodePureOff;
    }
}
