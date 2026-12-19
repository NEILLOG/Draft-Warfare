using System;
using System.Collections.Generic;

namespace DraftWarfare.Cards;

/// <summary>
/// Pure C# roguelike deck/hand/discard/shuffle engine with zero Godot native dependencies,
/// shared by DeckManager in Godot and verified directly by xUnit unit tests.
/// </summary>
public sealed class DeckPile<TCard> where TCard : class
{
    public const int DefaultMinDeckSize = 3;

    private readonly List<TCard> _masterDeck = new();
    private readonly List<TCard> _drawPile = new();
    private readonly List<TCard> _hand = new();
    private readonly List<TCard> _discardPile = new();
    private readonly Func<int, int, int> _randomRangeInclusive;

    public DeckPile(Func<int, int, int>? randomRangeInclusive = null)
    {
        _randomRangeInclusive = randomRangeInclusive ?? ((min, max) => Random.Shared.Next(min, max + 1));
    }

    public TCard? PermanentWeapon { get; private set; }
    public IReadOnlyList<TCard> MasterDeck => _masterDeck;
    public IReadOnlyList<TCard> DrawPile => _drawPile;
    public IReadOnlyList<TCard> Hand => _hand;
    public IReadOnlyList<TCard> DiscardPile => _discardPile;

    public void InitializeRunDeck(TCard permanentWeapon, IEnumerable<TCard> starterCards)
    {
        PermanentWeapon = permanentWeapon;
        _masterDeck.Clear();
        _masterDeck.AddRange(starterCards);
        StartBattleShuffle();
    }

    public void AddCardToMasterDeck(TCard card)
    {
        _masterDeck.Add(card);
    }

    public bool UpgradeMasterCardAt(int masterIndex, Func<TCard, bool> isAlreadyUpgraded, Func<TCard, TCard> createUpgraded)
    {
        if (masterIndex < 0 || masterIndex >= _masterDeck.Count)
        {
            return false;
        }

        TCard original = _masterDeck[masterIndex];
        if (isAlreadyUpgraded(original))
        {
            return false;
        }

        _masterDeck[masterIndex] = createUpgraded(original);
        return true;
    }

    public bool RemoveMasterCardAt(int masterIndex, int minDeckSize = DefaultMinDeckSize)
    {
        if (masterIndex < 0 || masterIndex >= _masterDeck.Count || _masterDeck.Count <= minDeckSize)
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
            TCard card = _drawPile[lastIdx];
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

        TCard card = _hand[handIndex];
        _hand.RemoveAt(handIndex);
        _discardPile.Add(card);
        return true;
    }

    public int DiscardEntireHandAndRedraw(int drawCount)
    {
        DiscardHand();
        return DrawCards(drawCount);
    }

    private void ShuffleList(List<TCard> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = _randomRangeInclusive(0, i);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
