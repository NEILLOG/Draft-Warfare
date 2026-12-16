using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.Combat;

public partial class TankBase : CharacterBody2D
{
    public const string TanksGroupName = "tanks";

    [Signal]
    public delegate void HealthChangedEventHandler(int currentHp, int maxHp, int delta, string reason);

    [Signal]
    public delegate void FallDamageTakenEventHandler(int damage, float fallDistancePx);

    [Signal]
    public delegate void TankDestroyedEventHandler(TankBase tank);

    [Export] public GameConfig? Config { get; set; }
    [Export] public string UnitName { get; set; } = "SV-01";
    [Export] public int MaxHp { get; set; } = 100;
    [Export] public float MoveSpeed { get; set; } = 140.0f;
    [Export] public float ElevationMinDeg { get; set; } = 20.0f;
    [Export] public float ElevationMaxDeg { get; set; } = 70.0f;
    [Export] public float InitialElevationDeg { get; set; } = 45.0f;
    [Export] public int InitialFacingDirection { get; set; } = 1;
    [Export] public bool IsPlayerTeam { get; set; } = true;
    [Export] public Vector2 TurretPivotOffset { get; set; } = new Vector2(0.0f, -10.0f);
    [Export] public float BarrelLength { get; set; } = 34.0f;
    [Export] public float BlastHitboxRadius { get; set; } = 24.0f;
    [Export] public float MaxStepUpPx { get; set; } = 16.0f;
    [Export] public float ClimbAngleMaxDeg { get; set; } = 72.0f;
    [Export] public float FallDamageResistance { get; set; } = 0.0f;
    [Export] public bool ShowInlineDamageTag { get; set; } = false;

    public int CurrentHp { get; protected set; }
    public int CurrentShield { get; protected set; }
    public bool IsDead => CurrentHp <= 0;
    public int FacingDirection { get; protected set; } = 1;
    public float ElevationDeg { get; protected set; } = 45.0f;
    public bool IsSettled => IsDead || (IsOnFloor() && Mathf.Abs(Velocity.Y) < 2.0f);
    public bool IsMovingHorizontally => !IsDead && IsOnFloor() && Mathf.Abs(Velocity.X) > 12.0f;

    protected Color PrimaryInkColor { get; set; } = Color.FromHtml("#1D5B9E");
    protected Color CharcoalInkColor { get; set; } = Color.FromHtml("#1A1715");
    protected Color CorrectionRedColor { get; set; } = Color.FromHtml("#C83228");
    protected Color PencilGrayColor { get; set; } = Color.FromHtml("#7A7874");

    private bool _hasLandedOnce;
    private bool _wasOnFloor;
    private float _airbornePeakY;
    private float _hitFlashTimer;
    private string _lastDamageTag = string.Empty;
    private float _damageTagTimer;

    // Muzzle flash + barrel recoil kickback + animated tread wheel spin + 3-ray slope suspension
    private float _muzzleFlashTimer;
    private float _muzzleFlashDuration = 0.18f;
    private float _muzzleFlashIntensity = 1.0f;
    private float _wheelSpinAngle;
    protected float ChassisTiltRad { get; private set; }
    protected float SuspensionBounceY { get; private set; }
    private float _suspensionVelY;
    protected float BarrelRecoilOffsetPx =>
        _muzzleFlashTimer > 0.0f ? (_muzzleFlashTimer / _muzzleFlashDuration) * 6.0f * _muzzleFlashIntensity : 0.0f;

    public override void _Ready()
    {
        Config ??= GameConfig.CreateDefault();
        CharcoalInkColor = Config.InkBlackColor;
        CorrectionRedColor = Config.CorrectionRedColor;
        PencilGrayColor = Config.PencilGrayColor;
        PrimaryInkColor = IsPlayerTeam ? Config.PenBlueColor : Config.CorrectionRedColor;

        AddToGroup(TanksGroupName);
        ConfigurePhysicsBody();
        EnsureHorizontalCapsuleCollision();

        ResetTankState();
    }

    public virtual void ResetTankState()
    {
        CurrentHp = MaxHp;
        CurrentShield = 0;
        FacingDirection = InitialFacingDirection >= 0 ? 1 : -1;
        ElevationDeg = Mathf.Clamp(InitialElevationDeg, ElevationMinDeg, ElevationMaxDeg);
        Velocity = Vector2.Zero;
        _hasLandedOnce = false;
        _wasOnFloor = false;
        _airbornePeakY = GlobalPosition.Y;
        _hitFlashTimer = 0.0f;
        _damageTagTimer = 0.0f;
        _muzzleFlashTimer = 0.0f;
        ChassisTiltRad = 0.0f;
        SuspensionBounceY = 0.0f;
        _suspensionVelY = 0.0f;
        _lastDamageTag = string.Empty;
        Visible = true;
        SetCollisionLayerValue(IsPlayerTeam ? 2 : 3, true);
        QueueRedraw();
    }

    public void AddShield(int amount)
    {
        if (IsDead || amount <= 0)
        {
            return;
        }

        CurrentShield = Mathf.Min(60, CurrentShield + amount);
        QueueRedraw();
    }

    public void TriggerMuzzleFlash(float intensity = 1.0f)
    {
        _muzzleFlashIntensity = Mathf.Clamp(intensity, 0.7f, 1.5f);
        _muzzleFlashDuration = 0.18f;
        _muzzleFlashTimer = _muzzleFlashDuration;
        _suspensionVelY += 42.0f * _muzzleFlashIntensity; // Recoil dips suspension downward
        QueueRedraw();
    }

    public Vector2 GetFireDirection()
    {
        return BallisticMath.ComputeFireDirection(ElevationDeg, FacingDirection);
    }

    public Vector2 GetMuzzleGlobalPosition()
    {
        return GlobalPosition + TurretPivotOffset + GetFireDirection() * BarrelLength;
    }

    public Vector2 GetHitboxCenterGlobal()
    {
        return GlobalPosition + new Vector2(0.0f, -4.0f);
    }

    public void SetElevationDeg(float degrees)
    {
        float clamped = Mathf.Clamp(degrees, ElevationMinDeg, ElevationMaxDeg);
        if (!Mathf.IsEqualApprox(clamped, ElevationDeg))
        {
            ElevationDeg = clamped;
            QueueRedraw();
        }
    }

    public void SetFacingDirection(int sign)
    {
        int normalized = sign >= 0 ? 1 : -1;
        if (normalized != FacingDirection)
        {
            FacingDirection = normalized;
            QueueRedraw();
        }
    }

    public void SetCurrentHp(int hp)
    {
        CurrentHp = Mathf.Clamp(hp, 0, MaxHp);
        QueueRedraw();
    }

    public int Heal(int amount)
    {
        if (IsDead || amount <= 0)
        {
            return 0;
        }

        int prev = CurrentHp;
        CurrentHp = Mathf.Min(MaxHp, CurrentHp + amount);
        int actual = CurrentHp - prev;
        if (actual > 0)
        {
            EmitSignal(SignalName.HealthChanged, CurrentHp, MaxHp, actual, "HEAL");
            QueueRedraw();
        }
        return actual;
    }

    public virtual void TakeDamage(int amount, string reason = "HIT", string? customCallout = null)
    {
        if (IsDead || amount <= 0)
        {
            return;
        }

        int incoming = amount;
        if (reason == "FALL" && FallDamageResistance > 0.0f)
        {
            incoming = Mathf.Max(1, Mathf.RoundToInt(incoming * (1.0f - FallDamageResistance)));
        }

        // Origami Paper Shield absorbs non-abyss damage first
        if (reason != "ABYSS" && CurrentShield > 0)
        {
            int absorbed = Mathf.Min(CurrentShield, incoming);
            CurrentShield -= absorbed;
            incoming -= absorbed;
        }

        int prevHp = CurrentHp;
        if (incoming > 0)
        {
            CurrentHp = Mathf.Max(0, CurrentHp - incoming);
        }
        int actualDelta = CurrentHp - prevHp;

        _hitFlashTimer = 0.24f;
        _lastDamageTag = !string.IsNullOrEmpty(customCallout) ? customCallout :
                         reason == "FALL" ? $"-{incoming} 墜落!" :
                         reason == "ABYSS" ? "墜出邊界!" :
                         incoming == 0 ? "護盾抵擋!" : $"-{incoming}";
        _damageTagTimer = !string.IsNullOrEmpty(customCallout) ? 1.65f : 1.15f;

        EmitSignal(SignalName.HealthChanged, CurrentHp, MaxHp, actualDelta, reason);
        QueueRedraw();

        if (CurrentHp <= 0)
        {
            OnTankDestroyed();
        }
    }

    protected virtual void OnTankDestroyed()
    {
        Velocity = Vector2.Zero;
        SetCollisionLayerValue(2, false);
        SetCollisionLayerValue(3, false);
        EmitSignal(SignalName.TankDestroyed, this);
        QueueRedraw();
    }

    protected virtual float GetDesiredHorizontalVelocity(float dt)
    {
        return 0.0f;
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;

        if (_hitFlashTimer > 0.0f)
        {
            _hitFlashTimer = Mathf.Max(0.0f, _hitFlashTimer - dt);
            QueueRedraw();
        }

        if (_damageTagTimer > 0.0f)
        {
            _damageTagTimer = Mathf.Max(0.0f, _damageTagTimer - dt);
            QueueRedraw();
        }

        if (_muzzleFlashTimer > 0.0f)
        {
            _muzzleFlashTimer = Mathf.Max(0.0f, _muzzleFlashTimer - dt);
            QueueRedraw();
        }

        if (IsDead || Config == null)
        {
            return;
        }

        Vector2 posBefore = GlobalPosition;
        bool groundedBefore = IsOnFloor();

        Vector2 vel = Velocity;
        vel.X = GetDesiredHorizontalVelocity(dt);

        if (groundedBefore)
        {
            // Light downward stickiness keeps floor contact clean over uneven craters
            // while immediately allowing free-fall if the ground underneath disappears.
            vel.Y = Mathf.Max(vel.Y, 24.0f);
        }
        else
        {
            vel.Y += Config.Gravity * dt;
        }

        Velocity = vel;
        MoveAndSlide();

        if (Mathf.Abs(Velocity.X) > 4.0f && IsOnFloor())
        {
            _wheelSpinAngle += Velocity.X * dt * 0.18f;
            QueueRedraw();
        }

        // Crater-rim step-up assist: climbs small craters & jagged lips (<= MaxStepUpPx)
        // while still letting deep sheer pits (>= 90px Whiteout Bomb craters) trap tanks.
        if (groundedBefore && Mathf.Abs(vel.X) > 5.0f && MaxStepUpPx > 0.0f)
        {
            float expectedDx = Mathf.Abs(vel.X * dt);
            float actualDx = Mathf.Abs(GlobalPosition.X - posBefore.X);
            if (IsOnWall() || actualDx < expectedDx * 0.35f)
            {
                TryStepUpCraterLip(Mathf.Sign(vel.X), expectedDx);
            }
        }

        // Keep tank inside horizontal battlefield margins
        float minX = 44.0f;
        float maxX = Config.TerrainWidth - 44.0f;
        if (GlobalPosition.X < minX || GlobalPosition.X > maxX)
        {
            GlobalPosition = new Vector2(Mathf.Clamp(GlobalPosition.X, minX, maxX), GlobalPosition.Y);
        }

        UpdateFallDamageTracking();
        UpdateThreeRaySuspension(dt);
    }

    /// <summary>
    /// Three-ray downward terrain probe (left/center/right) tilts the tank chassis smoothly along hills
    /// and drives spring-damped landing/recoil suspension compression (B1).
    /// </summary>
    private void UpdateThreeRaySuspension(float dt)
    {
        float targetTilt = 0.0f;
        if (IsOnFloor())
        {
            PhysicsDirectSpaceState2D? space = GetWorld2D()?.DirectSpaceState;
            if (space != null)
            {
                bool hitL = ProbeGroundY(space, GlobalPosition + new Vector2(-16.0f, -6.0f), out float yL);
                bool hitR = ProbeGroundY(space, GlobalPosition + new Vector2(16.0f, -6.0f), out float yR);
                if (hitL && hitR)
                {
                    targetTilt = Mathf.Clamp(Mathf.Atan2(yR - yL, 32.0f), Mathf.DegToRad(-26.0f), Mathf.DegToRad(26.0f));
                }
            }
        }

        float prevTilt = ChassisTiltRad;
        ChassisTiltRad = Mathf.Lerp(ChassisTiltRad, targetTilt, Mathf.Clamp(dt * 11.0f, 0.0f, 1.0f));

        // Spring-damper vertical bounce
        float prevBounce = SuspensionBounceY;
        const float stiffness = 190.0f;
        const float damping = 16.0f;
        float accel = -stiffness * SuspensionBounceY - damping * _suspensionVelY;
        _suspensionVelY += accel * dt;
        SuspensionBounceY = Mathf.Clamp(SuspensionBounceY + _suspensionVelY * dt, -5.0f, 6.0f);

        if (Mathf.Abs(ChassisTiltRad - prevTilt) > 0.002f || Mathf.Abs(SuspensionBounceY - prevBounce) > 0.04f)
        {
            QueueRedraw();
        }
    }

    private static bool ProbeGroundY(PhysicsDirectSpaceState2D space, Vector2 origin, out float hitY)
    {
        var query = PhysicsRayQueryParameters2D.Create(origin, origin + new Vector2(0.0f, 36.0f), 1u);
        query.CollideWithAreas = false;
        query.CollideWithBodies = true;
        Godot.Collections.Dictionary res = space.IntersectRay(query);
        if (res.Count > 0 && res.TryGetValue("position", out Variant posVar))
        {
            hitY = posVar.AsVector2().Y;
            return true;
        }

        hitY = origin.Y + 20.0f;
        return false;
    }

    private void UpdateFallDamageTracking()
    {
        if (Config == null || IsDead)
        {
            return;
        }

        if (GlobalPosition.Y > Config.KillFloorY)
        {
            TakeDamage(CurrentHp, "ABYSS");
            return;
        }

        bool onFloorNow = IsOnFloor();

        if (onFloorNow)
        {
            if (!_hasLandedOnce)
            {
                _hasLandedOnce = true;
            }
            else if (!_wasOnFloor)
            {
                _suspensionVelY += 55.0f; // Landing compresses suspension springs
                float fallDistance = GlobalPosition.Y - _airbornePeakY;
                int fallDamage = Config.CalculateFallDamage(fallDistance);
                if (fallDamage > 0)
                {
                    TakeDamage(fallDamage, "FALL");
                    EmitSignal(SignalName.FallDamageTaken, fallDamage, fallDistance);
                }
            }

            _airbornePeakY = GlobalPosition.Y;
        }
        else
        {
            if (_wasOnFloor)
            {
                _airbornePeakY = GlobalPosition.Y;
            }
            else
            {
                _airbornePeakY = Mathf.Min(_airbornePeakY, GlobalPosition.Y);
            }
        }

        _wasOnFloor = onFloorNow;
    }

    private void TryStepUpCraterLip(float dirX, float expectedDx)
    {
        float probeForward = Mathf.Max(3.5f, expectedDx * 0.72f);

        for (float stepH = 4.0f; stepH <= MaxStepUpPx; stepH += 3.0f)
        {
            // 1. Ensure lifting up by stepH does not hit an overhang/ceiling
            if (TestMove(GlobalTransform, new Vector2(0.0f, -stepH)))
            {
                break;
            }

            // 2. Ensure moving forward over the crater lip at raised height is clear
            Transform2D raised = GlobalTransform;
            raised.Origin += new Vector2(0.0f, -stepH);
            if (!TestMove(raised, new Vector2(dirX * probeForward, 0.0f)))
            {
                // Smoothly climb up & forward, then settle treads snugly onto the rim
                GlobalPosition += new Vector2(dirX * probeForward, -stepH);
                MoveAndCollide(new Vector2(0.0f, stepH + 1.0f));
                Velocity = new Vector2(Velocity.X * 0.72f, 0.0f);
                _wasOnFloor = true;
                _airbornePeakY = GlobalPosition.Y;
                return;
            }
        }
    }

    private void ConfigurePhysicsBody()
    {
        MotionMode = MotionModeEnum.Grounded;
        UpDirection = Vector2.Up;
        FloorMaxAngle = Mathf.DegToRad(ClimbAngleMaxDeg);
        FloorSnapLength = 16.0f;
        FloorConstantSpeed = true;
        FloorBlockOnWall = false;
        SafeMargin = 0.5f;

        CollisionLayer = IsPlayerTeam ? 2u : 4u; // Layer 2: Player, Layer 3: Enemy
        CollisionMask = 1u;                      // Layer 1: Terrain
    }

    private void EnsureHorizontalCapsuleCollision()
    {
        CollisionShape2D? existing = GetNodeOrNull<CollisionShape2D>("CollisionShape");
        if (existing == null)
        {
            existing = new CollisionShape2D { Name = "CollisionShape" };
            AddChild(existing);
        }

        if (existing.Shape is not CapsuleShape2D)
        {
            existing.Shape = new CapsuleShape2D
            {
                Radius = 13.0f,
                Height = 40.0f
            };
        }

        // Rotate 90 degrees so the capsule lies horizontally, gliding over rough crater edges
        existing.Rotation = Mathf.Pi * 0.5f;
        existing.Position = Vector2.Zero;
    }

    public override void _Draw()
    {
        Color tint = _hitFlashTimer > 0.0f ? CorrectionRedColor : PrimaryInkColor;
        Color fillWash = new Color(tint.R, tint.G, tint.B, IsDead ? 0.14f : 0.28f);
        Color stroke = IsDead ? PencilGrayColor : CharcoalInkColor;

        // 1. Cannon Barrel (with subtle recoil kickback on fire)
        Vector2 pivot = TurretPivotOffset;
        Vector2 fireDir = GetFireDirection();
        Vector2 barrelEnd = pivot + fireDir * Mathf.Max(14.0f, BarrelLength - BarrelRecoilOffsetPx);
        DrawLine(pivot, barrelEnd, stroke, 7.5f, true);
        DrawLine(pivot, barrelEnd, tint, 4.0f, true);

        // Muzzle ring
        Vector2 perp = new Vector2(-fireDir.Y, fireDir.X) * 4.5f;
        DrawLine(barrelEnd - perp, barrelEnd + perp, stroke, 3.0f, true);

        // Hand-inked muzzle flame + expanding smoke puffs
        DrawMuzzleFlashEffect(pivot + fireDir * BarrelLength, fireDir);

        // 2~4. Chassis, Turret & Spinning Treads tilted by 3-ray slope suspension
        DrawSetTransform(new Vector2(0.0f, SuspensionBounceY), ChassisTiltRad, Vector2.One);

        // 2. Stubby Turret Dome (SV-01 Chubby Tiger silhouette)
        var turretRect = new Rect2(-13.0f, -20.0f, 26.0f, 14.0f);
        DrawRect(turretRect, fillWash, true);
        DrawRect(turretRect, stroke, false, 2.5f);

        // Turret hatch accent
        DrawLine(new Vector2(-6.0f, -20.0f), new Vector2(6.0f, -20.0f), tint, 3.0f, true);

        // 3. Tank Hull Body
        Vector2[] hull =
        {
            new(-23.0f, 4.0f),
            new(-19.0f, -7.0f),
            new(19.0f, -7.0f),
            new(24.0f, 4.0f)
        };
        DrawColoredPolygon(hull, fillWash);
        DrawPolyline(new[] { hull[0], hull[1], hull[2], hull[3], hull[0] }, stroke, 2.6f, true);

        // Facing arrow chevron on hull
        float fx = FacingDirection * 7.0f;
        DrawLine(new Vector2(fx - FacingDirection * 4.0f, -4.0f), new Vector2(fx, -1.5f), tint, 2.2f, true);
        DrawLine(new Vector2(fx - FacingDirection * 4.0f, 1.0f), new Vector2(fx, -1.5f), tint, 2.2f, true);

        // Sketchbook diagonal shading lines on hull
        Color hatchCol = new Color(stroke.R, stroke.G, stroke.B, 0.24f);
        DrawLine(new Vector2(-14.0f, -6.0f), new Vector2(-18.0f, 3.0f), hatchCol, 1.2f, true);
        DrawLine(new Vector2(-8.0f, -6.0f), new Vector2(-12.0f, 3.0f), hatchCol, 1.2f, true);
        DrawLine(new Vector2(-2.0f, -6.0f), new Vector2(-6.0f, 3.0f), hatchCol, 1.2f, true);

        // 4. Rounded Treads & Spinning Road Wheels (matching horizontal capsule footprint)
        var treadRect = new Rect2(-22.0f, 3.0f, 44.0f, 11.0f);
        DrawRect(treadRect, new Color(stroke.R, stroke.G, stroke.B, 0.12f), true);
        DrawRect(treadRect, stroke, false, 2.5f);

        float[] wheelXs = { -15.0f, -5.0f, 5.0f, 15.0f };
        Vector2 spoke = new Vector2(Mathf.Cos(_wheelSpinAngle), Mathf.Sin(_wheelSpinAngle)) * 2.8f;
        foreach (float wx in wheelXs)
        {
            Vector2 wc = new Vector2(wx, 8.5f);
            DrawCircle(wc, 3.6f, fillWash);
            DrawArc(wc, 3.6f, 0.0f, Mathf.Tau, 12, stroke, 1.8f, true);
            DrawLine(wc - spoke, wc + spoke, stroke, 1.3f, true);
        }

        // Reset local transform so overhead HP bar, origami shield, and protractor stay perfectly level
        DrawSetTransform(Vector2.Zero, 0.0f, Vector2.One);

        // Origami Paper Shield visual aura when shielded
        if (CurrentShield > 0 && !IsDead)
        {
            DrawArc(new Vector2(0.0f, -4.0f), 31.0f, Mathf.Pi * 0.92f, Mathf.Tau + 0.25f, 20, PrimaryInkColor, 2.2f, true);
            DrawArc(new Vector2(0.0f, -4.0f), 34.0f, Mathf.Pi * 1.05f, Mathf.Tau - 0.05f, 16, new Color(PrimaryInkColor.R, PrimaryInkColor.G, PrimaryInkColor.B, 0.45f), 1.3f, true);
        }

        // 5. Destroyed cross-out scribble (teacher red-pen X)
        if (IsDead)
        {
            DrawLine(new Vector2(-22.0f, -20.0f), new Vector2(22.0f, 14.0f), CorrectionRedColor, 3.2f, true);
            DrawLine(new Vector2(22.0f, -20.0f), new Vector2(-22.0f, 14.0f), CorrectionRedColor, 3.2f, true);
        }

        // 6. Lightweight Paper-Transparent HP Readout above unit (zero opaque black boxes)
        DrawOverheadHpReadout(tint, stroke);
    }

    protected void DrawMuzzleFlashEffect(Vector2 muzzleLocalPos, Vector2 fireDir)
    {
        if (_muzzleFlashTimer <= 0.0f)
        {
            return;
        }

        float t = 1.0f - Mathf.Clamp(_muzzleFlashTimer / _muzzleFlashDuration, 0.0f, 1.0f);
        Vector2 perp = new Vector2(-fireDir.Y, fireDir.X);
        float scale = _muzzleFlashIntensity;

        // 1. Spiky hand-drawn flame petals during the initial 0.09s flash
        if (t < 0.52f)
        {
            float ft = t / 0.52f;
            float flameAlpha = 1.0f - ft * ft;
            float reach = Mathf.Lerp(10.0f, 34.0f, 1.0f - (1.0f - ft) * (1.0f - ft)) * scale;
            float spread = Mathf.Lerp(13.0f, 7.0f, ft) * scale;

            Vector2[] outerFlame =
            {
                muzzleLocalPos - perp * (4.0f * scale),
                muzzleLocalPos + fireDir * (reach * 0.55f) - perp * spread,
                muzzleLocalPos + fireDir * (reach * 0.42f) - perp * (spread * 0.35f),
                muzzleLocalPos + fireDir * reach,
                muzzleLocalPos + fireDir * (reach * 0.42f) + perp * (spread * 0.35f),
                muzzleLocalPos + fireDir * (reach * 0.55f) + perp * spread,
                muzzleLocalPos + perp * (4.0f * scale)
            };

            Color orangeRed = new Color(0.96f, 0.46f, 0.14f, flameAlpha * 0.94f);
            Color ink = new Color(CharcoalInkColor.R, CharcoalInkColor.G, CharcoalInkColor.B, flameAlpha * 0.85f);
            DrawColoredPolygon(outerFlame, orangeRed);

            Vector2[] closedFlame = new Vector2[outerFlame.Length + 1];
            for (int i = 0; i < outerFlame.Length; i++) closedFlame[i] = outerFlame[i];
            closedFlame[outerFlame.Length] = outerFlame[0];
            DrawPolyline(closedFlame, ink, 1.8f, true);

            // Bright warm-yellow inner core
            Vector2[] coreFlame =
            {
                muzzleLocalPos - perp * (2.5f * scale),
                muzzleLocalPos + fireDir * (reach * 0.62f),
                muzzleLocalPos + perp * (2.5f * scale)
            };
            DrawColoredPolygon(coreFlame, new Color(1.0f, 0.94f, 0.66f, flameAlpha));
        }

        // 2. Expanding sketchy graphite smoke puffs drifting forward from muzzle
        float smokeAlpha = (1.0f - t) * 0.58f;
        Color smokeFill = new Color(0.94f, 0.92f, 0.87f, smokeAlpha);
        Color smokeRim = new Color(PencilGrayColor.R, PencilGrayColor.G, PencilGrayColor.B, smokeAlpha * 1.15f);

        float distMain = Mathf.Lerp(8.0f, 30.0f, t) * scale;
        float rMain = Mathf.Lerp(4.5f, 12.5f, t) * scale;
        Vector2 p1 = muzzleLocalPos + fireDir * distMain + perp * (4.0f * t * scale);
        Vector2 p2 = muzzleLocalPos + fireDir * (distMain * 0.72f) - perp * (8.0f * t * scale);
        Vector2 p3 = muzzleLocalPos + fireDir * (distMain * 0.45f) + perp * (9.0f * t * scale);

        DrawCircle(p1, rMain, smokeFill);
        DrawArc(p1, rMain, 0.0f, Mathf.Tau, 12, smokeRim, 1.4f, true);
        DrawCircle(p2, rMain * 0.72f, smokeFill);
        DrawArc(p2, rMain * 0.72f, 0.0f, Mathf.Tau, 10, smokeRim, 1.2f, true);
        DrawCircle(p3, rMain * 0.55f, smokeFill);
        DrawArc(p3, rMain * 0.55f, 0.0f, Mathf.Tau, 10, smokeRim, 1.1f, true);
    }

    protected void DrawOverheadHpReadout(Color teamColor, Color inkColor)
    {
        const float barWidth = 48.0f;
        const float barHeight = 5.0f;
        var barOrigin = new Vector2(-barWidth * 0.5f, -34.0f);
        float hpRatio = MaxHp > 0 ? Mathf.Clamp((float)CurrentHp / MaxHp, 0.0f, 1.0f) : 0.0f;

        // Outline + ink fill (transparent paper background)
        DrawRect(new Rect2(barOrigin, new Vector2(barWidth * hpRatio, barHeight)), teamColor, true);
        DrawRect(new Rect2(barOrigin, new Vector2(barWidth, barHeight)), inkColor, false, 1.4f);

        Font? font = FontPalette.MainFont;
        if (font != null)
        {
            string hpLabel = CurrentShield > 0
                ? $"{CurrentHp}/{MaxHp} (+{CurrentShield})"
                : $"{CurrentHp}/{MaxHp}";
            DrawString(
                font,
                new Vector2(-56.0f, -39.0f),
                hpLabel,
                HorizontalAlignment.Center,
                112.0f,
                13,
                IsDead ? PencilGrayColor : teamColor);

            if (ShowInlineDamageTag && _damageTagTimer > 0.0f && !string.IsNullOrEmpty(_lastDamageTag))
            {
                float floatOffset = (1.65f - _damageTagTimer) * 20.0f;
                bool isSpecial = _lastDamageTag.Contains("Q.E.D.") || _lastDamageTag.Contains("漂亮");
                DrawString(
                    font,
                    new Vector2(-110.0f, -54.0f - floatOffset),
                    _lastDamageTag,
                    HorizontalAlignment.Center,
                    220.0f,
                    isSpecial ? 19 : 16,
                    CorrectionRedColor);
            }
        }
    }
}
