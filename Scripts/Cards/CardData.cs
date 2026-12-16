using Godot;

namespace DraftWarfare.Cards;

public enum CardKind
{
    Ammo = 0,
    Command = 1
}

public enum CardSpecialEffect
{
    None = 0,
    Protractor = 1,
    HighArcDouble = 2,
    WindNeedle = 3,
    SplitAtApex = 4,
    VerticalDrill = 5,
    WashiTapeRepair = 6,
    RedrawHand = 7,
    DoubleFire = 8
}

[GlobalClass]
public partial class CardData : Resource
{
    [Export] public string CardId { get; set; } = string.Empty;
    [Export] public string DisplayName { get; set; } = string.Empty;
    [Export] public string ShortTag { get; set; } = string.Empty;
    [Export] public string Description { get; set; } = string.Empty;
    [Export] public CardKind Kind { get; set; } = CardKind.Ammo;
    [Export] public int ApCost { get; set; } = 1;
    [Export] public int BaseDamage { get; set; } = 20;
    [Export] public float BlastRadius { get; set; } = 35.0f;
    [Export] public float WindScale { get; set; } = 1.0f;
    [Export] public float GravityScale { get; set; } = 1.0f;
    [Export] public int MaxUsesPerTurn { get; set; } = 0; // 0 = unlimited
    [Export] public CardSpecialEffect SpecialEffect { get; set; } = CardSpecialEffect.None;
    [Export] public bool IsDefaultWeapon { get; set; } = false;
    [Export] public Color AccentColor { get; set; } = Color.FromHtml("#1D5B9E");
}
