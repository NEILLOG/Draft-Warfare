using DraftWarfare.Core;

namespace DraftWarfare.Cards;

/// <summary>
/// Godot-facing Plan A card resolver bound to DeckManager / CardData.
/// Delegates all stateful turn logic and impact math to the pure-C# CardEffectResolverCore&lt;CardData&gt;.
/// </summary>
public sealed class CardEffectResolver : CardEffectResolverCore<CardData>
{
    public void BindDeckManager(DeckManager deckManager)
    {
        BindDeckPile(deckManager.InternalPile);
    }

    public static ShotDamageEvaluation EvaluateImpactDamage(
        int baseDamage,
        float blastFalloff,
        bool isPlayerShotHittingEnemy,
        bool isHighArcCard,
        float launchElevationDeg,
        float flightTimeSec,
        bool protractorEligible,
        bool passedApex,
        GameConfig config,
        float? highArcThresholdOverrideDeg = null,
        float? critMultiplierOverride = null)
    {
        return EvaluateImpactDamagePure(
            baseDamage,
            blastFalloff,
            isPlayerShotHittingEnemy,
            isHighArcCard,
            launchElevationDeg,
            flightTimeSec,
            protractorEligible,
            passedApex,
            highArcThresholdOverrideDeg ?? config.HighArcThresholdDeg,
            config.HighArcAirTimeThresholdSec,
            critMultiplierOverride ?? config.PerfectSolutionCritMultiplier);
    }
}
