#include "Enemy.h"
#include "Engine/Physics/Actors/WheeledVehicle.h"
#include "Engine/Physics/Physics.h"
#include "Engine/Physics/Colliders/Collider.h"
#include "Engine/Level/Level.h"
#include "Engine/Audio/AudioSource.h"
#include "Engine/Content/Content.h"
#include "Engine/Engine/Globals.h"
#include "Engine/Engine/Time.h"
#include "Engine/Core/Log.h"
#include "Engine/Core/Math/Math.h"

Array<Enemy*> Enemy::AllEnemies;

static const float RayAngles[5]  = { -90.0f, -45.0f, 0.0f, 45.0f, 90.0f };
static const float RayWeights[5] = { 0.3f, 0.7f, 1.0f, 0.7f, 0.3f }; // side rays push less (track edges)

static float MoveTowards(float current, float target, float maxDelta)
{
    if (Math::Abs(target - current) <= maxDelta)
        return target;
    return current + (target > current ? maxDelta : -maxDelta);
}

Enemy::Enemy(const SpawnParams& params)
    : Racer(params)
{
    _tickUpdate = true;
}

void Enemy::OnEnable()
{
    actor = ScriptingObject::Cast<WheeledVehicle>(GetActor());
    if (!actor)
    {
        LOG(Warning, "Enemy script must be attached to a WheeledVehicle");
        return;
    }

    // Panel points / collisions / skill state (shared with the player cars)
    Racer::OnEnable();

    // One shared spline for all enemies: find it by name if not assigned.
    if (!Path)
        Path = ScriptingObject::Cast<Spline>(Level::FindActor(PathName));
    // Endpoint: find by name if not assigned.
    if (!Goal)
        Goal = Level::FindActor(GoalName);
    if (!Path && !Goal)
        LOG(Warning, "Enemy: no Spline '{0}' and no Goal '{1}' found, driving straight", PathName, GoalName);
    else if (!Path)
        LOG(Info, "Enemy: no Spline '{0}', driving toward Goal '{1}'", PathName, GoalName);

    // Spread enemies over 5 lanes by spawn order, so they don't drive single-file.
    const int32 index = AllEnemies.Count();
    laneOffset = (float)((index % 5) - 2) * LaneSpacing;
    if (!AllEnemies.Contains(this))
        AllEnemies.Add(this);

    // Audio (created once; the old version made a new AudioSource on every enable).
    // 没选声音就不放声音
    if (EngineSound && !audioSource)
    {
        audioSource = New<AudioSource>();
        audioSource->Clip = EngineSound;
        audioSource->SetIsLooping(true);
        audioSource->SetParent(GetActor(), false);
    }

    throttle = steer = stuckTimer = reverseTimer = 0.0f;
}

void Enemy::OnDisable()
{
    Racer::OnDisable();
    AllEnemies.Remove(this);
    if (actor)
    {
        actor->SetThrottle(0.0f);
        actor->SetSteering(0.0f);
    }
}

void Enemy::OnUpdate()
{
    const float dt = Time::GetDeltaTime();
    UpdateRacer(dt); // skill timers, re-apply panel points when they change

    if (!actor || !AutoForward)
        return;

    const Transform t = actor->GetTransform();
    const Vector3 forward = t.GetForward();
    const Vector3 right = t.GetRight();
    const Vector3 up = t.GetUp();
    const float forwardSpeed = actor->GetForwardSpeed();

    // UpdateAudio(forwardSpeed);

    // ---------- Finish: stop at the goal ----------
    if (Goal)
    {
        Vector3 toGoal = Goal->GetPosition() - actor->GetPosition();
        toGoal.Y = 0;
        if ((float)toGoal.Length() < FinishRadius)
        {
            throttle = 0.0f;
            actor->SetThrottle(0.0f);
            actor->SetBrake(1.0f);
            return;
        }
    }

    // ---------- Unstick: reverse for a moment, steering the other way ----------
    if (reverseTimer > 0.0f)
    {
        reverseTimer -= dt;
        actor->SetThrottle(-1.0f); // brakes, then reverses
        actor->SetSteering(reverseSteer);
        return;
    }
    if (throttle > 0.2f && Math::Abs(forwardSpeed) < StuckSpeed)
        stuckTimer += dt;
    else
        stuckTimer = 0.0f;
    if (stuckTimer > StuckTime)
    {
        stuckTimer = 0.0f;
        reverseTimer = ReverseTime;
        reverseSteer = -steer;
        throttle = 0.0f;
        return;
    }

    // ---------- Attraction: look-ahead point on the racing line ----------
    float curveAngle = 0.0f;
    Vector3 toTarget = forward;
    if (Path)
    {
        toTarget = GetTargetPoint(curveAngle) - actor->GetPosition();
    }
    else if (Goal)
    {
        // No spline: aim at the goal, shifted sideways into this enemy's lane
        // so all 20 cars don't converge on the exact same point.
        Vector3 goalDir = Goal->GetPosition() - actor->GetPosition();
        goalDir.Y = 0;
        goalDir.Normalize();
        const Vector3 laneRight = Vector3::Cross(Vector3::Up, goalDir);
        toTarget = Goal->GetPosition() + laneRight * laneOffset - actor->GetPosition();
    }
    toTarget.Y = 0;
    toTarget.Normalize();

    // ---------- Repulsion: blocks (rays) + other enemies, sideways only ----------
    float frontBlock = 0.0f;
    const float lateral = GetAvoidance(forward, right, up, frontBlock);
    Vector3 desired = toTarget + right * lateral;
    desired.Y = 0;
    desired.Normalize();

    // ---------- Steering ----------
    const float x = (float)Vector3::Dot(desired, right);
    const float z = (float)Vector3::Dot(desired, forward);
    const float angle = Math::Atan2(x, z) * RadiansToDegrees;
    float targetSteer = Math::Clamp(angle / MaxSteerAngle, -1.0f, 1.0f);
    if (InvertSteering)
        targetSteer = -targetSteer;
    steer = MoveTowards(steer, targetSteer, SteerRate * dt);
    actor->SetSteering(steer);

    // ---------- Throttle: slow for curves and for blocks close ahead ----------
    const float curveFactor = Math::Saturate(curveAngle / CurveBrakeAngle);
    float targetThrottle = CruiseThrottle * Math::Lerp(1.0f, MinCurveThrottle, curveFactor);
    targetThrottle *= 1.0f - 0.6f * frontBlock;
    if (targetThrottle > throttle)
        throttle = Math::Min(throttle + Acceleration * dt, targetThrottle); // ease in
    else
        throttle = targetThrottle;                                          // back off instantly
    actor->SetThrottle(throttle);

    // Panel points: top speed + cornering. The assist wants the world turn direction,
    // so undo InvertSteering (that flag only fixes the vehicle's input sign).
    if (UsePanelPoints)
    {
        ApplySpeedAssist(throttle, dt);
        ApplyStabilityAssist(false, dt);
    }
}

Vector3 Enemy::GetTargetPoint(float& curveAngle) const
{
    Spline* s = Path.Get();
    const float duration = s->GetSplineDuration();
    const float length = Math::Max(s->GetSplineLength(), 1.0f);
    const float tNow = s->GetSplineTimeClosestToPoint(actor->GetPosition());

    // Look further ahead at higher speed (approximate distance -> spline time).
    const float speed = Math::Max(actor->GetForwardSpeed(), 0.0f);
    const float aheadCm = LookAhead + speed * 0.5f;
    const float tAhead = Math::Min(tNow + aheadCm * duration / length, duration);

    // How much the road bends between here and the look-ahead point.
    const Vector3 dirNow = s->GetSplineDirection(tNow);
    Vector3 dirAhead = s->GetSplineDirection(tAhead);
    const float dot = Math::Clamp((float)Vector3::Dot(dirNow, dirAhead), -1.0f, 1.0f);
    curveAngle = Math::Acos(dot) * RadiansToDegrees;

    // Offset into this enemy's lane.
    dirAhead.Y = 0;
    dirAhead.Normalize();
    const Vector3 laneRight = Vector3::Cross(Vector3::Up, dirAhead);
    return s->GetSplinePoint(tAhead) + laneRight * laneOffset;
}

float Enemy::GetAvoidance(const Vector3& forward, const Vector3& right, const Vector3& up, float& frontBlock) const
{
    float lateral = 0.0f;   // + = push right, - = push left
    float closeness[5] = { 0, 0, 0, 0, 0 };
    const Vector3 origin = actor->GetPosition() + forward * RayForward + up * RayHeight;

    for (int32 i = 0; i < 5; i++)
    {
        const float a = RayAngles[i] * DegreesToRadians;
        const Vector3 dir = forward * Math::Cos(a) + right * Math::Sin(a);
        RayCastHit hit;
        const bool blocked = Physics::RayCast(origin, dir, hit, RayLength, ObstacleLayers, false)
                             && hit.Normal.Y < 0.7f; // mostly-flat surface = ground/ramp, ignore
        closeness[i] = blocked ? 1.0f - hit.Distance / RayLength : 0.0f; // 0 far .. 1 touching
#if COMPILE_WITH_DEBUG_DRAW
        // Uncomment to see the rays (needs #include "Engine/Debug/DebugDraw.h"):
        // DEBUG_DRAW_LINE(origin, origin + dir * (blocked ? hit.Distance : RayLength), blocked ? Color::Red : Color::Green, 0, true);
#endif
        // Side rays push away from their side.
        const float c2 = closeness[i] * closeness[i];
        lateral -= Math::Sin(a) * c2 * RayWeights[i] * AvoidStrength;
    }

    // Center ray: a block dead ahead has no sideways push, so dodge toward the clearer side.
    const float c0 = closeness[2] * closeness[2];
    if (c0 > 0.0f)
    {
        const float leftBlocked = closeness[0] + closeness[1];
        const float rightBlocked = closeness[3] + closeness[4];
        float side = rightBlocked < leftBlocked ? 1.0f : -1.0f;
        if (Math::Abs(rightBlocked - leftBlocked) < 0.05f)
            side = laneOffset >= 0.0f ? 1.0f : -1.0f; // tie: go toward own lane side
        lateral += side * c0 * RayWeights[2] * AvoidStrength;
    }
    frontBlock = Math::Max(closeness[1], Math::Max(closeness[2], closeness[3]));

    // Other enemies: push sideways away from nearby cars.
    for (Enemy* other : AllEnemies)
    {
        if (other == this || !other->actor)
            continue;
        Vector3 d = actor->GetPosition() - other->actor->GetPosition();
        d.Y = 0;
        const float dist = (float)d.Length();
        if (dist < 1.0f || dist > CarAvoidRadius)
            continue;
        const float c = 1.0f - dist / CarAvoidRadius;
        lateral += (float)Vector3::Dot(d / dist, right) * c * c * CarAvoidStrength;
    }

    return lateral;
}

void Enemy::UpdateAudio(float forwardSpeed)
{
    if (!audioSource || !audioSource->Clip)
        return;
    // if (forwardSpeed > 0.0f && audioSource->GetState() != AudioSource::States::Playing)
    //     audioSource->Play();
} 