using DraftWarfare.Core;
using Godot;
using Xunit;

namespace DraftWarfare.Tests;

public sealed class BallisticMathTests
{
    [Fact]
    public void ComputeFireDirection_SupportsFlatNegativeAndHighArcAngles()
    {
        Vector2 flatRight = BallisticMath.ComputeFireDirection(0.0f, 1);
        Assert.Equal(1.0f, flatRight.X, precision: 4);
        Assert.Equal(0.0f, flatRight.Y, precision: 4);

        Vector2 downhillRight = BallisticMath.ComputeFireDirection(-12.0f, 1);
        Assert.True(downhillRight.X > 0.9f);
        Assert.True(downhillRight.Y > 0.15f); // Godot +Y is downward

        Vector2 highArcLeft = BallisticMath.ComputeFireDirection(60.0f, -1);
        Assert.True(highArcLeft.X < -0.45f);
        Assert.True(highArcLeft.Y < -0.80f); // Godot -Y is upward
    }

    [Fact]
    public void Step_AppliesWindDirectionAndRespectsZeroWindScale()
    {
        Vector2 posPosWind = Vector2.Zero;
        Vector2 velPosWind = new Vector2(400.0f, -400.0f);
        BallisticMath.Step(ref posPosWind, ref velPosWind, wind: 4.0f, gravity: 680.0f, windScale: 1.0f, gravityScale: 1.0f, dt: BallisticMath.FixedPhysicsDelta, windAccelFactor: 58.0f);

        Vector2 posNoWind = Vector2.Zero;
        Vector2 velNoWind = new Vector2(400.0f, -400.0f);
        BallisticMath.Step(ref posNoWind, ref velNoWind, wind: 4.0f, gravity: 680.0f, windScale: 0.0f, gravityScale: 1.0f, dt: BallisticMath.FixedPhysicsDelta, windAccelFactor: 58.0f);

        Assert.True(velPosWind.X > velNoWind.X);
        Assert.Equal(400.0f, velNoWind.X, precision: 4);
        Assert.Equal(velPosWind.Y, velNoWind.Y, precision: 4);
    }

    [Fact]
    public void SimulateTrajectory_MatchesLiveFixedPhysicsStepsBitForBit()
    {
        Vector2 start = new Vector2(240.0f, 520.0f);
        Vector2 initialVel = BallisticMath.ComputeLaunchVelocity(55.0f, 1, 780.0f);

        BallisticMath.TrajectorySimulationResult sim = BallisticMath.SimulateTrajectory(
            start,
            initialVel,
            wind: -2.5f,
            gravity: 680.0f,
            windScale: 1.0f,
            gravityScale: 1.0f,
            ghostSteps: 20,
            ghostStepDelta: 0.05f,
            windAccelFactor: 58.0f);

        // Manually run the exact 60Hz loop (3 ticks per 0.05s dot)
        Vector2 livePos = start;
        Vector2 liveVel = initialVel;
        for (int dot = 0; dot < 20; dot++)
        {
            for (int sub = 0; sub < 3; sub++)
            {
                BallisticMath.Step(ref livePos, ref liveVel, -2.5f, 680.0f, 1.0f, 1.0f, BallisticMath.FixedPhysicsDelta, 58.0f);
            }

            Assert.Equal(livePos.X, sim.Points[dot].X, precision: 4);
            Assert.Equal(livePos.Y, sim.Points[dot].Y, precision: 4);
        }
    }

    [Fact]
    public void SimulateTrajectory_DetectsApexAndStopsOnObstacle()
    {
        Vector2 start = new Vector2(200.0f, 600.0f);
        Vector2 vel = BallisticMath.ComputeLaunchVelocity(65.0f, 1, 650.0f);

        BallisticMath.TrajectorySimulationResult sim = BallisticMath.SimulateTrajectory(
            start,
            vel,
            wind: 0.0f,
            gravity: 680.0f,
            windScale: 1.0f,
            gravityScale: 1.0f,
            ghostSteps: 50,
            ghostStepDelta: 0.05f,
            windAccelFactor: 58.0f,
            stopPredicate: p => p.Y >= 620.0f);

        Assert.True(sim.HasApex);
        Assert.True(sim.ApexPosition.Y < start.Y);
        Assert.True(sim.HitObstacle);
        Assert.True(sim.Points[^1].Y >= 620.0f);
    }
}
