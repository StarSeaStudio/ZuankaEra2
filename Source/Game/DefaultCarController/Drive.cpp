#include "Drive.h"
#include "Engine/Physics/Actors/WheeledVehicle.h"
#include "Engine/Core/Log.h"
#include "Engine/Core/Math/Math.h"
#include "Engine/Audio/AudioSource.h"
#include "Engine/Content/Content.h"
#include "Engine/Engine/Globals.h"
#include "Engine/Engine/Engine.h"
#include "Engine/Engine/Time.h"
#include "Engine/Input/Input.h"
#include "Engine/Physics/Colliders/Collider.h"
#include "../MapleQController/AttributeCurve.h"
#include "../Save/SaveGame.h"

namespace
{
    constexpr float KmhToCms = 27.7778f; // km/h -> cm/s
}

const Char* Drive::TurningGearsSaveKey = TEXT("turning_gears");

Drive::Drive(const SpawnParams& params)
    : Racer(params)
{
    _tickUpdate = true;
    // 辅助模式和裸车是同一辆车：面板分数不改车重 / 角阻尼
    _keepBaseBody = true;
}

// =====================================================================
// 生命周期
// =====================================================================

void Drive::OnEnable()
{
    actor = ScriptingObject::Cast<WheeledVehicle>(GetActor());

    if (!actor)
    {
        LOG(Warning, "找不到车");
        return;
    }

    LOG(Info, "Drive script enabled");

    // 手动挡：关掉引擎的自动换挡 (OnDisable 时还原)
    _gearboxChanged = false;
    _reverseAsBrakeChanged = false;
    if (ManualGearbox)
    {
        SetAutoGear(false);

        // 手动挡要关掉车上的「倒车当刹车」(UseReverseAsBrake)：开着的时候 Flax 看到
        // 「正油门 + 不在前进挡」会自动切回 1 挡、把油门清零，按 S 倒车就变成挂 1 挡慢慢往前溜
        _originalReverseAsBrake = actor->UseReverseAsBrake;
        actor->UseReverseAsBrake = false;
        _reverseAsBrakeChanged = true;
    }

    // 转向档位：读调整界面的开关，开局在 3 档
    int32 gearsOn = 0;
    SaveGame::LoadValue(TurningGearsSaveKey, gearsOn);
    _turningGearsEnabled = gearsOn != 0;
    _turningGear = 3;

    // 面板分数 / 碰撞 / 技能状态 (面板分数模式会在这里换算一次)
    Racer::OnEnable();

    // 手刹只锁后轮 (裸车模式也开：这是操作问题，不是辅助)
    ApplyHandlingFixes();

    // 开局灵能
    _energy = GetMaxEnergy() * Math::Saturate(StartEnergyPercent / 100.0f);

    // 编辑器里没选声音就不放声音
    if (EngineSound && !audioSource)
    {
        audioSource = New<AudioSource>();
        audioSource->Clip = EngineSound;
        audioSource->SetIsLooping(true);
        audioSource->SetVolume(EngineVolume);
        audioSource->SetParent(GetActor(), false);
        audioSource->Play();
    }
}

void Drive::OnDisable()
{
    CheckTearingDown();
    ReleaseInputs();

    // 车要被删掉 / 场景卸载时不还原：这时改车轮会让引擎崩溃 (见 Racer::CheckTearingDown)
    if (!_tearingDown)
    {
        if (_gearboxChanged)
            SetAutoGear(_originalAutoGear);
        if (_reverseAsBrakeChanged && actor)
            actor->UseReverseAsBrake = _originalReverseAsBrake;
        _reverseAsBrakeChanged = false;

        // 手刹拉着时被禁用：把差速器改回四驱
        if (_rearDisconnected && actor)
        {
            auto differential = actor->GetDifferential();
            differential.Type = _handbrakeDiffType;
            actor->SetDifferential(differential);
        }

        // 先还原操控修正，再让 Racer 还原面板分数改过的东西
        RestoreHandlingFixes();
    }

    // 还原面板分数改过的车身数据、解除碰撞绑定
    Racer::OnDisable();
    _rearDisconnected = false;

    if (audioSource)
    {
        audioSource->Stop();
        audioSource->DeleteObject();
        audioSource = nullptr;
    }

    actor = nullptr;
}

void Drive::OnUpdate()
{
    if (!actor)
        return;

    const float dt = Time::GetDeltaTime();

    UpdateRacer(dt);
    HandleKeyboard();
    HandleGearKeys();
    HandleShiftKeys();

    // 四驱车拉手刹：断开后轴 (临时改前驱)
    UpdateHandbrakeDrive();

    // 拉手刹时断油：不然后轮被发动机推着转，手刹只锁得住前轮，车直着往前推
    // (speed 不清零，松开手刹下一帧按着 W 就接着给油)
    // 低速时不断油：不然按着 W + 空格车就停在原地爬
    // 四驱已断开后轴时不断油：油门只给前轮，正好用来把车头拽进弯
    if (isDrifting && HandbrakeCutsThrottle && !_rearDisconnected
        && Math::Abs(actor->GetForwardSpeed()) > HandbrakeCutThrottleMinKmh * KmhToCms)
        actor->SetThrottle(0.0f);

    // 牵引力控制 (机娘辅助)：驱动轮空转就收油
    ApplyTractionControl(dt);

    // 松开油门
    if (speed > 0.0f && !IsHeld(lastForwardFrame))
    {
        speed = 0.0f;
        actor->SetThrottle(speed);
    }

    // 松开倒车
    if (speed < 0.0f && !IsHeld(lastBackwardFrame))
    {
        speed = 0.0f;
        actor->SetThrottle(speed);
    }

    // 松开刹车
    if (isBraking && !IsHeld(lastBrakeFrame))
    {
        isBraking = false;
        actor->SetBrake(0.0f);
    }

    // 松开转向键，方向盘逐渐回正
    if (TurnedAngle != 0.0f && !IsHeld(lastTurnFrame))
    {
        // TurnedAngle = Math::MoveTowards(TurnedAngle, 0.0f, SteerReturnSpeed * dt);
        TurnedAngle -= Math::Clamp(TurnedAngle, -SteerReturnSpeed * dt, SteerReturnSpeed * dt);
        ApplySteering();
    }

    // 松开漂移键
    if (isDrifting && !IsHeld(lastDriftFrame))
    {
        StopDrift();
    }

    // 防拖滑：松油门时后轮被发动机拖死就补油
    ApplyEngineDragControl(dt);

    // 面板分数: 加速度 (最高速度)。弯道 = 轮胎抓地力，在 ApplyPanelPoints 里写进车轮，不用每帧处理
    if (UsePanelPoints)
    {
        // 拉着手刹 (按住漂移键) 时加速辅助不推：不然按着 W 拉手刹车也不减速、甩不起来
        ApplySpeedAssist(isDrifting ? 0.0f : speed, dt);
        ApplyStabilityAssist(isDrifting, dt);
    }

    // 防打转：车身和行驶方向夹角太大时收住 (裸车模式只算夹角给日志用，不收)
    ApplySpinGuard(dt);

    // 集气：漂移时获得灵能，车速越快越多 (显示车速 100 km/h 以上满额)
    if (isDrifting)
    {
        const float speedFactor = Math::Saturate(Math::Abs(actor->GetForwardSpeed()) * GetWorldScale() / (100.0f * KmhToCms));
        AddEnergy(collectGas * speedFactor * dt);
    }

    // 累计行驶距离 (cm)
    Mileage +=Math::Abs(actor->GetForwardSpeed()) * dt;

    // 调试日志：每 0.25 秒一行 (查车速上不去、挡位、加速辅助有没有在推)
    //   勾 Drive 的 Debug Log 或者 稳定性 -> 调试日志 都会打印
    //   按键一有变化 (按下 / 松开) 也马上打一行，用来对「延迟」「反向」的时间点
    if (DebugLog || StabilityDebugLog)
    {
        const int32 keys = (Input::GetKey(KeyboardKeys::A) ? 1 : 0) | (Input::GetKey(KeyboardKeys::D) ? 2 : 0)
            | (Input::GetKey(KeyboardKeys::W) ? 4 : 0) | (Input::GetKey(KeyboardKeys::S) ? 8 : 0)
            | (Input::GetKey(KeyboardKeys::Spacebar) ? 16 : 0);
        const bool keysChanged = keys != _debugKeys;
        _debugKeys = keys;
        _debugLogTimer -= dt;
        if (keysChanged || _debugLogTimer <= 0.0f)
        {
            _debugLogTimer = 0.25f;
            int32 grounded = 0;
            const int32 wheelCount = actor->GetWheels().Count();
            for (int32 i = 0; i < wheelCount; i++)
            {
                WheeledVehicle::WheelState state;
                actor->GetWheelState(i, state);
                if (!state.IsInAir)
                    grounded++;
            }
            const float assistKmh = UsePanelPoints ? GetTopSpeedKmh() * GetSpeedCapMultiplier() / GetWorldScale() : 0.0f;
            LOG(Info,
                "车速调试 {0}: 车头方向 {1} km/h 实际 {2} km/h | 加速辅助目标 {3} km/h (面板分数 {4} 裸车 {5}) | 着地 {6}/{7} 轮 | 挡位 {8}->{9} 转速 {10}/{11} | 油门输入 {12} 实际 {13} 刹车 {14} 手刹 {15} | 贴地 {16}",
                GetActor()->GetName(),
                actor->GetForwardSpeed() / KmhToCms,
                (float)actor->GetLinearVelocity().Length() / KmhToCms,
                assistKmh, UsePanelPoints, BareCar,
                grounded, wheelCount,
                actor->GetCurrentGear(), actor->GetTargetGear(),
                actor->GetEngineRotationSpeed(), actor->GetEngine().MaxRotationSpeed,
                speed, actor->GetThrottle(), actor->GetBrake(), actor->GetHandbrake(),
                IsGroundHugging());

            // 转向：输入 -> 车轮实际转角、前后轮打滑、路面摩擦、车身转得多快 (查「打到底不转」)
            float frontSteer = 0.0f, frontLat = 0.0f, frontLong = 0.0f, rearLat = 0.0f, rearLong = 0.0f, friction = 0.0f;
            int32 frontAir = 0, frontCount = 0, rearCount = 0;
            for (int32 i = 0; i < wheelCount; i++)
            {
                const auto& wheel = actor->GetWheels()[i];
                WheeledVehicle::WheelState state;
                actor->GetWheelState(i, state);
                friction = Math::Max(friction, state.TireFriction);
                if (wheel.MaxSteerAngle > 0.0f)
                {
                    frontCount++;
                    frontSteer = Math::Abs(state.SteerAngle) > Math::Abs(frontSteer) ? state.SteerAngle : frontSteer;
                    frontLat = Math::Max(frontLat, Math::Abs(state.LateralSlip));
                    frontLong = Math::Max(frontLong, Math::Abs(state.LongitudinalSlip));
                    if (state.IsInAir)
                        frontAir++;
                }
                else
                {
                    rearCount++;
                    rearLat = Math::Max(rearLat, Math::Abs(state.LateralSlip));
                    rearLong = Math::Max(rearLong, Math::Abs(state.LongitudinalSlip));
                }
            }
            const float yawDegS = (float)Vector3::Dot(actor->GetAngularVelocity(), actor->GetTransform().GetUp()) / Attr::DegToRad;
            String keysText;
            if (keys & 1) keysText += TEXT("A ");
            if (keys & 2) keysText += TEXT("D ");
            if (keys & 4) keysText += TEXT("W ");
            if (keys & 8) keysText += TEXT("S ");
            if (keys & 16) keysText += TEXT("空格 ");
            if (keysText.IsEmpty()) keysText = TEXT("无");
            LOG(Info,
                "转向调试: 按键 [{13}] 方向盘输入 {0} (档位倍率 {1}, 给车 {14}) -> 前轮实际转角 {2} 度 | 前轮离地 {3}/{4} | 打滑 前 侧{5} 纵{6} 后 侧{7} 纵{8} | 路面摩擦 {9} | 车身转动 {10} 度/秒 | 侧滑角 {11} 度 | 角阻尼 {12} | 帧时间 {15} ms",
                TurnedAngle, GetSteerScale(), frontSteer, frontAir, frontCount,
                frontLat, frontLong, rearLat, rearLong, friction, yawDegS, GetDriftAngle(), actor->GetAngularDamping(),
                keysText, actor->GetSteering(), dt * 1000.0f);
        }
    }
}

// =====================================================================
// 输入
// =====================================================================

bool Drive::IsHeld(uint64 lastFrame)
{
    // lastFrame == 0 表示从未按下过
    return lastFrame != 0 && Engine::FrameCount - lastFrame <= 1;
}

void Drive::HandleKeyboard()
{
    if (Input::GetKey(KeyboardKeys::W))
        OnForwardKeyPressed();

    // S: 向前行驶时刹车，停下后倒车
    if (Input::GetKey(KeyboardKeys::S))
        OnBrakePedalPressed();

    if (Input::GetKey(KeyboardKeys::A))
        OnTurnLeftKeyPressed();

    if (Input::GetKey(KeyboardKeys::D))
        OnTurnRightKeyPressed();

    if (Input::GetKey(KeyboardKeys::Spacebar))
        OnDriftKeyPressed();
}

void Drive::OnBrakePedalPressed()
{
    if (!actor)
        return;
    if (actor->GetForwardSpeed() > BackwardSwitchSpeedKmh * KmhToCms)
        OnBrakeKeyPressed();
    else
        OnBackwardKeyPressed();
}

void Drive::OnForwardKeyPressed()
{
    if (!actor)
        return;

    lastForwardFrame = Engine::FrameCount;

    // 从倒档切回前进档 (UseReverseAsBrake 关闭时需要手动换档)
    // 手动挡在空挡 / 倒挡时按 W，直接挂 1 挡起步
    if (ManualGearbox ? actor->GetTargetGear() <= 0 : (!actor->UseReverseAsBrake && actor->GetTargetGear() < 0))
        actor->SetTargetGear(1);

    speed = Math::Clamp(speed + Acceleration * Time::GetDeltaTime() * 60.0f, 0.0f, 1.0f);
    actor->SetThrottle(speed);
}

void Drive::OnBackwardKeyPressed()
{
    if (!actor)
        return;

    lastBackwardFrame = Engine::FrameCount;

    const float maxThrottle = Math::Saturate(BackwardMaxThrottle);
    speed = Math::Clamp(speed - Acceleration * Time::GetDeltaTime() * 60.0f, -maxThrottle, 0.0f);

    if (actor->UseReverseAsBrake && !ManualGearbox)
    {
        // 负油门 = 倒车 (speed 这时是负的)
        actor->SetThrottle(speed);
    }
    else
    {
        // 真实模式：挂倒档 + 正油门
        if (actor->GetTargetGear() >= 0)
            actor->SetTargetGear(-1);
        actor->SetThrottle(-speed);
    }
}

void Drive::OnTurnLeftKeyPressed()
{
    if (!actor)
        return;

    lastTurnFrame = Engine::FrameCount;

    TurnedAngle = Math::Clamp(TurnedAngle - TurnSpeed * Time::GetDeltaTime() * 60.0f, -1.0f, 1.0f);
    ApplySteering();
}

void Drive::OnTurnRightKeyPressed()
{
    if (!actor)
        return;

    lastTurnFrame = Engine::FrameCount;

    TurnedAngle = Math::Clamp(TurnedAngle + TurnSpeed * Time::GetDeltaTime() * 60.0f, -1.0f, 1.0f);
    ApplySteering();
}

// =====================================================================
// 转向档位: 1 档 33% / 2 档 66% / 3 档 100% (倍率在编辑器 "转向档位" 里改)
// 方向盘打满时的转向 = 倍率；漂移甩尾速度也乘倍率 (GearAffectsDrift)
// =====================================================================

float Drive::GetSteerScale() const
{
    if (!_turningGearsEnabled)
        return 1.0f;
    switch (_turningGear)
    {
    case 1: return Math::Saturate(Gear1Scale);
    case 2: return Math::Saturate(Gear2Scale);
    default: return Math::Saturate(Gear3Scale);
    }
}

void Drive::SetTurningGear(int32 gear)
{
    if (!_turningGearsEnabled)
        return;
    gear = Math::Clamp(gear, 1, 3);
    if (gear == _turningGear)
        return;
    _turningGear = gear;
    ApplySteering();
    if (DebugLog)
        LOG(Info, "Turning gear: {0}", _turningGear);
}

void Drive::HandleGearKeys()
{
    if (!_turningGearsEnabled || !CanUseGearKeys())
        return;
    if (Input::GetKeyDown(Gear1Key))
        SetTurningGear(1);
    else if (Input::GetKeyDown(Gear2Key))
        SetTurningGear(2);
    else if (Input::GetKeyDown(Gear3Key))
        SetTurningGear(3);
}

// =====================================================================
// 操控修正
//   手刹只锁后轮：前轮锁死 = 前轮没有侧向抓地，方向打满车也直着推 (日志里前轮纵向打滑 0.99)
//   (方向盘延迟另在车的 Drive Control 里改：Rise Rate Steer 10、Fall Rate Steer 15，默认 2.5/5 要 0.3~0.4 秒)
// =====================================================================

void Drive::ApplyHandlingFixes()
{
    if (!actor || _handlingApplied)
        return;
    _handlingApplied = true;

    // 方向盘速度 (Drive Control 的 Rise/Fall Rate Steer) 只能在车的属性里改：
    // Flax 没把 DriveControlSettings 导出给游戏模块，C++ 这边复制它会链接失败

    _originalHandbrakeTorque.Clear();
    if (RearHandbrakeOnly)
    {
        // 能转向的轮 = 前轮
        auto& wheels = const_cast<Array<WheeledVehicle::Wheel>&>(actor->GetWheels());
        bool changed = false;
        for (auto& wheel : wheels)
        {
            _originalHandbrakeTorque.Add(wheel.MaxHandBrakeTorque);
            if (!Math::IsZero(wheel.MaxSteerAngle) && wheel.MaxHandBrakeTorque > 0.0f)
            {
                wheel.MaxHandBrakeTorque = 0.0f;
                changed = true;
            }
        }
        if (changed)
            ApplyWheels(actor);
        else
            _originalHandbrakeTorque.Clear();
    }
}

void Drive::RestoreHandlingFixes()
{
    if (!actor || !_handlingApplied)
        return;
    _handlingApplied = false;

    auto& wheels = const_cast<Array<WheeledVehicle::Wheel>&>(actor->GetWheels());
    if (_originalHandbrakeTorque.Count() > 0 && _originalHandbrakeTorque.Count() == wheels.Count())
    {
        for (int32 i = 0; i < wheels.Count(); i++)
            wheels[i].MaxHandBrakeTorque = _originalHandbrakeTorque[i];
        ApplyWheels(actor);
    }
    _originalHandbrakeTorque.Clear();
}

void Drive::ApplySpinGuard(float dt)
{
    _driftAngleDeg = 0.0f;
    if (!actor || dt <= 0.0f)
        return;

    const Transform transform = actor->GetTransform();
    const Vector3 up = transform.GetUp();
    const Vector3 forward = transform.GetForward();

    // 只看贴着路面的速度
    Vector3 velocity = actor->GetLinearVelocity();
    velocity -= up * Vector3::Dot(velocity, up);
    const float speed = (float)velocity.Length();
    if (speed < 15.0f * KmhToCms)
        return;

    // 倒车时不管
    if (actor->GetCurrentGear() < 0)
        return;

    const Vector3 direction = velocity / speed;
    // 夹角：从行驶方向转到车头方向，绕车身向上轴，带正负
    const float angle = Math::Atan2((float)Vector3::Dot(Vector3::Cross(direction, forward), up),
                                    (float)Vector3::Dot(direction, forward));
    _driftAngleDeg = angle / Attr::DegToRad;

    if (BareCar || MaxDriftAngle <= 0.0f || SpinGuardStrength <= 0.0f)
        return;

    // 拉着手刹 = 玩家想甩，允许甩得更大 (HandbrakeMaxDriftAngle)；超过了照样收，不然后轮一锁就原地转圈
    // (15 km/h 以下上面已经不管了，低速原地掉头不受影响)
    const float limit = isDrifting ? Math::Max(HandbrakeMaxDriftAngle, MaxDriftAngle) : MaxDriftAngle;
    if (limit >= 180.0f)
        return;
    const float excess = Math::Abs(_driftAngleDeg) - limit;
    if (excess <= 0.0f)
        return;

    // 只收回让夹角继续变大的转动；反打 (往回转) 不管
    const float yawRate = (float)Vector3::Dot(actor->GetAngularVelocity(), up);
    if (Math::Sign(yawRate) != Math::Sign(angle))
        return;

    // 超得越多收得越快 (超 10 度 = 满力度)
    const float blend = Math::Saturate(SpinGuardStrength * Math::Saturate(excess / 10.0f) * dt);
    actor->AddTorque(up * (-yawRate * blend), ForceMode::VelocityChange);
}

// 牵引力控制 (机娘辅助，裸车不开)：踩着油门时轮子比路面转得快太多 = 空转，按超出的多少收油，
// 不滑了再慢慢把油给回去 (约 0.5 秒)。低挡扭矩大、猛踩油门原地烧胎甩尾的情况由它收住
void Drive::ApplyTractionControl(float dt)
{
    if (BareCar || !TractionControl || speed <= 0.0f || isDrifting || dt <= 0.0f)
    {
        _tractionScale = 1.0f;
        return;
    }

    // 纵向打滑是正的 = 轮子比路面快 (不驱动的轮不会正打滑，所以四驱 / 后驱都直接看全部轮)
    float spin = 0.0f;
    const int32 wheelCount = actor->GetWheels().Count();
    for (int32 i = 0; i < wheelCount; i++)
    {
        WheeledVehicle::WheelState state;
        actor->GetWheelState(i, state);
        if (!state.IsInAir)
            spin = Math::Max(spin, state.LongitudinalSlip);
    }

    if (spin > TractionSlipLimit)
        _tractionScale = Math::Max(_tractionScale - (spin - TractionSlipLimit) * 10.0f * dt, 0.1f);
    else
        _tractionScale = Math::Min(_tractionScale + 2.0f * dt, 1.0f);

    if (_tractionScale < 1.0f)
        actor->SetThrottle(speed * _tractionScale);
}

// 防拖滑 (MSR)：只在 没踩油 / 没刹车 / 没拉手刹 / 前进挡往前跑 时介入，
// 这时候后轮变慢只可能是发动机在拖。后轮比路面慢得多就补油，恢复了就慢慢收油
void Drive::ApplyEngineDragControl(float dt)
{
    const bool active = EngineDragControl && speed == 0.0f && !isBraking && !isDrifting
        && actor->GetCurrentGear() > 0 && actor->GetForwardSpeed() > 20.0f * KmhToCms;
    if (!active)
    {
        if (_dragThrottle > 0.0f)
        {
            _dragThrottle = 0.0f;
            if (speed == 0.0f)
                actor->SetThrottle(0.0f);
        }
        return;
    }

    // 后轮 (不转向的轮) 被拖慢了多少：纵向打滑是负的 = 轮子比路面慢
    float lockSlip = 0.0f, rearLatSlip = 0.0f;
    const int32 wheelCount = actor->GetWheels().Count();
    for (int32 i = 0; i < wheelCount; i++)
    {
        if (!Math::IsZero(actor->GetWheels()[i].MaxSteerAngle))
            continue;
        WheeledVehicle::WheelState state;
        actor->GetWheelState(i, state);
        if (!state.IsInAir)
        {
            lockSlip = Math::Max(lockSlip, -state.LongitudinalSlip);
            rearLatSlip = Math::Max(rearLatSlip, Math::Abs(state.LateralSlip));
        }
    }

    // 车尾已经在横着滑：这时补油只会让后轮空转、把侧向抓地也吃掉，车直接转圈
    // (日志：松开 W+A 后 油门输入 0 实际 1，后轮侧滑 0.07 -> 0.38 -> 1.0，侧滑角甩到 70 度)
    // 横滑时轮子"比路面慢"是侧着走造成的，不是发动机在拖，立刻收油
    if (rearLatSlip > EngineDragMaxLateralSlip)
    {
        _dragThrottle = 0.0f;
        actor->SetThrottle(0.0f);
        return;
    }

    // 打滑超过阈值越多补油越快，低于阈值慢慢收 (完全不滑时大约 0.3 秒收完)
    _dragThrottle = Math::Saturate(_dragThrottle + (lockSlip - EngineDragSlipLimit) * 20.0f * dt);
    actor->SetThrottle(_dragThrottle);
}

// =====================================================================
// 变速箱：手动挡用 升挡键 / 降挡键 (默认 Shift / Ctrl，备用 X / Z：中文输入法会吃掉 Shift)
// 停车按 S 自动挂倒挡、按 W 自动挂 1 挡，起步不用自己换
// =====================================================================

void Drive::SetAutoGear(bool autoGear)
{
    if (!actor)
        return;
    auto gearbox = actor->GetGearbox();
    if (!_gearboxChanged)
    {
        _originalAutoGear = gearbox.AutoGear;
        _gearboxChanged = true;
    }
    if (gearbox.AutoGear == autoGear)
        return;
    gearbox.AutoGear = autoGear;
    actor->SetGearbox(gearbox);
}

void Drive::ShiftUp()
{
    if (!actor || !ManualGearbox)
        return;
    const int32 gear = actor->GetTargetGear();
    if (gear < GetGearCount())
        actor->SetTargetGear(gear + 1);
    if (DebugLog)
        LOG(Info, "升挡: {0} -> {1} (共 {2} 挡)", gear, actor->GetTargetGear(), GetGearCount());
}

void Drive::ShiftDown()
{
    if (!actor || !ManualGearbox)
        return;
    const int32 gear = actor->GetTargetGear();
    // 车还在往前跑时不许直接挂倒挡
    if (gear <= 0 && actor->GetForwardSpeed() > BackwardSwitchSpeedKmh * KmhToCms)
        return;
    if (gear > -1)
        actor->SetTargetGear(gear - 1);
    if (DebugLog)
        LOG(Info, "降挡: {0} -> {1}", gear, actor->GetTargetGear());
}

void Drive::HandleShiftKeys()
{
    if (!ManualGearbox)
        return;
    if (Input::GetKeyDown(ShiftUpKey) || Input::GetKeyDown(ShiftUpKeyAlt))
        ShiftUp();
    else if (Input::GetKeyDown(ShiftDownKey) || Input::GetKeyDown(ShiftDownKeyAlt))
        ShiftDown();
}

void Drive::ApplySteering()
{
    if (actor)
        actor->SetSteering(TurnedAngle * GetSteerScale());
}

void Drive::OnBrakeKeyPressed()
{
    if (!actor)
        return;

    lastBrakeFrame = Engine::FrameCount;

    isBraking = true;
    actor->SetBrake(BrakeStrength);
}

void Drive::OnDriftKeyPressed()
{
    if (!actor)
        return;

    lastDriftFrame = Engine::FrameCount;

    // 车速不足时不允许漂移
    if (Math::Abs(actor->GetForwardSpeed()) <= DriftMinSpeedKmh * KmhToCms)
    {
        StopDrift();
        return;
    }

    isDrifting = true;
    actor->SetHandbrake(1.0f);

    // 裸车模式：空格只是手刹，不额外甩尾
    if (BareCar)
        return;

    const float direction = Math::Sign(TurnedAngle);
    if (direction == 0.0f)
        return;

    const Vector3 up = actor->GetTransform().GetUp();

    // 物理角速度单位为 rad/s
    const float yawRate = (float)Vector3::Dot(actor->GetAngularVelocity(), up);
    const float signedYawRate = direction * yawRate;

    // 转向档位也限制漂移甩尾 (低档 = 甩得慢、甩得少)
    const float driftScale = GearAffectsDrift ? GetSteerScale() : 1.0f;
    const float remaining = Math::Max(DriftMaxYawRate * driftScale - signedYawRate, 0.0f);

    const float yawChange = Math::Min(
        DriftSpeed * driftScale * Time::GetDeltaTime(),
        remaining
    );

    if (yawChange > 0.0f)
    {
        // VelocityChange 忽略质量；想让重车更难甩尾可改为 ForceMode::Force 并调大 DriftSpeed
        actor->AddTorque(up * (direction * yawChange), ForceMode::VelocityChange);
    }
}

void Drive::StopDrift()
{
    if (!isDrifting)
        return;

    isDrifting = false;

    if (actor)
        actor->SetHandbrake(0.0f);

    // 松开手刹：后轴接回去
    UpdateHandbrakeDrive();
}

// 四驱手刹断开后轴：真拉力车拉液压手刹会断开通往后轴的离合，后轮锁死、前轮照样有动力
// Flax 没法只断后轴，就在手刹拉着时把差速器临时换成同类型的前驱版本，松开再换回来
void Drive::UpdateHandbrakeDrive()
{
    if (!actor)
        return;
    // 车要被删掉时不碰车 (见 Racer::CheckTearingDown)
    if (_tearingDown)
    {
        _rearDisconnected = false;
        return;
    }

    const bool want = isDrifting && HandbrakeDisconnectsRear;
    if (want == _rearDisconnected)
        return;

    auto differential = actor->GetDifferential();
    if (want)
    {
        WheeledVehicle::DifferentialTypes front = WheeledVehicle::DifferentialTypes::LimitedSlipFrontDrive;
        if (differential.Type == WheeledVehicle::DifferentialTypes::LimitedSlip4W)
            front = WheeledVehicle::DifferentialTypes::LimitedSlipFrontDrive;
        else if (differential.Type == WheeledVehicle::DifferentialTypes::Open4W)
            front = WheeledVehicle::DifferentialTypes::OpenFrontDrive;
        else
            return; // 不是四驱 (后驱 / 前驱)：不用断
        _handbrakeDiffType = differential.Type;
        differential.Type = front;
        actor->SetDifferential(differential);
        _rearDisconnected = true;
    }
    else
    {
        differential.Type = _handbrakeDiffType;
        actor->SetDifferential(differential);
        _rearDisconnected = false;
    }
    if (DebugLog)
        LOG(Info, "四驱手刹: {0}", _rearDisconnected ? TEXT("断开后轴 (前驱)") : TEXT("接回四驱"));
}

void Drive::ReleaseInputs()
{
    if (actor)
    {
        actor->ClearInput();
        actor->SetHandbrake(0.0f);
    }

    speed = 0.0f;
    TurnedAngle = 0.0f;

    isBraking = false;
    isDrifting = false;

    lastForwardFrame = 0;
    lastBackwardFrame = 0;
    lastTurnFrame = 0;
    lastBrakeFrame = 0;
    lastDriftFrame = 0;
}

// =====================================================================
// 物理同步
// =====================================================================

// =====================================================================
// 面板分数 -> 这辆车自己的字段 (曲线见 MapleQController/AttributeCurve.h)
// =====================================================================

void Drive::ApplyPanelPoints()
{
    // 引擎转速 / 最高速度 / 弯道 (玩家车不改车重和角阻尼，见 _keepBaseBody)
    Racer::ApplyPanelPoints();

    const float drift = GetAppliedPoints(PanelStat::Drift);

    // 漂移
    DriftMaxYawRate = Attr::DriftMaxYawRate.ValueFromPoints(drift) * Attr::DegToRad; // rad/s
    DriftSpeed      = Attr::DriftYawAccel.ValueFromPoints(drift);                    // rad/s^2

    // 集气 / 抗撞 / 续航
    collectGas          = Attr::CollectGas.ValueFromPoints(GetAppliedPoints(PanelStat::CollectGas)); // 灵能/s
    CollisionResistance = GetAppliedPoints(PanelStat::Resistance);                                    // 抗撞直接存分数
    Endurance           = Attr::Endurance.ValueFromPoints(GetAppliedPoints(PanelStat::Endurance));   // 最大灵能
    _energy = Math::Min(_energy, GetMaxEnergy());

}

// =====================================================================
// 灵能
// =====================================================================

void Drive::AddEnergy(float amount)
{
    _energy = Math::Clamp(_energy + amount, 0.0f, GetMaxEnergy());
}

bool Drive::TrySpendEnergy(float amount)
{
    const float cost = Math::Max(amount, 0.0f) * GetEnergyCostMultiplier();
    if (_energy < cost)
        return false;
    _energy -= cost;
    return true;
}

bool Drive::DrainEnergy(float perSecond, float dt)
{
    const float cost = Math::Max(perSecond, 0.0f) * GetEnergyCostMultiplier() * dt;
    if (_energy <= 0.0f || _energy < cost)
    {
        _energy = 0.0f;
        return false;
    }
    _energy -= cost;
    return true;
}

// =====================================================================
// 碰撞
// =====================================================================

// 面板分数模式：撞到赛车 (玩家或 AI) 按抗撞分数损失车速 (Racer 规则)
// 旧规则：只有和 Drive 车撞才扣 CollisionResistance
void Drive::onCollided()
{
    if (UsePanelPoints)
    {
        Racer::onCollided();
        return;
    }

    Drive* car = GetLastHitCar();
    if (!car)
        return;

    CollisionResistance = Math::Max(
        0.0f,
        CollisionResistance - car->CollisionResistance / 50.0f
    );
}
