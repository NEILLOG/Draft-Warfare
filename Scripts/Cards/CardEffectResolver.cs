using System.Collections.Generic;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.Cards;

/// <summary>
/// Manages Plan A load/cancel card state, per-turn usage caps, Protractor buff,
/// and impact damage multipliers ([完美解] Q.E.D. 1.5x & High-Arc 2x).
/// </summary>
public sealed class CardEffectResolver
{
    public readonly struct ShotDamageEvaluation
    {
        public ShotDamageEvaluation(
            int finalDamage,
            bool isHighArcDouble,
            bool isPerfectSolutionCrit,
            string calloutTag)
        {
            FinalDamage = finalDamage;
            IsHighArcDouble = isHighArcDouble;
            IsPerfectSolutionCrit = isPerfectSolutionCrit;
            CalloutTag = calloutTag;
        }

        public int FinalDamage { get; }
        public bool IsHighArcDouble { get; }
        public bool IsPerfectSolutionCrit { get; }
        public string CalloutTag { get; }
    }

    private readonly Dictionary<string, int> _usesThisTurn = new();
    private readonly List<CardData> _deck = new();

    public IReadOnlyList<CardData> Deck => _deck;
    public CardData? DefaultWeapon { get; private set; }
    public CardData? LoadedAmmoCard { get; private set; }
    public bool ProtractorActiveThisTurn { get; private set; }

    public void InitializeDeck(IEnumerable<CardData> cards)
    {
        _deck.Clear();
        DefaultWeapon = null;

        foreach (CardData card in cards)
        {
            _deck.Add(card);
            if (card.IsDefaultWeapon && DefaultWeapon == null)
            {
                DefaultWeapon = card;
            }
        }

        DefaultWeapon ??= _deck.Count > 0 ? _deck[0] : null;
        ResetForNewTurn();
    }

    public void ResetForNewTurn()
    {
        _usesThisTurn.Clear();
        ProtractorActiveThisTurn = false;
        LoadedAmmoCard = DefaultWeapon;
    }

    public int GetUsesThisTurn(CardData card)
    {
        return _usesThisTurn.TryGetValue(card.CardId, out int count) ? count : 0;
    }

    public bool IsCardAvailable(CardData card, int currentAp, out string blockReason)
    {
        if (card.MaxUsesPerTurn > 0 && GetUsesThisTurn(card) >= card.MaxUsesPerTurn)
        {
            blockReason = "本回合已使用";
            return false;
        }

        if (currentAp < card.ApCost)
        {
            blockReason = $"AP 不足（需 {card.ApCost} AP）";
            return false;
        }

        blockReason = string.Empty;
        return true;
    }

    /// <summary>
    /// Plan A interaction:
    /// - Command cards (e.g. Protractor) execute immediately.
    /// - Ammo cards enter LoadAim without deducting AP yet; switching is lossless.
    /// </summary>
    public bool TrySelectOrUseCard(
        CardData card,
        ref int currentAp,
        out string feedback,
        out bool executedCommand)
    {
        executedCommand = false;

        if (!IsCardAvailable(card, currentAp, out string reason))
        {
            feedback = reason;
            return false;
        }

        if (card.Kind == CardKind.Command)
        {
            currentAp = Mathf.Max(0, currentAp - card.ApCost);
            IncrementUsage(card);
            executedCommand = true;

            if (card.SpecialEffect == CardSpecialEffect.Protractor)
            {
                ProtractorActiveThisTurn = true;
                feedback = "已展開《半圓量角器》：38 步預測 + ▲ Vertex（下墜命中 1.5x）";
            }
            else
            {
                feedback = $"已使用《{card.DisplayName}》";
            }

            return true;
        }

        // Ammo card: load without spending AP yet
        LoadedAmmoCard = card;
        feedback = $"已裝填《{card.DisplayName}》（擊發時消耗 {card.ApCost} AP）";
        return true;
    }

    public bool ResetToDefaultWeapon()
    {
        if (DefaultWeapon == null || LoadedAmmoCard == DefaultWeapon)
        {
            return false;
        }

        LoadedAmmoCard = DefaultWeapon;
        return true;
    }

    public bool CanFireLoadedAmmo(int currentAp, out string reason)
    {
        if (LoadedAmmoCard == null)
        {
            reason = "未裝填彈藥";
            return false;
        }

        return IsCardAvailable(LoadedAmmoCard, currentAp, out reason);
    }

    public bool TryConsumeLoadedAmmoOnFire(ref int currentAp, out CardData? firedCard)
    {
        firedCard = null;
        if (LoadedAmmoCard == null || !IsCardAvailable(LoadedAmmoCard, currentAp, out _))
        {
            return false;
        }

        firedCard = LoadedAmmoCard;
        currentAp = Mathf.Max(0, currentAp - firedCard.ApCost);
        IncrementUsage(firedCard);

        // If remaining AP cannot afford the currently loaded special ammo, fall back cleanly to Main Cannon
        if (DefaultWeapon != null && currentAp < LoadedAmmoCard.ApCost)
        {
            LoadedAmmoCard = DefaultWeapon;
        }

        return true;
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
        GameConfig config)
    {
        float rawDamage = baseDamage * blastFalloff;

        bool highArcTriggered = isHighArcCard &&
            (launchElevationDeg >= config.HighArcThresholdDeg || flightTimeSec >= config.HighArcAirTimeThresholdSec);
        if (highArcTriggered)
        {
            rawDamage *= 2.0f;
        }

        bool perfectSolutionTriggered = isPlayerShotHittingEnemy && protractorEligible && passedApex;
        if (perfectSolutionTriggered)
        {
            rawDamage *= config.PerfectSolutionCritMultiplier;
        }

        int finalDamage = Mathf.Max(1, Mathf.RoundToInt(rawDamage));

        string callout = (perfectSolutionTriggered, highArcTriggered) switch
        {
            (true, true) => $"100分! Q.E.D. 高拋 -{finalDamage}",
            (true, false) => $"100分! Q.E.D. -{finalDamage}",
            (false, true) => $"漂亮! 高拋 -{finalDamage}",
            _ => string.Empty
        };

        return new ShotDamageEvaluation(finalDamage, highArcTriggered, perfectSolutionTriggered, callout);
    }

    private void IncrementUsage(CardData card)
    {
        _usesThisTurn[card.CardId] = GetUsesThisTurn(card) + 1;
    }
}
