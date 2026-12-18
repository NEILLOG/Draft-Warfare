using DraftWarfare.Core;
using DraftWarfare.Terrain;
using Godot;

namespace DraftWarfare.Combat;

public enum EnemyArchetype
{
    HeavyTurret = 0,
    LightRover = 1,
    ExamBoss = 2
}

/// <summary>
/// Enemy tank controller supporting Heavy Turret (stationary) and Light Rover (reposition 40~80px).
/// Uses shared BallisticMath.Step for inverse-ballistic trial-shot solving with ±10% power error.
/// </summary>
public partial class EnemyTankAI : TankBase
{
    [Signal]
    public delegate void EnemyShotFiredEventHandler(
        EnemyTankAI shooter,
        Vector2 muzzlePos,
        Vector2 launchVelocity,
        float elevationDeg,
        int damage,
        float blastRadius);

    [Signal]
    public delegate void EnemyActionAbortedEventHandler(EnemyTankAI shooter);

    [Signal]
    public delegate void BossPhaseTwoTriggeredEventHandler(EnemyTankAI boss);

    [Export] public EnemyArchetype Archetype { get; set; } = EnemyArchetype.HeavyTurret;
    [Export] public int AttackDamage { get; set; } = 15;
    [Export] public float AttackBlastRadius { get; set; } = 32.0f;
    [Export] public int ShotsPerTurn { get; set; } = 1;
    [Export] public float SpeedErrorFraction { get; set; } = 0.10f;
    [Export] public bool CanRepositionBeforeFire { get; set; } = false;
    [Export] public float MinRepositionDistancePx { get; set; } = 40.0f;
    [Export] public float MaxRepositionDistancePx { get; set; } = 80.0f;

    public bool IsPhaseTwo { get; private set; }

    private enum ActionState
    {
        Idle,
        PreMovePause,
        Repositioning,
        Aiming
    }

    private ActionState _state = ActionState.Idle;
    private TankBase? _target;
    private DestructibleTerrain? _terrain;
    private float _currentWind;
    private bool _targetInSmoke;

    private float _stateTimer;
    private int _moveDir;
    private float _moveRemainingPx;
    private float _moveElapsedSec;

    private float _aimStartDeg;
    private float _aimTargetDeg;
    private float _plannedLaunchSpeed;
    private float _aimDurationSec = 0.45f;

    public bool IsActing => _state != ActionState.Idle;

    public override void _Ready()
    {
        IsPlayerTeam = false;

        // Enforce unmistakable Flat-Fire Assault vs High-Arc Mortar enemy roles!
        if (Archetype == EnemyArchetype.LightRover)
        {
            ElevationMinDeg = -8.0f;
            ElevationMaxDeg = 38.0f;
            InitialElevationDeg = 16.0f;
        }
        else if (Archetype == EnemyArchetype.HeavyTurret)
        {
            ElevationMinDeg = 42.0f;
            ElevationMaxDeg = 80.0f;
            InitialElevationDeg = 58.0f;
        }

        base._Ready();
    }

    public override void ResetTankState()
    {
        IsPhaseTwo = false;
        base.ResetTankState();
        CancelAction();
    }

    public override void TakeDamage(int amount, string reason = "HIT", string? customCallout = null)
    {
        base.TakeDamage(amount, reason, customCallout);

        // Final Exam Boss transitions into Phase 2 (3-shell barrage!) upon dropping below 50% HP
        if (Archetype == EnemyArchetype.ExamBoss && !IsPhaseTwo && !IsDead && CurrentHp <= MaxHp / 2)
        {
            IsPhaseTwo = true;
            ShotsPerTurn = 3;
            AttackDamage += 3;
            EmitSignal(SignalName.BossPhaseTwoTriggered, this);
            QueueRedraw();
        }
    }

    public void CancelAction()
    {
        _state = ActionState.Idle;
        _target = null;
        _terrain = null;
        _stateTimer = 0.0f;
        _moveRemainingPx = 0.0f;
        _moveElapsedSec = 0.0f;
        QueueRedraw();
    }

    public void BeginTurnAction(TankBase target, DestructibleTerrain terrain, float currentWind, bool targetInSmoke = false)
    {
        if (IsDead || target.IsDead)
        {
            EmitSignal(SignalName.EnemyActionAborted, this);
            return;
        }

        _target = target;
        _terrain = terrain;
        _currentWind = currentWind;
        _targetInSmoke = targetInSmoke;
        _state = ActionState.PreMovePause;
        _stateTimer = 0.35f;

        // Turn to face the player immediately as a telegraph
        SetFacingDirection(target.GlobalPosition.X >= GlobalPosition.X ? 1 : -1);
        QueueRedraw();
    }

    protected override float GetDesiredHorizontalVelocity(float dt)
    {
        if (_state != ActionState.Repositioning || IsDead)
        {
            return 0.0f;
        }

        float step = MoveSpeed * dt;
        _moveRemainingPx -= step;
        _moveElapsedSec += dt;

        // Avoid walking off steep cliff drop-offs into the abyss
        if (_terrain != null && Config != null)
        {
            float probeX = GlobalPosition.X + _moveDir * 24.0f;
            float groundAheadY = _terrain.GetSurfaceY(probeX, Mathf.Max(0.0f, GlobalPosition.Y - 40.0f));
            if (groundAheadY - GlobalPosition.Y > 90.0f || probeX < 70.0f || probeX > Config.TerrainWidth - 70.0f)
            {
                _moveRemainingPx = 0.0f;
                return 0.0f;
            }
        }

        return _moveDir * MoveSpeed;
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        base._PhysicsProcess(delta);

        if (_state == ActionState.Idle)
        {
            return;
        }

        if (IsDead || _target == null || _target.IsDead || _terrain == null || Config == null)
        {
            CancelAction();
            EmitSignal(SignalName.EnemyActionAborted, this);
            return;
        }

        switch (_state)
        {
            case ActionState.PreMovePause:
                _stateTimer -= dt;
                if (_stateTimer <= 0.0f)
                {
                    if (CanRepositionBeforeFire && MoveSpeed > 1.0f)
                    {
                        StartReposition();
                    }
                    else
                    {
                        BeginAimingSolution();
                    }
                }
                break;

            case ActionState.Repositioning:
                if (_moveRemainingPx <= 0.0f || _moveElapsedSec >= 1.15f)
                {
                    BeginAimingSolution();
                }
                break;

            case ActionState.Aiming:
                _stateTimer += dt;
                float t = Mathf.Clamp(_stateTimer / _aimDurationSec, 0.0f, 1.0f);
                float eased = t * t * (3.0f - 2.0f * t);
                SetElevationDeg(Mathf.Lerp(_aimStartDeg, _aimTargetDeg, eased));

                if (t >= 1.0f)
                {
                    ExecuteFire();
                }
                break;
        }
    }

    private void StartReposition()
    {
        _state = ActionState.Repositioning;
        _moveRemainingPx = (float)GD.RandRange(MinRepositionDistancePx, MaxRepositionDistancePx);
        _moveElapsedSec = 0.0f;

        // LightRover is a Rush/Direct-Fire flanker: advances toward target if far (> 380px)
        int preferredDir;
        if (Archetype == EnemyArchetype.LightRover && _target != null && Mathf.Abs(_target.GlobalPosition.X - GlobalPosition.X) > 380.0f)
        {
            preferredDir = _target.GlobalPosition.X >= GlobalPosition.X ? 1 : -1;
            _moveRemainingPx *= 1.35f;
        }
        else
        {
            preferredDir = GD.Randf() < 0.5f ? -1 : 1;
        }

        if (!IsDirectionSafe(preferredDir) && IsDirectionSafe(-preferredDir))
        {
            preferredDir = -preferredDir;
        }

        _moveDir = preferredDir;
        SetFacingDirection(_moveDir);
        QueueRedraw();
    }

    private bool IsDirectionSafe(int dir)
    {
        if (_terrain == null || Config == null)
        {
            return true;
        }

        float probeX = GlobalPosition.X + dir * MaxRepositionDistancePx;
        if (probeX < 80.0f || probeX > Config.TerrainWidth - 80.0f)
        {
            return false;
        }

        float groundY = _terrain.GetSurfaceY(probeX, Mathf.Max(0.0f, GlobalPosition.Y - 40.0f));
        return groundY - GlobalPosition.Y < 80.0f;
    }

    private void BeginAimingSolution()
    {
        if (_target == null || _terrain == null || Config == null)
        {
            CancelAction();
            EmitSignal(SignalName.EnemyActionAborted, this);
            return;
        }

        int facing = _target.GlobalPosition.X >= GlobalPosition.X ? 1 : -1;
        SetFacingDirection(facing);

        (float solvedAngle, float solvedSpeed) = SolveInverseBallisticShot(
            _target.GetHitboxCenterGlobal(),
            facing,
            _currentWind,
            _terrain,
            Config);

        // HeavyTurret suffers a close-range blind-spot penalty when rushed within 340px (Rush counters High-Arc!)
        float targetDist = GlobalPosition.DistanceTo(_target.GlobalPosition);
        float effError = Archetype == EnemyArchetype.HeavyTurret && targetDist < 340.0f
            ? SpeedErrorFraction * 1.75f
            : SpeedErrorFraction;

        // Ink Smoke Screen severely disrupts enemy targeting: +2.45x power error & ±9° elevation scatter!
        float angleScatter = 0.0f;
        if (_targetInSmoke)
        {
            effError = Mathf.Clamp(effError * 2.45f, 0.24f, 0.38f);
            angleScatter = (float)GD.RandRange(-9.5, 9.5);
        }

        // Apply power error so enemy is threatening but not a perfect laser aimbot
        float errorMultiplier = (float)GD.RandRange(1.0 - effError, 1.0 + effError);
        float roverFlatBoost = Archetype == EnemyArchetype.LightRover && solvedAngle <= 26.0f ? 1.12f : 1.0f;
        _plannedLaunchSpeed = Mathf.Clamp(solvedSpeed * roverFlatBoost * errorMultiplier, Config.MinLaunchSpeed, Config.MaxLaunchSpeed);
        _aimStartDeg = ElevationDeg;
        _aimTargetDeg = Mathf.Clamp(solvedAngle + angleScatter, ElevationMinDeg, ElevationMaxDeg);
        _stateTimer = 0.0f;
        _state = ActionState.Aiming;
        QueueRedraw();
    }

    private void ExecuteFire()
    {
        if (Config == null)
        {
            CancelAction();
            return;
        }

        SetElevationDeg(_aimTargetDeg);
        Vector2 muzzlePos = GetMuzzleGlobalPosition();
        float firedAngle = ElevationDeg;

        _state = ActionState.Idle;
        QueueRedraw();

        int shots = Mathf.Max(1, ShotsPerTurn);
        for (int i = 0; i < shots; i++)
        {
            float spreadOffset = shots == 1 ? 0.0f : (i - (shots - 1) * 0.5f) * 3.5f;
            float spreadAngle = firedAngle + spreadOffset;
            float speedScale = shots == 1 ? 1.0f : 1.0f + (i - (shots - 1) * 0.5f) * 0.045f;
            float spreadSpeed = Mathf.Clamp(_plannedLaunchSpeed * speedScale, Config.MinLaunchSpeed, Config.MaxLaunchSpeed);
            Vector2 launchVel = BallisticMath.ComputeLaunchVelocity(spreadAngle, FacingDirection, spreadSpeed);

            EmitSignal(
                SignalName.EnemyShotFired,
                this,
                muzzlePos + new Vector2(0.0f, i * -5.0f),
                launchVel,
                spreadAngle,
                AttackDamage,
                AttackBlastRadius);
        }
    }

    /// <summary>
    /// Searches candidate elevation angles and speeds using the exact shared BallisticMath.Step
    /// to find a clean parabolic arc under current wind & terrain obstacles.
    /// </summary>
    private (float AngleDeg, float Speed) SolveInverseBallisticShot(
        Vector2 targetPos,
        int facing,
        float wind,
        DestructibleTerrain terrain,
        GameConfig config)
    {
        float[] candidateAngles = Archetype switch
        {
            EnemyArchetype.LightRover => new[] { -4.0f, 4.0f, 12.0f, 20.0f, 28.0f, 36.0f },
            EnemyArchetype.HeavyTurret => new[] { 46.0f, 54.0f, 62.0f, 70.0f, 76.0f },
            _ => IsPhaseTwo
                ? new[] { 16.0f, 30.0f, 48.0f, 60.0f, 70.0f }
                : new[] { 42.0f, 52.0f, 62.0f, 70.0f }
        };
        float bestScore = float.MaxValue;
        float bestAngle = 48.0f;
        float bestSpeed = 750.0f;

        // Coarse search across angles & speeds
        foreach (float angle in candidateAngles)
        {
            float clampedAngle = Mathf.Clamp(angle, ElevationMinDeg, ElevationMaxDeg);
            Vector2 muzzle = GlobalPosition + TurretPivotOffset +
                BallisticMath.ComputeFireDirection(clampedAngle, facing) * BarrelLength;

            for (int s = 0; s <= 18; s++)
            {
                float speed = Mathf.Lerp(config.MinLaunchSpeed + 60.0f, config.MaxLaunchSpeed, s / 18.0f);
                float score = EvaluateTrialShot(muzzle, clampedAngle, facing, speed, targetPos, wind, terrain, config);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestAngle = clampedAngle;
                    bestSpeed = speed;
                }
            }
        }

        // Local fine refinement around best speed (±75 px/s in 12 steps)
        Vector2 bestMuzzle = GlobalPosition + TurretPivotOffset +
            BallisticMath.ComputeFireDirection(bestAngle, facing) * BarrelLength;
        float minRefine = Mathf.Max(config.MinLaunchSpeed, bestSpeed - 75.0f);
        float maxRefine = Mathf.Min(config.MaxLaunchSpeed, bestSpeed + 75.0f);

        for (int i = 0; i <= 12; i++)
        {
            float speed = Mathf.Lerp(minRefine, maxRefine, i / 12.0f);
            float score = EvaluateTrialShot(bestMuzzle, bestAngle, facing, speed, targetPos, wind, terrain, config);
            if (score < bestScore)
            {
                bestScore = score;
                bestSpeed = speed;
            }
        }

        return (bestAngle, bestSpeed);
    }

    private static float EvaluateTrialShot(
        Vector2 muzzlePos,
        float angleDeg,
        int facing,
        float launchSpeed,
        Vector2 targetPos,
        float wind,
        DestructibleTerrain terrain,
        GameConfig config)
    {
        Vector2 pos = muzzlePos;
        Vector2 vel = BallisticMath.ComputeLaunchVelocity(angleDeg, facing, launchSpeed);

        float closestDist = float.MaxValue;
        const int maxTicks = 270; // 4.5 seconds at 60 Hz

        for (int tick = 1; tick <= maxTicks; tick++)
        {
            BallisticMath.Step(
                ref pos,
                ref vel,
                wind,
                config.Gravity,
                1.0f,
                1.0f,
                BallisticMath.FixedPhysicsDelta,
                config.WindAccelFactor);

            float distToTarget = pos.DistanceTo(targetPos);
            if (distToTarget < closestDist)
            {
                closestDist = distToTarget;
                if (closestDist < 16.0f)
                {
                    return closestDist;
                }
            }

            // Stop when hitting terrain (after clearing own barrel)
            if (tick > 4 && terrain.IsSolidAt(pos))
            {
                // Penalize hitting a hill early far away from target
                return Mathf.Min(closestDist, distToTarget) + (distToTarget > 90.0f ? 120.0f : 0.0f);
            }

            if (pos.Y > config.KillFloorY + 100.0f || pos.X < -200.0f || pos.X > config.TerrainWidth + 200.0f)
            {
                break;
            }
        }

        return closestDist;
    }

    public override void _Draw()
    {
        if (Archetype == EnemyArchetype.ExamBoss)
        {
            DrawExamBossVisual();
        }
        else if (Archetype == EnemyArchetype.HeavyTurret)
        {
            DrawHeavyTurretVisual();
        }
        else
        {
            base._Draw();
            DrawLightRoverAccents();
        }

        // Red telegraph indicator while enemy is taking its turn, otherwise show archetype role tag!
        if (IsActing && !IsDead)
        {
            Font? font = FontPalette.MainFont;
            if (font != null)
            {
                string actionTxt = _state == ActionState.Repositioning ? "移動中..." :
                                   _targetInSmoke ? "☁ 煙霧干擾!" : "瞄準中!";
                DrawString(
                    font,
                    new Vector2(-46.0f, -58.0f),
                    actionTxt,
                    HorizontalAlignment.Center,
                    92.0f,
                    14,
                    CorrectionRedColor);
            }
        }
        else
        {
            DrawArchetypeRoleTag();
        }
    }

    private void DrawExamBossVisual()
    {
        Color tint = CorrectionRedColor;
        Color fillWash = new Color(tint.R, tint.G, tint.B, IsDead ? 0.14f : 0.32f);
        Color stroke = IsDead ? PencilGrayColor : CharcoalInkColor;

        // Twin heavy artillery barrels (with recoil & muzzle flash)
        Vector2 pivot = TurretPivotOffset + new Vector2(0.0f, -6.0f);
        Vector2 fireDir = GetFireDirection();
        Vector2 perp = new Vector2(-fireDir.Y, fireDir.X) * 5.0f;
        Vector2 endA = pivot + perp + fireDir * (BarrelLength + 12.0f - BarrelRecoilOffsetPx);
        Vector2 endB = pivot - perp + fireDir * (BarrelLength + 8.0f - BarrelRecoilOffsetPx);

        DrawLine(pivot + perp, endA, stroke, 7.5f, true);
        DrawLine(pivot + perp, endA, tint, 3.8f, true);
        DrawLine(pivot - perp, endB, stroke, 7.5f, true);
        DrawLine(pivot - perp, endB, tint, 3.8f, true);
        DrawMuzzleFlashEffect(pivot + fireDir * (BarrelLength + 10.0f), fireDir);

        // Fortress command tower + red exam-stamp crown
        var tower = new Rect2(-22.0f, -26.0f, 44.0f, 20.0f);
        DrawRect(tower, fillWash, true);
        DrawRect(tower, stroke, false, 3.0f);

        // Red "BOSS" star crown on top of tower
        Vector2[] crown =
        {
            new(-14.0f, -26.0f),
            new(-10.0f, -35.0f),
            new(-3.0f, -29.0f),
            new(0.0f, -37.0f),
            new(3.0f, -29.0f),
            new(10.0f, -35.0f),
            new(14.0f, -26.0f)
        };
        DrawColoredPolygon(crown, tint);

        // Wide armored bastion base
        Vector2[] fortress =
        {
            new(-36.0f, 14.0f),
            new(-30.0f, -6.0f),
            new(30.0f, -6.0f),
            new(36.0f, 14.0f)
        };
        DrawColoredPolygon(fortress, fillWash);
        DrawPolyline(new[] { fortress[0], fortress[1], fortress[2], fortress[3], fortress[0] }, stroke, 3.0f, true);
        DrawLine(new Vector2(-18.0f, -6.0f), new Vector2(-21.0f, 14.0f), stroke, 2.0f, true);
        DrawLine(new Vector2(0.0f, -6.0f), new Vector2(0.0f, 14.0f), stroke, 2.0f, true);
        DrawLine(new Vector2(18.0f, -6.0f), new Vector2(21.0f, 14.0f), stroke, 2.0f, true);

        if (IsDead)
        {
            DrawLine(new Vector2(-34.0f, -30.0f), new Vector2(34.0f, 16.0f), CorrectionRedColor, 4.0f, true);
            DrawLine(new Vector2(34.0f, -30.0f), new Vector2(-34.0f, 16.0f), CorrectionRedColor, 4.0f, true);
        }

        // Red Phase-2 rage aura around Boss fortress
        if (IsPhaseTwo && !IsDead)
        {
            DrawArc(new Vector2(0.0f, -6.0f), 46.0f, Mathf.Pi * 0.95f, Mathf.Tau + 0.15f, 24, CorrectionRedColor, 2.4f, true);
            Font? p2Font = FontPalette.MainFont;
            if (p2Font != null)
            {
                DrawString(p2Font, new Vector2(-60.0f, -54.0f), "PHASE 2 · 三連加考!", HorizontalAlignment.Center, 120.0f, 12, CorrectionRedColor);
            }
        }

        DrawOverheadHpReadout(tint, stroke);
    }

    private void DrawHeavyTurretVisual()
    {
        // Reuse base HP bar & damage callouts by drawing distinct fortified bunker body
        Color tint = CorrectionRedColor;
        Color fillWash = new Color(tint.R, tint.G, tint.B, IsDead ? 0.14f : 0.28f);
        Color stroke = IsDead ? PencilGrayColor : CharcoalInkColor;

        // Thick heavy artillery barrel (with recoil & muzzle flash)
        Vector2 pivot = TurretPivotOffset;
        Vector2 fireDir = GetFireDirection();
        Vector2 barrelEnd = pivot + fireDir * (BarrelLength + 4.0f - BarrelRecoilOffsetPx);
        DrawLine(pivot, barrelEnd, stroke, 9.5f, true);
        DrawLine(pivot, barrelEnd, tint, 5.2f, true);
        DrawMuzzleFlashEffect(pivot + fireDir * (BarrelLength + 4.0f), fireDir);

        // Reinforced cupola dome
        DrawArc(pivot, 16.0f, Mathf.Pi, Mathf.Tau, 18, stroke, 2.8f, true);
        DrawCircle(pivot, 14.5f, fillWash);

        // Heavy bunker baseplate anchored firmly to ground
        Vector2[] bunker =
        {
            new(-26.0f, 13.0f),
            new(-22.0f, -4.0f),
            new(22.0f, -4.0f),
            new(26.0f, 13.0f)
        };
        DrawColoredPolygon(bunker, fillWash);
        DrawPolyline(new[] { bunker[0], bunker[1], bunker[2], bunker[3], bunker[0] }, stroke, 2.8f, true);

        // Crosshatch armor ribs
        DrawLine(new Vector2(-12.0f, -4.0f), new Vector2(-15.0f, 13.0f), stroke, 1.8f, true);
        DrawLine(new Vector2(12.0f, -4.0f), new Vector2(15.0f, 13.0f), stroke, 1.8f, true);
        DrawLine(new Vector2(-24.0f, 13.0f), new Vector2(24.0f, 13.0f), stroke, 3.2f, true);

        if (IsDead)
        {
            DrawLine(new Vector2(-24.0f, -22.0f), new Vector2(24.0f, 14.0f), CorrectionRedColor, 3.4f, true);
            DrawLine(new Vector2(24.0f, -22.0f), new Vector2(-24.0f, 14.0f), CorrectionRedColor, 3.4f, true);
        }

        DrawOverheadHpReadout(tint, stroke);
    }

    private void DrawArchetypeRoleTag()
    {
        if (IsDead)
        {
            return;
        }

        Font? font = FontPalette.MainFont;
        if (font == null)
        {
            return;
        }

        string tag = Archetype switch
        {
            EnemyArchetype.LightRover => "[平射突擊]",
            EnemyArchetype.HeavyTurret => "[高拋迫擊]",
            _ => IsPhaseTwo ? "[狂暴要塞]" : "[高拋要塞]"
        };
        Color paper = Config?.PaperBackgroundColor ?? Colors.White;
        Vector2 pos = new Vector2(-46.0f, -53.0f);
        DrawStringOutline(font, pos, tag, HorizontalAlignment.Center, 92.0f, 11, 3, paper);
        DrawString(font, pos, tag, HorizontalAlignment.Center, 92.0f, 11, CorrectionRedColor);
    }

    private void DrawLightRoverAccents()
    {
        if (IsDead)
        {
            return;
        }

        // Small scout antenna & pennant on Light Rover to differentiate visually from Heavy Turret
        Vector2 antennaBase = new Vector2(-FacingDirection * 12.0f, -18.0f);
        Vector2 antennaTip = antennaBase + new Vector2(-FacingDirection * 4.0f, -14.0f);
        DrawLine(antennaBase, antennaTip, CharcoalInkColor, 1.6f, true);
        Vector2[] flag =
        {
            antennaTip,
            antennaTip + new Vector2(-FacingDirection * 10.0f, 3.0f),
            antennaTip + new Vector2(0.0f, 6.0f)
        };
        DrawColoredPolygon(flag, CorrectionRedColor);
    }
}
