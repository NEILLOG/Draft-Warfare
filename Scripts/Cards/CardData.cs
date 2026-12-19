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
    DoubleFire = 8,
    ClusterSplitFive = 9,
    PaperShield = 10,
    OverchargeAp = 11,
    SquadRelay = 12,
    SmokeScreen = 13
}

[GlobalClass]
public partial class CardData : Resource, ICardDefinition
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
    [Export] public bool IsUpgraded { get; set; } = false;
    [Export] public int ShopPrice { get; set; } = 50;
    [Export] public Color AccentColor { get; set; } = Color.FromHtml("#1D5B9E");

    /// <summary>
    /// Creates a red-pen upgraded (+) copy of this card for the Shop / Rest Station (B2).
    /// </summary>
    public CardData CreateUpgradedCopy()
    {
        var copy = (CardData)Duplicate();
        if (copy.IsUpgraded)
        {
            return copy;
        }

        copy.IsUpgraded = true;
        copy.DisplayName = copy.DisplayName.EndsWith("+") ? copy.DisplayName : $"{copy.DisplayName}+";
        copy.ShortTag = $"{copy.ShortTag}+";

        if (copy.Kind == CardKind.Ammo)
        {
            copy.BaseDamage = Mathf.Max(copy.BaseDamage + 4, Mathf.RoundToInt(copy.BaseDamage * 1.35f));
            copy.BlastRadius = Mathf.RoundToInt(copy.BlastRadius * 1.15f);
            copy.Description = $"[強化] 傷{copy.BaseDamage}｜{copy.Description}";
        }
        else
        {
            if (copy.ApCost > 0)
            {
                copy.ApCost = Mathf.Max(0, copy.ApCost - 1);
                copy.Description = $"[降費] {copy.Description}";
            }
            else
            {
                copy.Description = $"[強化] {copy.Description}";
            }
        }

        return copy;
    }
}
