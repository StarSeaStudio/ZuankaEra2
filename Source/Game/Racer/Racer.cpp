#include "Racer.h"
#include "Engine/Physics/Actors/WheeledVehicle.h"
#include "Engine/Physics/Actors/RigidBody.h"
#include "Engine/Physics/Colliders/Collider.h"
#include "Engine/Physics/Collisions.h"
#include "Engine/Physics/Physics.h"
#include "Engine/Core/Log.h"
#include "Engine/Core/Math/Math.h"
#include "Engine/Engine/Time.h"
#include "../MapleQController/AttributeCurve.h"
#include "../Save/SaveGame.h"
#include "Engine/Level/Actor.h"

Array<Racer*> Racer::s_all;
int32 Racer::s_gravityUsers = 0;
Vector3 Racer::s_originalGravity = Vector3::Zero;

Racer::Racer(const SpawnParams& params)
    : Script(params)
{
    _tickFixedUpdate = true; // 贴地每一步物理都要算
}

// =====================================================================
// 生命周期
// =====================================================================

void Racer::OnEnable()
{
    _tearingDown = false;
    _vehicle = ScriptingObject::Cast<WheeledVehicle>(GetActor());
    if (!_vehicle)
        return;

    // 车轮原始摩擦：下次 ApplyTireGrip 时重新记 (上次 OnDisable 已经还原过)
    _baseTireFriction.Clear();
    _corneringGrip = 1.0f;
    _gripMultiplier = 1.0f;

    if (!s_all.Contains(this))
        s_all.Add(this);

    // 记下原始车身数据，面板分数会改它们
    _baseAngularDamping = _vehicle->GetAngularDamping();
    _baseEngineRpm = _vehicle->GetEngine().MaxRotationSpeed;
    _baseOverrideMass = _vehicle->GetOverrideMass();
    _baseMass = _vehicle->GetMass();

    // 防飞车 (物理设置，不是外力)：限制 PhysX 把卡进去的车推出来的速度
    _baseDepenetration = -1.0f;
    if (MaxDepenetrationVelocity > 0.0f)
    {
        _baseDepenetration = _vehicle->GetMaxDepenetrationVelocity();
        _vehicle->SetMaxDepenetrationVelocity(MaxDepenetrationVelocity);
    }

    // 按比例尺缩小重力 (全局，第一辆勾了的车改，最后一辆关掉时还原)
    _gravityScaled = false;
    if (ScaleGravity)
    {
        if (s_gravityUsers == 0)
        {
            s_originalGravity = Physics::GetGravity();
            Physics::SetGravity(s_originalGravity / GetWorldScale());
        }
        s_gravityUsers++;
        _gravityScaled = true;
    }

    // 新的一场：清掉上次留下的技能效果，从存档读训练分数和升华等级
    for (int32 i = 0; i < (int32)PanelStat::MAX; i++)
    {
        _skillPoints[i] = 0.0f;
        _trainedPoints[i] = 0.0f;
    }
    _baseMultiplier = 1.0f;
    if (UseSaveData)
        SaveGame::LoadCar(this);

    _panelApplied = false;
    _silenceTimer = 0.0f;
    _phaseTimer = 0.0f;
    _speedCapMultiplier = 1.0f;
    _spinRecoverTimer = 0.0f;
    _hugSuppressTimer = 0.0f;
    _hugActive = false;
    _rideHeight = -1.0f;
    _lastHitActor = nullptr;
    _lastHitRacer = nullptr;
    _lastHitKey = nullptr;

    BindCollisionEvents(true);

    if (UsePanelPoints)
        ApplyPanelPoints();
}

// Flax 1.12 的坑 (按第二次 Play 就崩溃的原因)：
// 车被删除 / 场景卸载时，引擎先跑 WheeledVehicle::EndPlay (把车从车辆物理里拿掉，内部的 PhysX 车辆清空)，
// 然后才调用车上脚本的 OnDisable。这时候如果再 SetWheels / Setup / 改车轮碰撞体，
// 引擎会以为车还在比赛中，重新建一个 PhysX 车辆并登记进去；可是之后没有人再把它拿掉，
// 车删掉后引擎的车辆列表里留下一个野指针，下一次物理更新 (常常是下一次按 Play) 就崩溃：
//   Assertion failed! PhysicsBackendPhysX.cpp Line 767, Expression: drive
// 区分方法：脚本在运行中被关掉 (Enabled = false) 时，OnDisable 里 GetEnabled() 已经是 false；
// 车被删除 / 场景卸载时，脚本和车都还是开着的
void Racer::CheckTearingDown()
{
    const Actor* actor = GetActor();
    _tearingDown = GetEnabled() && actor && actor->IsActiveInHierarchy();
}

void Racer::OnDisable()
{
    CheckTearingDown();
    s_all.Remove(this);

    if (_vehicle)
        BindCollisionEvents(false);

    // 车要被删掉了：不用还原，也不能改它 (见 CheckTearingDown)
    if (_vehicle && !_tearingDown)
    {
        // 结束虚化、还原抓地力
        if (_phaseTimer > 0.0f)
            SetPhasedColliders(false);
        _phaseTimer = 0.0f;
        _gripMultiplier = 1.0f;
        _corneringGrip = 1.0f;
        ApplyTireGrip();

        if (_baseDepenetration > 0.0f)
            _vehicle->SetMaxDepenetrationVelocity(_baseDepenetration);
        _baseDepenetration = -1.0f;
    }

    if (_gravityScaled)
    {
        _gravityScaled = false;
        if (--s_gravityUsers <= 0)
        {
            s_gravityUsers = 0;
            Physics::SetGravity(s_originalGravity);
        }
    }

    if (_vehicle && !_tearingDown)
    {
        // 还原面板分数改过的车身数据
        if (_panelApplied)
        {
            if (_baseAngularDamping >= 0.0f)
                _vehicle->SetAngularDamping(_baseAngularDamping);
            if (_baseEngineRpm > 0.0f)
            {
                auto engine = _vehicle->GetEngine();
                engine.MaxRotationSpeed = _baseEngineRpm;
                _vehicle->SetEngine(engine);
            }
            _vehicle->SetOverrideMass(_baseOverrideMass);
            if (_baseOverrideMass && _baseMass > 0.0f)
                _vehicle->SetMass(_baseMass);
        }
    }

    _panelApplied = false;
    _vehicle = nullptr;
}

void Racer::UpdateRacer(float dt)
{
    if (_silenceTimer > 0.0f)
        _silenceTimer = Math::Max(_silenceTimer - dt, 0.0f);

    if (_phaseTimer > 0.0f)
    {
        _phaseTimer -= dt;
        if (_phaseTimer <= 0.0f)
        {
            _phaseTimer = 0.0f;
            SetPhasedColliders(false);
        }
    }

    if (UsePanelPoints)
        ApplyPanelPointsIfChanged();

    ApplyTiltDamping(dt);
}

// 只收绕水平轴的转动 (前后翻、左右翻)，偏航不管。
// 为什么不直接调 WheeledVehicle 的角阻尼：它三个方向一起收，调到不翻车 (约 5) 时车也转不动弯了
void Racer::ApplyTiltDamping(float dt)
{
    if (!_vehicle || dt <= 0.0f)
        return;

    const int32 count = _vehicle->GetWheels().Count();
    if (count <= 0)
        return;

    int32 inAir = 0;
    for (int32 i = 0; i < count; i++)
    {
        WheeledVehicle::WheelState state;
        _vehicle->GetWheelState(i, state);
        if (state.IsInAir)
            inAir++;
    }

    const float damping = Math::Lerp(GroundTiltDamping, AirTiltDamping, (float)inAir / (float)count);
    if (damping <= 0.0f)
        return;

    // 去掉沿车身向上轴的部分 (偏航)，剩下的就是俯仰 + 侧滚
    const Vector3 up = _vehicle->GetTransform().GetUp();
    const Vector3 angular = _vehicle->GetAngularVelocity(); // rad/s
    const Vector3 tiltSpin = angular - up * Vector3::Dot(angular, up);

    // 跟 PhysX 角阻尼同样的衰减：每秒剩 e^(-damping)，和帧率无关
    const float remove = 1.0f - Math::Exp(-damping * dt);
    _vehicle->AddTorque(tiltSpin * -remove, ForceMode::VelocityChange);
}

// =====================================================================
// 贴地 (见 Racer.h 的 GroundHug)
// =====================================================================

void Racer::OnFixedUpdate()
{
    ApplyGroundHug(Time::GetDeltaTime()); // 物理更新里 = 一步物理的时间
}

void Racer::SuppressGroundHug(float seconds)
{
    _hugSuppressTimer = Math::Max(_hugSuppressTimer, seconds);
}

float Racer::GetRideHeight()
{
    if (_rideHeight > 0.0f || !_vehicle)
        return _rideHeight > 0.0f ? _rideHeight : 30.0f;

    // 车轮中心在车身原点下面多少 + 车轮半径 = 着地时原点离路面的高度
    const Vector3 origin = _vehicle->GetPosition();
    const Vector3 up = _vehicle->GetTransform().GetUp();
    float sum = 0.0f;
    int32 counted = 0;
    for (const auto& wheel : _vehicle->GetWheels())
    {
        if (const Collider* collider = wheel.Collider.Get())
        {
            sum += (float)Vector3::Dot(origin - collider->GetPosition(), up) + wheel.Radius;
            counted++;
        }
    }
    _rideHeight = counted > 0 ? Math::Max(sum / (float)counted, 1.0f) : 30.0f;
    return _rideHeight;
}

void Racer::ApplyGroundHug(float dt)
{
    _hugActive = false;
    if (_hugSuppressTimer > 0.0f)
        _hugSuppressTimer = Math::Max(_hugSuppressTimer - dt, 0.0f);
    if (!_vehicle || _tearingDown || !GroundHug || dt <= 0.0f || _hugSuppressTimer > 0.0f)
        return;

    // 四个轮子都着地 = 交给悬挂
    const int32 count = _vehicle->GetWheels().Count();
    if (count <= 0)
        return;
    int32 inAir = 0;
    for (int32 i = 0; i < count; i++)
    {
        WheeledVehicle::WheelState state;
        _vehicle->GetWheelState(i, state);
        if (state.IsInAir)
            inAir++;
    }
    if (inAir == 0)
        return;

    // 往车身下面找路面 (车翻过来了就往正下方找，翻车交给稳定性扶正)
    const Vector3 up = _vehicle->GetTransform().GetUp();
    const Vector3 origin = _vehicle->GetPosition();
    const Vector3 down = Vector3::Dot(up, Vector3::Up) > 0.3f ? -up : Vector3::Down;
    const float rideHeight = GetRideHeight();

    Array<RayCastHit> hits;
    if (!Physics::RayCastAll(origin, down, hits, rideHeight + GroundHugDistance, MAX_uint32, false))
        return;

    // 最近的路面：跳过刚体 (自己、别的车、能被撞飞的东西)，只贴地形和静态物体
    const RayCastHit* ground = nullptr;
    for (const RayCastHit& hit : hits)
    {
        if (!hit.Collider || hit.Collider->GetAttachedRigidBody())
            continue;
        if (!ground || hit.Distance < ground->Distance)
            ground = &hit;
    }
    if (!ground)
        return;

    // 墙不算路面
    const Vector3 normal = ground->Normal;
    if (Vector3::Dot(normal, -down) < 0.5f)
        return;

    // 强度：车速 (显示车速) 从开始贴地车速到它的 2 倍渐强，离地的轮子越多越强
    const Vector3 velocity = _vehicle->GetLinearVelocity();
    const float normalSpeed = (float)Vector3::Dot(velocity, normal); // > 0 = 正在离开路面
    const float alongKmh = (float)(velocity - normal * normalSpeed).Length() * GetWorldScale() / Attr::KmhToCms;
    const float minKmh = Math::Max(GroundHugMinSpeedKmh, 1.0f);
    const float weight = Math::Saturate((alongKmh - minKmh) / minKmh) * (float)inAir / (float)count;
    if (weight <= 0.0f)
        return;

    _hugActive = true;

    // 1. 收掉离开路面的速度，再以最多 GroundHugApproachSpeed 往路面靠 (离得越远靠得越快)
    const float clearance = Math::Max(ground->Distance - rideHeight, 0.0f);
    const float targetSpeed = -Math::Min(clearance * 4.0f, GroundHugApproachSpeed);
    float change = targetSpeed - normalSpeed;
    if (change < 0.0f)
    {
        const float g = (float)Physics::GetGravity().Length();
        change = Math::Max(change, -GroundHugMaxG * g * dt * weight);
        _vehicle->AddForce(normal * change, ForceMode::VelocityChange);
    }

    // 2. 车身转到和路面平行，同时收住前后翻、左右翻 (偏航不管)
    if (GroundHugAlignRate > 0.0f)
    {
        Vector3 axis = Vector3::Cross(up, normal);
        const float length = (float)axis.Length();
        const float angle = Math::Atan2(length, (float)Vector3::Dot(up, normal));
        const Vector3 target = length > 0.0001f ? axis / length * (angle * GroundHugAlignRate) : Vector3::Zero;
        const Vector3 angular = _vehicle->GetAngularVelocity();
        const Vector3 tiltSpin = angular - normal * Vector3::Dot(angular, normal);
        const float blend = Math::Saturate(GroundHugAlignRate * dt) * weight;
        _vehicle->AddTorque((target - tiltSpin) * blend, ForceMode::VelocityChange);
    }
}

bool Racer::IsAlive(const Racer* racer)
{
    return racer && s_all.Contains(const_cast<Racer*>(racer));
}

Vector3 Racer::GetRacerPosition() const
{
    return _vehicle ? _vehicle->GetPosition() : Vector3::Zero;
}

Vector3 Racer::GetRacerVelocity() const
{
    return _vehicle ? _vehicle->GetLinearVelocity() : Vector3::Zero;
}

// =====================================================================
// 分数
// =====================================================================

float Racer::GetBasePanelPoints(PanelStat stat) const
{
    return GetWrittenPoints(stat) + GetTrainedPoints(stat);
}

float Racer::GetWrittenPoints(PanelStat stat) const
{
    switch (stat)
    {
    case PanelStat::Drift:      return DriftPoints;
    case PanelStat::Speed:      return SpeedPoints;
    case PanelStat::Cornering:  return CorneringPoints;
    case PanelStat::CollectGas: return CollectGasPoints;
    case PanelStat::Stability:  return StabilityPoints;
    case PanelStat::Resistance: return ResistancePoints;
    case PanelStat::Endurance:  return EndurancePoints;
    default:                    return 0.0f;
    }
}

void Racer::AddBasePoints(PanelStat stat, float delta)
{
    const int32 i = (int32)stat;
    if (i < 0 || i >= (int32)PanelStat::MAX)
        return;
    // 训练加的分数单独记在 _trainedPoints 里，不改场景里写的分数，这样才能只把 "加了多少" 存进存档。
    // 写的分数 + 训练分数 一共限制在 0~300
    const float before = GetBasePanelPoints(stat);
    const float after = Math::Clamp(before + delta, 0.0f, 300.0f);
    _trainedPoints[i] += after - before;
}

float Racer::GetTrainedPoints(PanelStat stat) const
{
    const int32 i = (int32)stat;
    return i >= 0 && i < (int32)PanelStat::MAX ? _trainedPoints[i] : 0.0f;
}

void Racer::SetTrainedPoints(PanelStat stat, float points)
{
    const int32 i = (int32)stat;
    if (i >= 0 && i < (int32)PanelStat::MAX)
        _trainedPoints[i] = points;
}

String Racer::GetSaveKey() const
{
    if (SaveId.HasChars())
        return SaveId;
    const Actor* actor = GetActor();
    if (!actor)
        return String::Empty;
    // 同一个预制体在不同场景里是同一台车
    if (actor->GetPrefabID().IsValid())
        return actor->GetPrefabID().ToString();
    return actor->GetName();
}

float Racer::GetBonusPoints(PanelStat stat) const
{
    const int32 i = (int32)stat;
    return i >= 0 && i < (int32)PanelStat::MAX ? _bonusPoints[i] : 0.0f;
}

void Racer::SetBonusPoints(PanelStat stat, float points)
{
    const int32 i = (int32)stat;
    if (i >= 0 && i < (int32)PanelStat::MAX)
        _bonusPoints[i] = points;
}

float Racer::GetSkillPoints(PanelStat stat) const
{
    const int32 i = (int32)stat;
    return i >= 0 && i < (int32)PanelStat::MAX ? _skillPoints[i] : 0.0f;
}

void Racer::AddSkillPoints(PanelStat stat, float delta)
{
    const int32 i = (int32)stat;
    if (i >= 0 && i < (int32)PanelStat::MAX)
        _skillPoints[i] += delta;
}

void Racer::AddSkillPointsToAll(float delta)
{
    for (int32 i = 0; i < (int32)PanelStat::MAX; i++)
        _skillPoints[i] += delta;
}

float Racer::GetPanelPoints(PanelStat stat) const
{
    return Math::Max(GetBasePanelPoints(stat) * _baseMultiplier + GetBonusPoints(stat) + GetSkillPoints(stat), 0.0f);
}

float Racer::GetAppliedPoints(PanelStat stat) const
{
    const int32 i = (int32)stat;
    return i >= 0 && i < (int32)PanelStat::MAX ? _appliedPoints[i] : 0.0f;
}

void Racer::ApplyPanelPointsIfChanged()
{
    if (_panelApplied)
    {
        bool changed = false;
        for (int32 i = 0; i < (int32)PanelStat::MAX; i++)
        {
            if (!Math::NearEqual(_appliedPoints[i], GetPanelPoints((PanelStat)i)))
            {
                changed = true;
                break;
            }
        }
        if (!changed)
            return;
    }
    ApplyPanelPoints();
}

// 分数 -> 物理数值 (曲线见 MapleQController/AttributeCurve.h)
// 子类 override 时先调用这个，再把 GetAppliedPoints 写进自己的字段
void Racer::ApplyPanelPoints()
{
    for (int32 i = 0; i < (int32)PanelStat::MAX; i++)
        _appliedPoints[i] = GetPanelPoints((PanelStat)i);
    _panelApplied = true;

    const float stab = GetAppliedPoints(PanelStat::Stability);
    _topSpeedKmh = Attr::Speed.ValueFromPoints(GetAppliedPoints(PanelStat::Speed));
    _recoveryTime = Attr::StabilityRecovery.ValueFromPoints(stab);

    if (!_vehicle)
        return;

    // 引擎转速上限跟着最高速度放大，否则车轮转不够快会拖住车。
    // 属于加速辅助，裸车模式也保留
    if (_baseEngineRpm > 0.0f)
    {
        auto engine = _vehicle->GetEngine();
        engine.MaxRotationSpeed = _baseEngineRpm * Math::Max(1.0f, _topSpeedKmh / Math::Max(PhysicsTopSpeedKmh, 1.0f));
        _vehicle->SetEngine(engine);
    }

    // 裸车模式：其余不改车 (车重 / 角阻尼 / 轮胎抓地都用 WheeledVehicle 自己的)
    if (BareCar)
        return;

    // 弯道 = 轮胎抓地力 (不再直接给车身加转向扭矩：转多快交给轮胎和路面)
    _corneringGrip = Attr::CorneringGrip.ValueFromPoints(GetAppliedPoints(PanelStat::Cornering));
    ApplyTireGrip();

    // 玩家车：车重 / 角阻尼不改 (只在裸车上调，辅助模式跟着用)
    if (_keepBaseBody)
        return;

    // 车重固定 (BodyMassKg)，不跟稳定性走：轻车落地会像气球一样弹
    _vehicle->SetOverrideMass(true);
    _vehicle->SetMass(BodyMassKg);

    // 稳定性 = 容不容易失控 (角阻尼，被撞/颠簸时转得少) + 恢复时间 (ApplyStabilityAssist)
    _vehicle->SetAngularDamping(Attr::StabilityDamping.ValueFromPoints(stab));
}

// =====================================================================
// 加速度 (最高速度)
// =====================================================================

bool Racer::IsGrounded() const
{
    if (!_vehicle)
        return false;

    const int32 count = _vehicle->GetWheels().Count();
    for (int32 i = 0; i < count; i++)
    {
        WheeledVehicle::WheelState state;
        _vehicle->GetWheelState(i, state);
        if (!state.IsInAir)
            return true;
    }
    return false;
}

// 按油门时推力 a = (最高速度 - 车速) / SpeedAssistTime，越接近最高速度推得越少
// 超过最高速度时松油门 (限速)。裸车模式也生效
void Racer::ApplySpeedAssist(float throttle, float dt)
{
    if (!_vehicle || dt <= 0.0f)
        return;

    // 面板最高速度是显示车速，换回物理车速
    const float top = _topSpeedKmh * _speedCapMultiplier / GetWorldScale() * Attr::KmhToCms; // cm/s
    if (top <= 0.0f)
        return;

    const float forwardSpeed = _vehicle->GetForwardSpeed();
    if (forwardSpeed > top)
    {
        if (throttle > 0.0f)
            _vehicle->SetThrottle(0.0f);
        return;
    }

    if (throttle <= 0.0f || !IsGrounded())
        return;

    const float gap = top - Math::Max(forwardSpeed, 0.0f);
    const float dv = Math::Min(gap / Math::Max(SpeedAssistTime, 0.1f) * Math::Saturate(throttle) * dt, gap);
    if (dv > 0.0f)
        _vehicle->AddForce(_vehicle->GetTransform().GetForward() * dv, ForceMode::VelocityChange);
}

// =====================================================================
// 稳定性：失控 -> 恢复
//   恢复时间 T 由稳定性分数决定 (0 分 2 秒，99 分 0.25 秒)，失控的部分大约 T 秒回到正常
//   0. 防飞车 (所有车一样，和稳定性无关)：着地时按车速往路面压 (下压力)，空中重力加大
//   1. (已删) 落地限制往上的速度：会跟悬挂打架，反而更容易弹飞
//   2. 扶正：空中 (或地上翻车时) 把车身慢慢转回水平
//   3. 收住打转：撞到东西后，转得比弯道角速度还快的部分慢慢收回 (平时的甩尾、漂移不管)
// =====================================================================

void Racer::ApplyStabilityAssist(bool drifting, float dt)
{
    if (!_vehicle || dt <= 0.0f)
        return;

    if (StabilityDebugLog)
    {
        const bool groundedNow = IsGrounded();
        _debugLogTimer -= dt;
        if (groundedNow != _debugWasGrounded || _debugLogTimer <= 0.0f)
        {
            _debugLogTimer = 0.25f;
            const Vector3 v = _vehicle->GetLinearVelocity();
            const float tiltDeg = Math::Acos(Math::Clamp((float)Vector3::Dot(_vehicle->GetTransform().GetUp(), Vector3::Up), -1.0f, 1.0f)) / Attr::DegToRad;
            LOG(Info, "稳定性调试 {0}: {1} 向上速度 {2} cm/s 高度 {3} 倾斜 {4} 度 车重 {5} kg 恢复 {6} 秒 辅助 {7}",
                GetActor()->GetName(), groundedNow ? TEXT("着地") : TEXT("空中"), (float)v.Y, (float)_vehicle->GetPosition().Y,
                tiltDeg, _vehicle->GetMass(), _recoveryTime, StabilityAssist);
        }
        _debugWasGrounded = groundedNow;
    }

    const bool grounded = IsGrounded();
    const Vector3 up = _vehicle->GetTransform().GetUp();
    const Vector3 worldUp = Vector3::Up;

    // 0. 防飞车。用 VelocityChange × dt，跟加速 / 弯道辅助一样每帧算，和帧率无关。
    //    裸车模式也保留 (跟贴地一样)：高速试车时没有它会一直飞
    const float g = (float)Physics::GetGravity().Length(); // cm/s^2
    if (grounded)
    {
        // 下压力：沿车身向下 (斜坡、弯道上也是压向路面)，车速越快压得越重
        const float speedRatio = Math::Abs(_vehicle->GetForwardSpeed()) / (200.0f * Attr::KmhToCms);
        const float downG = Math::Min(DownforceG * speedRatio * speedRatio, DownforceMaxG);
        if (downG > 0.0f)
            _vehicle->AddForce(up * (-downG * g * dt), ForceMode::VelocityChange);
    }
    else if (AirGravityMultiplier > 1.0f)
    {
        // 空中多给 (倍数 - 1) 倍重力，落得快、不飘
        _vehicle->AddForce(worldUp * (-(AirGravityMultiplier - 1.0f) * g * dt), ForceMode::VelocityChange);
    }

    // 裸车模式：防飞车以外 (扶正、收住打转) 不加
    if (!StabilityAssist || BareCar)
        return;

    // 每秒收回 3/T：T 秒后剩下约 5%
    const float rate = 3.0f / Math::Max(_recoveryTime, 0.05f);
    const float blend = Math::Saturate(rate * dt);

    const Vector3 angular = _vehicle->GetAngularVelocity(); // rad/s
    Vector3 change = Vector3::Zero;

    // 2. 扶正：目标角速度 = 歪的角度 × 3/T，转回水平。
    //    贴地中不扶正 (贴地会把车身转到和路面平行，斜坡上两个打架)
    const float tilt = Math::Acos(Math::Clamp((float)Vector3::Dot(up, worldUp), -1.0f, 1.0f));
    if (!_hugActive && (!grounded || tilt > GroundTiltLimit * Attr::DegToRad))
    {
        Vector3 axis = Vector3::Cross(up, worldUp);
        const float length = (float)axis.Length();
        if (length > 0.0001f)
            axis = axis / length;
        else
            axis = _vehicle->GetTransform().GetForward(); // 正好朝上 (目标为 0) 或正好倒过来 (侧翻回来)

        // 只管绕水平轴的转动，偏航交给 3 和玩家
        const Vector3 tiltSpin = angular - worldUp * Vector3::Dot(angular, worldUp);
        change += (axis * (tilt * rate) - tiltSpin) * blend;
    }

    // 3. 收住打转：只在撞到东西之后 (恢复时间内)，平时转向甩尾 / 自然漂移不管
    if (_spinRecoverTimer > 0.0f)
        _spinRecoverTimer -= dt;
    if (grounded && !drifting && _spinRecoverTimer > 0.0f)
    {
        const float yawRate = (float)Vector3::Dot(angular, up);
        const float maxYaw = SpinRecoverMaxYawDegS * Attr::DegToRad;
        const float excess = Math::Abs(yawRate) - maxYaw;
        if (excess > 0.0f)
            change += up * (-Math::Sign(yawRate) * excess * blend);
    }

    if (!change.IsZero())
        _vehicle->AddTorque(change, ForceMode::VelocityChange);
}

// =====================================================================
// 技能状态
// =====================================================================

bool Racer::CanBeAffectedBy(Racer* source) const
{
    return source == this || !IsImmuneToSkills();
}

bool Racer::Silence(float seconds)
{
    if (IsImmuneToSkills())
        return false;
    _silenceTimer = Math::Max(_silenceTimer, seconds);
    return true;
}

void Racer::Phase(float seconds)
{
    if (!_vehicle || seconds <= 0.0f)
        return;
    if (_phaseTimer <= 0.0f)
        SetPhasedColliders(true);
    _phaseTimer = Math::Max(_phaseTimer, seconds);
}

// 车身碰撞体 (不含车轮和挂在车上的其他刚体)
void Racer::CollectBodyColliders(Actor* node, Array<Collider*>& out) const
{
    for (int32 i = 0; i < node->Children.Count(); i++)
    {
        Actor* child = node->Children[i];
        if (ScriptingObject::Cast<RigidBody>(child))
            continue;
        if (Collider* collider = ScriptingObject::Cast<Collider>(child))
            out.Add(collider);
        CollectBodyColliders(child, out);
    }
}

void Racer::SetPhasedColliders(bool phased)
{
    if (_tearingDown)
        return; // 车要被删掉了，改碰撞体会让引擎把它重新登记进车辆物理 (见 CheckTearingDown)
    if (phased)
    {
        if (!_vehicle)
            return;

        Array<Collider*> colliders;
        CollectBodyColliders(_vehicle, colliders);

        // 车轮用的碰撞体不能动，否则车会掉下去
        const auto& wheels = _vehicle->GetWheels();
        _phasedColliders.Clear();
        for (Collider* collider : colliders)
        {
            bool isWheel = false;
            for (const auto& wheel : wheels)
            {
                if (wheel.Collider.Get() == collider)
                {
                    isWheel = true;
                    break;
                }
            }
            if (isWheel || collider->GetIsTrigger())
                continue;
            collider->SetIsTrigger(true);
            _phasedColliders.Add(collider);
        }
    }
    else
    {
        for (Collider* collider : _phasedColliders)
        {
            if (collider)
                collider->SetIsTrigger(false);
        }
        _phasedColliders.Clear();
    }
}

void Racer::SetGripMultiplier(float multiplier)
{
    multiplier = Math::Clamp(multiplier, 0.05f, 2.0f);
    if (!_vehicle || _tearingDown)
        return; // 车要被删掉了不能改车轮 (见 CheckTearingDown)

    // 变化很小时不更新 (SetWheels 有开销)，但还原到 1 时一定要更新
    const bool restoring = multiplier == 1.0f && _gripMultiplier != 1.0f;
    if (!restoring && Math::Abs(multiplier - _gripMultiplier) < 0.02f)
        return;

    _gripMultiplier = multiplier;
    ApplyTireGrip();
}

void Racer::ApplyTireGrip()
{
    if (!_vehicle || _tearingDown)
        return; // 车要被删掉了不能改车轮 (见 CheckTearingDown)

    // 直接改车上的车轮数组再让它生效：游戏模块不能复制 Wheel (引擎没有导出它的序列化函数)
    auto& wheels = const_cast<Array<WheeledVehicle::Wheel>&>(_vehicle->GetWheels());

    // 第一次修改前记下原始摩擦 (OnEnable 会清空，重新记)
    if (_baseTireFriction.Count() != wheels.Count())
    {
        _baseTireFriction.Clear();
        for (const auto& wheel : wheels)
            _baseTireFriction.Add(wheel.TireFrictionScale);
    }

    const float scale = _corneringGrip * _gripMultiplier;
    bool changed = false;
    for (int32 i = 0; i < wheels.Count(); i++)
    {
        const float value = _baseTireFriction[i] * scale;
        if (Math::NotNearEqual(wheels[i].TireFrictionScale, value))
        {
            wheels[i].TireFrictionScale = value;
            changed = true;
        }
    }
    if (changed)
        ApplyWheels(_vehicle);
}

// Flax 1.12 的坑：SetWheels 在只改数值时走 PhysicsBackend::UpdateVehicleWheels，它按 *数组顺序*
// 把车轮数据写进 PhysX；但 PhysX 里的车轮是创建车辆时按前后 (车轮碰撞体的本地 Z 从大到小) 重新排过序的。
// 数组顺序和排序后的不一样时，数据会写到别的轮子上：后轮的抓地力写到前轮、转向角写到后轮……车会乱转。
// 所以：数组已经是从前到后 (Z 严格从大到小) 排好的 -> SetWheels (保留车轮转速等状态)；
//       否则整车重建 (Setup 会重新排序，数据跟着正确的轮子走)
void Racer::ApplyWheels(WheeledVehicle* vehicle)
{
    if (!vehicle)
        return;
    const auto& wheels = vehicle->GetWheels();
    bool sorted = true;
    float lastZ = MAX_float;
    for (const auto& wheel : wheels)
    {
        Collider* collider = wheel.Collider.Get();
        if (!collider || collider->GetParent() != vehicle || collider->GetIsTrigger())
        {
            sorted = false;
            break;
        }
        const float z = (float)collider->GetLocalPosition().Z;
        if (!(z < lastZ))
        {
            sorted = false;
            break;
        }
        lastZ = z;
    }

    if (sorted)
        vehicle->SetWheels(wheels);
    else if (vehicle->IsDuringPlay() && vehicle->IsActiveInHierarchy())
        vehicle->Setup();
    // 其他情况：改动留在数组里，车下次创建时会用上
}

// =====================================================================
// 碰撞
// =====================================================================

void Racer::BindCollisionEvents(bool bind)
{
    if (Actor* self = GetActor())
        BindCollidersRecursive(self, bind);
}

void Racer::BindCollidersRecursive(Actor* node, bool bind)
{
    for (int32 i = 0; i < node->Children.Count(); i++)
    {
        Actor* child = node->Children[i];

        // 子物体是另一个刚体（挂件等）时不算车身
        if (ScriptingObject::Cast<RigidBody>(child))
            continue;

        if (Collider* collider = ScriptingObject::Cast<Collider>(child))
        {
            if (bind)
                collider->CollisionEnter.Bind<Racer, &Racer::OnRacerCollisionEnter>(this);
            else
                collider->CollisionEnter.Unbind<Racer, &Racer::OnRacerCollisionEnter>(this);
        }

        BindCollidersRecursive(child, bind);
    }
}

// 只在 PhysX 报告"开始接触"时调用，不是每帧
void Racer::OnRacerCollisionEnter(const Collision& collision)
{
    PhysicsColliderActor* other = collision.OtherActor;
    RigidBody* otherBody = other ? other->GetAttachedRigidBody() : nullptr;

    // 忽略自己的碰撞体
    if (otherBody && otherBody == _vehicle)
        return;

    // 同一个物体：有刚体按刚体算，没有按碰撞体算
    Actor* key = otherBody ? (Actor*)otherBody : (Actor*)other;
    const float now = Time::GetGameTime();

    // 同一次撞击会因"多个碰撞体两两接触"或"撞上瞬间弹开又贴上"报多次 Enter，
    // 冷却时间内同一个物体只算第一次
    if (key == _lastHitKey && now - _lastHitTime < CollisionCooldown)
        return;

    _lastHitKey = key;
    _lastHitTime = now;

    _lastHitActor = other;
    _lastHitRacer = otherBody ? otherBody->GetScript<Racer>() : nullptr;
    _lastHitVelocity = collision.GetRelativeVelocity();

    // 稳定性：真正撞上去 = 失控，接下来恢复时间内收住打转。
    // 擦地、碾过石板缝这种不算 (以前算，窄路上车身一直在擦，转向一直被限)：
    // 看沿接触面法线方向的相对速度 (垂直撞上去多快)
    float impactSpeed = (float)_lastHitVelocity.Length();
    if (collision.ContactsCount > 0)
    {
        impactSpeed = 0.0f;
        for (int32 i = 0; i < collision.ContactsCount; i++)
            impactSpeed = Math::Max(impactSpeed, Math::Abs((float)Vector3::Dot(_lastHitVelocity, collision.Contacts[i].Normal)));
    }
    if (_lastHitRacer || impactSpeed >= SpinRecoverMinImpactKmh * Attr::KmhToCms)
        _spinRecoverTimer = _recoveryTime;

    onCollided();
}

// 默认：面板分数模式下撞到赛车，按抗撞分数损失车速
void Racer::onCollided()
{
    if (!UsePanelPoints || !_vehicle || !GetLastHitRacer())
        return;

    const float relativeKmh = (float)_lastHitVelocity.Length() / Attr::KmhToCms * GetWorldScale(); // 显示车速
    const float loss = Attr::CollisionSpeedLoss(relativeKmh, GetPanelPoints(PanelStat::Resistance));
    _vehicle->SetLinearVelocity(_vehicle->GetLinearVelocity() * (1.0f - loss));
}
