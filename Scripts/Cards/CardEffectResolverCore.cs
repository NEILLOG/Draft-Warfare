using System;
using System.Collections.Generic;

namespace DraftWarfare.Cards;

/// <summary>
/// Pure-C# Plan-A card slot/AP state machine &amp; ballistic impact multiplier evaluator
/// with zero Godot native dependencies. Shared by CardEffectResolver and tested directly in xUnit.
/// </summary>
public class CardEffectResolverCore<TCard> where TCard : class, ICardDefinition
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
            TCard firedCard,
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

        public TCard FiredCard { get; }
        public bool IgnoreWind { get; }
        public bool DoubleFire { get; }
        public bool ProtractorEligible { get; }
        public float DamageBonusRatio { get; }
    }

    private readonly Dictionary<string, int> _usesThisTurn = new();
    protected DeckPile<TCard> DeckPile { get; private set; } = new();

    public int LoadedHandIndex { get; private set; } = -1;
    public TCard? DefaultWeapon => DeckPile.PermanentWeapon;
    public TCard? LoadedAmmoCard =>
        LoadedHandIndex >= 0 && LoadedHandIndex < DeckPile.Hand.Count
            ? DeckPile.Hand[LoadedHandIndex]
            : DeckPile.PermanentWeapon;

    public bool ProtractorActiveThisTurn { get; private set; }
    public bool IgnoreWindNextShot { get; private set; }
    public bool DoubleFireNextShot { get; private set; }
    public float NextShotDamageBonusRatio { get; private set; }

    public void BindDeckPile(DeckPile<TCard> deckPile)
    {
        DeckPile = deckPile;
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

    public int GetUsesThisTurn(TCard card)
    {
        return _usesThisTurn.TryGetValue(card.CardId, out int count) ? count : 0;
    }

    public bool IsCardAvailable(TCard card, int currentAp, out string blockReason)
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

    public bool TrySelectOrUseSlot(
        int slotIndex,
        ref int currentAp,
        out string feedback,
        out CardSpecialEffect executedCommandEffect,
        out TCard? executedCard)
    {
        executedCommandEffect = CardSpecialEffect.None;
        executedCard = null;

        if (slotIndex == 0)
        {
            TCard? mainCannon = DefaultWeapon;
            if (mainCannon == null)
            {
                feedback = "主砲未初始化";
                return false;
            }

            if (!IsCardAvailable(mainCannon, currentAp, out string mainBlock))
            {
                feedback = mainBlock;
                return false;
            }

            LoadedHandIndex = -1;
            feedback = $"已裝填《{mainCannon.DisplayName}》（擊發時消耗 {mainCannon.ApCost} AP）";
            return true;
        }

        int handIndex = slotIndex - 1;
        if (handIndex < 0 || handIndex >= DeckPile.Hand.Count)
        {
            feedback = "此欄位目前無手牌";
            return false;
        }

        TCard card = DeckPile.Hand[handIndex];
        if (!IsCardAvailable(card, currentAp, out string blockReason))
        {
            feedback = blockReason;
            return false;
        }

        if (card.Kind == CardKind.Command)
        {
            currentAp = Math.Max(0, currentAp - card.ApCost);
            IncrementUsage(card);
            executedCommandEffect = card.SpecialEffect;
            executedCard = card;

            int prevLoaded = LoadedHandIndex;
            DeckPile.DiscardHandIndex(handIndex);
            if (prevLoaded == handIndex)
            {
                LoadedHandIndex = -1;
            }
            else if (prevLoaded > handIndex)
            {
                LoadedHandIndex = prevLoaded - 1;
            }

            switch (card.SpecialEffect)
            {
                case CardSpecialEffect.Protractor:
                    ProtractorActiveThisTurn = true;
                    feedback = "已啟用《半圓量角器》：顯示紅線下墜與 ▲ 最高點，下墜命中觸發 1.5x Q.E.D. 暴擊！";
                    break;

                case CardSpecialEffect.WindNeedle:
                    IgnoreWindNextShot = true;
                    feedback = "已啟動《定風針》：本回合下一發砲彈無視風力！";
                    break;

                case CardSpecialEffect.WashiTapeRepair:
                    feedback = "已使用《紙膠帶修補》：修補地形並恢復車體！";
                    break;

                case CardSpecialEffect.RedrawHand:
                    LoadedHandIndex = -1;
                    int redrawTarget = card.IsUpgraded ? 4 : 3;
                    int redrawn = DeckPile.DiscardEntireHandAndRedraw(redrawTarget);
                    feedback = $"已使用《{card.DisplayName}》：重抽 {redrawn} 張新牌！";
                    break;

                case CardSpecialEffect.DoubleFire:
                    DoubleFireNextShot = true;
                    feedback = "已啟動《雙倍筆記》：下一發彈藥自動連射 2 發！";
                    break;

                case CardSpecialEffect.PaperShield:
                    feedback = "已啟動《折紙護盾》：目前戰車獲得折紙護盾！";
                    break;

                case CardSpecialEffect.OverchargeAp:
                    int bonusAp = card.IsUpgraded ? 3 : 2;
                    currentAp += bonusAp;
                    feedback = $"已啟動《{card.DisplayName}》：立刻獲得 +{bonusAp} AP（自損 8 HP）！";
                    break;

                case CardSpecialEffect.SquadRelay:
                    int drawCnt = DeckPile.DrawCards(2);
                    NextShotDamageBonusRatio += card.IsUpgraded ? 0.50f : 0.35f;
                    feedback = $"已啟動《{card.DisplayName}》：抽 {drawCnt} 張牌，下發傷害 +{(int)MathF.Round(NextShotDamageBonusRatio * 100.0f)}%！";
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
        TCard? card = LoadedAmmoCard;
        if (card == null)
        {
            reason = "未裝填彈藥";
            return false;
        }

        return IsCardAvailable(card, currentAp, out reason);
    }

    public bool TryConsumeLoadedAmmoOnFire(ref int currentAp, out ConsumedShotContext context)
    {
        TCard? card = LoadedAmmoCard;
        if (card == null || !IsCardAvailable(card, currentAp, out _))
        {
            context = default;
            return false;
        }

        currentAp = Math.Max(0, currentAp - card.ApCost);
        IncrementUsage(card);

        bool ignoreWind = IgnoreWindNextShot;
        bool doubleFire = DoubleFireNextShot;
        bool protractor = ProtractorActiveThisTurn;
        float dmgBonus = NextShotDamageBonusRatio;

        IgnoreWindNextShot = false;
        DoubleFireNextShot = false;
        NextShotDamageBonusRatio = 0.0f;

        if (LoadedHandIndex >= 0 && LoadedHandIndex < DeckPile.Hand.Count)
        {
            DeckPile.DiscardHandIndex(LoadedHandIndex);
            LoadedHandIndex = -1;
        }

        context = new ConsumedShotContext(card, ignoreWind, doubleFire, protractor, dmgBonus);
        return true;
    }

    public static ShotDamageEvaluation EvaluateImpactDamagePure(
        int baseDamage,
        float blastFalloff,
        bool isPlayerShotHittingEnemy,
        bool isHighArcCard,
        float launchElevationDeg,
        float flightTimeSec,
        bool protractorEligible,
        bool passedApex,
        float highArcThresholdDeg = 55.0f,
        float highArcAirTimeThresholdSec = 1.6f,
        float perfectSolutionCritMultiplier = 1.5f)
    {
        float rawDamage = baseDamage * blastFalloff;

        bool highArcTriggered = isHighArcCard &&
            (launchElevationDeg >= highArcThresholdDeg || flightTimeSec >= highArcAirTimeThresholdSec);
        if (highArcTriggered)
        {
            rawDamage *= 2.0f;
        }

        bool perfectSolutionTriggered = isPlayerShotHittingEnemy && protractorEligible && passedApex;
        if (perfectSolutionTriggered)
        {
            rawDamage *= perfectSolutionCritMultiplier;
        }

        int finalDamage = Math.Max(1, (int)MathF.Round(rawDamage));

        string callout = (perfectSolutionTriggered, highArcTriggered) switch
        {
            (true, true) => $"100分! Q.E.D. 高拋 -{finalDamage}",
            (true, false) => $"100分! Q.E.D. -{finalDamage}",
            (false, true) => $"漂亮! 高拋 -{finalDamage}",
            _ => string.Empty
        };

        return new ShotDamageEvaluation(finalDamage, highArcTriggered, perfectSolutionTriggered, callout);
    }

    private void IncrementUsage(TCard card)
    {
        _usesThisTurn[card.CardId] = GetUsesThisTurn(card) + 1;
    }
}
