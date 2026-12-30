#pragma once

#include "Engine/Physics/PhysicalMaterial.h"
#include "Engine/Scripting/Script.h"
#include "Engine/Physics/Actors/WheeledVehicle.h"
#include "Engine/Core/Log.h"
#include "Engine/Core/Math/Math.h"
#include "Engine/Content/Content.h"
#include "Engine/Audio/AudioClip.h"
#include "Engine/Engine/Globals.h"
#include "Engine/Audio/AudioSource.h"
#include "Engine/Content/AssetReference.h"
#include "Engine/Input/KeyboardKeys.h"
#include "../Racer/Racer.h"

// 默认车 (新手车，没有技能)，也是所有玩家车的驾驶基础：
// 枫浅 (CarController) 等有技能的车都继承它。别把某辆车专属的技能写在这里，
// 要写就像枫浅一样新建一个类继承 Drive。
// 玩家驾驶。面板分数 / 技能状态 / 碰撞在 Racer 里
// 面板分数模式会覆盖 DriftMaxYawRate / DriftSpeed / collectGas /
// CollisionResistance / Endurance
API_CLASS() class GAME_API Drive : public Racer
{
API_AUTO_SERIALIZATION();

DECLARE_SCRIPTING_TYPE(Drive);
/*
Found them in [Racer.cpp](../Racer/Racer.cpp):

| Function | Line | Purpose |
|----------|------|---------|

| **SetBonusPoints** | [149](../Racer/Racer.cpp#L149) | Set passive/bonus points for one stat |
| **AddSkillPoints** | [162](../Racer/Racer.cpp#L162) | Add skill points to one stat |
| **AddSkillPointsToAll** | [169](../Racer/Racer.cpp#L169) | Add skill points to all seven stats |
*/
public:
    void OnEnable() override;
    void OnDisable() override;
    void OnUpdate() override;

    // 面板分数 -> 这辆车自己的字段
    void ApplyPanelPoints() override;

    // 每帧增加多少油门 (0~1)，按 60fps 计，内部已做帧率补偿
    API_FIELD() float Acceleration = 0.12f;

    // 续航 = 最大灵能
    API_FIELD() float Endurance = 1000.0f;

    // 旧字段，已不再使用：车重只用 WheeledVehicle 自己的 (辅助模式也不改车重)。留着是为了不弄坏已存的场景
    API_FIELD() float stability = 1000.0f;

    // 转向速度 (每帧，按 60fps 计，内部已做帧率补偿)
    API_FIELD() float TurnSpeed = 0.5f;

    // 松开转向键后方向盘每秒回正多少
    API_FIELD() float SteerReturnSpeed = 2.0f;

    // 刹车力度 (0~1)
    API_FIELD() float BrakeStrength = 1.0f;

    // 倒车最大油门 (0~1)
    API_FIELD() float BackwardMaxThrottle = 1.0f;

    // 按 S 时：前进车速高于该值 (km/h) 是刹车，低于该值开始倒车
    API_FIELD() float BackwardSwitchSpeedKmh = 1.0f;

    // 漂移时每秒增加的偏航角速度 (rad/s^2)
    API_FIELD() float DriftSpeed = 3.0f;

    // 漂移最大偏航角速度 (rad/s)，2.5 rad/s ≈ 143 deg/s
    API_FIELD() float DriftMaxYawRate = 2.5f;

    // 低于该车速不允许漂移 (km/h)
    API_FIELD() float DriftMinSpeedKmh = 3.6f;

    // 集气：漂移时每秒获得的灵能 (再乘 显示车速/100km/h，最多 1)
    API_FIELD() float collectGas = 1000.0f;

    // 抗撞属性 (面板分数模式下 = 抗撞分数)
    API_FIELD() float CollisionResistance = 1000.0f;

    // 开局灵能占最大灵能的百分比
    API_FIELD(Attributes="Limit(0, 100)") float StartEnergyPercent = 50.0f;

    // ---------------- 转向档位 ----------------
    // 开关在 调整 界面 (存档 "turning_gears")，开局时读取。关闭 = 永远 3 档 (100%)

    // 1 档 (慢速) 的转向倍率
    API_FIELD(Attributes="EditorDisplay(\"转向档位\"), Limit(0.05f, 1)") float Gear1Scale = 0.33f;

    // 2 档的转向倍率
    API_FIELD(Attributes="EditorDisplay(\"转向档位\"), Limit(0.05f, 1)") float Gear2Scale = 0.66f;

    // 3 档的转向倍率
    API_FIELD(Attributes="EditorDisplay(\"转向档位\"), Limit(0.05f, 1)") float Gear3Scale = 1.0f;

    // 档位也影响漂移的甩尾速度
    API_FIELD(Attributes="EditorDisplay(\"转向档位\")") bool GearAffectsDrift = true;

    API_FIELD(Attributes="EditorDisplay(\"转向档位\")") KeyboardKeys Gear1Key = KeyboardKeys::Alpha1;
    API_FIELD(Attributes="EditorDisplay(\"转向档位\")") KeyboardKeys Gear2Key = KeyboardKeys::Alpha2;
    API_FIELD(Attributes="EditorDisplay(\"转向档位\")") KeyboardKeys Gear3Key = KeyboardKeys::Alpha3;

    // 存档里的开关名字
    static const Char* TurningGearsSaveKey;

    // 转向档位系统开了没有 (调整界面的勾选框)
    API_PROPERTY() bool GetTurningGearsEnabled() const { return _turningGearsEnabled; }

    // 当前档位 1~3
    API_PROPERTY() int32 GetTurningGear() const { return _turningGear; }

    // 切换档位 (1~3)，给手机按钮用。系统没开时无效
    API_FUNCTION() void SetTurningGear(int32 gear);

    // 当前转向倍率 (系统没开 = 1)
    API_PROPERTY() float GetSteerScale() const;

    // ---------------- 机娘辅助 (裸车模式全部关掉) ----------------
    // 辅助模式和裸车是同一辆车：车重 / 角阻尼 / 驱动方式 / 轮胎都用 WheeledVehicle 自己的，只在裸车上调。
    // 辅助只做「把失控拉回来」的修正 (像真车的牵引力控制 / 车身稳定)，不改车本身

    // 防打转：车身和行驶方向的夹角超过这个角度 (度) 时，把多出来的转动慢慢收回。0 = 不管
    API_FIELD(Attributes="EditorDisplay(\"机娘辅助\"), EditorOrder(4), Limit(0, 120)") float MaxDriftAngle = 55.0f;

    // 防打转力度：越大越难转圈，越小越真实 (也越容易打转)
    API_FIELD(Attributes="EditorDisplay(\"机娘辅助\"), EditorOrder(5), Limit(0, 20)") float SpinGuardStrength = 4.0f;

    // 牵引力控制：驱动轮空转 (纵向打滑超过阈值) 就自动收油，低挡猛踩油门也不会原地烧胎甩尾
    API_FIELD(Attributes="EditorDisplay(\"机娘辅助\", \"牵引力控制\"), EditorOrder(6)") bool TractionControl = true;

    // 牵引力控制介入的打滑阈值 (0~1)。越小越早收油，越大允许越多空转
    API_FIELD(Attributes="EditorDisplay(\"机娘辅助\", \"牵引力控制打滑阈值\"), EditorOrder(7), Limit(0.02f, 1)") float TractionSlipLimit = 0.3f;

    // 当前车身和行驶方向的夹角 (度，带正负)。车速太低时为 0
    API_PROPERTY() float GetDriftAngle() const { return _driftAngleDeg; }

    // ---------------- 变速箱 ----------------

    // 手动挡：开局关掉引擎的自动换挡，用 升挡键 / 降挡键 自己换
    API_FIELD(Attributes="EditorDisplay(\"变速箱\")") bool ManualGearbox = true;

    API_FIELD(Attributes="EditorDisplay(\"变速箱\")") KeyboardKeys ShiftUpKey = KeyboardKeys::Shift;
    API_FIELD(Attributes="EditorDisplay(\"变速箱\")") KeyboardKeys ShiftDownKey = KeyboardKeys::Control;
    // 备用升降挡键：开着中文输入法 (微软拼音等) 时 Shift 会被输入法拿去切中/英，游戏收不到
    API_FIELD(Attributes="EditorDisplay(\"变速箱\")") KeyboardKeys ShiftUpKeyAlt = KeyboardKeys::X;
    API_FIELD(Attributes="EditorDisplay(\"变速箱\")") KeyboardKeys ShiftDownKeyAlt = KeyboardKeys::Z;

    // 升一挡 (倒挡 -> 空挡 -> 1 挡 -> ...)，给手机按钮用
    API_FUNCTION() void ShiftUp();

    // 降一挡 (... -> 1 挡 -> 空挡 -> 倒挡)
    API_FUNCTION() void ShiftDown();

    // 当前挡位：-1 倒挡，0 空挡，1+ 前进挡
    API_PROPERTY() int32 GetGear() const { return actor ? actor->GetCurrentGear() : 0; }

    // 前进挡数量
    API_PROPERTY() int32 GetGearCount() const { return actor ? actor->GetGearbox().ForwardGearsRatios : 0; }

    // 物理车速 (km/h，倒车为负)。显示给玩家的要乘 Racer::GetWorldScale() (C# 用 WorldScale.ToDisplayKmh)
    API_PROPERTY() float GetSpeedKmh() const { return actor ? actor->GetForwardSpeed() / 27.7778f : 0.0f; }

    // 发动机转速 (rpm)
    API_PROPERTY() float GetEngineRpm() const { return actor ? actor->GetEngineRotationSpeed() : 0.0f; }

    // 发动机最高转速 (rpm)，给转速表用
    API_PROPERTY() float GetMaxEngineRpm() const { return actor ? actor->GetEngine().MaxRotationSpeed : 0.0f; }

    // 开车时循环播放的声音。把 Content 里的音频拖进来；留空 = 没有声音
    API_FIELD(Attributes="EditorDisplay(\"声音\")") AssetReference<AudioClip> EngineSound;

    // 音量 (0~1)
    API_FIELD(Attributes="EditorDisplay(\"声音\"), Limit(0, 1)") float EngineVolume = 1.0f;

    // 手刹只锁后轮 (前轮手刹力临时设成 0)。前轮被锁住时车不转向，打满方向也只会直着推
    API_FIELD(Attributes="EditorDisplay(\"操控\", \"手刹只锁后轮\")") bool RearHandbrakeOnly = true;

    // 拉手刹时断油 (相当于踩离合)。不断油的话发动机会把后轮推着转，手刹锁不住后轮，车甩不起来
    API_FIELD(Attributes="EditorDisplay(\"操控\", \"拉手刹时断油\")") bool HandbrakeCutsThrottle = true;

    // 四驱车拉手刹时断开后轴 (真拉力车的液压手刹就是这样)：手刹拉着时临时改成前驱，松开改回四驱
    // 不断开的话四驱差速器会把前轮跟锁死的后轮连在一起，前轮也被拖死，方向打满车也直着滑
    // 断开后不断油：前轮照样有动力，可以踩着油把车头拽进弯。后驱车不受影响 (照旧按「拉手刹时断油」)
    API_FIELD(Attributes="EditorDisplay(\"操控\", \"四驱手刹断开后轴\")") bool HandbrakeDisconnectsRear = true;

    // 低于这个车速 (km/h) 拉手刹不断油：低速按着 W + 空格还能动、能甩着掉头
    API_FIELD(Attributes="EditorDisplay(\"操控\", \"断油最低车速\"), Limit(0)") float HandbrakeCutThrottleMinKmh = 25.0f;

    // 拉手刹时允许的最大甩尾角度 (度)。超过就收住转动，防止一拉手刹就原地转圈。180 = 不管
    API_FIELD(Attributes="EditorDisplay(\"操控\", \"手刹最大甩尾角\"), Limit(0, 180)") float HandbrakeMaxDriftAngle = 75.0f;

    // 防拖滑 (真车叫 MSR / 滑动离合)：松油门时发动机把后轮拖得打滑，就自动补一点油，不让车尾自己甩出去
    // 转速上限被放大了好几倍，松油门的发动机制动也跟着放大，不开的话高速松油门后轮会直接被拖死
    API_FIELD(Attributes="EditorDisplay(\"操控\", \"防拖滑\")") bool EngineDragControl = true;

    // 后轮被拖得打滑超过这个值才补油 (0~1，0.15 = 慢了 15%)。越小越早介入
    API_FIELD(Attributes="EditorDisplay(\"操控\", \"防拖滑打滑阈值\"), Limit(0, 1)") float EngineDragSlipLimit = 0.15f;

    // 后轮侧滑超过这个值 (车尾已经横着滑) 防拖滑就不补油，不然补的油会把车推得原地转圈
    API_FIELD(Attributes="EditorDisplay(\"操控\", \"防拖滑最大侧滑\"), Limit(0, 1)") float EngineDragMaxLateralSlip = 0.1f;

    // 调试日志 (车速 / 转向 / 按键)。勾 稳定性 -> 调试日志 也会一起打印
    API_FIELD(Attributes="EditorOrder(-84), EditorDisplay(\"稳定性\", \"车速转向日志\")") bool DebugLog = false;

    // 已行驶距离 (cm)
    API_FIELD(ReadOnly) float Mileage = 0.0f;

    API_FUNCTION() void OnForwardKeyPressed();
    API_FUNCTION() void OnBackwardKeyPressed();
    API_FUNCTION() void OnTurnLeftKeyPressed();
    API_FUNCTION() void OnTurnRightKeyPressed();
    API_FUNCTION() void OnBrakeKeyPressed();
    API_FUNCTION() void OnDriftKeyPressed();
    // S 键 / 手机刹车按钮：向前行驶时刹车，停下后倒车
    API_FUNCTION() void OnBrakePedalPressed();

    // 碰撞：面板分数模式用 Racer 的抗撞规则；
    // 否则只有撞到 Drive 车才扣 CollisionResistance (旧规则)
    void onCollided() override;

    // 最近一次碰撞到的 Drive 车 (玩家车)，不是则为 nullptr。AI 也算的话用 LastHitRacer
    API_PROPERTY() Drive* GetLastHitCar() const { return ScriptingObject::Cast<Drive>(GetLastHitRacer()); }

    // ---------------- 灵能 ----------------

    API_PROPERTY() float GetEnergy() const { return _energy; }
    API_PROPERTY() float GetMaxEnergy() const { return Math::Max(Endurance, 0.0f); }
    API_PROPERTY() bool GetIsDrifting() const { return isDrifting; }

    // 技能消耗倍率 (枫浅完美驾驶 5 层 = 0.5)
    API_FUNCTION() virtual float GetEnergyCostMultiplier() const { return 1.0f; }

    // 一次性消耗 (会乘消耗倍率)。不够时不扣，返回 false
    API_FUNCTION() bool TrySpendEnergy(float amount);

    // 持续消耗 (每秒，会乘消耗倍率)。用完返回 false，技能应该结束
    API_FUNCTION() bool DrainEnergy(float perSecond, float dt);

    API_FUNCTION() void AddEnergy(float amount);

protected:
    WheeledVehicle* actor = nullptr;

    // 现在能不能用数字键换档 (枫浅选属性时 1~7 被技能占用)
    virtual bool CanUseGearKeys() const { return true; }

private:
    void HandleKeyboard();
    void HandleGearKeys();
    void ApplySteering();
    void HandleShiftKeys();
    void SetAutoGear(bool autoGear);

    bool _originalAutoGear = true;
    bool _gearboxChanged = false;
    bool _originalReverseAsBrake = true;
    bool _reverseAsBrakeChanged = false;
    float _debugLogTimer = 0.0f;
    int32 _debugKeys = 0;

    // 操控修正 (手刹只锁后轮) 改之前的值
    bool _handlingApplied = false;
    Array<float> _originalHandbrakeTorque;

    void ApplyHandlingFixes();
    void RestoreHandlingFixes();
    void ApplySpinGuard(float dt);
    void ApplyEngineDragControl(float dt);
    float _dragThrottle = 0.0f;

    // 四驱手刹断开后轴：手刹拉着时差速器临时改成前驱
    void UpdateHandbrakeDrive();
    bool _rearDisconnected = false;
    WheeledVehicle::DifferentialTypes _handbrakeDiffType = WheeledVehicle::DifferentialTypes::LimitedSlip4W;

    // 牵引力控制 (机娘辅助)：油门实际给多少 (0~1 倍)
    void ApplyTractionControl(float dt);
    float _tractionScale = 1.0f;

    float _driftAngleDeg = 0.0f;

    bool _turningGearsEnabled = false;
    int32 _turningGear = 3;
    void ReleaseInputs();
    void StopDrift();

    static bool IsHeld(uint64 lastFrame);

    float speed = 0.0f;
    float TurnedAngle = 0.0f;

    bool isDrifting = false;
    bool isBraking = false;

    uint64 lastForwardFrame = 0;
    uint64 lastBackwardFrame = 0;
    uint64 lastTurnFrame = 0;
    uint64 lastBrakeFrame = 0;
    uint64 lastDriftFrame = 0;

    float _energy = 0.0f;

    AudioSource* audioSource = nullptr;
};
