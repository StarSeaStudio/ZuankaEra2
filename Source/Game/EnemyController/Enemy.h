#pragma once

#include "Engine/Scripting/Script.h"
#include "Engine/Scripting/ScriptingObjectReference.h"
#include "Engine/Content/AssetReference.h"
#include "Engine/Core/Collections/Array.h"
#include "Engine/Core/Types/String.h"
#include "Engine/Core/Math/Vector3.h"
#include "Engine/Audio/AudioClip.h"
#include "Engine/Level/Actors/Spline.h"
#include "../Racer/Racer.h"

class WheeledVehicle;
class AudioSource;

/// <summary>
/// AI racer: follows a shared racing-line spline, dodges blocks with 5 rays,
/// keeps distance from other enemies, brakes for curves, reverses when stuck.
/// Panel points (Racer): tick UsePanelPoints so speed / cornering / stability / resistance
/// come from points, and skills like Parameter Overwrite and Vector Geometry affect this car.
/// </summary>
API_CLASS() class GAME_API Enemy : public Racer
{
    API_AUTO_SERIALIZATION();
    DECLARE_SCRIPTING_TYPE(Enemy);

public:
    // ---------------- Original settings ----------------
    API_FIELD() bool AutoForward = true;       // AI drives by itself
    API_FIELD() float CruiseThrottle = 0.6f;   // 0..1, how hard each enemy pushes the gas
    API_FIELD() float Acceleration = 0.5f;     // throttle rise per second
    API_FIELD() float Endurance = 1000.0f;
    API_FIELD() float stability = 1000.0f;
    API_FIELD() float TurnSpeed = 0.5f;
    API_FIELD() float DriftSpeed = 1000.0f;
    API_FIELD() float collectGas = 1000.0f;

    // Engine sound. Assign in the editor; leave empty for no sound.
    API_FIELD() AssetReference<AudioClip> EngineSound;

    // ---------------- Route (shared by all enemies) ----------------
    // Leave empty: every enemy finds the spline named PathName automatically.
    API_FIELD() ScriptingObjectReference<Spline> Path;
    API_FIELD() String PathName = TEXT("RacingLine");
    // Endpoint. Used as the target when there is no spline, and to stop at the finish.
    // Leave empty: every enemy finds the actor named GoalName automatically.
    API_FIELD() ScriptingObjectReference<Actor> Goal;
    API_FIELD() String GoalName = TEXT("Goal");
    API_FIELD() float FinishRadius = 1000.0f;   // cm: stop when this close to the goal
    API_FIELD() float LookAhead = 1500.0f;      // cm ahead on the spline to aim at
    API_FIELD() float LaneSpacing = 250.0f;     // cm between the 5 lanes

    // ---------------- Obstacle rays ----------------
    API_FIELD() float RayForward = 250.0f;      // cm in front of the car's pivot
    API_FIELD() float RayHeight = 60.0f;        // cm above the car's pivot
    API_FIELD() float RayLength = 1500.0f;      // cm
    API_FIELD() uint32 ObstacleLayers = MAX_uint32; // exclude the layer your cars' own colliders use if rays hit self
    API_FIELD() float AvoidStrength = 2.0f;

    // ---------------- Other enemies ----------------
    API_FIELD() float CarAvoidRadius = 600.0f;  // cm
    API_FIELD() float CarAvoidStrength = 1.0f;

    // ---------------- Steering / speed ----------------
    API_FIELD() float MaxSteerAngle = 35.0f;    // heading error (deg) that gives full steering
    API_FIELD() float SteerRate = 4.0f;         // steering change per second
    API_FIELD() bool InvertSteering = false;    // tick if cars turn the wrong way
    API_FIELD() float CurveBrakeAngle = 45.0f;  // curve this sharp (deg) ahead -> slowest speed
    API_FIELD() float MinCurveThrottle = 0.35f; // fraction of CruiseThrottle in the sharpest curves

    // ---------------- Unstick ----------------
    API_FIELD() float StuckSpeed = 100.0f;      // cm/s
    API_FIELD() float StuckTime = 1.5f;         // s
    API_FIELD() float ReverseTime = 1.2f;       // s

public:
    void OnEnable() override;
    void OnDisable() override;
    void OnUpdate() override;

private:
    Vector3 GetTargetPoint(float& curveAngle) const;
    float GetAvoidance(const Vector3& forward, const Vector3& right, const Vector3& up, float& frontBlock) const;
    void UpdateAudio(float forwardSpeed);

    WheeledVehicle* actor = nullptr;
    AudioSource* audioSource = nullptr;
    float throttle = 0.0f;
    float steer = 0.0f;
    float laneOffset = 0.0f;
    float stuckTimer = 0.0f;
    float reverseTimer = 0.0f;
    float reverseSteer = 0.0f;

    static Array<Enemy*> AllEnemies;
};