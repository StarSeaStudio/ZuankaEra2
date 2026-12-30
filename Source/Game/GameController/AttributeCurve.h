#pragma once

#include "Engine/Core/Math/Math.h"

// Exponential attribute curve: Value = Base * Growth^points, points clamped to [0, 99.99].
struct AttributeCurve
{
    float Base;
    float Growth;

    static constexpr float MinPoints = 0.0f;
    static constexpr float MaxPoints = 99.99f;

    float ValueFromPoints(float points) const
    {
        points = Math::Clamp(points, 0.0f, 99.99f);
        return Base * Math::Pow(Growth, points);
    }
};

namespace Attr
{
    // Design-space units (see comments). Convert with the factors below.
    constexpr AttributeCurve Speed        { 82.7f, 1.0188f }; // km/h
    constexpr AttributeCurve Acceleration { 3.0f,  1.0165f }; // m/s^2
    constexpr AttributeCurve Handling     { 70.0f, 1.0092f }; // deg/s
    constexpr AttributeCurve Braking      { 15.0f, 1.0105f }; // m/s^2
    constexpr AttributeCurve Grip         { 0.40f, 1.0093f }; // ratio 0..1

    constexpr float KmhToCms  = 27.7778f; // km/h  -> cm/s
    constexpr float MsToCms   = 100.0f;   // m/s^2 -> cm/s^2
}