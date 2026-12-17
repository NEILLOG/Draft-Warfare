using Godot;

namespace DraftWarfare.Core;

[GlobalClass]
public partial class GameConfig : Resource
{
    [ExportGroup("Physics & Ballistics")]
    [Export] public float Gravity { get; set; } = 680.0f;
    [Export] public float WindMin { get; set; } = -5.0f;
    [Export] public float WindMax { get; set; } = 5.0f;
    [Export] public float WindStep { get; set; } = 0.5f;
    [Export] public float WindAccelFactor { get; set; } = 46.0f;

    [ExportGroup("Launch & Charging (Plan A)")]
    [Export] public float MinLaunchSpeed { get; set; } = 200.0f;
    [Export] public float MaxLaunchSpeed { get; set; } = 1200.0f;
    [Export] public float IdlePreviewChargeRatio { get; set; } = 0.5f;
    [Export] public float ChargeDuration { get; set; } = 2.0f;
    [Export] public float ChargePeakHold { get; set; } = 0.35f;

    [ExportGroup("Trajectory Preview")]
    [Export] public int GhostStepsDefault { get; set; } = 12;
    [Export] public int GhostStepsProtractor { get; set; } = 38;
    [Export] public float GhostStepDelta { get; set; } = 0.05f;

    [ExportGroup("Tank Movement & Aiming")]
    [Export] public int PlayerMaxHp { get; set; } = 115;
    [Export] public float PlayerMoveSpeed { get; set; } = 165.0f;
    [Export] public float PlayerTurnMoveLimitPx { get; set; } = 300.0f;
    [Export] public float GridCellSizePx { get; set; } = 50.0f;
    [Export] public float PlayerElevationMinDeg { get; set; } = -12.0f;
    [Export] public float PlayerElevationMaxDeg { get; set; } = 52.0f;
    [Export] public float AimKeyboardSpeedDegPerSec { get; set; } = 50.0f;

    [ExportGroup("Combat & Fall Damage")]
    [Export] public int MainCannonDamage { get; set; } = 20;
    [Export] public float MainCannonBlastRadius { get; set; } = 35.0f;
    [Export] public float HighArcThresholdDeg { get; set; } = 55.0f;
    [Export] public float HighArcAirTimeThresholdSec { get; set; } = 1.6f;
    [Export] public float PerfectSolutionCritMultiplier { get; set; } = 1.5f;
    [Export] public float FallDamageThresholdPx { get; set; } = 60.0f;
    [Export] public float FallDamagePerPx { get; set; } = 0.25f;
    [Export] public float KillFloorY { get; set; } = 1140.0f;

    [ExportGroup("Battlefield Dimensions")]
    [Export] public int TerrainWidth { get; set; } = 1920;
    [Export] public int TerrainHeight { get; set; } = 1080;

    [ExportGroup("Draft Sketch Color Palette")]
    [Export] public Color PaperBackgroundColor { get; set; } = Color.FromHtml("#F7F3E8");
    [Export] public Color InkBlackColor { get; set; } = Color.FromHtml("#1A1715");
    [Export] public Color PenBlueColor { get; set; } = Color.FromHtml("#1D5B9E");
    [Export] public Color CorrectionRedColor { get; set; } = Color.FromHtml("#C83228");
    [Export] public Color PencilGrayColor { get; set; } = Color.FromHtml("#7A7874");

    public float EvaluateLaunchSpeed(float chargeRatio)
    {
        float clamped = Mathf.Clamp(chargeRatio, 0.0f, 1.0f);
        return Mathf.Lerp(MinLaunchSpeed, MaxLaunchSpeed, clamped);
    }

    public int CalculateFallDamage(float fallDistancePx)
    {
        if (fallDistancePx <= FallDamageThresholdPx)
        {
            return 0;
        }

        return Mathf.RoundToInt((fallDistancePx - FallDamageThresholdPx) * FallDamagePerPx);
    }

    public static GameConfig CreateDefault() => new();
}
