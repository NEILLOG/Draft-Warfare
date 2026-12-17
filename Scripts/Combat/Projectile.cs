using System.Collections.Generic;
using DraftWarfare.Cards;
using DraftWarfare.Core;
using DraftWarfare.Terrain;
using Godot;

namespace DraftWarfare.Combat;

public partial class Projectile : Node2D
{
    [Signal]
    public delegate void DetonatedEventHandler(Vector2 impactPos, float blastRadius, bool directHit);

    [Signal]
    public delegate void HitResolvedEventHandler(
        TankBase target,
        int damage,
        bool isPerfectSolutionCrit,
        bool isHighArcDouble,
        string calloutTag);

    [Signal]
    public delegate void SplitAtApexTriggeredEventHandler(
        Vector2 apexPos,
        Vector2 velocity,
        float launchElevationDeg,
        int damage,
        float blastRadius,
        int splitCount);

    [Signal]
    public delegate void ProjectileFinishedEventHandler();

    [Export] public GameConfig? Config { get; set; }

    public Vector2 Velocity { get; private set; }
    public float FlightTime { get; private set; }
    public bool PassedApex { get; private set; }
    public float LaunchElevationDeg { get; private set; }
    public bool ProtractorEligible { get; private set; }
    public bool IsHighArcCard { get; private set; }
    public int SplitCountAtApex { get; private set; }
    public bool VerticalDrill { get; private set; }
    public bool FiredByPlayer { get; private set; }
    public bool HasDetonated { get; private set; }

    private DestructibleTerrain? _terrain;
    private Rid _shooterRid;
    private float _wind;
    private float _gravity = 680.0f;
    private float _windScale = 1.0f;
    private float _gravityScale = 1.0f;
    private float _windAccelFactor = BallisticMath.DefaultWindAccelFactor;
    private int _baseDamage = 20;
    private float _blastRadius = 35.0f;
    private float? _highArcThresholdOverride;
    private float? _critMultiplierOverride;
    private Vector2 _launchOriginWorld;
    private bool _directFireAssaultEligible;
    private float _highArcSplashBonusPx;
    private Color _accentColor = Color.FromHtml("#C83228");
    private bool _launched;
    private bool _hasSplit;

    private readonly List<Vector2> _trailWorldPoints = new(12);
    private float _impactFlashTimer;
    private const float ImpactFlashDuration = 0.24f;

    public void Launch(
        Vector2 startWorldPos,
        Vector2 initialVelocity,
        float wind,
        DestructibleTerrain? terrain,
        TankBase? shooter,
        int baseDamage,
        float blastRadius,
        float launchElevationDeg = 45.0f,
        float windScale = 1.0f,
        float gravityScale = 1.0f,
        bool protractorEligible = false,
        GameConfig? config = null,
        bool isHighArcCard = false,
        bool firedByPlayer = true,
        Color? accentColor = null,
        int splitCountAtApex = 0,
        bool verticalDrill = false,
        float? highArcThresholdOverrideDeg = null,
        float? critMultiplierOverride = null,
        bool startAlreadyPassedApex = false,
        bool directFireAssaultEligible = false,
        float highArcSplashBonusPx = 0.0f)
    {
        Config = config ?? Config ?? GameConfig.CreateDefault();
        _terrain = terrain;
        _shooterRid = shooter != null ? shooter.GetRid() : new Rid();

        GlobalPosition = startWorldPos;
        _launchOriginWorld = startWorldPos;
        Velocity = initialVelocity;
        _wind = wind;
        _gravity = Config.Gravity;
        _windAccelFactor = Config.WindAccelFactor;
        _windScale = windScale;
        _gravityScale = gravityScale;
        _baseDamage = baseDamage;
        _blastRadius = blastRadius;
        LaunchElevationDeg = launchElevationDeg;
        ProtractorEligible = protractorEligible;
        IsHighArcCard = isHighArcCard;
        SplitCountAtApex = splitCountAtApex;
        VerticalDrill = verticalDrill;
        FiredByPlayer = firedByPlayer;
        _highArcThresholdOverride = highArcThresholdOverrideDeg;
        _critMultiplierOverride = critMultiplierOverride;
        _directFireAssaultEligible = directFireAssaultEligible;
        _highArcSplashBonusPx = highArcSplashBonusPx;
        _accentColor = accentColor ?? Config.CorrectionRedColor;

        FlightTime = 0.0f;
        PassedApex = startAlreadyPassedApex;
        _hasSplit = false;
        HasDetonated = false;
        _launched = true;
        _trailWorldPoints.Clear();
        _trailWorldPoints.Add(startWorldPos);

        QueueRedraw();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!_launched || Config == null)
        {
            return;
        }

        if (HasDetonated)
        {
            _impactFlashTimer -= (float)delta;
            QueueRedraw();
            if (_impactFlashTimer <= 0.0f)
            {
                QueueFree();
            }
            return;
        }

        Vector2 prevPos = GlobalPosition;
        Vector2 simPos = prevPos;
        Vector2 simVel = Velocity;
        float prevVelY = simVel.Y;

        // Shared deterministic step (exact same dt as TrajectoryPreview)
        BallisticMath.Step(
            ref simPos,
            ref simVel,
            _wind,
            _gravity,
            _windScale,
            _gravityScale,
            BallisticMath.FixedPhysicsDelta,
            _windAccelFactor);

        FlightTime += BallisticMath.FixedPhysicsDelta;
        if (!PassedApex && prevVelY < 0.0f && simVel.Y >= 0.0f)
        {
            PassedApex = true;
            if (SplitCountAtApex >= 3 && !_hasSplit)
            {
                _hasSplit = true;
                EmitSignal(
                    SignalName.SplitAtApexTriggered,
                    simPos,
                    simVel,
                    LaunchElevationDeg,
                    _baseDamage,
                    _blastRadius,
                    SplitCountAtApex);
            }
        }

        if (TryDetectImpact(prevPos, simPos, out Vector2 hitPos, out TankBase? directHitTank))
        {
            Velocity = simVel;
            GlobalPosition = hitPos;
            Detonate(hitPos, directHitTank);
            return;
        }

        GlobalPosition = simPos;
        Velocity = simVel;

        _trailWorldPoints.Add(simPos);
        if (_trailWorldPoints.Count > 12)
        {
            _trailWorldPoints.RemoveAt(0);
        }

        // Out-of-bounds cleanup
        if (GlobalPosition.Y > Config.KillFloorY + 250.0f
            || GlobalPosition.X < -450.0f
            || GlobalPosition.X > Config.TerrainWidth + 450.0f)
        {
            HasDetonated = true;
            EmitSignal(SignalName.ProjectileFinished);
            QueueFree();
            return;
        }

        QueueRedraw();
    }

    private bool TryDetectImpact(
        Vector2 fromPos,
        Vector2 toPos,
        out Vector2 hitPos,
        out TankBase? directHitTank)
    {
        hitPos = toPos;
        directHitTank = null;

        float closestDistSq = float.MaxValue;
        bool hasHit = false;

        // 1. Physics raycast against Terrain (Layer 1) + Player (Layer 2) + Enemy (Layer 3)
        PhysicsDirectSpaceState2D? spaceState = GetWorld2D()?.DirectSpaceState;
        if (spaceState != null)
        {
            var query = PhysicsRayQueryParameters2D.Create(fromPos, toPos, 1u | 2u | 4u);
            query.CollideWithAreas = false;
            query.CollideWithBodies = true;

            // Ignore shooter briefly right out of the barrel
            if (FlightTime < 0.15f && _shooterRid.IsValid)
            {
                query.Exclude = new Godot.Collections.Array<Rid> { _shooterRid };
            }

            Godot.Collections.Dictionary result = spaceState.IntersectRay(query);
            if (result.Count > 0 && result.TryGetValue("position", out Variant posVar))
            {
                Vector2 rayHitPos = posVar.AsVector2();
                float distSq = fromPos.DistanceSquaredTo(rayHitPos);
                if (distSq < closestDistSq)
                {
                    closestDistSq = distSq;
                    hitPos = rayHitPos;
                    hasHit = true;

                    if (result.TryGetValue("collider", out Variant colliderVar)
                        && colliderVar.AsGodotObject() is TankBase hitTank)
                    {
                        directHitTank = hitTank;
                    }
                }
            }
        }

        // 2. Exact pixel-mask backup check against DestructibleTerrain so thin ledges never tunnel
        if (_terrain != null && FlightTime > BallisticMath.FixedPhysicsDelta * 2.0f)
        {
            const int samples = 4;
            for (int i = 1; i <= samples; i++)
            {
                float t = i / (float)samples;
                Vector2 samplePos = fromPos.Lerp(toPos, t);
                if (_terrain.IsSolidAt(samplePos))
                {
                    float distSq = fromPos.DistanceSquaredTo(samplePos);
                    if (distSq < closestDistSq)
                    {
                        closestDistSq = distSq;
                        hitPos = samplePos;
                        directHitTank = null;
                        hasHit = true;
                    }
                    break;
                }
            }
        }

        return hasHit;
    }

    private void Detonate(Vector2 impactPos, TankBase? directHitTank)
    {
        if (HasDetonated)
        {
            return;
        }

        HasDetonated = true;
        _impactFlashTimer = ImpactFlashDuration;

        // 1. Carve watercolor terrain mask & queue deferred collision polygon rebuild
        // (For VerticalDrill / Heavy Eraser, blasts #2 and #3 are chained with dramatic delay by BattleManager)
        _terrain?.CarveCircle(impactPos, _blastRadius);

        // 2. Apply blast damage to all tanks in blast radius (High-Arc gets forgiving shockwave splash!)
        float highArcThreshold = _highArcThresholdOverride ?? (Config?.HighArcThresholdDeg ?? 55.0f);
        bool qualifiedHighArcShockwave = FiredByPlayer && PassedApex && LaunchElevationDeg >= highArcThreshold && _highArcSplashBonusPx > 0.0f;
        float damageRadius = _blastRadius + (qualifiedHighArcShockwave ? _highArcSplashBonusPx : 0.0f);

        Godot.Collections.Array<Node> tankNodes = GetTree().GetNodesInGroup(TankBase.TanksGroupName);
        foreach (Node node in tankNodes)
        {
            if (node is not TankBase tank || tank.IsDead)
            {
                continue;
            }

            bool isDirect = tank == directHitTank;
            float dist = impactPos.DistanceTo(tank.GetHitboxCenterGlobal());
            float effectiveRadius = damageRadius + tank.BlastHitboxRadius;

            if (!isDirect && dist > effectiveRadius)
            {
                continue;
            }

            float falloff = 1.0f;
            if (!isDirect && dist > damageRadius * 0.5f)
            {
                float span = Mathf.Max(1.0f, effectiveRadius - damageRadius * 0.5f);
                float t = Mathf.Clamp((dist - damageRadius * 0.5f) / span, 0.0f, 1.0f);
                falloff = Mathf.Lerp(1.0f, 0.45f, t);
            }

            bool playerHittingEnemy = FiredByPlayer && !tank.IsPlayerTeam;
            CardEffectResolver.ShotDamageEvaluation eval = CardEffectResolver.EvaluateImpactDamage(
                _baseDamage,
                falloff,
                playerHittingEnemy,
                IsHighArcCard,
                LaunchElevationDeg,
                FlightTime,
                ProtractorEligible,
                PassedApex,
                Config ?? GameConfig.CreateDefault(),
                _highArcThresholdOverride,
                _critMultiplierOverride);

            int finalDamage = eval.FinalDamage;
            string calloutTag = eval.CalloutTag;

            // Rock-Paper-Scissors Rush / Direct-Fire Assault Bonus (SV-01 flat close-quarters strike!)
            if (playerHittingEnemy && _directFireAssaultEligible)
            {
                float shotDist = _launchOriginWorld.DistanceTo(impactPos);
                if (shotDist <= 490.0f)
                {
                    bool counterArtillery = tank is EnemyTankAI ai && (ai.Archetype == EnemyArchetype.HeavyTurret || ai.Archetype == EnemyArchetype.ExamBoss);
                    float rushMult = counterArtillery ? 1.50f : 1.35f;
                    finalDamage = Mathf.Max(1, Mathf.RoundToInt(finalDamage * rushMult));
                    calloutTag = counterArtillery ? "★ 貼臉破陣!" : "★ 衝鋒直轟!";
                }
            }

            string reason = eval.IsPerfectSolutionCrit ? "QED" :
                            eval.IsHighArcDouble ? "HIGH_ARC" :
                            isDirect ? "DIRECT" : "BLAST";

            tank.TakeDamage(finalDamage, reason, string.IsNullOrEmpty(calloutTag) ? null : calloutTag);
            EmitSignal(
                SignalName.HitResolved,
                tank,
                finalDamage,
                eval.IsPerfectSolutionCrit,
                eval.IsHighArcDouble,
                calloutTag);
        }

        EmitSignal(SignalName.Detonated, impactPos, _blastRadius, directHitTank != null);
        EmitSignal(SignalName.ProjectileFinished);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (Config == null)
        {
            return;
        }

        if (HasDetonated)
        {
            float progress = 1.0f - Mathf.Clamp(_impactFlashTimer / ImpactFlashDuration, 0.0f, 1.0f);
            float ringRadius = Mathf.Lerp(_blastRadius * 0.35f, _blastRadius * 1.15f, progress);
            float alpha = 1.0f - progress;

            Color redFlash = new Color(Config.CorrectionRedColor.R, Config.CorrectionRedColor.G, Config.CorrectionRedColor.B, alpha * 0.32f);
            Color inkRing = new Color(Config.InkBlackColor.R, Config.InkBlackColor.G, Config.InkBlackColor.B, alpha * 0.9f);
            Color redRing = new Color(Config.CorrectionRedColor.R, Config.CorrectionRedColor.G, Config.CorrectionRedColor.B, alpha * 0.85f);

            DrawCircle(Vector2.Zero, ringRadius * 0.85f, redFlash);
            DrawArc(Vector2.Zero, ringRadius, 0.0f, Mathf.Tau, 28, inkRing, 3.0f, true);
            DrawArc(Vector2.Zero, ringRadius * 0.7f, 0.0f, Mathf.Tau, 20, redRing, 1.8f, true);

            // Sketch radial ink ticks
            for (int i = 0; i < 8; i++)
            {
                float angle = i * (Mathf.Tau / 8.0f) + 0.3f;
                Vector2 dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                DrawLine(dir * (ringRadius * 0.75f), dir * (ringRadius * 1.18f), inkRing, 2.0f, true);
            }
            return;
        }

        // Faint pencil ink trail
        Color pencil = Config.PencilGrayColor;
        for (int i = 1; i < _trailWorldPoints.Count; i++)
        {
            float t = i / (float)_trailWorldPoints.Count;
            Vector2 a = ToLocal(_trailWorldPoints[i - 1]);
            Vector2 b = ToLocal(_trailWorldPoints[i]);
            DrawLine(a, b, new Color(pencil.R, pencil.G, pencil.B, t * 0.65f), 2.2f, true);
        }

        // Artillery shell silhouette oriented along velocity
        float angleRad = Velocity.LengthSquared() > 0.01f ? Velocity.Angle() : 0.0f;
        Vector2 fwd = new Vector2(Mathf.Cos(angleRad), Mathf.Sin(angleRad));
        Vector2 right = new Vector2(-fwd.Y, fwd.X);

        Vector2 nose = fwd * 9.0f;
        Vector2 tailLeft = -fwd * 7.0f + right * 4.5f;
        Vector2 tailRight = -fwd * 7.0f - right * 4.5f;

        Vector2[] shellPoly = { nose, tailLeft, tailRight };
        DrawColoredPolygon(shellPoly, Config.InkBlackColor);
        DrawCircle(fwd * 2.0f, 3.2f, _accentColor);
    }
}
