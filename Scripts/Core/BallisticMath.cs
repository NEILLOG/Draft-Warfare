using System;
using System.Collections.Generic;
using Godot;

namespace DraftWarfare.Core;

/// <summary>
/// Pure deterministic ballistic stepper with zero Godot Node dependencies.
/// Shared identically by Projectile, TrajectoryPreview, and EnemyTankAI to guarantee 100% trajectory match.
/// </summary>
public static class BallisticMath
{
    public const float FixedPhysicsDelta = 1.0f / 60.0f;
    public const float DefaultWindAccelFactor = 30.0f;

    public readonly struct TrajectorySimulationResult
    {
        public TrajectorySimulationResult(
            IReadOnlyList<Vector2> points,
            bool hasApex,
            Vector2 apexPosition,
            int apexPointIndex,
            bool hitObstacle)
        {
            Points = points;
            HasApex = hasApex;
            ApexPosition = apexPosition;
            ApexPointIndex = apexPointIndex;
            HitObstacle = hitObstacle;
        }

        public IReadOnlyList<Vector2> Points { get; }
        public bool HasApex { get; }
        public Vector2 ApexPosition { get; }
        public int ApexPointIndex { get; }
        public bool HitObstacle { get; }
    }

    /// <summary>
    /// Advances position and velocity by one deterministic integration step.
    /// </summary>
    public static void Step(
        ref Vector2 pos,
        ref Vector2 vel,
        float wind,
        float gravity,
        float windScale,
        float gravityScale,
        float dt)
    {
        Step(ref pos, ref vel, wind, gravity, windScale, gravityScale, dt, DefaultWindAccelFactor);
    }

    /// <summary>
    /// Advances position and velocity by one deterministic integration step with configurable wind factor.
    /// </summary>
    public static void Step(
        ref Vector2 pos,
        ref Vector2 vel,
        float wind,
        float gravity,
        float windScale,
        float gravityScale,
        float dt,
        float windAccelFactor)
    {
        vel.X += wind * windAccelFactor * windScale * dt;
        vel.Y += gravity * gravityScale * dt;
        pos += vel * dt;
    }

    /// <summary>
    /// Returns a unit vector pointing along the barrel elevation in Godot 2D coordinates (-Y is up).
    /// </summary>
    public static Vector2 ComputeFireDirection(float elevationDeg, int facingDirection)
    {
        float rad = Mathf.DegToRad(elevationDeg);
        float signX = facingDirection >= 0 ? 1.0f : -1.0f;
        return new Vector2(Mathf.Cos(rad) * signX, -Mathf.Sin(rad)).Normalized();
    }

    /// <summary>
    /// Computes initial projectile velocity from elevation angle, facing sign (+1/-1), and speed.
    /// </summary>
    public static Vector2 ComputeLaunchVelocity(float elevationDeg, int facingDirection, float launchSpeed)
    {
        return ComputeFireDirection(elevationDeg, facingDirection) * launchSpeed;
    }

    /// <summary>
    /// Simulates ghost trajectory dots by stepping strictly in FixedPhysicsDelta (60 Hz) sub-steps,
    /// ensuring every preview dot lies bit-for-bit on the live projectile path.
    /// </summary>
    public static TrajectorySimulationResult SimulateTrajectory(
        Vector2 startPos,
        Vector2 initialVel,
        float wind,
        float gravity,
        float windScale,
        float gravityScale,
        int ghostSteps,
        float ghostStepDelta,
        float windAccelFactor = DefaultWindAccelFactor,
        Func<Vector2, bool>? stopPredicate = null)
    {
        var points = new List<Vector2>(Mathf.Max(0, ghostSteps));
        Vector2 pos = startPos;
        Vector2 vel = initialVel;

        int subStepsPerDot = Mathf.Max(1, Mathf.RoundToInt(ghostStepDelta / FixedPhysicsDelta));
        bool hasApex = false;
        Vector2 apexPos = startPos;
        int apexPointIndex = -1;
        bool hitObstacle = false;
        int totalSubSteps = 0;

        for (int dot = 0; dot < ghostSteps; dot++)
        {
            for (int sub = 0; sub < subStepsPerDot; sub++)
            {
                float prevVelY = vel.Y;
                Step(ref pos, ref vel, wind, gravity, windScale, gravityScale, FixedPhysicsDelta, windAccelFactor);
                totalSubSteps++;

                if (!hasApex && prevVelY < 0.0f && vel.Y >= 0.0f)
                {
                    hasApex = true;
                    apexPos = pos;
                    apexPointIndex = dot;
                }

                // Skip obstacle check on the first 2 ticks right out of the barrel
                if (totalSubSteps > 2 && stopPredicate != null && stopPredicate(pos))
                {
                    points.Add(pos);
                    hitObstacle = true;
                    return new TrajectorySimulationResult(points, hasApex, apexPos, apexPointIndex, hitObstacle);
                }
            }

            points.Add(pos);
        }

        return new TrajectorySimulationResult(points, hasApex, apexPos, apexPointIndex, hitObstacle);
    }
}
