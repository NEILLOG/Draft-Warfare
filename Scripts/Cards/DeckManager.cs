using System.Collections.Generic;
using Godot;

namespace DraftWarfare.Cards;

/// <summary>
/// Roguelike draw/hand/discard pile manager (A1-01).
/// Keeps the permanent Main Cannon outside the cycling deck so the player always has a baseline weapon.
/// </summary>
public sealed class DeckManager
{
    public const int DefaultHandDrawCount = 4;

    private readonly List<CardData> _masterDeck = new();
    private readonly List<CardData> _drawPile = new();
    private readonly List<CardData> _hand = new();
    private readonly List<CardData> _discardPile = new();

    public CardData? PermanentWeapon { get; private set; }
    public IReadOnlyList<CardData> MasterDeck => _masterDeck;
    public IReadOnlyList<CardData> DrawPile => _drawPile;
    public IReadOnlyList<CardData> Hand => _hand;
    public IReadOnlyList<CardData> DiscardPile => _discardPile;

    public void InitializeRunDeck(CardData permanentWeapon, IEnumerable<CardData> starterCards)
    {
        PermanentWeapon = permanentWeapon;
        _masterDeck.Clear();
        _masterDeck.AddRange(starterCards);
        StartBattleShuffle();
    }

    public void AddCardToMasterDeck(CardData card)
    {
        _masterDeck.Add(card);
    }

    public bool UpgradeMasterCardAt(int masterIndex)
    {
        if (masterIndex < 0 || masterIndex >= _masterDeck.Count)
        {
            return false;
        }

        CardData original = _masterDeck[masterIndex];
        if (original.IsUpgraded)
        {
            return false;
        }

        _masterDeck[masterIndex] = original.CreateUpgradedCopy();
        return true;
    }

    public bool RemoveMasterCardAt(int masterIndex)
    {
        if (masterIndex < 0 || masterIndex >= _masterDeck.Count || _masterDeck.Count <= 3)
        {
            return false;
        }

        _masterDeck.RemoveAt(masterIndex);
        return true;
    }

    public void StartBattleShuffle()
    {
        _drawPile.Clear();
        _hand.Clear();
        _discardPile.Clear();
        _drawPile.AddRange(_masterDeck);
        ShuffleList(_drawPile);
    }

    public void DiscardHand()
    {
        if (_hand.Count == 0)
        {
            return;
        }

        _discardPile.AddRange(_hand);
        _hand.Clear();
    }

    public int DrawCards(int count)
    {
        int drawn = 0;
        for (int i = 0; i < count; i++)
        {
            if (_drawPile.Count == 0)
            {
                if (_discardPile.Count == 0)
                {
                    break;
                }

                _drawPile.AddRange(_discardPile);
                _discardPile.Clear();
                ShuffleList(_drawPile);
            }

            int lastIdx = _drawPile.Count - 1;
            CardData card = _drawPile[lastIdx];
            _drawPile.RemoveAt(lastIdx);
            _hand.Add(card);
            drawn++;
        }

        return drawn;
    }

    public bool DiscardHandIndex(int handIndex)
    {
        if (handIndex < 0 || handIndex >= _hand.Count)
        {
            return false;
        }

        CardData card = _hand[handIndex];
        _hand.RemoveAt(handIndex);
        _discardPile.Add(card);
        return true;
    }

    public int DiscardEntireHandAndRedraw(int drawCount)
    {
        DiscardHand();
        return DrawCards(drawCount);
    }

    private static void ShuffleList<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = GD.RandRange(0, i);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
