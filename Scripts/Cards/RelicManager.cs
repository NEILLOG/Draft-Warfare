using System.Collections.Generic;
using DraftWarfare.Core;
using Godot;

namespace DraftWarfare.Cards;

/// <summary>
/// Tracks owned drafting-tool relics and computes stacked combat modifiers (A1-03).
/// </summary>
public sealed class RelicManager
{
    private readonly List<RelicData> _ownedRelics = new();

    public IReadOnlyList<RelicData> OwnedRelics => _ownedRelics;

    public void Clear()
    {
        _ownedRelics.Clear();
    }

    public bool HasRelic(string relicId)
    {
        foreach (RelicData r in _ownedRelics)
        {
            if (r.RelicId == relicId)
            {
                return true;
            }
        }
        return false;
    }

    public bool AddRelic(RelicData relic)
    {
        if (HasRelic(relic.RelicId))
        {
            return false;
        }

        _ownedRelics.Add(relic);
        return true;
    }

    public float GetEffectiveHighArcThresholdDeg(GameConfig config)
    {
        float offset = 0.0f;
        foreach (RelicData r in _ownedRelics)
        {
            offset += r.HighArcThresholdOffsetDeg;
        }
        return Mathf.Clamp(config.HighArcThresholdDeg + offset, config.PlayerElevationMinDeg + 5.0f, config.PlayerElevationMaxDeg);
    }

    public float GetEffectiveBlastRadius(float baseRadius)
    {
        float bonusRatio = 0.0f;
        foreach (RelicData r in _ownedRelics)
        {
            bonusRatio += r.BlastRadiusBonusRatio;
        }
        return baseRadius * (1.0f + bonusRatio);
    }

    public float GetEffectiveCritMultiplier(GameConfig config)
    {
        float bonus = 0.0f;
        foreach (RelicData r in _ownedRelics)
        {
            bonus += r.PerfectSolutionCritBonus;
        }
        return config.PerfectSolutionCritMultiplier + bonus;
    }

    public int GetTurnStartAp(int baseAp, int turnNumber)
    {
        if (turnNumber != 1)
        {
            return baseAp;
        }

        int bonus = 0;
        foreach (RelicData r in _ownedRelics)
        {
            bonus += r.FirstTurnBonusAp;
        }
        return baseAp + bonus;
    }

    public float GetEffectiveTurnMoveLimit(GameConfig config)
    {
        float bonus = 0.0f;
        foreach (RelicData r in _ownedRelics)
        {
            bonus += r.BonusTurnMovePx;
        }
        return config.PlayerTurnMoveLimitPx + bonus;
    }

    public float GetEffectiveStepUpPx(float baseStepUpPx)
    {
        float bonus = 0.0f;
        foreach (RelicData r in _ownedRelics)
        {
            bonus += r.BonusStepUpPx;
        }
        return baseStepUpPx + bonus;
    }
}
