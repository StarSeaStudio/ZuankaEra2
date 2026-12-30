#pragma once

#include "Engine/Scripting/Script.h"
#include "Engine/Core/Collections/Array.h"
#include "Engine/Core/Math/Vector3.h"

class WheeledVehicle;
class Collider;
struct Collision;

// 面板七项属性
API_ENUM() enum class PanelStat
{
    Drift,       // 漂移
    Speed,       // 加速度 (= 最高速度)
    Cornering,   // 弯道
    CollectGas,  // 集气
    Stability,   // 稳定性
    Resistance,  // 抗撞
    Endurance,   // 续航
    MAX
};

// =====================================================================
// 所有赛车 (玩家 Drive / AI Enemy) 的共同部分：
//   面板分数 -> 物理数值、技能加成、技能免疫 / 沉默 / 虚化、抓地力区域、碰撞
// 分数 = 写的分数 × 基础倍率 (幽灵漫游) + 被动加成 (完美驾驶) + 技能加成 (参数覆写 / 矢量几何)
// =====================================================================
API_CLASS(Abstract) class GAME_API Racer : public Script
{
API_AUTO_SERIALIZATION();
DECLARE_SCRIPTING_TYPE(Racer);

public:
    void OnEnable() override;
    void OnDisable() override;
    void OnFixedUpdate() override;

    // ---------------- 裸车测试 ----------------

    // 裸车模式：关掉除加速辅助以外所有脚本加在车上的东西，其余按 WheeledVehicle 自己的物理参数开。
    // 一直保留的：加速辅助 (往最高速度推) 和它需要的引擎转速放大，否则车只能跑到约 100 km/h；
    // 俯仰 / 侧滚阻尼 (稳定性分组，防空中翻车，不影响转弯)；防飞车 (下压力、空中重力，要开面板分数)；贴地。
    // 关掉的有：面板分数改车重 / 角阻尼 / 轮胎抓地、扶正、收住打转、
    // 物理漂移 (后驱 / 后轮抓地)、防打转、一键漂移的额外甩尾、枫浅的爆发加速、Drive 的 stability 车重。
    // 用来检查车本身的设置 (车重、车轮、悬挂、重心) 对不对。开局时读取
    API_FIELD(Attributes="EditorOrder(-200), EditorDisplay(\"裸车测试\", \"裸车模式\")")
    bool BareCar = false;

    // 穿透弹开速度上限 (cm/s)：车身卡进路面 / 墙 / 别的车时，PhysX 最多用这个速度把它推出来。
    // PhysX 默认几乎不限制，车稍微卡进去一点就会被弹飞。0 = 不改 (用 PhysX 默认)。裸车模式下也生效
    API_FIELD(Attributes="EditorOrder(-199), EditorDisplay(\"裸车测试\", \"穿透弹开速度上限 (cm/s)\"), Limit(0, 100000)")
    float MaxDepenetrationVelocity = 1000.0f;

    // 按比例尺缩小重力 (重力 ÷ 比例尺)。影响整个场景的物理，场上只要有一辆车勾了就生效，所有车都关掉后还原。
    // 原理 (缩比模型)：长度、速度都是真车的 1/比例尺 时，重力也缩小，抓地极限、重量转移、转向灵敏度就和真车一样
    API_FIELD(Attributes="EditorOrder(-198), EditorDisplay(\"裸车测试\", \"按比例尺缩小重力\")")
    bool ScaleGravity = false;

    // ---------------- 比例尺 ----------------
    // 地图是按小车做的：车的物理尺寸约是真车的 1 / 比例尺。
    // 用「显示车速」(= 物理车速 × 比例尺) 的地方：速度表、调参面板、面板分数的最高速度、撞车减速、集气满速。
    // 其他写着 km/h 的小阈值 (漂移最低车速、倒车切换车速、弯道满速) 还是物理车速。
    // 只改这里：C# 的 WorldScale 读的也是这个
    // 1 = 不缩放 (显示车速 = 物理车速，跟加比例尺之前一样)。之前试过 2.3 (车的尺寸约是真车的 1/2.3)
    API_FUNCTION() static float GetWorldScale() { return 1.0f; }

    // 改完车上的车轮数组 (const_cast GetWheels() 拿到的那份) 之后调用，让改动生效。
    // 不要直接调用 WheeledVehicle::SetWheels，原因见 Racer.cpp
    static void ApplyWheels(WheeledVehicle* vehicle);

    // ---------------- 面板分数 ----------------
    // 勾选后直接写分数，运行时自动用 AttributeCurve 换算成物理数值

    API_FIELD(Attributes="EditorOrder(-100), EditorDisplay(\"面板分数\", \"使用面板分数\")")
    bool UsePanelPoints = false;

    API_FIELD(Attributes="EditorOrder(-99), EditorDisplay(\"面板分数\", \"漂移\"), Limit(0, 300)")
    float DriftPoints = 50.0f;

    API_FIELD(Attributes="EditorOrder(-98), EditorDisplay(\"面板分数\", \"加速度 (最高速度)\"), Limit(0, 300)")
    float SpeedPoints = 50.0f;

    API_FIELD(Attributes="EditorOrder(-97), EditorDisplay(\"面板分数\", \"弯道\"), Limit(0, 300)")
    float CorneringPoints = 50.0f;

    API_FIELD(Attributes="EditorOrder(-96), EditorDisplay(\"面板分数\", \"集气\"), Limit(0, 300)")
    float CollectGasPoints = 50.0f;

    API_FIELD(Attributes="EditorOrder(-95), EditorDisplay(\"面板分数\", \"稳定性\"), Limit(0, 300)")
    float StabilityPoints = 50.0f;

    API_FIELD(Attributes="EditorOrder(-94), EditorDisplay(\"面板分数\", \"抗撞\"), Limit(0, 300)")
    float ResistancePoints = 50.0f;

    API_FIELD(Attributes="EditorOrder(-93), EditorDisplay(\"面板分数\", \"续航\"), Limit(0, 300)")
    float EndurancePoints = 50.0f;

    // 加速度：推力 = (最高速度 - 车速) / 这个时间，约 3 倍时间达到 95% 最高速度。越小越快
    API_FIELD(Attributes="EditorOrder(-92), EditorDisplay(\"面板分数\", \"加速时间常数 (秒)\"), Limit(0.1f, 30)")
    float SpeedAssistTime = 4.0f;

    // 加速度：不用面板分数时这台车能跑到的最高速度 (km/h，显示车速，见 GetWorldScale)。
    // 引擎最高转速会按 (面板最高速度 / 这个值) 放大，否则车轮转不够快会拖住车
    API_FIELD(Attributes="EditorOrder(-91), EditorDisplay(\"面板分数\", \"物理原本最高速度 (km/h)\"), Limit(1, 1000)")
    float PhysicsTopSpeedKmh = 90.0f;

    // 关掉 = 不做扶正 / 收住打转 (用来排查问题)。防飞车 (下压力、空中重力) 不受影响
    API_FIELD(Attributes="EditorOrder(-88), EditorDisplay(\"稳定性\", \"稳定性辅助\")")
    bool StabilityAssist = true;

    // 撞到东西之后 (恢复时间内)，车身每秒最多转多少度，超过的部分收住 (防撞车后原地打转)
    API_FIELD(Attributes="EditorOrder(-87), EditorDisplay(\"稳定性\", \"撞后最大打转 (度/秒)\"), Limit(10, 720)")
    float SpinRecoverMaxYawDegS = 150.0f;

    // 垂直撞上去的速度超过这个 (km/h，物理车速) 才算撞车、开始收住打转。擦地、碾过路面的缝不算。撞到别的赛车总是算
    API_FIELD(Attributes="EditorOrder(-87), EditorDisplay(\"稳定性\", \"算撞车的撞击速度 (km/h)\"), Limit(0, 200)")
    float SpinRecoverMinImpactKmh = 15.0f;

    // 在 Output Log 里打印离地 / 落地、向上速度、车重 (排查飞车用)
    API_FIELD(Attributes="EditorOrder(-83), EditorDisplay(\"稳定性\", \"调试日志\")")
    bool StabilityDebugLog = false;

    // 车重 (kg)。稳定性不改车重，每台车在这里自己写
    API_FIELD(Attributes="EditorOrder(-87), EditorDisplay(\"稳定性\", \"车重 (kg)\"), Limit(10, 5000)")
    float BodyMassKg = 200.0f;

    // 下压力 (几倍重力)：着地时把车往路面压，车速 200 km/h 时是这么多，按车速平方变大。0 = 关
    // 车速很快时一点小坡就会把车抛起来，下压力让车贴着路 (所有车一样，和稳定性无关)
    API_FIELD(Attributes="EditorOrder(-86), EditorDisplay(\"防飞车\", \"下压力 (200km/h 时几倍重力)\"), Limit(0, 10)")
    float DownforceG = 1.0f;

    // 下压力最多几倍重力 (太大会把悬挂压到底)
    API_FIELD(Attributes="EditorOrder(-85), EditorDisplay(\"防飞车\", \"下压力上限 (几倍重力)\"), Limit(0, 10)")
    float DownforceMaxG = 2.0f;

    // 在空中时重力是平时的几倍：1 = 正常，越大落得越快、越不飘
    API_FIELD(Attributes="EditorOrder(-84), EditorDisplay(\"防飞车\", \"空中重力倍数\"), Limit(1, 10)")
    float AirGravityMultiplier = 2.0f;

    // 在地上时车身歪超过这个角度 (度) 才算翻车、开始扶正；斜坡上不会被扶
    API_FIELD(Attributes="EditorOrder(-82), EditorDisplay(\"稳定性\", \"地面翻车角度 (度)\"), Limit(10, 180)")
    float GroundTiltLimit = 45.0f;

    // 俯仰 / 侧滚阻尼：只收前后翻、左右翻的转动，不管偏航 (转弯、甩尾、漂移不受影响)。
    // 单位跟 WheeledVehicle 的角阻尼一样 (越大收得越快)，加在角阻尼之上。
    // 按离地车轮的比例在「地面」和「空中」两个值之间过渡 (两轮离地 = 各一半)。
    // 不受裸车模式、面板分数影响，一直生效。0 = 关
    API_FIELD(Attributes="EditorOrder(-81), EditorDisplay(\"稳定性\", \"空中俯仰/侧滚阻尼\"), Limit(0, 50)")
    float AirTiltDamping = 5.0f;

    API_FIELD(Attributes="EditorOrder(-80), EditorDisplay(\"稳定性\", \"地面俯仰/侧滚阻尼\"), Limit(0, 50)")
    float GroundTiltDamping = 0.0f;

    // ---------------- 贴地 ----------------
    // 高速过坡顶一定会被抛起来：要贴着坡顶走，坡顶半径要大于 车速² / 压地加速度
    // (523 km/h 约 700 米，超音速约 4000 米)，地形上的小鼓包都比这急得多。
    // 贴地：车刚离地、离路面还很近时，收掉「离开路面」方向的速度，把车拉回路面，车身转到和路面平行。
    // 四个轮子都着地时不管 (交给悬挂，不跟悬挂打架)；车速越快越强，低速跳跃保持自然。
    // 每一步物理都算 (OnFixedUpdate)。不受裸车模式、面板分数影响。飞跃坡用 JumpZone 暂时关掉
    API_FIELD(Attributes="EditorOrder(-79), EditorDisplay(\"贴地\", \"贴地\")")
    bool GroundHug = true;

    // 车身离路面多高以内算「刚离地」(cm，不含正常着地时的车身高度)。越大越不容易飞，但小跳也会被拉下来
    API_FIELD(Attributes="EditorOrder(-78), EditorDisplay(\"贴地\", \"贴地高度 (cm)\"), Limit(0, 2000)")
    float GroundHugDistance = 150.0f;

    // 显示车速从这里开始贴地，到 2 倍时全力 (km/h)
    API_FIELD(Attributes="EditorOrder(-77), EditorDisplay(\"贴地\", \"开始贴地车速 (km/h)\"), Limit(0, 2000)")
    float GroundHugMinSpeedKmh = 120.0f;

    // 往路面拉最多几倍重力
    API_FIELD(Attributes="EditorOrder(-76), EditorDisplay(\"贴地\", \"最大拉力 (几倍重力)\"), Limit(0, 50)")
    float GroundHugMaxG = 6.0f;

    // 往路面靠的最快速度 (cm/s)。太快会砸到地上、被悬挂弹起来
    API_FIELD(Attributes="EditorOrder(-75), EditorDisplay(\"贴地\", \"靠近路面速度 (cm/s)\"), Limit(0, 5000)")
    float GroundHugApproachSpeed = 300.0f;

    // 车身转到和路面平行的快慢 (每秒)，同时收住空中的前后翻、左右翻
    API_FIELD(Attributes="EditorOrder(-74), EditorDisplay(\"贴地\", \"车身贴合路面速度\"), Limit(0, 30)")
    float GroundHugAlignRate = 4.0f;

    // 接下来这么多秒不贴地 (飞跃坡 JumpZone 调用)
    API_FUNCTION() void SuppressGroundHug(float seconds);

    // 这一步物理有没有在贴地
    API_FUNCTION() bool IsGroundHugging() const { return _hugActive; }

    // 稳定性换算出的恢复时间 (秒)：失控后大约这么久回到正常
    API_FUNCTION() float GetRecoveryTime() const { return _recoveryTime; }

    // 同一个物体在这段时间 (秒) 内的重复碰撞只算一次
    API_FIELD() float CollisionCooldown = 0.2f;

    // ---------------- 分数 ----------------

    // 最终分数 = 写的分数 × 基础倍率 + 被动加成 + 技能加成 (最低 0)
    API_FUNCTION() float GetPanelPoints(PanelStat stat) const;

    // 基础分数 = 写的分数 + 训练分数 (不含倍率和加成)
    API_FUNCTION() float GetBasePanelPoints(PanelStat stat) const;

    // 场景 / 预制体里写的分数
    API_FUNCTION() float GetWrittenPoints(PanelStat stat) const;

    // 训练：加到训练分数上 (基础分数限制在 0~300)。要永久保存就再调用 SaveGame::SaveCar
    API_FUNCTION() void AddBasePoints(PanelStat stat, float delta);

    // 训练加了多少分 (开局时从存档读取)
    API_FUNCTION() float GetTrainedPoints(PanelStat stat) const;
    API_FUNCTION() void SetTrainedPoints(PanelStat stat, float points);

    // ---------------- 存档 ----------------

    // 开局时从存档读取训练分数和升华等级
    API_FIELD(Attributes="EditorOrder(-89), EditorDisplay(\"存档\", \"读取存档\")")
    bool UseSaveData = true;

    // 存档里用的名字。不填 = 预制体 ID (同一个预制体在所有场景里共用存档)，没有预制体就用 Actor 名字
    API_FIELD(Attributes="EditorOrder(-88), EditorDisplay(\"存档\", \"存档名字\")")
    String SaveId;

    API_FUNCTION() String GetSaveKey() const;

    // 升华等级：-1 = 这台车没有升华技能
    API_FUNCTION() virtual int32 GetSkillGrade() const { return -1; }
    API_FUNCTION() virtual void SetSkillGrade(int32 grade) { }

    // 被动加成 (完美驾驶等自己的被动)，直接设置，不保存
    API_FUNCTION() float GetBonusPoints(PanelStat stat) const;
    API_FUNCTION() void SetBonusPoints(PanelStat stat, float points);

    // 技能加成 (参数覆写 / 矢量几何等)，累加，技能结束时要减回去
    API_FUNCTION() float GetSkillPoints(PanelStat stat) const;
    API_FUNCTION() void AddSkillPoints(PanelStat stat, float delta);
    API_FUNCTION() void AddSkillPointsToAll(float delta);

    // 写的分数的倍率 (幽灵漫游 = 2)
    API_FUNCTION() float GetBaseMultiplier() const { return _baseMultiplier; }
    API_FUNCTION() void SetBaseMultiplier(float multiplier) { _baseMultiplier = multiplier; }

    // 换算后的最高速度 (km/h) 和弯道角速度 (deg/s)
    API_FUNCTION() float GetTopSpeedKmh() const { return _topSpeedKmh; }
    // 弯道分数换算出的轮胎抓地倍率 (1 = 车本身的设置)
    API_FUNCTION() float GetCorneringGrip() const { return _corneringGrip; }

    // 最高速度倍率 (爆发加速等临时提高上限)
    API_FUNCTION() float GetSpeedCapMultiplier() const { return _speedCapMultiplier; }
    API_FUNCTION() void SetSpeedCapMultiplier(float multiplier) { _speedCapMultiplier = multiplier; }

    // 立刻把分数换算成物理数值 (分数有变化时也会自动调用)
    API_FUNCTION() virtual void ApplyPanelPoints();

    // ---------------- 技能状态 ----------------

    // 不受其他赛车的技能影响 (枫浅完美驾驶 1 层)
    API_FUNCTION() virtual bool IsImmuneToSkills() const { return false; }

    // 升级：解锁下一个升华技能。这台车没有升华技能 / 已经满级时返回 false
    API_FUNCTION() virtual bool EnableSkill() { return false; }

    // source 的技能能不能影响这台车 (自己的技能总是可以)
    API_FUNCTION() bool CanBeAffectedBy(Racer* source) const;

    // 沉默：不能使用技能。免疫时无效，返回是否成功
    API_FUNCTION() bool Silence(float seconds);
    API_FUNCTION() bool IsSilenced() const { return _silenceTimer > 0.0f; }

    // 净化：清除沉默
    API_FUNCTION() void Cleanse() { _silenceTimer = 0.0f; }

    // 虚化：车身碰撞体变成触发器，穿过其他车 (车轮不受影响)
    API_FUNCTION() void Phase(float seconds);
    API_FUNCTION() bool IsPhased() const { return _phaseTimer > 0.0f; }

    // 抓地力倍率 (局部拓扑)：乘在每个车轮的 TireFrictionScale 上，1 = 还原
    API_FUNCTION() void SetGripMultiplier(float multiplier);
    API_FUNCTION() float GetGripMultiplier() const { return _gripMultiplier; }

    // ---------------- 碰撞 ----------------

    // 发生任何碰撞时调用，子类可 override。
    // 默认：面板分数模式下，撞到其他赛车时按抗撞分数损失车速
    API_FUNCTION() virtual void onCollided();

    // 最近一次碰撞到的物体
    API_PROPERTY() Actor* GetLastHitActor() const { return _lastHitActor; }

    // 最近一次碰撞到的赛车 (玩家或 AI)，不是赛车则为 nullptr
    API_PROPERTY() Racer* GetLastHitRacer() const { return IsAlive(_lastHitRacer) ? _lastHitRacer : nullptr; }

    // 最近一次碰撞的相对速度 (cm/s)
    API_PROPERTY() Vector3 GetLastHitVelocity() const { return _lastHitVelocity; }

    // ---------------- 其它 ----------------

    API_FUNCTION() WheeledVehicle* GetVehicle() const { return _vehicle; }
    API_FUNCTION() Vector3 GetRacerPosition() const;
    API_FUNCTION() Vector3 GetRacerVelocity() const;

    // 场上所有启用中的赛车
    API_FUNCTION() static Array<Racer*> GetAllRacers() { return s_all; }
    static const Array<Racer*>& GetRacers() { return s_all; }

    // 还在场上 (指针还能用)
    static bool IsAlive(const Racer* racer);

protected:
    // 子类每帧调用：计时器、分数变化时重新换算
    void UpdateRacer(float dt);

    // 面板分数：加速度 (最高速度) 和弯道，throttle / steer 是 -1..1 的输入
    void ApplySpeedAssist(float throttle, float dt);

    // 面板分数：防飞车 (下压力、空中重力) + 稳定性 = 失控后把车拉回正常 (空中扶正、翻车扶正、收住打转)
    void ApplyStabilityAssist(bool drifting, float dt);

    bool IsGrounded() const;

    // 俯仰 / 侧滚阻尼 (AirTiltDamping / GroundTiltDamping)，UpdateRacer 里每帧调用
    void ApplyTiltDamping(float dt);

    // 贴地 (GroundHug)，OnFixedUpdate 里每一步物理调用
    void ApplyGroundHug(float dt);

    // 正常着地时车身原点离路面多高 (cm)，按车轮位置算一次
    float GetRideHeight();

    // 上次换算用的分数
    float GetAppliedPoints(PanelStat stat) const;

    // OnDisable 的第一行调用：判断这次 OnDisable 是不是因为车要被删除 / 场景卸载 (原因见 Racer.cpp)。
    // 是的话 _tearingDown = true，之后不要再改这辆车的车轮、碰撞体
    void CheckTearingDown();

    // 车轮摩擦 = 原始值 x 弯道抓地 x 技能抓地倍率，有变化才写进车轮
    void ApplyTireGrip();

    WheeledVehicle* _vehicle = nullptr;
    bool _tearingDown = false;

    // true = 面板分数不改车重 / 角阻尼，只用 WheeledVehicle 自己的 (玩家车 Drive：辅助模式和裸车是同一辆车)
    // 敌车等其他 Racer 还是 false (照旧按 BodyMassKg / 稳定性分数改)
    bool _keepBaseBody = false;

private:
    void ApplyPanelPointsIfChanged();
    void BindCollisionEvents(bool bind);
    void BindCollidersRecursive(Actor* node, bool bind);
    void OnRacerCollisionEnter(const Collision& collision);
    void SetPhasedColliders(bool phased);
    void CollectBodyColliders(Actor* node, Array<Collider*>& out) const;

    float _bonusPoints[(int32)PanelStat::MAX] = {};
    float _skillPoints[(int32)PanelStat::MAX] = {};
    float _trainedPoints[(int32)PanelStat::MAX] = {};
    float _appliedPoints[(int32)PanelStat::MAX] = {};
    float _baseMultiplier = 1.0f;
    bool _panelApplied = false;
    float _topSpeedKmh = 0.0f;
    float _corneringGrip = 1.0f; // 弯道分数换算出的抓地倍率 (不用面板分数 / 裸车 = 1)
    float _speedCapMultiplier = 1.0f;
    float _recoveryTime = 1.0f;
    float _spinRecoverTimer = 0.0f;
    float _debugLogTimer = 0.0f;
    bool _debugWasGrounded = true;

    // 面板分数改动之前的车身数据，关闭脚本时还原
    float _baseAngularDamping = -1.0f;
    float _baseEngineRpm = -1.0f;
    float _baseMass = -1.0f;
    bool _baseOverrideMass = false;
    float _baseDepenetration = -1.0f;
    bool _gravityScaled = false;

    float _silenceTimer = 0.0f;
    float _phaseTimer = 0.0f;
    Array<Collider*> _phasedColliders;

    float _gripMultiplier = 1.0f;
    Array<float> _baseTireFriction;

    // 贴地
    float _hugSuppressTimer = 0.0f;
    bool _hugActive = false;
    float _rideHeight = -1.0f;

    Actor* _lastHitActor = nullptr;
    Racer* _lastHitRacer = nullptr;
    Vector3 _lastHitVelocity = Vector3::Zero;
    Actor* _lastHitKey = nullptr;   // 碰撞去重：只比较指针，不解引用
    float _lastHitTime = -1000.0f;

    static Array<Racer*> s_all;

    // 按比例尺缩小重力：几辆车勾了 + 原来的重力
    static int32 s_gravityUsers;
    static Vector3 s_originalGravity;
};
