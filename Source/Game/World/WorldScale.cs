using FlaxEngine;

namespace Game;

/// <summary>
/// 比例尺：地图按小车做的，车的物理尺寸约是真车的 1 / <see cref="Scale"/>。
/// 显示给玩家的车速 / 距离 = 物理值 × 比例尺，看起来就是真车的数字。
/// 比例尺的数值只在 C++ 的 Racer::GetWorldScale 里改。
/// </summary>
public static class WorldScale
{
    /// <summary>Flax 的速度单位是 cm/s：1 km/h = 27.7778 cm/s。</summary>
    public const float KmhToCms = 27.7778f;

    /// <summary>比例尺 (约 2.3)。</summary>
    public static float Scale => Racer.GetWorldScale();

    /// <summary>物理速度 (cm/s) → 显示车速 (km/h)。</summary>
    public static float ToDisplayKmh(float cmPerSecond) => cmPerSecond / KmhToCms * Scale;

    /// <summary>
    /// 速度表倍数：车的模型比真车小，照实显示会觉得慢，所以速度表上的数字乘这个。
    /// 只改显示，不影响重力、极速和手感。想调就改这里。
    /// </summary>
    public const float SpeedometerFactor = 2.3f;

    /// <summary>物理速度 (cm/s) → 速度表上给玩家看的车速 (km/h)。调参面板和面板分数不用它，用 <see cref="ToDisplayKmh"/>。</summary>
    public static float ToSpeedometerKmh(float cmPerSecond) => ToDisplayKmh(cmPerSecond) * SpeedometerFactor;

    /// <summary>物理距离 (cm) → 显示距离 (米)。</summary>
    public static float ToDisplayMeters(float cm) => cm / 100.0f * Scale;

    /// <summary>
    /// 物理加速度 (cm/s²) → 显示世界里的 g 值 (拿来和真车比)。
    /// 显示世界的长度和速度都是物理的 × 比例尺，所以加速度也是 × 比例尺，再除以真实重力 981 cm/s²。
    /// </summary>
    public static float ToDisplayG(float cmPerSecond2) => cmPerSecond2 * Scale / 981.0f;
}
