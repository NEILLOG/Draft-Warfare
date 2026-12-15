using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.Combat;

public partial class PlayerTankController : TankBase
{
    [Signal]
    public delegate void ShotFiredEventHandler(
        Vector2 muzzlePos,
        Vector2 launchVelocity,
        float elevationDeg,
        float chargeRatio,
        int damage,
        float blastRadius);

    [Signal]
    public delegate void ChargeStateChangedEventHandler(bool isCharging, float chargeRatio);

    [Signal]
    public delegate void ShotCancelledEventHandler();

    [Signal]
    public delegate void CancelSelectionRequestedEventHandler();

    [Signal]
    public delegate void FireBlockedEventHandler(string reason);

    [Export] public bool ControlsEnabled { get; set; } = true;
    [Export] public bool MouseClickFireEnabled { get; set; } = true;
    [Export] public bool CanFireNow { get; set; } = true;
    [Export] public float TurnMoveLimitPx { get; set; } = 240.0f;

    public bool IsCharging { get; private set; }
    public float ChargeRatio { get; private set; }
    public bool HasLastShot { get; private set; }
    public float LastShotAngleDeg { get; private set; }
    public float LastShotPowerRatio { get; private set; }
    public int LastShotFacing { get; private set; } = 1;
    public float RemainingTurnMovePx { get; private set; } = 240.0f;

    public float PreviewChargeRatio =>
        IsCharging ? ChargeRatio : (Config?.IdlePreviewChargeRatio ?? 0.5f);

    private enum ChargeTriggerSource
    {
        None,
        KeyboardSpace,
        MouseLeft
    }

    private ChargeTriggerSource _chargeTrigger = ChargeTriggerSource.None;
    private int _chargeDirection = 1; // +1 rising, 0 peak hold, -1 falling
    private float _peakHoldTimer;

    public override void _Ready()
    {
        IsPlayerTeam = true;
        UnitName = "SV-01";
        base._Ready();

        if (Config != null)
        {
            MaxHp = Config.PlayerMaxHp;
            MoveSpeed = Config.PlayerMoveSpeed;
            TurnMoveLimitPx = Config.PlayerTurnMoveLimitPx;
            ElevationMinDeg = Config.PlayerElevationMinDeg;
            ElevationMaxDeg = Config.PlayerElevationMaxDeg;
            ResetTankState();
        }
    }

    public void ResetTurnMoveBudget()
    {
        RemainingTurnMovePx = TurnMoveLimitPx;
        QueueRedraw();
    }

    public override void ResetTankState()
    {
        base.ResetTankState();
        CancelChargeInternal(emitSignal: false);
        RemainingTurnMovePx = TurnMoveLimitPx;
        HasLastShot = false;
        LastShotAngleDeg = ElevationDeg;
        LastShotPowerRatio = 0.0f;
        LastShotFacing = FacingDirection;
        QueueRedraw();
    }

    public void CancelCharge()
    {
        if (IsCharging)
        {
            CancelChargeInternal(emitSignal: true);
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!ControlsEnabled || IsDead)
        {
            return;
        }

        // Lossless cancel (Right Mouse Button or Esc — Cross-Platform Rule #3)
        // If charging: cancel charge; if idle: return loaded ammo card to Main Cannon (Plan A)
        if (@event.IsActionPressed("cancel_action"))
        {
            if (IsCharging)
            {
                CancelChargeInternal(emitSignal: true);
            }
            else
            {
                EmitSignal(SignalName.CancelSelectionRequested);
            }
            GetViewport().SetInputAsHandled();
            return;
        }

        // Keyboard Space charge begin/release
        if (@event.IsActionPressed("fire_charge", allowEcho: false))
        {
            if (!IsCharging)
            {
                if (!CanFireNow)
                {
                    EmitSignal(SignalName.FireBlocked, "AP 不足，請點擊「結束回合」");
                    GetViewport().SetInputAsHandled();
                    return;
                }

                BeginCharge(ChargeTriggerSource.KeyboardSpace);
                GetViewport().SetInputAsHandled();
            }
            return;
        }

        if (@event.IsActionReleased("fire_charge"))
        {
            if (IsCharging && _chargeTrigger == ChargeTriggerSource.KeyboardSpace)
            {
                ReleaseChargeAndFire();
                GetViewport().SetInputAsHandled();
            }
            return;
        }

        // Mouse Left Button charge begin/release (when not in Debug Click-to-Dig mode and not Shift-clicking)
        if (@event is InputEventMouseButton mouseBtn && mouseBtn.ButtonIndex == MouseButton.Left)
        {
            if (!MouseClickFireEnabled || mouseBtn.ShiftPressed)
            {
                return;
            }

            if (mouseBtn.Pressed && !IsCharging)
            {
                if (!CanFireNow)
                {
                    EmitSignal(SignalName.FireBlocked, "AP 不足，請點擊「結束回合」");
                    GetViewport().SetInputAsHandled();
                    return;
                }

                AimTowardWorldPoint(GetGlobalMousePosition());
                BeginCharge(ChargeTriggerSource.MouseLeft);
                GetViewport().SetInputAsHandled();
            }
            else if (!mouseBtn.Pressed && IsCharging && _chargeTrigger == ChargeTriggerSource.MouseLeft)
            {
                ReleaseChargeAndFire();
                GetViewport().SetInputAsHandled();
            }
            return;
        }

        // Mouse cursor aiming (active on actual pointer movement so W/S keyboard aiming never fights the cursor)
        if (@event is InputEventMouseMotion mouseMotion
            && !IsCharging
            && MouseClickFireEnabled
            && mouseMotion.Relative.LengthSquared() > 1.0f)
        {
            AimTowardWorldPoint(GetGlobalMousePosition());
        }
    }

    protected override float GetDesiredHorizontalVelocity(float dt)
    {
        if (!ControlsEnabled || IsDead || IsCharging)
        {
            return 0.0f;
        }

        float moveAxis = Input.GetAxis("move_left", "move_right");
        if (Mathf.Abs(moveAxis) < 0.05f)
        {
            return 0.0f;
        }

        SetFacingDirection(moveAxis > 0.0f ? 1 : -1);

        if (TurnMoveLimitPx > 0.0f)
        {
            if (RemainingTurnMovePx <= 0.01f)
            {
                return 0.0f;
            }

            float stepDist = Mathf.Abs(moveAxis * MoveSpeed * dt);
            RemainingTurnMovePx = Mathf.Max(0.0f, RemainingTurnMovePx - stepDist);
        }

        return moveAxis * MoveSpeed;
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;

        if (ControlsEnabled && !IsDead && Config != null)
        {
            if (!IsCharging)
            {
                float aimAxis = Input.GetAxis("aim_down", "aim_up");
                if (Mathf.Abs(aimAxis) > 0.05f)
                {
                    SetElevationDeg(ElevationDeg + aimAxis * Config.AimKeyboardSpeedDegPerSec * dt);
                }
            }
            else
            {
                StepChargeOscillator(dt);
            }
        }

        base._PhysicsProcess(delta);
    }

    private void AimTowardWorldPoint(Vector2 worldPoint)
    {
        Vector2 pivotWorld = GlobalPosition + TurretPivotOffset;
        Vector2 delta = worldPoint - pivotWorld;

        // Deadzone avoids rapid facing flips when pointing almost straight up
        if (Mathf.Abs(delta.X) > 18.0f)
        {
            SetFacingDirection(delta.X >= 0.0f ? 1 : -1);
        }

        float horiz = Mathf.Max(1.0f, Mathf.Abs(delta.X));
        float vertUp = -delta.Y; // Godot -Y is up
        float angleDeg = Mathf.RadToDeg(Mathf.Atan2(vertUp, horiz));
        SetElevationDeg(angleDeg);
    }

    private void BeginCharge(ChargeTriggerSource source)
    {
        IsCharging = true;
        _chargeTrigger = source;
        ChargeRatio = 0.0f;
        _chargeDirection = 1;
        _peakHoldTimer = 0.0f;
        EmitSignal(SignalName.ChargeStateChanged, true, ChargeRatio);
        QueueRedraw();
    }

    private void StepChargeOscillator(float dt)
    {
        if (Config == null)
        {
            return;
        }

        float duration = Mathf.Max(0.1f, Config.ChargeDuration);

        if (_chargeDirection > 0)
        {
            ChargeRatio += dt / duration;
            if (ChargeRatio >= 1.0f)
            {
                ChargeRatio = 1.0f;
                _peakHoldTimer = Config.ChargePeakHold;
                _chargeDirection = 0; // Hold at 100% peak for 0.25s
            }
        }
        else if (_chargeDirection == 0)
        {
            _peakHoldTimer -= dt;
            if (_peakHoldTimer <= 0.0f)
            {
                _chargeDirection = -1; // Reverse downward — never auto-fire!
            }
        }
        else
        {
            ChargeRatio -= dt / duration;
            if (ChargeRatio <= 0.0f)
            {
                ChargeRatio = 0.0f;
                _chargeDirection = 1;
            }
        }

        EmitSignal(SignalName.ChargeStateChanged, true, ChargeRatio);
        QueueRedraw();
    }

    private void CancelChargeInternal(bool emitSignal)
    {
        IsCharging = false;
        _chargeTrigger = ChargeTriggerSource.None;
        ChargeRatio = 0.0f;
        _chargeDirection = 1;
        _peakHoldTimer = 0.0f;
        EmitSignal(SignalName.ChargeStateChanged, false, 0.0f);
        if (emitSignal)
        {
            EmitSignal(SignalName.ShotCancelled);
        }
        QueueRedraw();
    }

    private void ReleaseChargeAndFire()
    {
        if (!IsCharging || Config == null)
        {
            return;
        }

        float firedRatio = ChargeRatio;
        float firedElevation = ElevationDeg;
        int firedFacing = FacingDirection;

        // Record 2B pencil notch marks for the next shot
        HasLastShot = true;
        LastShotAngleDeg = firedElevation;
        LastShotPowerRatio = firedRatio;
        LastShotFacing = firedFacing;

        CancelChargeInternal(emitSignal: false);

        float launchSpeed = Config.EvaluateLaunchSpeed(firedRatio);
        Vector2 muzzlePos = GetMuzzleGlobalPosition();
        Vector2 launchVel = BallisticMath.ComputeLaunchVelocity(firedElevation, firedFacing, launchSpeed);

        EmitSignal(
            SignalName.ShotFired,
            muzzlePos,
            launchVel,
            firedElevation,
            firedRatio,
            Config.MainCannonDamage,
            Config.MainCannonBlastRadius);
    }

    public override void _Draw()
    {
        base._Draw();

        if (IsDead || Config == null)
        {
            return;
        }

        DrawDiegeticProtractor();
        DrawDiegeticChargeBar();
    }

    private void DrawDiegeticProtractor()
    {
        if (Config == null)
        {
            return;
        }

        Vector2 pivot = TurretPivotOffset;
        const float radius = 58.0f;
        Color arcColor = new Color(PrimaryInkColor.R, PrimaryInkColor.G, PrimaryInkColor.B, 0.72f);

        // Draw sector arc strictly across [ElevationMinDeg, ElevationMaxDeg] on the facing side
        const int arcSegments = 20;
        Vector2[] arcPoints = new Vector2[arcSegments + 1];
        for (int i = 0; i <= arcSegments; i++)
        {
            float t = i / (float)arcSegments;
            float deg = Mathf.Lerp(ElevationMinDeg, ElevationMaxDeg, t);
            Vector2 dir = BallisticMath.ComputeFireDirection(deg, FacingDirection);
            arcPoints[i] = pivot + dir * radius;
        }

        DrawPolyline(arcPoints, arcColor, 1.8f, true);

        // Tick marks every 10 degrees along the protractor rim
        for (float deg = ElevationMinDeg; deg <= ElevationMaxDeg + 0.01f; deg += 10.0f)
        {
            Vector2 dir = BallisticMath.ComputeFireDirection(deg, FacingDirection);
            float innerR = Mathf.IsEqualApprox(deg % 20.0f, 0.0f) ? radius - 7.0f : radius - 4.5f;
            DrawLine(pivot + dir * innerR, pivot + dir * (radius + 2.0f), arcColor, 1.4f, true);
        }

        // High-arc threshold subtle red marker (55 deg)
        if (Config.HighArcThresholdDeg >= ElevationMinDeg && Config.HighArcThresholdDeg <= ElevationMaxDeg)
        {
            Vector2 highDir = BallisticMath.ComputeFireDirection(Config.HighArcThresholdDeg, FacingDirection);
            DrawLine(pivot + highDir * (radius - 6.0f), pivot + highDir * (radius + 4.0f), CorrectionRedColor, 1.8f, true);
        }

        // 2B Pencil Notch for previous shot elevation
        if (HasLastShot && LastShotFacing == FacingDirection)
        {
            Vector2 lastDir = BallisticMath.ComputeFireDirection(LastShotAngleDeg, FacingDirection);
            Vector2 notchInner = pivot + lastDir * (radius - 9.0f);
            Vector2 notchOuter = pivot + lastDir * (radius + 9.0f);
            DrawLine(notchInner, notchOuter, PencilGrayColor, 2.4f, true);
            DrawCircle(pivot + lastDir * (radius + 10.5f), 2.8f, PencilGrayColor);
        }

        // Current angle pointer + degree label
        Vector2 curDir = GetFireDirection();
        bool isHighArc = ElevationDeg >= Config.HighArcThresholdDeg;
        Color activeAngleColor = isHighArc ? CorrectionRedColor : PrimaryInkColor;
        DrawLine(pivot + curDir * (BarrelLength + 2.0f), pivot + curDir * (radius + 5.0f), activeAngleColor, 1.6f, true);

        Font? font = ThemeDB.FallbackFont;
        if (font != null)
        {
            Vector2 labelPos = pivot + curDir * (radius + 16.0f) + new Vector2(FacingDirection >= 0 ? 0.0f : -32.0f, 4.0f);
            DrawString(font, labelPos, $"{Mathf.RoundToInt(ElevationDeg)}°", HorizontalAlignment.Left, -1.0f, 13, activeAngleColor);
        }
    }

    private void DrawDiegeticChargeBar()
    {
        if (!IsCharging && !HasLastShot)
        {
            return;
        }

        const float barWidth = 92.0f;
        const float barHeight = 8.0f;
        var origin = new Vector2(-barWidth * 0.5f, 24.0f);

        // Transparent paper gauge outline (no opaque black box)
        DrawRect(new Rect2(origin, new Vector2(barWidth, barHeight)), new Color(CharcoalInkColor.R, CharcoalInkColor.G, CharcoalInkColor.B, 0.08f), true);

        // Active charge fill
        if (IsCharging)
        {
            bool atPeak = _chargeDirection == 0;
            Color fillCol = atPeak ? CorrectionRedColor : PrimaryInkColor;
            DrawRect(new Rect2(origin, new Vector2(barWidth * ChargeRatio, barHeight)), fillCol, true);
        }

        // Hand-inked border
        DrawRect(new Rect2(origin, new Vector2(barWidth, barHeight)), CharcoalInkColor, false, 1.6f);

        // 2B Pencil Notch for previous shot power
        if (HasLastShot)
        {
            float notchX = origin.X + barWidth * LastShotPowerRatio;
            DrawLine(new Vector2(notchX, origin.Y - 4.0f), new Vector2(notchX, origin.Y + barHeight + 4.0f), PencilGrayColor, 2.4f, true);
            Vector2[] tri =
            {
                new(notchX, origin.Y - 3.0f),
                new(notchX - 3.5f, origin.Y - 8.0f),
                new(notchX + 3.5f, origin.Y - 8.0f)
            };
            DrawColoredPolygon(tri, PencilGrayColor);
        }

        Font? font = ThemeDB.FallbackFont;
        if (font != null && IsCharging)
        {
            int pct = Mathf.RoundToInt(ChargeRatio * 100.0f);
            DrawString(
                font,
                new Vector2(origin.X, origin.Y + barHeight + 14.0f),
                $"{pct}%",
                HorizontalAlignment.Center,
                barWidth,
                12,
                _chargeDirection == 0 ? CorrectionRedColor : PrimaryInkColor);
        }
    }
}
