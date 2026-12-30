using System;
using System.IO;
using FlaxEngine;

namespace Game;

/// <summary>
/// 玩家名字。存档 (SaveGame) 只能存数字，所以名字单独存在存档旁边的 player_name.txt 里。
/// </summary>
public static class PlayerProfile
{
    public const int MaxNameLength = 12;

    private static string _name;

    /// <summary>默认名字 (玩家什么都不填时用)。</summary>
    public static string DefaultName => Tr.Get("story.default_name", "Driver");

    /// <summary>玩家名字。没起过名字就是默认名字。</summary>
    public static string Name
    {
        get
        {
            if (_name == null)
            {
                try
                {
                    var path = FilePath;
                    _name = File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;
                }
                catch (Exception e)
                {
                    Debug.LogWarning("PlayerProfile: can't read name: " + e.Message);
                    _name = string.Empty;
                }
            }
            return _name.Length > 0 ? _name : DefaultName;
        }
        set
        {
            _name = Clean(value);
            try
            {
                File.WriteAllText(FilePath, _name);
            }
            catch (Exception e)
            {
                Debug.LogWarning("PlayerProfile: can't save name: " + e.Message);
            }
        }
    }

    /// <summary>去掉首尾空格，最多 12 个字 (中文一个字算一个)。</summary>
    public static string Clean(string name)
    {
        name = (name ?? string.Empty).Trim();
        var info = new System.Globalization.StringInfo(name);
        if (info.LengthInTextElements > MaxNameLength)
            name = info.SubstringByTextElements(0, MaxNameLength);
        return name;
    }

    private static string FilePath => Path.Combine(Path.GetDirectoryName(SaveGame.GetSavePath()) ?? Globals.ProductLocalFolder, "player_name.txt");
}
