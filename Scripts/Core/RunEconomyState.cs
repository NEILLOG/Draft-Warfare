using System;

namespace DraftWarfare.Core;

/// <summary>
/// Pure-C# Run economy &amp; squad HP persistence state (zero Godot native calls),
/// shared directly by RunManager and verified by xUnit tests.
/// </summary>
public sealed class RunEconomyState
{
    public const int DefaultStartingCoins = 35;

    public int Coins { get; private set; }
    public int[] SquadCarriedHp { get; } = { 115, 75 };
    public int[] SquadMaxHp { get; } = { 115, 75 };

    public void ResetForNewRun(int sv01MaxHp = 115, int sv02MaxHp = 75, int startingCoins = DefaultStartingCoins)
    {
        Coins = Math.Max(0, startingCoins);
        SquadMaxHp[0] = Math.Max(1, sv01MaxHp);
        SquadMaxHp[1] = Math.Max(1, sv02MaxHp);
        SquadCarriedHp[0] = SquadMaxHp[0];
        SquadCarriedHp[1] = SquadMaxHp[1];
    }

    public void AddCoins(int amount)
    {
        if (amount > 0)
        {
            Coins += amount;
        }
    }

    public bool TrySpendCoins(int amount)
    {
        if (amount <= 0)
        {
            return true;
        }

        if (Coins < amount)
        {
            return false;
        }

        Coins -= amount;
        return true;
    }

    public void SetCarriedHp(int squadIndex, int hp)
    {
        if (squadIndex < 0 || squadIndex >= SquadCarriedHp.Length)
        {
            return;
        }

        SquadCarriedHp[squadIndex] = Math.Clamp(hp, 0, SquadMaxHp[squadIndex]);
    }

    public void HealLivingSquad(int amount)
    {
        if (amount <= 0)
        {
            return;
        }

        for (int i = 0; i < SquadCarriedHp.Length; i++)
        {
            if (SquadCarriedHp[i] > 0)
            {
                SquadCarriedHp[i] = Math.Min(SquadMaxHp[i], SquadCarriedHp[i] + amount);
            }
        }
    }

    public static int GetClearCoinReward(MapNodeKind? nodeKind)
    {
        return nodeKind switch
        {
            MapNodeKind.EliteBattle => 55,
            MapNodeKind.BossBattle => 90,
            _ => 35
        };
    }

    public static int CalculateFallDamage(float fallDistancePx, float thresholdPx = 60.0f, float damagePerPx = 0.25f)
    {
        if (fallDistancePx <= thresholdPx)
        {
            return 0;
        }

        return (int)MathF.Round((fallDistancePx - thresholdPx) * damagePerPx);
    }
}
