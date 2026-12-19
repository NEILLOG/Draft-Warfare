using System.Collections.Generic;
using Godot;

namespace DraftWarfare.Cards;

/// <summary>
/// Roguelike draw/hand/discard pile manager (A1-01).
/// Wraps the pure-C# DeckPile&lt;CardData&gt; core using Godot's seeded RNG.
/// </summary>
public sealed class DeckManager
{
    public const int DefaultHandDrawCount = 4;

    private readonly DeckPile<CardData> _pile = new((min, max) => GD.RandRange(min, max));

    public DeckPile<CardData> InternalPile => _pile;
    public CardData? PermanentWeapon => _pile.PermanentWeapon;
    public IReadOnlyList<CardData> MasterDeck => _pile.MasterDeck;
    public IReadOnlyList<CardData> DrawPile => _pile.DrawPile;
    public IReadOnlyList<CardData> Hand => _pile.Hand;
    public IReadOnlyList<CardData> DiscardPile => _pile.DiscardPile;

    public void InitializeRunDeck(CardData permanentWeapon, IEnumerable<CardData> starterCards)
        => _pile.InitializeRunDeck(permanentWeapon, starterCards);

    public void AddCardToMasterDeck(CardData card)
        => _pile.AddCardToMasterDeck(card);

    public bool UpgradeMasterCardAt(int masterIndex)
        => _pile.UpgradeMasterCardAt(masterIndex, c => c.IsUpgraded, c => c.CreateUpgradedCopy());

    public bool RemoveMasterCardAt(int masterIndex)
        => _pile.RemoveMasterCardAt(masterIndex);

    public void StartBattleShuffle() => _pile.StartBattleShuffle();
    public void DiscardHand() => _pile.DiscardHand();
    public int DrawCards(int count) => _pile.DrawCards(count);
    public bool DiscardHandIndex(int handIndex) => _pile.DiscardHandIndex(handIndex);
    public int DiscardEntireHandAndRedraw(int drawCount) => _pile.DiscardEntireHandAndRedraw(drawCount);
}
