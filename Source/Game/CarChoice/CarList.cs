using FlaxEngine;

namespace Game;

/// <summary>
/// 一辆可以选的车 (在 Content/Settings/Car List 里编辑)。
/// </summary>
public class CarEntry
{
    [Tooltip("车的预制体 (Content/PREFAB 里的)")]
    public Prefab Prefab;

    [Tooltip("名字。可以直接写字，也可以选翻译表里的 key (例如 car.default)")]
    public LocalizedString Name;

    [Tooltip("关闭纯净赛车模式后显示的机娘名字。留空 = 用上面的名字")]
    public LocalizedString GirlName;

    [Tooltip("一句话介绍")]
    public LocalizedString Description;
}

/// <summary>
/// 玩家能选的所有车。这是一个设置文件 (Content/Settings/Car List)，
/// 在 Game Settings → Custom Settings 里用名字 "CarList" 登记。
/// 加新车：打开 Car List，Cars 里点 + ，拖预制体，填名字。只往最后面加 (存档存的是序号)。
/// </summary>
public class CarList
{
    [Tooltip("第一辆 = 新玩家第一次进游戏时的车")]
    public CarEntry[] Cars;
}
