#pragma once

#include "Engine/Core/Math/Math.h"

// Every attribute uses the same shape as speed:
//     value  = Base * Growth^points          (points: 0 .. 99.99)
//     points = ln(value / Base) / ln(Growth)
struct AttributeCurve
{
    float Base;
    float Growth;

    float ValueFromPoints(float points) const
    {
        points = Math::Clamp(points, 0.0f, 99.99f);
        return Base * Math::Pow(Growth, points);
    }

    float PointsFromValue(float value) const
    {
        value = Math::Max(value, Base);
        return Math::Clamp(Math::Log(value / Base) / Math::Log(Growth), 0.0f, 99.99f);
    }

    static AttributeCurve Fit(float points1, float value1, float points2, float value2)
    {
        AttributeCurve c;
        c.Growth = Math::Pow(value2 / value1, 1.0f / (points2 - points1));
        c.Base = value1 / Math::Pow(c.Growth, points1);
        return c;
    }
};

//                                       Base     Growth      0 pts -> 99 pts
// Speed         (km/h)                  82.7     1.0188      82.7  -> 523
// Acceleration  (m/s^2)                 3.0      1.0165      3.0   -> 15.2
// Handling      (max turn deg/s)        70.0     1.0092      70    -> 173
// Braking       (m/s^2)                 15.0     1.0105      15    -> 42
// Grip          (turn kept at top speed, 0..1)  0.40  1.0093  0.40 -> 1.0
// Reflex        (steering response, 1/s) 2.5     1.0093      2.5   -> 6.3
// Vision        (ray length, cm)        400.0    1.0093      400   -> 1000
// Skill         (min throttle in curves, 0..1)  0.30  1.0103  0.30 -> 0.83
namespace Attr
{
    static const AttributeCurve Speed        = { 82.7f,  1.0188f };
    static const AttributeCurve Acceleration = { 3.0f,   1.0165f };
    static const AttributeCurve Handling     = { 70.0f,  1.0092f };
    static const AttributeCurve Braking      = { 15.0f,  1.0105f };
    static const AttributeCurve Grip         = { 0.40f,  1.0093f };
    static const AttributeCurve Reflex       = { 2.5f,   1.0093f };
    static const AttributeCurve Vision       = { 400.0f, 1.0093f };
    static const AttributeCurve Skill        = { 0.30f,  1.0103f };

    static const float KmhToCms = 27.7778f; // km/h -> cm/s (Flax units are cm)
    static const float MsToCms = 100.0f;    // m/s(^2) -> cm/s(^2)
}