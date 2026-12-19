using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.Combat;

public enum PlayerVehicleKind
{
    HeavyTiger = 0,  // SV-01 矮胖虎: 100 HP, 25% fall resist, sturdy all-rounder
    ScoutMortar = 1  // SV-02 鉛筆偵察車: 75 HP, high speed, 25°~80° high-arc mortar (-5° high-arc threshold!)
}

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

    [Export] public PlayerVehicleKind VehicleKind { get; set; } = PlayerVehicleKind.HeavyTiger;
    [Export] public bool ControlsEnabled { get; set; } = true;
    [Export] public bool IsActiveSquadUnit { get; set; } = true;
    [Export] public bool MouseClickFireEnabled { get; set; } = true;
    [Export] public bool CanFireNow { get; set; } = true;
    [Export] public float TurnMoveLimitPx { get; set; } = 250.0f;
    [Export] public float FuelRegenPerTurnPx { get; set; } = 150.0f;
    [Export] public float HighArcBonusOffsetDeg { get; set; } = 0.0f;

    public float EffectiveHighArcThresholdDeg { get; set; } = 55.0f;

    public bool IsCharging { get; private set; }
    public float ChargeRatio { get; private set; }
    public bool HasLastShot { get; private set; }
    public float LastShotAngleDeg { get; private set; }
    public float LastShotPowerRatio { get; private set; }
    public int LastShotFacing { get; private set; } = 1;
    public float RemainingTurnMovePx { get; private set; } = 250.0f;

    public float PreviewChargeRatio =>
        IsCharging ? ChargeRatio : (Config?.IdlePreviewChargeRatio ?? 0.5f);

    public int IdlePreviewSteps => VehicleKind == PlayerVehicleKind.ScoutMortar ? 18 : (Config?.GhostStepsDefault ?? 12);

    public bool IsDirectFireAngle(float elevationDeg) =>
        VehicleKind == PlayerVehicleKind.HeavyTiger && elevationDeg <= 28.0f;

    public bool IsHighArcAngle(float elevationDeg) =>
        elevationDeg >= (EffectiveHighArcThresholdDeg > 0.0f ? EffectiveHighArcThresholdDeg : (Config?.HighArcThresholdDeg ?? 55.0f));

    /// <summary>
    /// Shared deterministic launch speed helper used by both ReleaseChargeAndFire and TrajectoryPreview.
    /// SV-01 Heavy Tiger gets +15% muzzle velocity on flat direct-fire shots (<= 28 deg)!
    /// </summary>
    public float EvaluateEffectiveLaunchSpeed(float chargeRatio, float elevationDeg)
    {
        float baseSpeed = (Config ?? GameConfig.CreateDefault()).EvaluateLaunchSpeed(chargeRatio);
        return IsDirectFireAngle(elevationDeg) ? baseSpeed * 1.15f : baseSpeed;
    }

    /// <summary>
    /// Shared deterministic wind damping for High-Arc playability:
    /// SV-02 Mortar stabilizes high-arc wind drift (0.62x); general high-arc gets light stabilization (0.78x).
    /// </summary>
    public float EvaluateVehicleWindScale(float elevationDeg)
    {
        if (IsHighArcAngle(elevationDeg))
        {
            return VehicleKind == PlayerVehicleKind.ScoutMortar ? 0.78f : 0.90f;
        }
        return 1.0f;
    }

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
        if (VehicleKind == PlayerVehicleKind.HeavyTiger)
        {
            UnitName = "SV-01 矮胖虎";
            FallDamageResistance = 0.30f;
        }
        else
        {
            UnitName = "SV-02 迫擊車";
            HighArcBonusOffsetDeg = -7.0f;
        }

        base._Ready();

        if (Config != null && VehicleKind == PlayerVehicleKind.HeavyTiger)
        {
            MaxHp = Config.PlayerMaxHp;
            MoveSpeed = Config.PlayerMoveSpeed;
            TurnMoveLimitPx = Config.PlayerTurnMoveLimitPx;
            ElevationMinDeg = Config.PlayerElevationMinDeg;
            ElevationMaxDeg = Config.PlayerElevationMaxDeg;
            ResetTankState();
        }
    }

    public void SetActiveSquadFocus(bool active)
    {
        if (IsActiveSquadUnit == active)
        {
            return;
        }

        IsActiveSquadUnit = active;
        if (!active)
        {
            CancelChargeInternal(emitSignal: false);
        }
        QueueRedraw();
    }

    public void ResetTurnMoveBudget()
    {
        // Fuel tank refills by FuelRegenPerTurnPx each turn (capped at TurnMoveLimitPx)
        RemainingTurnMovePx = Mathf.Min(TurnMoveLimitPx, RemainingTurnMovePx + FuelRegenPerTurnPx);
        QueueRedraw();
    }

    public void RefillFullFuel()
    {
        RemainingTurnMovePx = TurnMoveLimitPx;
        QueueRedraw();
    }

    public void AddEmergencyFuel(float bonusPx)
    {
        RemainingTurnMovePx = Mathf.Min(TurnMoveLimitPx, RemainingTurnMovePx + bonusPx);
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
        if (!IsActiveSquadUnit || !ControlsEnabled || IsDead)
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
        if (!IsActiveSquadUnit || !ControlsEnabled || IsDead || IsCharging)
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

        if (IsActiveSquadUnit && ControlsEnabled && !IsDead && Config != null)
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

        float launchSpeed = EvaluateEffectiveLaunchSpeed(firedRatio, firedElevation);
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

        if (!IsDead)
        {
            if (VehicleKind == PlayerVehicleKind.HeavyTiger)
            {
                // Distinct front steel assault dozer plow on SV-01 Heavy Tiger (flat-fire rusher silhouette!)
                float f = FacingDirection;
                Vector2[] plow =
                {
                    new(f * 20.0f, -6.0f),
                    new(f * 30.0f, 3.0f),
                    new(f * 27.0f, 13.0f),
                    new(f * 18.0f, 11.0f)
                };
                DrawColoredPolygon(plow, new Color(PrimaryInkColor.R, PrimaryInkColor.G, PrimaryInkColor.B, 0.34f));
                DrawPolyline(new[] { plow[0], plow[1], plow[2], plow[3], plow[0] }, CharcoalInkColor, 2.2f, true);
            }
            else
            {
                // Distinct rear recoil spade + tall radio antenna with red pennant on SV-02 Mortar!
                float f = FacingDirection;
                Vector2 mastBase = new Vector2(-f * 13.0f, -18.0f);
                Vector2 mastTip = mastBase + new Vector2(-f * 5.0f, -20.0f);
                DrawLine(mastBase, mastTip, CharcoalInkColor, 1.9f, true);
                Vector2[] flag =
                {
                    mastTip,
                    mastTip + new Vector2(-f * 11.0f, 3.5f),
                    mastTip + new Vector2(0.0f, 7.0f)
                };
                DrawColoredPolygon(flag, CorrectionRedColor);

                // Rear mortar stabilizing spade
                Vector2 spadeTop = new Vector2(-f * 19.0f, 0.0f);
                Vector2 spadeFoot = new Vector2(-f * 27.0f, 13.0f);
                DrawLine(spadeTop, spadeFoot, CharcoalInkColor, 2.8f, true);
                DrawLine(spadeFoot + new Vector2(-f * 4.0f, 0.0f), spadeFoot + new Vector2(f * 3.0f, 0.0f), CharcoalInkColor, 2.4f, true);
            }
        }

        if (IsDead || Config == null)
        {
            return;
        }

        if (!IsActiveSquadUnit)
        {
            // Subtle dimmed indicator on standby squadmate
            Font? standbyFont = FontPalette.MainFont;
            if (standbyFont != null)
            {
                DrawString(standbyFont, new Vector2(-36.0f, -54.0f), "[待命]", HorizontalAlignment.Center, 72.0f, 11, PencilGrayColor);
            }
            return;
        }

        // Active vehicle pen-blue chevron above HP bar
        Vector2[] activeTri =
        {
            new(0.0f, -52.0f),
            new(-6.0f, -61.0f),
            new(6.0f, -61.0f)
        };
        DrawColoredPolygon(activeTri, PrimaryInkColor);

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
        const float radius = 102.0f;
        Color paperHalo = Config.PaperBackgroundColor;
        Color arcColor = new Color(PrimaryInkColor.R, PrimaryInkColor.G, PrimaryInkColor.B, 0.78f);
        Color wedgeFill = new Color(PrimaryInkColor.R, PrimaryInkColor.G, PrimaryInkColor.B, 0.08f);
        Font? font = FontPalette.MainFont;

        // Horizontal 0-degree drafting baseline so the arc immediately reads as a protractor
        DrawLine(pivot, pivot + new Vector2(FacingDirection * (radius + 10.0f), 0.0f), new Color(PencilGrayColor.R, PencilGrayColor.G, PencilGrayColor.B, 0.42f), 1.5f, true);

        // Build sector fan & rim strictly across [ElevationMinDeg, ElevationMaxDeg]
        const int arcSegments = 24;
        Vector2[] arcPoints = new Vector2[arcSegments + 1];
        Vector2[] fanPoints = new Vector2[arcSegments + 2];
        fanPoints[0] = pivot;
        for (int i = 0; i <= arcSegments; i++)
        {
            float t = i / (float)arcSegments;
            float deg = Mathf.Lerp(ElevationMinDeg, ElevationMaxDeg, t);
            Vector2 dir = BallisticMath.ComputeFireDirection(deg, FacingDirection);
            Vector2 pt = pivot + dir * radius;
            arcPoints[i] = pt;
            fanPoints[i + 1] = pt;
        }

        DrawColoredPolygon(fanPoints, wedgeFill);
        DrawLine(pivot, arcPoints[0], new Color(arcColor.R, arcColor.G, arcColor.B, 0.42f), 1.5f, true);
        DrawLine(pivot, arcPoints[arcSegments], new Color(arcColor.R, arcColor.G, arcColor.B, 0.42f), 1.5f, true);
        DrawPolyline(arcPoints, arcColor, 2.6f, true);

        // Inner concentric drafting arc for clear school-protractor silhouette
        Vector2[] innerArcPoints = new Vector2[arcSegments + 1];
        for (int i = 0; i <= arcSegments; i++)
        {
            float t = i / (float)arcSegments;
            float deg = Mathf.Lerp(ElevationMinDeg, ElevationMaxDeg, t);
            innerArcPoints[i] = pivot + BallisticMath.ComputeFireDirection(deg, FacingDirection) * (radius * 0.64f);
        }
        DrawPolyline(innerArcPoints, new Color(arcColor.R, arcColor.G, arcColor.B, 0.28f), 1.3f, true);

        // Tick marks every 5 degrees (major ticks every 10 degrees)
        for (float deg = ElevationMinDeg; deg <= ElevationMaxDeg + 0.01f; deg += 5.0f)
        {
            Vector2 dir = BallisticMath.ComputeFireDirection(deg, FacingDirection);
            bool isMajor = Mathf.IsEqualApprox(deg % 10.0f, 0.0f);
            float innerR = isMajor ? radius - 11.0f : radius - 6.0f;
            DrawLine(pivot + dir * innerR, pivot + dir * (radius + 2.0f), arcColor, isMajor ? 2.0f : 1.2f, true);
        }

        // Explicit 20° and 70° boundary labels with warm-paper halo for crisp windowed readability
        if (font != null)
        {
            Vector2 minPos = pivot + BallisticMath.ComputeFireDirection(ElevationMinDeg, FacingDirection) * (radius + 12.0f);
            Vector2 maxPos = pivot + BallisticMath.ComputeFireDirection(ElevationMaxDeg, FacingDirection) * (radius + 12.0f);
            float xOff = FacingDirection >= 0 ? 4.0f : -34.0f;
            string minTxt = $"{Mathf.RoundToInt(ElevationMinDeg)}°";
            string maxTxt = $"{Mathf.RoundToInt(ElevationMaxDeg)}°";

            DrawStringOutline(font, minPos + new Vector2(xOff, 5.0f), minTxt, HorizontalAlignment.Left, -1.0f, 14, 4, paperHalo);
            DrawString(font, minPos + new Vector2(xOff, 5.0f), minTxt, HorizontalAlignment.Left, -1.0f, 14, PencilGrayColor);

            DrawStringOutline(font, maxPos + new Vector2(xOff, 2.0f), maxTxt, HorizontalAlignment.Left, -1.0f, 14, 4, paperHalo);
            DrawString(font, maxPos + new Vector2(xOff, 2.0f), maxTxt, HorizontalAlignment.Left, -1.0f, 14, PencilGrayColor);
        }

        // High-arc or Flat-Fire Assault zone marker on the protractor
        float highArcDeg = EffectiveHighArcThresholdDeg > 0.0f ? EffectiveHighArcThresholdDeg : Config.HighArcThresholdDeg;
        if (highArcDeg >= ElevationMinDeg && highArcDeg <= ElevationMaxDeg)
        {
            Vector2 highDir = BallisticMath.ComputeFireDirection(highArcDeg, FacingDirection);
            DrawLine(pivot + highDir * (radius - 13.0f), pivot + highDir * (radius + 7.0f), CorrectionRedColor, 2.6f, true);
            if (font != null && Mathf.Abs(ElevationDeg - highArcDeg) > 7.0f)
            {
                Vector2 hLabelPos = pivot + highDir * (radius + 14.0f) + new Vector2(FacingDirection >= 0 ? 4.0f : -66.0f, 5.0f);
                string highTxt = $"{Mathf.RoundToInt(highArcDeg)}°高拋";
                DrawStringOutline(font, hLabelPos, highTxt, HorizontalAlignment.Left, -1.0f, 14, 4, paperHalo);
                DrawString(font, hLabelPos, highTxt, HorizontalAlignment.Left, -1.0f, 14, CorrectionRedColor);
            }
        }
        else if (VehicleKind == PlayerVehicleKind.HeavyTiger && 28.0f >= ElevationMinDeg && 28.0f <= ElevationMaxDeg)
        {
            Vector2 flatDir = BallisticMath.ComputeFireDirection(28.0f, FacingDirection);
            DrawLine(pivot + flatDir * (radius - 13.0f), pivot + flatDir * (radius + 7.0f), PrimaryInkColor, 2.6f, true);
            if (font != null && Mathf.Abs(ElevationDeg - 28.0f) > 7.0f)
            {
                Vector2 fLabelPos = pivot + flatDir * (radius + 14.0f) + new Vector2(FacingDirection >= 0 ? 4.0f : -72.0f, 5.0f);
                DrawStringOutline(font, fLabelPos, "≤28°平射衝鋒", HorizontalAlignment.Left, -1.0f, 13, 4, paperHalo);
                DrawString(font, fLabelPos, "≤28°平射衝鋒", HorizontalAlignment.Left, -1.0f, 13, PrimaryInkColor);
            }
        }

        // Angle Memory (2B Pencil Dashed Ray): keeps a delicate fading graphite guideline
        // showing the exact previous launch angle, brightening gently when barrel realigns (±1°)
        if (HasLastShot)
        {
            Vector2 lastDir = BallisticMath.ComputeFireDirection(LastShotAngleDeg, LastShotFacing);
            bool sameFacing = LastShotFacing == FacingDirection;
            bool alignedToLast = sameFacing && Mathf.Abs(ElevationDeg - LastShotAngleDeg) <= 1.1f;

            float rayStart = BarrelLength + 8.0f;
            float rayEnd = radius + 126.0f;
            const float dashLen = 8.5f;
            const float gapLen = 7.0f;

            for (float d = rayStart; d < rayEnd; d += dashLen + gapLen)
            {
                float dEnd = Mathf.Min(d + dashLen, rayEnd);
                float t = Mathf.Clamp((d - rayStart) / (rayEnd - rayStart), 0.0f, 1.0f);
                float baseAlpha = alignedToLast ? 0.62f : (sameFacing ? 0.42f : 0.18f);
                float segAlpha = Mathf.Lerp(baseAlpha, baseAlpha * 0.18f, t);
                Color rayColor = alignedToLast
                    ? new Color(PrimaryInkColor.R, PrimaryInkColor.G, PrimaryInkColor.B, segAlpha)
                    : new Color(PencilGrayColor.R, PencilGrayColor.G, PencilGrayColor.B, segAlpha);
                DrawLine(pivot + lastDir * d, pivot + lastDir * dEnd, rayColor, alignedToLast ? 2.0f : 1.5f, true);
            }

            if (sameFacing)
            {
                // Crisp 2B pencil notch on the protractor rim
                Vector2 notchInner = pivot + lastDir * (radius - 12.0f);
                Vector2 notchOuter = pivot + lastDir * (radius + 14.0f);
                Color notchCol = alignedToLast ? PrimaryInkColor : PencilGrayColor;
                DrawLine(notchInner, notchOuter, notchCol, 2.8f, true);
                DrawCircle(pivot + lastDir * (radius + 15.5f), 3.6f, notchCol);

                // Subtle inline angle tag near ray tip when barrel moved away from previous angle
                if (font != null && Mathf.Abs(ElevationDeg - LastShotAngleDeg) >= 7.0f)
                {
                    Vector2 tipLabelPos = pivot + lastDir * (radius + 78.0f) + new Vector2(FacingDirection >= 0 ? 6.0f : -62.0f, 4.0f);
                    string tipTxt = $"{Mathf.RoundToInt(LastShotAngleDeg)}°";
                    DrawStringOutline(font, tipLabelPos, tipTxt, HorizontalAlignment.Left, -1.0f, 12, 3, paperHalo);
                    DrawString(font, tipLabelPos, tipTxt, HorizontalAlignment.Left, -1.0f, 12, new Color(PencilGrayColor.R, PencilGrayColor.G, PencilGrayColor.B, 0.78f));
                }
            }
        }

        // Floating last-shot calibration readout perched cleanly right beside the protractor (in grid units!)
        if (font != null && HasLastShot)
        {
            float lastGrids = LastShotPowerRatio * 10.0f;
            string lastFloatTxt = $"上次 {Mathf.RoundToInt(LastShotAngleDeg)}° · {lastGrids:0.0}格";
            Vector2 floatPos = pivot + new Vector2(FacingDirection >= 0 ? 18.0f : -168.0f, -(radius + 26.0f));
            DrawStringOutline(font, floatPos, lastFloatTxt, HorizontalAlignment.Left, -1.0f, 16, 5, paperHalo);
            DrawString(font, floatPos, lastFloatTxt, HorizontalAlignment.Left, -1.0f, 16, PencilGrayColor);
            DrawLine(
                floatPos + new Vector2(0.0f, 5.0f),
                floatPos + new Vector2(132.0f, 5.0f),
                new Color(PencilGrayColor.R, PencilGrayColor.G, PencilGrayColor.B, 0.55f),
                1.4f,
                true);
        }

        // Current angle pointer + large legible degree readout
        Vector2 curDir = GetFireDirection();
        bool isHighArc = ElevationDeg >= highArcDeg;
        Color activeAngleColor = isHighArc ? CorrectionRedColor : PrimaryInkColor;
        DrawLine(pivot + curDir * (BarrelLength + 2.0f), pivot + curDir * (radius + 9.0f), activeAngleColor, 2.4f, true);

        if (font != null)
        {
            Vector2 labelPos = pivot + curDir * (radius + 20.0f) + new Vector2(FacingDirection >= 0 ? 4.0f : -46.0f, 7.0f);
            string degTxt = $"{Mathf.RoundToInt(ElevationDeg)}°";
            DrawStringOutline(font, labelPos, degTxt, HorizontalAlignment.Left, -1.0f, 20, 5, paperHalo);
            DrawString(font, labelPos, degTxt, HorizontalAlignment.Left, -1.0f, 20, activeAngleColor);
        }
    }

    private void DrawDiegeticChargeBar()
    {
        if (!IsCharging && !HasLastShot)
        {
            return;
        }

        // High-contrast 10-grid segmented gauge (M4): opaque warm-paper backing so terrain never swallows it!
        const int segments = 10;
        const float barWidth = 170.0f;
        const float barHeight = 16.0f;
        var origin = new Vector2(-barWidth * 0.5f, 26.0f);
        Color paperBacking = new Color(0.985f, 0.968f, 0.928f, 0.96f);
        Color paperHalo = Config?.PaperBackgroundColor ?? Colors.White;

        // Crisp paper plaque + charcoal border
        var plaque = new Rect2(origin.X - 4.0f, origin.Y - 4.0f, barWidth + 8.0f, barHeight + 8.0f);
        DrawRect(plaque, paperBacking, true);
        DrawRect(plaque, new Color(CharcoalInkColor.R, CharcoalInkColor.G, CharcoalInkColor.B, 0.55f), false, 1.3f);

        // Inner empty track
        DrawRect(new Rect2(origin, new Vector2(barWidth, barHeight)), new Color(CharcoalInkColor.R, CharcoalInkColor.G, CharcoalInkColor.B, 0.08f), true);

        // Continuous precision fill (underlying 1~100% precision)
        if (IsCharging)
        {
            bool atPeak = _chargeDirection == 0;
            Color fillCol = atPeak ? CorrectionRedColor : PrimaryInkColor;
            DrawRect(new Rect2(origin, new Vector2(barWidth * ChargeRatio, barHeight)), fillCol, true);
        }

        // 10 crisp grid ticks (every 10%, extra bold at 5.0 midpoint)
        float cellW = barWidth / segments;
        for (int i = 1; i < segments; i++)
        {
            float tx = origin.X + i * cellW;
            bool isMid = i == 5;
            Color tickCol = isMid ? CharcoalInkColor : new Color(CharcoalInkColor.R, CharcoalInkColor.G, CharcoalInkColor.B, 0.65f);
            DrawLine(new Vector2(tx, origin.Y), new Vector2(tx, origin.Y + barHeight), tickCol, isMid ? 2.2f : 1.3f, true);
        }

        // Outer charcoal gauge border
        DrawRect(new Rect2(origin, new Vector2(barWidth, barHeight)), CharcoalInkColor, false, 2.2f);

        Font? font = FontPalette.MainFont;

        // Prominent Red/Charcoal Notch for previous shot power right on the 10-grid bar!
        if (HasLastShot)
        {
            float notchX = origin.X + barWidth * LastShotPowerRatio;
            DrawLine(new Vector2(notchX, origin.Y - 7.0f), new Vector2(notchX, origin.Y + barHeight + 6.0f), CorrectionRedColor, 3.0f, true);
            Vector2[] tri =
            {
                new(notchX, origin.Y - 5.0f),
                new(notchX - 5.5f, origin.Y - 12.5f),
                new(notchX + 5.5f, origin.Y - 12.5f)
            };
            DrawColoredPolygon(tri, CorrectionRedColor);
        }

        if (font != null)
        {
            // Subtle 1 / 5 / 10 ruler labels under the ticks
            if (IsCharging)
            {
                float curGrids = ChargeRatio * 10.0f;
                string liveText = HasLastShot
                    ? $"{curGrids:0.0} 格（上次 {LastShotPowerRatio * 10.0f:0.0} 格）"
                    : $"{curGrids:0.0} / 10 格";
                Vector2 txtPos = new Vector2(origin.X - 42.0f, origin.Y + barHeight + 21.0f);
                Color txtCol = _chargeDirection == 0 ? CorrectionRedColor : PrimaryInkColor;
                DrawStringOutline(font, txtPos, liveText, HorizontalAlignment.Center, barWidth + 84.0f, 15, 5, paperHalo);
                DrawString(font, txtPos, liveText, HorizontalAlignment.Center, barWidth + 84.0f, 15, txtCol);
            }
            else if (HasLastShot)
            {
                string memoText = $"上次力道 {LastShotPowerRatio * 10.0f:0.0} / 10 格";
                Vector2 txtPos = new Vector2(origin.X - 30.0f, origin.Y + barHeight + 19.0f);
                DrawStringOutline(font, txtPos, memoText, HorizontalAlignment.Center, barWidth + 60.0f, 13, 4, paperHalo);
                DrawString(font, txtPos, memoText, HorizontalAlignment.Center, barWidth + 60.0f, 13, CorrectionRedColor);
            }
        }
    }
}
