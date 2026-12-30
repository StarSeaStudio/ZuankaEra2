using System;
using System.Collections.Generic;
using FlaxEngine;

namespace Game;

/// <summary>
/// 现在选了哪一辆车 (存档 "selected_car")。
/// 车的列表：有 Content/Settings/Car List 就用它 (可以改名字、顺序、介绍，见 <see cref="CarList"/>)；
/// 没有的话自动找：所有根节点是 WheeledVehicle、带 Drive 脚本的预制体都算玩家车 (按文件路径排序)。
/// 主页的 <see cref="CarPicker"/> 负责选，比赛 / 升级场景的 <see cref="CarSelector"/> 负责用。
/// </summary>
public static class CarChoice
{
    /// <summary>存档里的名字。</summary>
    public const string SaveKey = "selected_car";

    /// <summary>Game Settings → Custom Settings 里登记的名字。</summary>
    public const string SettingsName = "CarList";

    /// <summary>换车的时候触发 (CarSelector / CarPicker 用它马上更新)。</summary>
    public static event Action Changed;

    private static CarEntry[] _autoCars;

    /// <summary>车的列表。不会是 null (一辆车都没有时是空数组)。</summary>
    public static CarEntry[] Cars
    {
        get
        {
            // 1. Game Settings 里登记的 Car List  2. 默认位置的 Car List 文件
            var asset = Engine.GetCustomSettings(SettingsName)
                        ?? Content.Load<JsonAsset>(Globals.ProjectContentFolder + "/Settings/Car List.json");
            var list = asset?.GetInstance<CarList>();
            if (list?.Cars != null && list.Cars.Length > 0)
                return list.Cars;
            // 3. 都没有：自动找
            return AutoFindCars();
        }
    }

    // 自动找玩家车：根节点是 WheeledVehicle、带 Drive 脚本 (枫浅的 CarController 也算) 的预制体
    private static CarEntry[] AutoFindCars()
    {
        if (_autoCars != null)
            return _autoCars;
        var found = new List<CarEntry>();
        foreach (var id in Content.GetAllAssetsByType(typeof(Prefab)))
        {
            var prefab = Content.Load<Prefab>(id);
            var root = prefab?.GetDefaultInstance();
            if (root is WheeledVehicle && root.GetScript<Drive>() != null)
            {
                string name = System.IO.Path.GetFileNameWithoutExtension(prefab.Path);
                found.Add(new CarEntry { Prefab = prefab, Name = new LocalizedString(name) });
            }
        }
        found.Sort((a, b) => string.CompareOrdinal(a.Prefab.Path, b.Prefab.Path));
        _autoCars = found.ToArray();
        if (_autoCars.Length == 0)
            Debug.LogWarning("CarChoice: 一辆玩家车都没找到 (需要根节点是 WheeledVehicle、带 Drive 脚本的预制体)");
        else
            Debug.Log("CarChoice: 没有 Car List，自动找到 " + _autoCars.Length + " 辆车");
        return _autoCars;
    }

    /// <summary>有几辆车可以选。</summary>
    public static int Count => Cars.Length;

    /// <summary>现在选的是第几辆 (0 开始)。</summary>
    public static int Index
    {
        get
        {
            int value = 0;
            SaveGame.LoadValue(SaveKey, ref value);
            return Mathf.Clamp(value, 0, Mathf.Max(Count - 1, 0));
        }
        set
        {
            int count = Count;
            if (count == 0)
                return;
            // 超出范围就绕回来：最后一辆再往后 = 第一辆
            int index = ((value % count) + count) % count;
            if (index == Index)
                return;
            SaveGame.SaveValue(SaveKey, index);
            Changed?.Invoke();
        }
    }

    public static void Next() => Index = Index + 1;

    public static void Previous() => Index = Index - 1;

    private static CarEntry Get(int index)
    {
        var cars = Cars;
        return index >= 0 && index < cars.Length ? cars[index] : null;
    }

    private static string Text(LocalizedString text)
    {
        return text != null ? text.ToString() : string.Empty;
    }

    /// <summary>车的名字 (跟着语言和模式变)。没填名字就用预制体的文件名。</summary>
    public static string Name(int index)
    {
        var car = Get(index);
        if (car == null)
            return string.Empty;
        string name = MechaGirlContent.MechaGirlsVisible ? Text(car.GirlName) : string.Empty;
        if (string.IsNullOrEmpty(name))
            name = Text(car.Name);
        if (string.IsNullOrEmpty(name) && car.Prefab != null)
            name = System.IO.Path.GetFileNameWithoutExtension(car.Prefab.Path);
        return name ?? string.Empty;
    }

    /// <summary>一句话介绍。</summary>
    public static string Description(int index)
    {
        var car = Get(index);
        return car != null ? Text(car.Description) : string.Empty;
    }

    /// <summary>这辆车的预制体 (没填返回 null)。</summary>
    public static Prefab LoadPrefab(int index)
    {
        return Get(index)?.Prefab;
    }

    /// <summary>这个 Actor 是列表里的第几辆车 (看它来自哪个预制体)，不是返回 -1。</summary>
    public static int IndexOf(Actor actor)
    {
        if (actor == null || actor.PrefabID == Guid.Empty)
            return -1;
        var cars = Cars;
        for (int i = 0; i < cars.Length; i++)
        {
            if (cars[i]?.Prefab != null && cars[i].Prefab.ID == actor.PrefabID)
                return i;
        }
        return -1;
    }
}
