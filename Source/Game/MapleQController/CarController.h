#pragma once

#include "Engine/Scripting/Script.h"
#include "Engine/Input/KeyboardKeys.h"
#include "../GameController/CarManager.h"
#include "../DefaultCarController/Drive.h"

// 枫浅的升华技能，按升级顺序解锁: 升级 1 = 矢量几何, 升级 2 = + 局部拓扑, 升级 3 = + 幽灵漫游
API_ENUM() enum class MapleUltimate
{
    VectorGeometry, // 升华技能 1: 矢量几何
    LocalTopology,  // 升华技能 2: 局部拓扑
    GhostRoam,      // 升华技能 3: 幽灵漫游
};

// 参数覆写的阶段
API_ENUM() enum class OverwriteState
{
    Idle,      // 待机
    Selecting, // 已扫描目标，正在选属性
    Active,    // 生效中 (持续消耗灵能)
};

// 参数覆写的模式
API_ENUM() enum class OverwriteMode
{
    SwapTargetStats, // 对方任意两项属性互换
    SwapWithSelf,    // 对方一项属性 和 自己一项属性互换
};

// 枫浅 (MapleQ-Π√2)
API_CLASS() class GAME_API CarController : public Drive
{
API_AUTO_SERIALIZATION();
DECLARE_SCRIPTING_TYPE(CarController);

public:
    // [Script]
    void OnEnable() override;
    void OnDisable() override;
    void OnUpdate() override;

    // [Racer]
    void onCollided() override;
    bool IsImmuneToSkills() const override { return level >= 1; }
    bool EnableSkill() override
    {
        if (UpgradeGrade >= 3)
            return false;
        Upgrade();
        return true;
    }
    int32 GetSkillGrade() const override { return UpgradeGrade; }
    void SetSkillGrade(int32 grade) override { UpgradeGrade = Math::Clamp(grade, 0, 3); }

    // [Drive]
    float GetEnergyCostMultiplier() const override { return isEnergyCostReduced ? 0.5f : 1.0f; }
    // 参数覆写选属性时，1~7 是选属性，不换档
    bool CanUseGearKeys() const override { return _owState != OverwriteState::Selecting; }

    // 根据当前 level 重新计算属性加成
    void PerfectDrive();

    // ---------------- 完美驾驶 ----------------

    // 连续多少秒没撞车升一层
    API_FIELD(Attributes="EditorDisplay(\"完美驾驶\")") float LevelUpInterval = 7.0f;

    // 最高层数
    API_FIELD(Attributes="EditorDisplay(\"完美驾驶\")") int32 MaxLevel = 35;

    // 达到这个层数后，每次撞车掉一层
    API_FIELD(Attributes="EditorDisplay(\"完美驾驶\")") int32 LoseLevelOnHitFrom = 10;

    // 4 层：一个弯至少转多少度才算 "经过弯道"
    API_FIELD(Attributes="EditorDisplay(\"完美驾驶\"), Limit(5, 360)") float CornerAngle = 45.0f;

    // 4 层：低于这个车速 (km/h) 转弯不算
    API_FIELD(Attributes="EditorDisplay(\"完美驾驶\"), Limit(0, 500)") float CornerMinSpeedKmh = 30.0f;

    // 4 层：爆发加速持续时间 (秒)
    API_FIELD(Attributes="EditorDisplay(\"完美驾驶\"), Limit(0, 10)") float BurstDuration = 1.0f;

    // 4 层：爆发加速的额外加速度 (m/s^2)
    API_FIELD(Attributes="EditorDisplay(\"完美驾驶\"), Limit(0, 200)") float BurstAccel = 15.0f;

    // 4 层：爆发期间最高速度可以超过多少倍
    API_FIELD(Attributes="EditorDisplay(\"完美驾驶\"), Limit(1, 3)") float BurstSpeedCap = 1.15f;

    // ---------------- 主动技能: 参数覆写 ----------------

    // 按一次: 扫描最近的赛车；再按: 取消 / 结束
    API_FIELD(Attributes="EditorDisplay(\"参数覆写\")") KeyboardKeys OverwriteKey = KeyboardKeys::Q;

    // 选择时: 切换模式
    API_FIELD(Attributes="EditorDisplay(\"参数覆写\")") KeyboardKeys OverwriteModeKey = KeyboardKeys::Tab;

    // 选择时: 换下一个目标
    API_FIELD(Attributes="EditorDisplay(\"参数覆写\")") KeyboardKeys OverwriteNextTargetKey = KeyboardKeys::R;

    // 扫描距离 (cm)，10000 = 100 米
    API_FIELD(Attributes="EditorDisplay(\"参数覆写\"), Limit(100, 1000000)") float OverwriteRange = 10000.0f;

    // 生效时每秒消耗的灵能
    API_FIELD(Attributes="EditorDisplay(\"参数覆写\"), Limit(0, 1000)") float OverwriteDrainPerSecond = 30.0f;

    // ---------------- 升华技能 ----------------

    // 升级等级 0~3：每升一级解锁一个升华技能 (默认 0 = 没有升华技能)
    API_FIELD(Attributes="EditorDisplay(\"升华技能\"), Limit(0, 3)") int32 UpgradeGrade = 0;

    // 矢量几何 (升级 1): 准备一次虚化躲避
    API_FIELD(Attributes="EditorDisplay(\"升华技能\")") KeyboardKeys VectorGeometryKey = KeyboardKeys::E;

    // 局部拓扑 (升级 2): 开 / 关
    API_FIELD(Attributes="EditorDisplay(\"升华技能\")") KeyboardKeys TopologyKey = KeyboardKeys::F;

    // 幽灵漫游 (升级 3): 开启 (整场一次)
    API_FIELD(Attributes="EditorDisplay(\"升华技能\")") KeyboardKeys GhostRoamKey = KeyboardKeys::G;

    // 这个升华技能解锁了没有
    API_FUNCTION() bool HasUltimate(MapleUltimate ultimate) const { return UpgradeGrade > (int32)ultimate; }

    // 升一级 (最多 3)，返回新的等级
    API_FUNCTION() int32 Upgrade() { UpgradeGrade = Math::Min(UpgradeGrade + 1, 3); return UpgradeGrade; }

    // 矢量几何: 被撞的机娘离枫浅多远 (cm) 时恢复属性，100000 = 1 km
    API_FIELD(Attributes="EditorDisplay(\"升华技能\"), Limit(100, 10000000)") float VectorRestoreDistance = 100000.0f;

    // 矢量几何: 最多储存几次虚化躲避
    API_FIELD(Attributes="EditorDisplay(\"升华技能\"), Limit(1, 10)") int32 DodgeMaxCharges = 2;

    // 矢量几何: 每多少秒恢复一次躲避
    API_FIELD(Attributes="EditorDisplay(\"升华技能\"), Limit(0.1f, 60)") float DodgeCooldown = 5.0f;

    // 矢量几何: 虚化持续时间 (秒)
    API_FIELD(Attributes="EditorDisplay(\"升华技能\"), Limit(0.1f, 5)") float PhaseDuration = 0.6f;

    // 矢量几何: 预测碰撞的距离 (cm)，两车预计靠近到这个距离以内就虚化
    API_FIELD(Attributes="EditorDisplay(\"升华技能\"), Limit(50, 2000)") float DodgeRadius = 350.0f;

    // 局部拓扑: 范围半径 (cm)，1000 = 10 米
    API_FIELD(Attributes="EditorDisplay(\"升华技能\"), Limit(100, 10000)") float TopologyRadius = 1000.0f;

    // 局部拓扑: 范围内的抓地力倍率
    API_FIELD(Attributes="EditorDisplay(\"升华技能\"), Limit(0.05f, 1)") float TopologyGrip = 0.4f;

    // 局部拓扑: 每秒消耗的灵能
    API_FIELD(Attributes="EditorDisplay(\"升华技能\"), Limit(0, 1000)") float TopologyDrainPerSecond = 45.0f;

    // 幽灵漫游: 基础属性倍率
    API_FIELD(Attributes="EditorDisplay(\"升华技能\"), Limit(1, 10)") float GhostRoamMultiplier = 2.0f;

    // ---------------- 给 C# (CarStatsLabel) 读取 ----------------

    static int level;
    static bool isEnergyCostReduced;

    API_FUNCTION() static int32 GetLevel() { return level; }
    API_FUNCTION() static bool GetIsEnergyCostReduced() { return isEnergyCostReduced; }

    API_FUNCTION() bool IsBursting() const { return _burstTimer > 0.0f; }

    // 手机上的技能按钮：等于在键盘上按一下 key (下一次 OnUpdate 生效)
    API_FUNCTION() void PressKey(KeyboardKeys key) { _touchKeys.Add(key); }

    API_FUNCTION() OverwriteState GetOverwriteState() const { return _owState; }
    API_FUNCTION() OverwriteMode GetOverwriteMode() const { return _owMode; }
    API_FUNCTION() Racer* GetOverwriteTarget() const { return IsAlive(_owTarget) ? _owTarget : nullptr; }
    // 选中的属性 (PanelStat 序号)，-1 = 还没选
    API_FUNCTION() int32 GetOverwriteFirstStat() const { return _owFirst; }
    API_FUNCTION() int32 GetOverwriteSecondStat() const { return _owSecond; }
    // 最近一次失败原因: 0 无, 1 目标免疫, 2 灵能不足, 3 范围内没有目标, 4 被沉默 (显示 2 秒)
    API_FUNCTION() int32 GetOverwriteNotice() const { return _owNoticeTimer > 0.0f ? _owNotice : 0; }

    API_FUNCTION() int32 GetDodgeCharges() const { return _dodgeCharges; }
    API_FUNCTION() bool IsDodgeArmed() const { return _dodgeArmed; }
    API_FUNCTION() bool IsTopologyActive() const { return _topologyActive; }
    API_FUNCTION() bool IsGhostRoamUsed() const { return _ghostRoamUsed; }
    // 矢量几何: 现在一共从多少台车身上拿了属性 (每台每次 +1)
    API_FUNCTION() float GetVectorStolenPoints() const;

private:
    // 手机按钮按下的键，OnUpdate 用完就清空
    Array<KeyboardKeys> _touchKeys;
    bool IsKeyDown(KeyboardKeys key) const;

    // 距离上次撞车已经过了多少秒
    float _noCarHitTimer = 0.0f;

    // 升级加成之前的原始属性 (旧模式)
    bool _hasBaseStats = false;
    float _baseAcceleration = 0.0f;
    float _baseStability = 0.0f;
    float _baseTurnSpeed = 0.0f;
    float _baseCollectGas = 0.0f;

    void SaveBaseStats();
    void RestoreBaseStats();

    // 4 层爆发加速
    void UpdateCornerBurst(float dt);
    float _cornerYaw = 0.0f;       // 这个弯已经转了多少度 (带符号)
    float _cornerExitTimer = 0.0f;
    float _burstTimer = 0.0f;

    // 参数覆写
    void UpdateOverwrite(float dt);
    Racer* FindOverwriteTarget(Racer* after) const;
    void StartOverwrite();
    void EndOverwrite();
    void OverwriteNotice(int32 notice);
    OverwriteState _owState = OverwriteState::Idle;
    OverwriteMode _owMode = OverwriteMode::SwapTargetStats;
    Racer* _owTarget = nullptr;
    int32 _owFirst = -1;
    int32 _owSecond = -1;
    float _owTargetDeltaFirst = 0.0f;
    float _owTargetDeltaSecond = 0.0f;
    float _owSelfDelta = 0.0f;
    int32 _owNotice = 0;
    float _owNoticeTimer = 0.0f;

    // 升华技能
    void UpdateUltimate(float dt);
    void UpdateVectorGeometry(float dt);
    bool IsCollisionImminent() const;
    void UpdateTopology();
    void StopTopology();
    void ClearVectorDebts();

    struct VectorDebt
    {
        Racer* Target;
        float Amount;
    };
    Array<VectorDebt> _vectorDebts;
    int32 _dodgeCharges = 0;
    float _dodgeTimer = 0.0f;
    bool _dodgeArmed = false;
    bool _topologyActive = false;
    Array<Racer*> _topologyTouched;
    bool _ghostRoamUsed = false;
};
