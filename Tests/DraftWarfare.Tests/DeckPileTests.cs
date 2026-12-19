using DraftWarfare.Cards;
using Xunit;

namespace DraftWarfare.Tests;

public sealed class DeckPileTests
{
    private sealed record StubCard(string Id, bool Upgraded = false);

    [Fact]
    public void InitializeRunDeck_KeepsPermanentWeaponSeparateFromMasterDeck()
    {
        var pile = new DeckPile<StubCard>((min, _) => min);
        var main = new StubCard("main_cannon");
        pile.InitializeRunDeck(main, new[] { new StubCard("a"), new StubCard("b"), new StubCard("c"), new StubCard("d") });

        Assert.Same(main, pile.PermanentWeapon);
        Assert.Equal(4, pile.MasterDeck.Count);
        Assert.Equal(4, pile.DrawPile.Count);
        Assert.Empty(pile.Hand);
        Assert.Empty(pile.DiscardPile);
    }

    [Fact]
    public void DrawCards_ReshufflesDiscardPileWhenDrawPileRunsEmpty()
    {
        var pile = new DeckPile<StubCard>((min, _) => min);
        pile.InitializeRunDeck(new StubCard("main"), new[]
        {
            new StubCard("c1"),
            new StubCard("c2"),
            new StubCard("c3"),
            new StubCard("c4")
        });

        Assert.Equal(3, pile.DrawCards(3));
        Assert.Equal(1, pile.DrawPile.Count);
        Assert.Equal(3, pile.Hand.Count);

        pile.DiscardHand();
        Assert.Empty(pile.Hand);
        Assert.Equal(3, pile.DiscardPile.Count);

        // Drawing 4 pulls remaining 1 + reshuffles 3 from discard
        Assert.Equal(4, pile.DrawCards(4));
        Assert.Equal(4, pile.Hand.Count);
        Assert.Empty(pile.DrawPile);
        Assert.Empty(pile.DiscardPile);
    }

    [Fact]
    public void UpgradeMasterCardAt_UpgradesOnceAndBlocksDoubleUpgrade()
    {
        var pile = new DeckPile<StubCard>((min, _) => min);
        pile.InitializeRunDeck(new StubCard("main"), new[] { new StubCard("c1"), new StubCard("c2"), new StubCard("c3") });

        bool first = pile.UpgradeMasterCardAt(1, c => c.Upgraded, c => c with { Upgraded = true });
        bool second = pile.UpgradeMasterCardAt(1, c => c.Upgraded, c => c with { Upgraded = true });

        Assert.True(first);
        Assert.False(second);
        Assert.True(pile.MasterDeck[1].Upgraded);
    }

    [Fact]
    public void RemoveMasterCardAt_EnforcesMinimumThreeCardDeckFloor()
    {
        var pile = new DeckPile<StubCard>((min, _) => min);
        pile.InitializeRunDeck(new StubCard("main"), new[]
        {
            new StubCard("c1"),
            new StubCard("c2"),
            new StubCard("c3"),
            new StubCard("c4")
        });

        Assert.True(pile.RemoveMasterCardAt(0));
        Assert.Equal(3, pile.MasterDeck.Count);

        // Cannot drop below 3 cards
        Assert.False(pile.RemoveMasterCardAt(0));
        Assert.Equal(3, pile.MasterDeck.Count);
    }
}
