using Godot;

namespace DraftWarfare.Cards;

[GlobalClass]
public partial class RelicData : Resource
{
    [Export] public string RelicId { get; set; } = string.Empty;
    [Export] public string DisplayName { get; set; } = string.Empty;
    [Export] public string IconGlyph { get; set; } = "★";
    [Export] public string Description { get; set; } = string.Empty;
    [Export] public Color AccentColor { get; set; } = Color.FromHtml("#1D5B9E");

    [ExportGroup("Gameplay Modifiers")]
    [Export] public float HighArcThresholdOffsetDeg { get; set; } = 0.0f;
    [Export] public float BlastRadiusBonusRatio { get; set; } = 0.0f;
    [Export] public float PerfectSolutionCritBonus { get; set; } = 0.0f;
    [Export] public int FirstTurnBonusAp { get; set; } = 0;
    [Export] public float BonusTurnMovePx { get; set; } = 0.0f;
    [Export] public float BonusStepUpPx { get; set; } = 0.0f;
}
