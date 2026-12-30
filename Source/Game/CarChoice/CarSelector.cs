using System;
using FlaxEngine;

namespace Game;

/// <summary>
/// 让场景用玩家在主页选的车 (<see cref="CarChoice"/>)。挂在场景里任意一个 Actor 上就行。
///
/// 比赛场景：玩家车不摆在场景里，开局时从预制体生成在出生点 (<see cref="SpawnPoint"/>，
///           留空 = 找名字叫 "PlayerSpawn" 的 Actor)，并且自动贴到地面上。
///           出生点用一个空 Actor 就行，它的朝向 = 车头朝向 (蓝色 Z 轴)。
/// 升级场景 (场景里有 <see cref="Upgrade"/>)：只把车读出来交给 Upgrade，不放进场景，看不见也不会跑。
///
/// 为什么不再摆好几辆车、开局再挑：Flax 1.12 的车辆物理处理「关着的车」有 bug，
/// 关着的车被删掉之后，引擎的车辆列表里可能还留着它，下一次物理更新就会崩溃
/// (编辑器报 Assertion failed: PhysicsBackendPhysX.cpp Line 767, Expression: drive)。
/// 所以：场景里不要摆关着的车，玩家车只从预制体生成。
///
/// 选车界面 (<see cref="CarPicker"/>) 也放在同一个场景的话，换车会马上生效。
/// </summary>
public class CarSelector : Script
{
    [Tooltip("升级场景用。留空 = 自动找场景里的 Upgrade；找不到 = 这是比赛场景")]
    public Upgrade Upgrade;

    [Tooltip("比赛场景：玩家车生成在这里 (位置 + 车头朝向)。留空 = 找名字叫 PlayerSpawn 的 Actor")]
    public Actor SpawnPoint;

    [Tooltip("生成后车轮离地面的高度 (cm)。太小可能卡进地面被弹飞，太大会摔一下")]
    [Limit(0, 100)]
    public float SpawnGap = 5.0f;

    /// <summary>
    /// 比赛场景里生成了玩家车 (换车也会触发)。
    /// RaceManager 用它重新收集车：它的 OnStart 可能比这里早，那时还没有玩家车。
    /// </summary>
    public static event Action<Actor> PlayerCarSpawned;

    /// <summary>升级场景 = 只把车交给 Upgrade，不让车跑。</summary>
    public bool IsGarage => Upgrade != null;

    /// <summary>现在用的车 (比赛场景 = 场景里的玩家车；升级场景 = 不在场景里的那份数据)。</summary>
    public Actor Car => _car;

    private Actor _car;
    private bool _carInScene;

    /// <inheritdoc/>
    public override void OnStart()
    {
        if (Upgrade == null)
            Upgrade = Actor.GetScript<Upgrade>() ?? Level.FindScript<Upgrade>();
        if (!IsGarage)
            RemovePlacedPlayerCars();
        Apply();
        if (!IsGarage && Level.FindScript<RaceHud>() == null)
            Actor.AddScript<RaceHud>();

#if FLAX_EDITOR
        // 编辑器里比赛时自动挂上调参面板 (F3 显示 / 隐藏)，查车的问题用。打包的游戏里没有
        if (!IsGarage && Level.FindScript<Telemetry>() == null)
            Actor.AddScript<Telemetry>();
#endif
    }

    /// <inheritdoc/>
    public override void OnEnable()
    {
        CarChoice.Changed += Apply;
    }

    /// <inheritdoc/>
    public override void OnDisable()
    {
        CarChoice.Changed -= Apply;
    }

    /// <inheritdoc/>
    public override void OnDestroy()
    {
        // 升级场景的车不在场景里，切场景时不会被自动删掉，要自己删
        if (_car != null && !_carInScene)
            Destroy(_car);
        _car = null;
    }

    /// <summary>按存档里选的车更新场景。</summary>
    public void Apply()
    {
        if (CarChoice.Count == 0)
            return; // 车的列表没设置好 (CarChoice 会在 Output Log 里说明)
        int index = CarChoice.Index;
        var prefab = CarChoice.LoadPrefab(index);
        if (prefab == null)
        {
            Debug.LogWarning("CarSelector: 找不到 " + CarChoice.Name(index) + " 的预制体", this);
            return;
        }

        // 换车：先删掉上一辆
        if (_car != null)
        {
            if (_carInScene)
                RemoveCar(_car);
            else
                Destroy(_car);
            _car = null;
        }

        if (IsGarage)
            ApplyGarage(prefab);
        else
            ApplyRace(prefab, index);
    }

    // 升级场景：只读出预制体的内容，不放进场景 (parent = null)。
    // 车不进场景就不会进 Flax 的车辆物理，不会触发上面说的 bug；Upgrade 只需要车上的 Racer 数据
    private void ApplyGarage(Prefab prefab)
    {
        _car = PrefabManager.SpawnPrefab(prefab, null, Transform.Identity);
        _carInScene = false;
        var racer = _car?.GetScript<Racer>();
        if (racer == null)
        {
            Debug.LogWarning("CarSelector: " + prefab + " 上没有赛车脚本", this);
            return;
        }
        SaveGame.LoadCar(racer);
        Upgrade.Car = racer;
    }

    private void ApplyRace(Prefab prefab, int index)
    {
        var place = SpawnPoint ?? Level.FindActor("PlayerSpawn");
        if (place == null)
        {
            Debug.LogWarning("CarSelector: 没有出生点。在场景里放一个空 Actor，名字叫 PlayerSpawn (或者拖到 CarSelector 的 Spawn Point)。这次先生成在 " + Actor.Name + " 的位置", this);
            place = Actor;
        }

        // 先找地面 (生成之前找，免得射线打到车自己)
        var origin = place.Position + Vector3.Up * 300.0f;
        bool hasGround = Physics.RayCast(origin, Vector3.Down, out var hit, 3000.0f, uint.MaxValue, false);

        _car = PrefabManager.SpawnPrefab(prefab, place.Position, place.Orientation);
        _carInScene = true;
        if (_car == null)
            return;

        // 每辆车的原点高度不一样：按最低的车轮把车放到地面上方 SpawnGap
        if (hasGround && _car is WheeledVehicle vehicle)
        {
            float bottom = LowestWheelBottom(vehicle);
            if (!float.IsNaN(bottom))
                _car.Position += Vector3.Up * (hit.Point.Y + SpawnGap - bottom);
        }

        var drive = _car.GetScript<Drive>();
        if (!_car.IsActiveInHierarchy || drive == null || !drive.Enabled)
            Debug.LogWarning("CarSelector: " + _car.Name + " 没有成功打开 (车或者它的 Drive 脚本是关着的)", this);
        else
            Debug.Log("CarSelector: 这场用 " + CarChoice.Name(index) + " (" + _car.Name + ")");

        PlayerCarSpawned?.Invoke(_car);
    }

    // 最低的车轮底部的世界高度 (cm)；没有车轮 = NaN
    private static float LowestWheelBottom(WheeledVehicle vehicle)
    {
        float lowest = float.NaN;
        foreach (var wheel in vehicle.Wheels)
        {
            if (wheel.Collider == null)
                continue;
            float y = (float)wheel.Collider.Position.Y - wheel.Radius * (float)vehicle.Scale.Y;
            if (float.IsNaN(lowest) || y < lowest)
                lowest = y;
        }
        return lowest;
    }

    // 比赛场景里还摆着的玩家车 (带 Drive 的 WheeledVehicle)：删掉，提醒从场景里删
    private void RemovePlacedPlayerCars()
    {
        foreach (var vehicle in Level.GetActors<WheeledVehicle>(false))
        {
            if (vehicle.GetScript<Drive>() == null || vehicle == _car)
                continue;
            Debug.LogWarning("CarSelector: 场景里摆着玩家车 " + vehicle.Name + "，已经自动删掉。玩家车现在由 CarSelector 生成，请在编辑器里把它删了", vehicle);
            // 关着的车直接删会留在引擎的车辆列表里 (见类说明)，先打开让引擎正常登记，再删
            if (!vehicle.IsActiveInHierarchy)
            {
                for (Actor a = vehicle; a != null && !(a is Scene); a = a.Parent)
                    a.IsActive = true;
            }
            RemoveCar(vehicle);
        }
    }

    // 删掉场景里的一辆车。删除要等到这一帧结束，先把它挪到很远的地方，免得和新生成的车撞在一起。
    // 不要用 IsActive = false 代替 (见类说明)
    private static void RemoveCar(Actor car)
    {
        car.Position += Vector3.Down * 1000000.0f;
        Destroy(car);
    }
}
