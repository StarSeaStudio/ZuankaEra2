using System;

namespace Game;

/// <summary>
/// C# copy of MapleQController/AttributeCurve.h. Keep both in sync when tuning.
/// Points are the real data; skills and stacks change points, the curves turn them into physics values.
/// Soft cap (SoftCap &gt; 0): eff = p up to 100, then 100 + S * (1 - e^(-(p - 100) / S)), never above 100 + S.
/// SoftCap = 0 means the old hard cap at 99.99.
/// </summary>
public static class AttrMath
{
    public const float MinPoints = 0.0f;
    public const float MaxPoints = 99.99f;
    public const float SoftStart = 100.0f;

    /// <summary>Highest effective points: 100 + softCap, or 99.99 with a hard cap.</summary>
    public static float MaxEffectivePoints(float softCap)
    {
        return softCap > 0.0f ? SoftStart + softCap : MaxPoints;
    }

    /// <summary>Raw points -> points the curve actually uses.</summary>
    public static float EffectivePoints(float points, float softCap)
    {
        points = MathF.Max(points, MinPoints);
        if (softCap <= 0.0f)
            return MathF.Min(points, MaxPoints);
        if (points <= SoftStart)
            return points;
        return SoftStart + softCap * (1.0f - MathF.Exp(-(points - SoftStart) / softCap));
    }

    /// <summary>Inverse of <see cref="EffectivePoints"/>. Returns +Infinity if eff is at or above the soft ceiling.</summary>
    public static float RawPoints(float eff, float softCap)
    {
        eff = MathF.Max(eff, MinPoints);
        if (softCap <= 0.0f)
            return MathF.Min(eff, MaxPoints);
        if (eff <= SoftStart)
            return eff;
        float t = 1.0f - (eff - SoftStart) / softCap;
        if (t <= 0.0f)
            return float.PositiveInfinity;
        return SoftStart - softCap * MathF.Log(t);
    }
}

/// <summary>value = Base * Growth^eff. For a new curve: Growth = (valueAt99 / valueAt0)^(1/99).</summary>
public readonly struct AttributeCurve
{
    public readonly float Base;
    public readonly float Growth;
    public readonly float SoftCap;

    public AttributeCurve(float @base, float growth, float softCap = 0.0f)
    {
        Base = @base;
        Growth = growth;
        SoftCap = softCap;
    }

    /// <summary>Highest effective points this curve can reach (100 + SoftCap, or 99.99 with a hard cap).</summary>
    public float MaxEffectivePoints => AttrMath.MaxEffectivePoints(SoftCap);

    public float ValueFromPoints(float points)
    {
        return Base * MathF.Pow(Growth, AttrMath.EffectivePoints(points, SoftCap));
    }

    /// <summary>Points that actually affect the car (soft cap applied), 0..MaxEffectivePoints.</summary>
    public float EffectivePointsFromValue(float value)
    {
        return AttrMath.EffectivePoints(PointsFromValue(value), SoftCap);
    }

    /// <summary>points = ln(value / Base) / ln(Growth), then undo the soft cap. Values below Base give 0 points.</summary>
    public float PointsFromValue(float value)
    {
        if (value <= Base)
            return AttrMath.MinPoints;
        return AttrMath.RawPoints(MathF.Log(value / Base) / MathF.Log(Growth), SoftCap);
    }
}

/// <summary>value = A*eff^2 + B*eff + C.</summary>
public readonly struct QuadraticCurve
{
    public readonly float A;
    public readonly float B;
    public readonly float C;
    public readonly float SoftCap;

    public QuadraticCurve(float a, float b, float c, float softCap = 0.0f)
    {
        A = a;
        B = b;
        C = c;
        SoftCap = softCap;
    }

    /// <summary>Highest effective points this curve can reach (100 + SoftCap, or 99.99 with a hard cap).</summary>
    public float MaxEffectivePoints => AttrMath.MaxEffectivePoints(SoftCap);

    public float ValueFromPoints(float points)
    {
        float p = AttrMath.EffectivePoints(points, SoftCap);
        return (A * p + B) * p + C;
    }

    /// <summary>Points that actually affect the car (soft cap applied), 0..MaxEffectivePoints.</summary>
    public float EffectivePointsFromValue(float value)
    {
        return AttrMath.EffectivePoints(PointsFromValue(value), SoftCap);
    }

    /// <summary>Solves A*p^2 + B*p + C = value on the rising side of the curve, then undoes the soft cap.</summary>
    public float PointsFromValue(float value)
    {
        float eff;
        if (MathF.Abs(A) < 1e-8f)
        {
            if (MathF.Abs(B) < 1e-8f)
                return AttrMath.MinPoints;
            eff = (value - C) / B;
        }
        else
        {
            float disc = B * B - 4.0f * A * (C - value);
            if (disc < 0.0f)
                return AttrMath.MinPoints;
            eff = (-B + MathF.Sqrt(disc)) / (2.0f * A);
        }
        return AttrMath.RawPoints(eff, SoftCap);
    }
}

/// <summary>value = p / (p + K), 0..1 with diminishing returns (p = K gives 0.5). Needs no cap.</summary>
public readonly struct ReductionCurve
{
    public readonly float K;

    public ReductionCurve(float k)
    {
        K = k;
    }

    public float ValueFromPoints(float points)
    {
        points = MathF.Max(points, AttrMath.MinPoints);
        return points / (points + K);
    }

    /// <summary>p = K * v / (1 - v).</summary>
    public float PointsFromValue(float value)
    {
        if (value <= 0.0f)
            return AttrMath.MinPoints;
        if (value >= 1.0f)
            return float.PositiveInfinity;
        return K * value / (1.0f - value);
    }
}

/// <summary>
/// Same numbers as the C++ Attr namespace. Keep both in sync when tuning.
/// </summary>
public static class Attr
{
    //                                                                          0 pts -> 99 pts      Maple-Q
    // 加速度 = top speed
    public static readonly AttributeCurve Speed            = new(82.7f, 1.0188f, 10.0f);   // km/h     82.7 -> 523   99 -> 523 (cap ~642)

    // 弯道 = tire grip, multiplies every wheel's TireFrictionScale (real cornering g = this x surface friction)
    public static readonly AttributeCurve CorneringGrip    = new(0.8f,  1.004473f, 25.0f); // x grip   0.80 -> 1.25  (50 pts = 1.00)

    // 漂移
    public static readonly AttributeCurve DriftMaxYawRate  = new(60.0f, 1.01224f, 25.0f);  // deg/s    60   -> 200   99 -> 200  (Drive.DriftMaxYawRate is rad/s)
    public static readonly AttributeCurve DriftYawAccel    = new(1.5f,  1.01705f, 25.0f);  // rad/s^2  1.5  -> 8.0   99 -> 8.0  (Drive.DriftSpeed)

    // 集气: energy per second while drifting, times clamp(speed / 100 km/h, 0, 1)
    public static readonly AttributeCurve CollectGas       = new(8.0f,  1.01410f, 25.0f);  // /s       8    -> 32    60 -> 18.5

    // 稳定性: how easily the car loses control (angular damping) + how long it takes to recover. Mass is Racer.BodyMassKg now
    public static readonly AttributeCurve StabilityRecovery = new(2.0f, 0.979214f, 25.0f); // seconds  2.0  -> 0.25  20 -> 1.31
    public static readonly AttributeCurve StabilityDamping = new(0.5f,  1.02353f, 25.0f);  // damping  0.5  -> 5.0   20 -> 0.80

    // 抗撞: fraction of collision speed loss that is blocked
    public static readonly ReductionCurve Resistance       = new(60.0f);                   // 0..1     30 -> 0.33, 60 -> 0.50, 99 -> 0.62

    // 续航: max energy. Old 0.120872x^2 - 2.53317x was negative below 21 pts, replaced
    public static readonly QuadraticCurve Endurance        = new(0.0755f, 0.0f, 200.0f, 25.0f); // energy 200 -> 955  100 -> 955

    // Not on the panel (加速度 is top speed). Kept for measuring / fixed values
    public static readonly AttributeCurve Acceleration     = new(3.0f,  1.0165f);          // m/s^2    3.0  -> 15.2
    public static readonly AttributeCurve Braking          = new(15.0f, 1.0105f);          // m/s^2    15   -> 42
    public static readonly AttributeCurve Grip             = new(0.40f, 1.0093f);          // ratio    0.40 -> 1.0

    // ---- Collisions ----
    public const float CollisionMaxSpeedLoss = 0.4f;   // full-speed hit with 0 resistance loses 40% speed
    public const float CollisionRefSpeedKmh  = 100.0f; // relative speed counted as a full-speed hit

    /// <summary>After being hit by a car: speed *= (1 - result).</summary>
    public static float CollisionSpeedLoss(float relativeSpeedKmh, float myResistancePoints)
    {
        float impact = MathF.Min(1.0f, MathF.Abs(relativeSpeedKmh) / CollisionRefSpeedKmh);
        return CollisionMaxSpeedLoss * impact * (1.0f - Resistance.ValueFromPoints(myResistancePoints));
    }

    // ---- Units ----
    public const float KmhToCms = 27.7778f;    // km/h  -> cm/s (Flax units are cm)
    public const float MsToCms  = 100.0f;      // m/s^2 -> cm/s^2
    public const float DegToRad = 0.01745329f; // deg   -> rad
}
