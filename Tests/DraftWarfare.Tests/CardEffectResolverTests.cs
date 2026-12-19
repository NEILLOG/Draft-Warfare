using DraftWarfare.Cards;
using Xunit;

namespace DraftWarfare.Tests;

public sealed class CardEffectResolverTests
{
    private sealed class FakeCard : ICardDefinition
    {
        public string CardId { get; init; } = "card";
        public string DisplayName { get; init; } = "Card";
        public CardKind Kind { get; init; } = CardKind.Ammo;
        public int ApCost { get; init; } = 1;
        public int BaseDamage { get; init; } = 20;
        public float BlastRadius { get; init; } = 35.0f;
        public float WindScale { get; init; } = 1.0f;
        public float GravityScale { get; init; } = 1.0f;
        public int MaxUsesPerTurn { get; init; } = 0;
        public CardSpecialEffect SpecialEffect { get; init; } = CardSpecialEffect.None;
        public bool IsUpgraded { get; init; } = false;
        public int ShopPrice { get; init; } = 50;
    }

    [Fact]
    public void PlanA_AmmoLoadAndSwitchIsLosslessUntilFire()
    {
        var pile = new DeckPile<FakeCard>((min, _) => min);
        var main = new FakeCard { CardId = "main", DisplayName = "主砲", ApCost = 1 };
        var bomb = new FakeCard { CardId = "bomb", DisplayName = "立可白", ApCost = 2 };
        var highArc = new FakeCard { CardId = "high", DisplayName = "高拋彈", ApCost = 2 };
        pile.InitializeRunDeck(main, new[] { bomb, highArc });
        pile.DrawCards(2);

        var resolver = new CardEffectResolverCore<FakeCard>();
        resolver.BindDeckPile(pile);

        int ap = 3;
        // Load hand slot 1 (index 0): AP must NOT be deducted yet
        Assert.True(resolver.TrySelectOrUseSlot(1, ref ap, out _, out CardSpecialEffect eff, out _));
        Assert.Equal(CardSpecialEffect.None, eff);
        Assert.Equal(3, ap);
        Assert.Equal(0, resolver.LoadedHandIndex);

        // Switch to hand slot 2 (index 1): still 3 AP
        Assert.True(resolver.TrySelectOrUseSlot(2, ref ap, out _, out _, out _));
        Assert.Equal(3, ap);
        Assert.Equal(1, resolver.LoadedHandIndex);

        // Cancel back to Main Cannon: still 3 AP
        Assert.True(resolver.ResetToDefaultWeapon());
        Assert.Equal(3, ap);
        Assert.Equal(-1, resolver.LoadedHandIndex);

        // Re-select slot 1 and fire -> deducts 2 AP and discards hand card!
        Assert.True(resolver.TrySelectOrUseSlot(1, ref ap, out _, out _, out _));
        Assert.True(resolver.TryConsumeLoadedAmmoOnFire(ref ap, out CardEffectResolverCore<FakeCard>.ConsumedShotContext ctx));
        Assert.Equal(1, ap);
        Assert.Same(pile.DiscardPile[0], ctx.FiredCard);
        Assert.Equal(-1, resolver.LoadedHandIndex);
    }

    [Fact]
    public void CommandCards_ApplyImmediateEffectsAndEnforcePerTurnLimit()
    {
        var pile = new DeckPile<FakeCard>((min, _) => min);
        var main = new FakeCard { CardId = "main", ApCost = 1 };
        var protractor = new FakeCard { CardId = "protractor", Kind = CardKind.Command, ApCost = 0, MaxUsesPerTurn = 1, SpecialEffect = CardSpecialEffect.Protractor };
        var overcharge = new FakeCard { CardId = "overcharge", Kind = CardKind.Command, ApCost = 0, MaxUsesPerTurn = 1, SpecialEffect = CardSpecialEffect.OverchargeAp, IsUpgraded = true };
        var smoke = new FakeCard { CardId = "smoke", Kind = CardKind.Command, ApCost = 1, MaxUsesPerTurn = 1, SpecialEffect = CardSpecialEffect.SmokeScreen };
        pile.InitializeRunDeck(main, new[] { protractor, overcharge, smoke });
        pile.DrawCards(3);

        var resolver = new CardEffectResolverCore<FakeCard>();
        resolver.BindDeckPile(pile);

        int ap = 2;
        // Find each card's current slot in hand and execute
        while (pile.Hand.Count > 0)
        {
            Assert.True(resolver.TrySelectOrUseSlot(1, ref ap, out _, out _, out _));
        }

        Assert.True(resolver.ProtractorActiveThisTurn);
        // Started at 2 AP, +3 AP from upgraded Overcharge, -1 AP from Smoke = 4 AP
        Assert.Equal(4, ap);

        // MaxUsesPerTurn blocks a second Protractor in the same turn
        Assert.False(resolver.IsCardAvailable(protractor, ap, out _));
    }

    [Fact]
    public void EvaluateImpactDamagePure_StacksHighArcDoubleAndQedCrit()
    {
        // High-Arc card (25 dmg) at 60 deg + Protractor + PassedApex -> 25 * 2.0 * 1.5 = 75!
        var stacked = CardEffectResolverCore<FakeCard>.EvaluateImpactDamagePure(
            baseDamage: 25,
            blastFalloff: 1.0f,
            isPlayerShotHittingEnemy: true,
            isHighArcCard: true,
            launchElevationDeg: 60.0f,
            flightTimeSec: 1.2f,
            protractorEligible: true,
            passedApex: true);

        Assert.True(stacked.IsHighArcDouble);
        Assert.True(stacked.IsPerfectSolutionCrit);
        Assert.Equal(75, stacked.FinalDamage);

        // Before apex: Q.E.D. must NOT trigger even if Protractor is active
        var ascending = CardEffectResolverCore<FakeCard>.EvaluateImpactDamagePure(
            baseDamage: 25,
            blastFalloff: 1.0f,
            isPlayerShotHittingEnemy: true,
            isHighArcCard: false,
            launchElevationDeg: 40.0f,
            flightTimeSec: 0.5f,
            protractorEligible: true,
            passedApex: false);

        Assert.False(ascending.IsPerfectSolutionCrit);
        Assert.Equal(25, ascending.FinalDamage);

        // Grading Red Pen relic override (1.75x) + Long Set Square override (48 deg)
        var relicBoosted = CardEffectResolverCore<FakeCard>.EvaluateImpactDamagePure(
            baseDamage: 20,
            blastFalloff: 1.0f,
            isPlayerShotHittingEnemy: true,
            isHighArcCard: true,
            launchElevationDeg: 49.0f,
            flightTimeSec: 0.9f,
            protractorEligible: true,
            passedApex: true,
            highArcThresholdDeg: 48.0f,
            perfectSolutionCritMultiplier: 1.75f);

        Assert.True(relicBoosted.IsHighArcDouble);
        Assert.True(relicBoosted.IsPerfectSolutionCrit);
        Assert.Equal(70, relicBoosted.FinalDamage);
    }
}
