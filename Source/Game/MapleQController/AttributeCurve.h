#pragma once

#include "Engine/Core/Math/Math.h"

// =====================================================================
// 面板分数 -> 物理数值
//
// 分数 (points) 是唯一的真实数据：完美驾驶层数、参数覆写、矢量几何 (+1/-1)、
// 幽灵漫游 (x2) 都只改分数，然后用下面的曲线重新算出物理数值。
//
// 软上限: SoftCap > 0 时分数可以超过 100：
//   eff = p                                   (p <= 100)
//   eff = 100 + S * (1 - e^(-(p - 100) / S))  (p >  100, 永远不超过 100 + S)
// SoftCap = 0 时是硬上限 99.99 (旧行为)
// =====================================================================

namespace AttrMath
{
    constexpr float MinPoints = 0.0f;
    constexpr float MaxPoints = 99.99f;   // 硬上限
    constexpr float SoftStart = 100.0f;   // 软上限从这里开始

    // 能达到的最高有效分数: 100 + softCap，硬上限时是 99.99
    constexpr float MaxEffectivePoints(float softCap)
    {
        return softCap > 0.0f ? SoftStart + softCap : MaxPoints;
    }

    inline float EffectivePoints(float points, float softCap)
    {
        points = Math::Max(points, MinPoints);
        if (softCap <= 0.0f)
            return Math::Min(points, MaxPoints);
        if (points <= SoftStart)
            return points;
        return SoftStart + softCap * (1.0f - Math::Exp(-(points - SoftStart) / softCap));
    }
}

// 指数曲线: Value = Base * Growth^eff
// 新曲线的 Growth = (99 分的数值 / 0 分的数值)^(1/99)
struct AttributeCurve
{
    float Base;
    float Growth;
    float SoftCap = 0.0f;

    constexpr float MaxEffectivePoints() const { return AttrMath::MaxEffectivePoints(SoftCap); }

    float ValueFromPoints(float points) const
    {
        return Base * Math::Pow(Growth, AttrMath::EffectivePoints(points, SoftCap));
    }
};

// 二次曲线: Value = A*eff^2 + B*eff + C
struct QuadraticCurve
{
    float A;
    float B;
    float C;
    float SoftCap = 0.0f;

    constexpr float MaxEffectivePoints() const { return AttrMath::MaxEffectivePoints(SoftCap); }

    float ValueFromPoints(float points) const
    {
        const float p = AttrMath::EffectivePoints(points, SoftCap);
        return (A * p + B) * p + C;   // 霍纳法则
    }
};

// 收益递减曲线: Value = p / (p + K)，0..1，永远到不了 1，所以不需要上限
// p = K 时正好 0.5
struct ReductionCurve
{
    float K;

    float ValueFromPoints(float points) const
    {
        points = Math::Max(points, AttrMath::MinPoints);
        return points / (points + K);
    }
};

namespace Attr
{
    //                                                              0 分  ->  99 分        枫浅
    // 【加速度】= 最高速度
    constexpr AttributeCurve Speed           { 82.7f, 1.0188f, 10.0f }; // km/h     82.7 -> 523   99 -> 523 (上限 ~642)

    // 【弯道】= 轮胎抓地力：乘在每个车轮的 TireFrictionScale 上 (同一路面上比普通轮胎多抓多少)
    //  0 分 0.80 (旧胎)  50 分 1.00 (车本身的设置)  99 分 1.25 (上限 ~1.40)。
    //  实际过弯 g 值还要乘路面摩擦：柏油 ~1.0 g、砂石 ~0.7 g、雪 ~0.4 g、冰 ~0.15 g
    constexpr AttributeCurve CorneringGrip   { 0.8f,  1.004473f, 25.0f };// x 摩擦  0.80 -> 1.25

    // 【漂移】
    constexpr AttributeCurve DriftMaxYawRate { 60.0f, 1.01224f, 25.0f };// deg/s    60   -> 200   99 -> 200  (Drive::DriftMaxYawRate 是 rad/s, 要乘 DegToRad)
    constexpr AttributeCurve DriftYawAccel   { 1.5f,  1.01705f, 25.0f };// rad/s^2  1.5  -> 8.0   99 -> 8.0  (Drive::DriftSpeed)

    // 【集气】漂移时每秒获得的灵能，再乘 clamp(车速 / 100 km/h, 0, 1)
    constexpr AttributeCurve CollectGas      { 8.0f,  1.01410f, 25.0f };// 灵能/s   8    -> 32    60 -> 18.5

    // 【稳定性】= 容不容易失控 (角阻尼) + 失控后多久恢复正常 (恢复时间)。车重不再跟稳定性走 (Racer::BodyMassKg)
    constexpr AttributeCurve StabilityRecovery{ 2.0f, 0.979214f, 25.0f };// 秒     2.0  -> 0.25  20 -> 1.31
    constexpr AttributeCurve StabilityDamping{ 0.5f,  1.02353f, 25.0f };// 角阻尼  0.5  -> 5.0   20 -> 0.80

    // 【抗撞】撞车速度损失的减免比例
    constexpr ReductionCurve Resistance      { 60.0f };                  // 0..1    30 -> 0.33, 60 -> 0.50, 99 -> 0.62

    // 【续航】最大灵能。旧公式 0.120872x^2 - 2.53317x 在 21 分以下是负数，已替换
    constexpr QuadraticCurve Endurance       { 0.0755f, 0.0f, 200.0f, 25.0f }; // 灵能 200 -> 955  100 -> 955

    // 不在面板上 (加速度面板项是最高速度)，保留给实测 / 固定值使用
    constexpr AttributeCurve Acceleration    { 3.0f,  1.0165f };         // m/s^2   3.0  -> 15.2
    constexpr AttributeCurve Braking         { 15.0f, 1.0105f };         // m/s^2   15   -> 42
    constexpr AttributeCurve Grip            { 0.40f, 1.0093f };         // ratio   0.40 -> 1.0

    // ---- 撞车 ----
    constexpr float CollisionMaxSpeedLoss = 0.4f;    // 满速相撞、0 抗撞时损失 40% 车速
    constexpr float CollisionRefSpeedKmh  = 100.0f;  // 相对速度到这里就算满速相撞

    // 被车撞之后: 车速 *= (1 - 返回值)
    inline float CollisionSpeedLoss(float relativeSpeedKmh, float myResistancePoints)
    {
        const float impact = Math::Min(1.0f, Math::Abs(relativeSpeedKmh) / CollisionRefSpeedKmh);
        return CollisionMaxSpeedLoss * impact * (1.0f - Resistance.ValueFromPoints(myResistancePoints));
    }

    // ---- 单位换算 ----
    constexpr float KmhToCms  = 27.7778f;     // km/h  -> cm/s
    constexpr float MsToCms   = 100.0f;       // m/s^2 -> cm/s^2
    constexpr float DegToRad  = 0.01745329f;  // deg   -> rad
}
