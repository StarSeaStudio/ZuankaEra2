#include "CarController.h"
#include "Engine/Physics/Actors/WheeledVehicle.h"
#include "Engine/Physics/Colliders/Collider.h"
#include "Engine/Core/Log.h"
#include "Engine/Core/Math/Math.h"
#include "Engine/Audio/AudioSource.h"
#include "Engine/Engine/Engine.h"
#include "Engine/Engine/Time.h"
#include "Engine/Input/Input.h"
#include "../DefaultCarController/Drive.h"
#include "../GameController/CarManager.h"
#include "AttributeCurve.h"

// =====================================================================
// 设计稿: 枫浅 (MapleQ-Π√2)  属性: 速度型  总结: 极度高速 + 不稳定
// 面板分数: 漂移 99 / 加速度 99 / 弯道 80 / 集气 60 / 稳定性 20 / 抗撞 30 / 续航 100
// (在编辑器 "面板分数" 里勾选 使用面板分数 并填写；换算见 AttributeCurve.h / Racer.cpp)
//
// 被动【完美驾驶】每 7 秒没撞赛车 +1 层，上限 35 层；10 层及以上每次撞赛车 -1 层
//   1 层: 不受其他赛车技能影响 (IsImmuneToSkills)，被沉默时立刻净化
//   2 层: 之后每层 +2 加速度        3 层: 之后每层 +1 稳定性 / 集气 / 弯道
//   4 层: 每次过弯后 1 秒爆发加速   5 层: 技能灵能消耗减半
//   10 层: 之后每层 +3 抗撞
//
// 主动【参数覆写】Q 扫描最近的赛车 -> Tab 切换模式 / R 换目标 -> 1~7 选两项属性 -> 生效
//   模式 A: 对方两项属性互换     模式 B: 对方一项 和 自己一项互换
//   生效期间持续消耗灵能，再按 Q / 灵能用完 / 被沉默 时结束并还原
//
// 升华技能: 升级等级 UpgradeGrade 0~3，每升一级按顺序解锁一个 (默认 0 = 没有)
//   升级 1 矢量几何 [E]  升级 2 局部拓扑 [F]  升级 3 幽灵漫游 [G]
//   矢量几何: 被动 - 每次和机娘相撞，对方全属性 -1，自己 +1 (不会被无效)，相距 1 km 时双方还原
//             主动 - 按 E 准备一次虚化躲避 (储存 2 次，5 秒恢复 1 次)，即将相撞时自动虚化
//   局部拓扑: 按 E 开关。半径 10 米内所有赛车 (包括自己) 抓地力下降，持续消耗灵能
//   幽灵漫游: 按 E，所有基础属性 x2，整场比赛有效 (只能用一次)
//
// 灵能 (Drive): 最大值 = 续航，漂移时按 集气 获得
// =====================================================================

// 正确定义类静态成员变量（解决 LNK2001 链接错误）
int CarController::level = 0;
bool CarController::isEnergyCostReduced = false;

CarController::CarController(const SpawnParams& params)
    : Drive(params)
{
    _tickUpdate = true;
}

// =====================================================================
// 生命周期 —— 必须调用 Drive 的版本，否则车开不动
// =====================================================================

void CarController::OnEnable()
{
    Drive::OnEnable();
    level = 0;

    _noCarHitTimer = 0.0f;
    _cornerYaw = 0.0f;
    _cornerExitTimer = 0.0f;
    _burstTimer = 0.0f;
    SetSpeedCapMultiplier(1.0f);

    _owState = OverwriteState::Idle;
    _owTarget = nullptr;
    _owFirst = _owSecond = -1;
    _owNoticeTimer = 0.0f;

    _vectorDebts.Clear();
    _dodgeCharges = DodgeMaxCharges;
    _dodgeTimer = 0.0f;
    _dodgeArmed = false;
    _topologyActive = false;
    _topologyTouched.Clear();
    _ghostRoamUsed = false;
    SetBaseMultiplier(1.0f);

    SaveBaseStats();
    PerfectDrive();
}

void CarController::OnDisable()
{
    CheckTearingDown(); // 下面这些也可能改到自己的车 (见 Racer::CheckTearingDown)
    // 技能结束，别人的属性还给别人
    EndOverwrite();
    StopTopology();
    ClearVectorDebts();
    SetBaseMultiplier(1.0f);
    SetSpeedCapMultiplier(1.0f);
    _burstTimer = 0.0f;

    RestoreBaseStats();
    Drive::OnDisable();
}

void CarController::OnUpdate()
{
    Drive::OnUpdate();
    if (!actor)
        return;

    const float dt = Time::GetDeltaTime();

    // 每连续 LevelUpInterval 秒没有撞赛车，level += 1
    if (level < MaxLevel)
    {
        _noCarHitTimer += dt;

        if (_noCarHitTimer >= LevelUpInterval)
        {
            _noCarHitTimer = 0.0f;
            level += 1;
            LOG(Info, "Perfect Drive: {0}", level);
            PerfectDrive();
        }
    }

    UpdateCornerBurst(dt);
    UpdateOverwrite(dt);
    UpdateUltimate(dt);
    _touchKeys.Clear();
}

bool CarController::IsKeyDown(KeyboardKeys key) const
{
    return Input::GetKeyDown(key) || _touchKeys.Contains(key);
}

// =====================================================================
// 碰撞
// =====================================================================

void CarController::onCollided()
{
    // 面板分数: 按抗撞损失车速；旧模式: 扣 CollisionResistance
    Drive::onCollided();

    // 只有撞赛车 (玩家或 AI) 才算，撞墙等不算
    Racer* other = GetLastHitRacer();
    if (!other)
        return;

    _noCarHitTimer = 0.0f;

    // 10 层及以上每次碰撞掉一层
    if (level > 0 && level >= LoseLevelOnHitFrom)
    {
        level -= 1;
        LOG(Info, "Perfect Drive lost a stack: {0}", level);
        PerfectDrive();
    }

    // 矢量几何 被动: 对方全属性 -1，自己 +1 (不会被无效，所以不检查免疫)
    if (HasUltimate(MapleUltimate::VectorGeometry))
    {
        other->AddSkillPointsToAll(-1.0f);
        AddSkillPointsToAll(1.0f);

        bool found = false;
        for (auto& debt : _vectorDebts)
        {
            if (debt.Target == other)
            {
                debt.Amount += 1.0f;
                found = true;
                break;
            }
        }
        if (!found)
            _vectorDebts.Add({ other, 1.0f });
    }
}

// =====================================================================
// 完美驾驶
// =====================================================================

void CarController::SaveBaseStats()
{
    _baseAcceleration = Acceleration;
    _baseStability = stability;
    _baseTurnSpeed = TurnSpeed;
    _baseCollectGas = collectGas;
    _hasBaseStats = true;
}

void CarController::RestoreBaseStats()
{
    if (!_hasBaseStats)
        return;

    Acceleration = _baseAcceleration;
    stability = _baseStability;
    TurnSpeed = _baseTurnSpeed;
    collectGas = _baseCollectGas;
}

// 每次都从原始属性重新计算，升级多少次都不会叠加出错
void CarController::PerfectDrive()
{
    if (!_hasBaseStats)
        return;

    RestoreBaseStats();

    // 1 层: 不会被其他技能影响 (IsImmuneToSkills)；被沉默时立刻净化
    if (level >= 1 && IsSilenced())
        Cleanse();

    if (UsePanelPoints)
    {
        // 面板分数模式：按设计稿给加成分数，Racer / Drive 会自动换算成物理数值
        const float L = (float)level;
        const float lv3 = Math::Max(0.0f, L - 2.0f);

        // 2 层及以上: 之后每层 +2 加速度
        SetBonusPoints(PanelStat::Speed, 2.0f * Math::Max(0.0f, L - 1.0f));

        // 3 层及以上: 之后每层 +1 稳定性、+1 集气、+1 弯道
        SetBonusPoints(PanelStat::Stability, lv3);
        SetBonusPoints(PanelStat::CollectGas, lv3);
        SetBonusPoints(PanelStat::Cornering, lv3);

        // 10 层及以上: 之后每层 +3 抗撞
        SetBonusPoints(PanelStat::Resistance, 3.0f * Math::Max(0.0f, L - 9.0f));

        ApplyPanelPoints();
    }
    else
    {
        // 旧模式：直接加原始数值 (只加一次)
        if (level >= 2)
            Acceleration += 2.0f;

        if (level >= 3)
        {
            stability += 1.0f;
            TurnSpeed += 1.0f;
            collectGas += 1.0f;
        }
    }

    // 4 层: 过弯爆发加速，见 UpdateCornerBurst

    // 5 层: 使用技能消耗灵能减半 (层数掉回 5 以下会恢复)
    isEnergyCostReduced = level >= 5;
}

// 4 层: 每次经过弯道进行 1 秒爆发加速
// 转弯 = 偏航角速度 >= 15 deg/s 且车速 >= CornerMinSpeedKmh；转够 CornerAngle 度、出弯 0.25 秒后触发
void CarController::UpdateCornerBurst(float dt)
{
    const Vector3 forward = actor->GetTransform().GetForward();
    const float forwardSpeed = actor->GetForwardSpeed();

    // 爆发中: 额外推力，最高速度上限提高
    if (_burstTimer > 0.0f)
    {
        _burstTimer -= dt;
        if (_burstTimer <= 0.0f)
        {
            _burstTimer = 0.0f;
            SetSpeedCapMultiplier(1.0f);
        }
        else if (!BareCar && actor->GetThrottle() > 0.0f && IsGrounded())
        {
            const float cap = UsePanelPoints ? GetTopSpeedKmh() * GetSpeedCapMultiplier() / GetWorldScale() * Attr::KmhToCms : 1e30f; // 显示车速 -> 物理
            const float gap = cap - Math::Max(forwardSpeed, 0.0f);
            const float dv = Math::Min(BurstAccel * Attr::MsToCms * dt, gap);
            if (dv > 0.0f)
                actor->AddForce(forward * dv, ForceMode::VelocityChange);
        }
    }

    if (level < 4)
    {
        _cornerYaw = 0.0f;
        _cornerExitTimer = 0.0f;
        return;
    }

    const Vector3 up = actor->GetTransform().GetUp();
    const float yawDeg = (float)Vector3::Dot(actor->GetAngularVelocity(), up) * RadiansToDegrees;
    const float speedKmh = Math::Abs(forwardSpeed) / Attr::KmhToCms;
    const bool turning = Math::Abs(yawDeg) >= 15.0f && speedKmh >= CornerMinSpeedKmh;

    auto finishCorner = [this]()
    {
        if (Math::Abs(_cornerYaw) >= CornerAngle)
        {
            _burstTimer = BurstDuration;
            SetSpeedCapMultiplier(BurstSpeedCap);
        }
        _cornerYaw = 0.0f;
        _cornerExitTimer = 0.0f;
    };

    if (turning)
    {
        // S 弯: 方向变了就算新的一个弯
        if (_cornerYaw != 0.0f && Math::Sign(yawDeg) != Math::Sign(_cornerYaw))
            finishCorner();
        _cornerYaw += yawDeg * dt;
        _cornerExitTimer = 0.0f;
    }
    else if (_cornerYaw != 0.0f)
    {
        _cornerExitTimer += dt;
        if (_cornerExitTimer >= 0.25f)
            finishCorner();
    }
}

// =====================================================================
// 主动技能: 参数覆写
// =====================================================================

void CarController::OverwriteNotice(int32 notice)
{
    _owNotice = notice;
    _owNoticeTimer = 2.0f;
}

// 范围内按距离排序的赛车，返回 after 的下一个 (after 不在列表里就返回最近的)
Racer* CarController::FindOverwriteTarget(Racer* after) const
{
    const Vector3 myPos = GetRacerPosition();

    Array<Racer*> candidates;
    Array<float> distances;
    for (Racer* racer : GetRacers())
    {
        if (racer == this || !racer->GetVehicle())
            continue;
        const float dist = (float)(racer->GetRacerPosition() - myPos).Length();
        if (dist > OverwriteRange)
            continue;

        // 按距离插入
        int32 index = 0;
        while (index < distances.Count() && distances[index] <= dist)
            index++;
        candidates.Insert(index, racer);
        distances.Insert(index, dist);
    }

    if (candidates.IsEmpty())
        return nullptr;

    const int32 afterIndex = after ? candidates.Find(after) : -1;
    if (afterIndex < 0)
        return candidates[0];
    return candidates[(afterIndex + 1) % candidates.Count()];
}

void CarController::UpdateOverwrite(float dt)
{
    if (_owNoticeTimer > 0.0f)
        _owNoticeTimer -= dt;

    // Q: 待机 -> 扫描；选择中 -> 取消；生效中 -> 结束
    if (IsKeyDown(OverwriteKey))
    {
        switch (_owState)
        {
        case OverwriteState::Idle:
            if (IsSilenced())
            {
                OverwriteNotice(4);
                break;
            }
            _owTarget = FindOverwriteTarget(nullptr);
            if (!_owTarget)
            {
                OverwriteNotice(3);
                break;
            }
            _owFirst = _owSecond = -1;
            _owState = OverwriteState::Selecting;
            return;
        case OverwriteState::Selecting:
        case OverwriteState::Active:
            EndOverwrite();
            return;
        default:
            break;
        }
    }

    if (_owState == OverwriteState::Selecting)
    {
        // 目标没了或跑出范围
        if (!IsAlive(_owTarget) ||
            (float)(_owTarget->GetRacerPosition() - GetRacerPosition()).Length() > OverwriteRange)
        {
            _owTarget = FindOverwriteTarget(nullptr);
            _owFirst = -1;
            if (!_owTarget)
            {
                OverwriteNotice(3);
                EndOverwrite();
                return;
            }
        }

        if (IsKeyDown(OverwriteModeKey))
        {
            _owMode = _owMode == OverwriteMode::SwapTargetStats ? OverwriteMode::SwapWithSelf : OverwriteMode::SwapTargetStats;
            _owFirst = -1;
        }

        if (IsKeyDown(OverwriteNextTargetKey))
        {
            _owTarget = FindOverwriteTarget(_owTarget);
            _owFirst = -1;
        }

        // 1~7 选属性: 模式 A 先后选对方两项；模式 B 先选对方一项，再选自己一项
        for (int32 i = 0; i < (int32)PanelStat::MAX; i++)
        {
            if (!IsKeyDown((KeyboardKeys)((int32)KeyboardKeys::Alpha1 + i)))
                continue;

            if (_owFirst < 0)
            {
                _owFirst = i;
            }
            else if (_owMode == OverwriteMode::SwapWithSelf || i != _owFirst)
            {
                _owSecond = i;
                StartOverwrite();
            }
            break;
        }
    }
    else if (_owState == OverwriteState::Active)
    {
        // 目标没了 / 被沉默 / 灵能用完 -> 结束
        if (!IsAlive(_owTarget) || IsSilenced() || !DrainEnergy(OverwriteDrainPerSecond, dt))
            EndOverwrite();
    }
}

void CarController::StartOverwrite()
{
    if (!IsAlive(_owTarget) || _owFirst < 0 || _owSecond < 0)
    {
        EndOverwrite();
        return;
    }
    if (IsSilenced())
    {
        OverwriteNotice(4);
        EndOverwrite();
        return;
    }
    if (!_owTarget->CanBeAffectedBy(this))
    {
        OverwriteNotice(1);
        EndOverwrite();
        return;
    }
    if (GetEnergy() <= 0.0f)
    {
        OverwriteNotice(2);
        EndOverwrite();
        return;
    }
    //算了先写个升华的界面
    const PanelStat first = (PanelStat)_owFirst;
    const PanelStat second = (PanelStat)_owSecond;
    const float targetFirst = _owTarget->GetPanelPoints(first);

    if (_owMode == OverwriteMode::SwapTargetStats)
    {
        // 对方两项互换
        const float targetSecond = _owTarget->GetPanelPoints(second);
        _owTargetDeltaFirst = targetSecond - targetFirst;
        _owTargetDeltaSecond = targetFirst - targetSecond;
        _owSelfDelta = 0.0f;
        _owTarget->AddSkillPoints(first, _owTargetDeltaFirst);
        _owTarget->AddSkillPoints(second, _owTargetDeltaSecond);
    }
    else
    {
        // 对方一项 和 自己一项互换
        const float mine = GetPanelPoints(second);
        _owTargetDeltaFirst = mine - targetFirst;
        _owTargetDeltaSecond = 0.0f;
        _owSelfDelta = targetFirst - mine;
        _owTarget->AddSkillPoints(first, _owTargetDeltaFirst);
        AddSkillPoints(second, _owSelfDelta);
    }

    _owState = OverwriteState::Active;
    LOG(Info, "Parameter Overwrite on {0}", _owTarget->GetActor() ? _owTarget->GetActor()->GetName() : String::Empty);
}

// 结束 / 取消，生效中的话把属性还原
void CarController::EndOverwrite()
{
    if (_owState == OverwriteState::Active && _owFirst >= 0 && _owSecond >= 0)
    {
        const PanelStat first = (PanelStat)_owFirst;
        const PanelStat second = (PanelStat)_owSecond;

        if (IsAlive(_owTarget))
        {
            _owTarget->AddSkillPoints(first, -_owTargetDeltaFirst);
            if (_owMode == OverwriteMode::SwapTargetStats)
                _owTarget->AddSkillPoints(second, -_owTargetDeltaSecond);
        }
        if (_owMode == OverwriteMode::SwapWithSelf)
            AddSkillPoints(second, -_owSelfDelta);
    }

    _owState = OverwriteState::Idle;
    _owTarget = nullptr;
    _owFirst = _owSecond = -1;
    _owTargetDeltaFirst = _owTargetDeltaSecond = _owSelfDelta = 0.0f;
}

// =====================================================================
// 升华技能
// =====================================================================

void CarController::UpdateUltimate(float dt)
{
    // 升华技能 1: 矢量几何 — 准备一次虚化躲避
    if (HasUltimate(MapleUltimate::VectorGeometry) && IsKeyDown(VectorGeometryKey))
    {
        if (!IsSilenced() && !_dodgeArmed && _dodgeCharges > 0)
        {
            _dodgeCharges--;
            _dodgeArmed = true;
        }
    }

    // 升华技能 2: 局部拓扑 — 开 / 关
    if (HasUltimate(MapleUltimate::LocalTopology) && IsKeyDown(TopologyKey))
    {
        if (_topologyActive)
            StopTopology();
        else if (!IsSilenced() && GetEnergy() > 0.0f)
            _topologyActive = true;
    }

    // 升华技能 3: 幽灵漫游 — 整场一次
    if (HasUltimate(MapleUltimate::GhostRoam) && IsKeyDown(GhostRoamKey))
    {
        if (!_ghostRoamUsed && !IsSilenced())
        {
            _ghostRoamUsed = true;
            SetBaseMultiplier(GhostRoamMultiplier);
            LOG(Info, "Ghost Roam: base stats x{0}", GhostRoamMultiplier);
        }
    }

    UpdateVectorGeometry(dt);

    if (_topologyActive)
    {
        if (!HasUltimate(MapleUltimate::LocalTopology) || IsSilenced() || !DrainEnergy(TopologyDrainPerSecond, dt))
            StopTopology();
        else
            UpdateTopology();
    }
}

void CarController::UpdateVectorGeometry(float dt)
{
    // 被拿走属性的机娘离开 1 km 时恢复 (自己拿到的也还回去)；车没了也还回去
    const Vector3 myPos = GetRacerPosition();
    for (int32 i = _vectorDebts.Count() - 1; i >= 0; i--)
    {
        const VectorDebt debt = _vectorDebts[i];
        if (!IsAlive(debt.Target))
        {
            AddSkillPointsToAll(-debt.Amount);
            _vectorDebts.RemoveAt(i);
            continue;
        }
        const float dist = (float)(debt.Target->GetRacerPosition() - myPos).Length();
        if (dist >= VectorRestoreDistance)
        {
            debt.Target->AddSkillPointsToAll(debt.Amount);
            AddSkillPointsToAll(-debt.Amount);
            _vectorDebts.RemoveAt(i);
        }
    }

    if (!HasUltimate(MapleUltimate::VectorGeometry))
    {
        _dodgeArmed = false;
        return;
    }

    // 躲避次数恢复
    if (_dodgeCharges < DodgeMaxCharges)
    {
        _dodgeTimer += dt;
        if (_dodgeTimer >= DodgeCooldown)
        {
            _dodgeTimer = 0.0f;
            _dodgeCharges++;
        }
    }
    else
    {
        _dodgeTimer = 0.0f;
    }

    // 已准备: 即将相撞时虚化
    if (_dodgeArmed && !IsPhased() && IsCollisionImminent())
    {
        Phase(PhaseDuration);
        _dodgeArmed = false;
    }
}

// 有赛车正在靠近，并且 0.3 秒内两车中心会进入 DodgeRadius
bool CarController::IsCollisionImminent() const
{
    const Vector3 myPos = GetRacerPosition();
    const Vector3 myVel = GetRacerVelocity();

    for (Racer* racer : GetRacers())
    {
        if (racer == this || !racer->GetVehicle())
            continue;

        const Vector3 d = racer->GetRacerPosition() - myPos;
        if ((float)d.Length() > 3000.0f)
            continue;

        const Vector3 v = racer->GetRacerVelocity() - myVel;
        const float closing = -(float)Vector3::Dot(d, v);
        if (closing <= 0.0f)
            continue; // 在远离

        const float v2 = (float)v.LengthSquared();
        if (v2 < 1.0f)
            continue;

        const float t = Math::Clamp(closing / v2, 0.0f, 0.3f);
        const Vector3 miss = d + v * t;
        if ((float)miss.Length() < DodgeRadius)
            return true;
    }
    return false;
}

// 半径内 (包括自己) 抓地力下降，最外 20% 平滑过渡
// 影响的是赛道，不是机娘，所以不检查免疫
void CarController::UpdateTopology()
{
    const Vector3 center = GetRacerPosition();
    const float inner = TopologyRadius * 0.8f;

    for (Racer* racer : GetRacers())
    {
        if (!racer->GetVehicle())
            continue;

        const float dist = (float)(racer->GetRacerPosition() - center).Length();
        float grip = 1.0f;
        if (dist <= inner)
            grip = TopologyGrip;
        else if (dist < TopologyRadius)
            grip = Math::Lerp(TopologyGrip, 1.0f, (dist - inner) / (TopologyRadius - inner));

        racer->SetGripMultiplier(grip);
        if (grip < 1.0f && !_topologyTouched.Contains(racer))
            _topologyTouched.Add(racer);
    }
}

void CarController::StopTopology()
{
    for (Racer* racer : _topologyTouched)
    {
        if (IsAlive(racer))
            racer->SetGripMultiplier(1.0f);
    }
    _topologyTouched.Clear();
    _topologyActive = false;
}

// 关闭脚本时: 所有被矢量几何拿走的属性还回去
void CarController::ClearVectorDebts()
{
    for (const VectorDebt& debt : _vectorDebts)
    {
        if (IsAlive(debt.Target))
            debt.Target->AddSkillPointsToAll(debt.Amount);
        AddSkillPointsToAll(-debt.Amount);
    }
    _vectorDebts.Clear();
}

float CarController::GetVectorStolenPoints() const
{
    float total = 0.0f;
    for (const VectorDebt& debt : _vectorDebts)
        total += debt.Amount;
    return total;
}
