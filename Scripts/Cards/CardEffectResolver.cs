using System.Collections.Generic;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.Cards;

/// <summary>
/// Manages Plan A load/cancel card state on top of DeckManager (permanent Main Cannon + cycling hand),
/// turn-scoped buffs (Protractor, WindNeedle, DoubleNotes), and impact damage multipliers.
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

    public readonly struct ConsumedShotContext
    {
        public ConsumedShotContext(
            CardData firedCard,
            bool ignoreWind,
            bool doubleFire,
            bool protractorEligible,
            float damageBonusRatio)
        {
            FiredCard = firedCard;
            IgnoreWind = ignoreWind;
            DoubleFire = doubleFire;
            ProtractorEligible = protractorEligible;
            DamageBonusRatio = damageBonusRatio;
        }

        public CardData FiredCard { get; }
        public bool IgnoreWind { get; }
        public bool DoubleFire { get; }
        public bool ProtractorEligible { get; }
        public float DamageBonusRatio { get; }
    }

    private readonly Dictionary<string, int> _usesThisTurn = new();
    private DeckManager _deck = new();

    /// <summary>
    /// -1 means the permanent Main Cannon is loaded; >= 0 indexes into Deck.Hand.
    /// </summary>
    public int LoadedHandIndex { get; private set; } = -1;
    public CardData? DefaultWeapon => _deck.PermanentWeapon;
    public CardData? LoadedAmmoCard =>
        LoadedHandIndex >= 0 && LoadedHandIndex < _deck.Hand.Count
            ? _deck.Hand[LoadedHandIndex]
            : _deck.PermanentWeapon;

    public bool ProtractorActiveThisTurn { get; private set; }
    public bool IgnoreWindNextShot { get; private set; }
    public bool DoubleFireNextShot { get; private set; }
    public float NextShotDamageBonusRatio { get; private set; }

    public void BindDeckManager(DeckManager deckManager)
    {
        _deck = deckManager;
        LoadedHandIndex = -1;
    }

    public void ResetForNewTurn()
    {
        _usesThisTurn.Clear();
        ProtractorActiveThisTurn = false;
        IgnoreWindNextShot = false;
        DoubleFireNextShot = false;
        NextShotDamageBonusRatio = 0.0f;
        LoadedHandIndex = -1;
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
    /// Slot 0 = Permanent Main Cannon; Slot 1..N = current Hand[slotIndex - 1].
    /// Command cards execute immediately and move to discard pile; Ammo cards load without spending AP (Plan A).
    /// </summary>
    public bool TrySelectOrUseSlot(
        int slotIndex,
        ref int currentAp,
        out string feedback,
        out CardSpecialEffect executedCommandEffect,
        out CardData? executedCard)
    {
        executedCommandEffect = CardSpecialEffect.None;
        executedCard = null;

        if (slotIndex == 0)
        {
            CardData? main = DefaultWeapon;
            if (main == null)
            {
                feedback = "未設定主砲";
                return false;
            }

            if (!IsCardAvailable(main, currentAp, out string mainReason))
            {
                feedback = mainReason;
                return false;
            }

            LoadedHandIndex = -1;
            feedback = $"已裝填《{main.DisplayName}》（擊發消耗 {main.ApCost} AP）";
            return true;
        }

        int handIndex = slotIndex - 1;
        if (handIndex < 0 || handIndex >= _deck.Hand.Count)
        {
            feedback = string.Empty;
            return false;
        }

        CardData card = _deck.Hand[handIndex];
        if (!IsCardAvailable(card, currentAp, out string reason))
        {
            feedback = reason;
            return false;
        }

        if (card.Kind == CardKind.Command)
        {
            currentAp = Mathf.Max(0, currentAp - card.ApCost);
            IncrementUsage(card);
            executedCard = card;
            executedCommandEffect = card.SpecialEffect;

            // Remove played command card from hand to discard pile, keeping loaded ammo index synced
            _deck.DiscardHandIndex(handIndex);
            if (LoadedHandIndex == handIndex)
            {
                LoadedHandIndex = -1;
            }
            else if (LoadedHandIndex > handIndex)
            {
                LoadedHandIndex--;
            }

            switch (card.SpecialEffect)
            {
                case CardSpecialEffect.Protractor:
                    ProtractorActiveThisTurn = true;
                    feedback = "已展開《半圓量角器》：紅線下墜命中觸發 1.5x 暴擊！";
                    break;

                case CardSpecialEffect.WindNeedle:
                    IgnoreWindNextShot = true;
                    feedback = "已啟動《定風針》：下一發完全無視風力！";
                    break;

                case CardSpecialEffect.WashiTapeRepair:
                    feedback = "已使用《紙膠帶修補》：車底補回地形並修復 +14 HP！";
                    break;

                case CardSpecialEffect.RedrawHand:
                    LoadedHandIndex = -1;
                    int redrawTarget = card.IsUpgraded ? 4 : 3;
                    int redrawn = _deck.DiscardEntireHandAndRedraw(redrawTarget);
                    feedback = $"已使用《{card.DisplayName}》：重抽 {redrawn} 張新牌！";
                    break;

                case CardSpecialEffect.DoubleFire:
                    DoubleFireNextShot = true;
                    feedback = "已啟動《雙倍筆記》：下一發彈藥自動連射 2 發！";
                    break;

                case CardSpecialEffect.PaperShield:
                    feedback = "已啟動《折紙護盾》：目前戰車獲得 +25 折紙護盾！";
                    break;

                case CardSpecialEffect.OverchargeAp:
                    int bonusAp = card.IsUpgraded ? 3 : 2;
                    currentAp += bonusAp;
                    feedback = $"已啟動《{card.DisplayName}》：立刻獲得 +{bonusAp} AP（自損 8 HP）！";
                    break;

                case CardSpecialEffect.SquadRelay:
                    int drawCnt = _deck.DrawCards(2);
                    NextShotDamageBonusRatio += card.IsUpgraded ? 0.50f : 0.35f;
                    feedback = $"已啟動《{card.DisplayName}》：抽 {drawCnt} 張牌，下發傷害 +{Mathf.RoundToInt(NextShotDamageBonusRatio * 100.0f)}%！";
                    break;

                case CardSpecialEffect.SmokeScreen:
                    int smokeRounds = card.IsUpgraded ? 3 : 2;
                    feedback = $"已施放《{card.DisplayName}》：我方小隊進入 {smokeRounds} 回合墨霧掩護，敵方命中率大幅下降！";
                    break;

                default:
                    feedback = $"已使用《{card.DisplayName}》";
                    break;
            }

            return true;
        }

        // Ammo card: lossless Plan A load without spending AP yet
        LoadedHandIndex = handIndex;
        feedback = $"已裝填《{card.DisplayName}》（擊發時消耗 {card.ApCost} AP）";
        return true;
    }

    public bool ResetToDefaultWeapon()
    {
        if (LoadedHandIndex == -1)
        {
            return false;
        }

        LoadedHandIndex = -1;
        return true;
    }

    public bool CanFireLoadedAmmo(int currentAp, out string reason)
    {
        CardData? card = LoadedAmmoCard;
        if (card == null)
        {
            reason = "未裝填彈藥";
            return false;
        }

        return IsCardAvailable(card, currentAp, out reason);
    }

    public bool TryConsumeLoadedAmmoOnFire(ref int currentAp, out ConsumedShotContext context)
    {
        CardData? card = LoadedAmmoCard;
        if (card == null || !IsCardAvailable(card, currentAp, out _))
        {
            context = default;
            return false;
        }

        currentAp = Mathf.Max(0, currentAp - card.ApCost);
        IncrementUsage(card);

        bool ignoreWind = IgnoreWindNextShot;
        bool doubleFire = DoubleFireNextShot;
        bool protractor = ProtractorActiveThisTurn;
        float dmgBonus = NextShotDamageBonusRatio;

        IgnoreWindNextShot = false;
        DoubleFireNextShot = false;
        NextShotDamageBonusRatio = 0.0f;

        // If fired from hand (not permanent Main Cannon), discard it to DiscardPile and return to Main Cannon
        if (LoadedHandIndex >= 0 && LoadedHandIndex < _deck.Hand.Count)
        {
            _deck.DiscardHandIndex(LoadedHandIndex);
            LoadedHandIndex = -1;
        }

        context = new ConsumedShotContext(card, ignoreWind, doubleFire, protractor, dmgBonus);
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
        GameConfig config,
        float? highArcThresholdOverrideDeg = null,
        float? critMultiplierOverride = null)
    {
        float rawDamage = baseDamage * blastFalloff;
        float highArcDeg = highArcThresholdOverrideDeg ?? config.HighArcThresholdDeg;
        float critMult = critMultiplierOverride ?? config.PerfectSolutionCritMultiplier;

        bool highArcTriggered = isHighArcCard &&
            (launchElevationDeg >= highArcDeg || flightTimeSec >= config.HighArcAirTimeThresholdSec);
        if (highArcTriggered)
        {
            rawDamage *= 2.0f;
        }

        bool perfectSolutionTriggered = isPlayerShotHittingEnemy && protractorEligible && passedApex;
        if (perfectSolutionTriggered)
        {
            rawDamage *= critMult;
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
