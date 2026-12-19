namespace DraftWarfare.Cards;

/// <summary>
/// Pure-C# card data contract implemented by CardData (Godot Resource) and lightweight test doubles,
/// allowing full Plan-A AP/slot/effect unit testing without launching the Godot native engine.
/// </summary>
public interface ICardDefinition
{
    string CardId { get; }
    string DisplayName { get; }
    CardKind Kind { get; }
    int ApCost { get; }
    int BaseDamage { get; }
    float BlastRadius { get; }
    float WindScale { get; }
    float GravityScale { get; }
    int MaxUsesPerTurn { get; }
    CardSpecialEffect SpecialEffect { get; }
    bool IsUpgraded { get; }
    int ShopPrice { get; }
}
