using DraftWarfare.Core;
using Xunit;

namespace DraftWarfare.Tests;

public sealed class RunEconomyStateTests
{
    [Fact]
    public void CoinTransactions_PreventNegativeBalanceAndIgnoreNonPositiveAdditions()
    {
        var econ = new RunEconomyState();
        econ.ResetForNewRun(115, 75, startingCoins: 35);

        Assert.Equal(35, econ.Coins);
        econ.AddCoins(-20);
        Assert.Equal(35, econ.Coins);

        Assert.False(econ.TrySpendCoins(40));
        Assert.Equal(35, econ.Coins);

        Assert.True(econ.TrySpendCoins(25));
        Assert.Equal(10, econ.Coins);

        econ.AddCoins(RunEconomyState.GetClearCoinReward(MapNodeKind.EliteBattle));
        Assert.Equal(65, econ.Coins);
    }

    [Fact]
    public void HealLivingSquad_HealsOnlyAliveUnitsAndClampsToMaxHp()
    {
        var econ = new RunEconomyState();
        econ.ResetForNewRun(115, 75);

        econ.SetCarriedHp(0, 90);
        econ.SetCarriedHp(1, 0); // SV-02 knocked out

        econ.HealLivingSquad(40);

        Assert.Equal(115, econ.SquadCarriedHp[0]); // Clamped to max
        Assert.Equal(0, econ.SquadCarriedHp[1]);   // Dead unit stays at 0
    }

    [Theory]
    [InlineData(0.0f, 0)]
    [InlineData(60.0f, 0)]
    [InlineData(100.0f, 10)]
    [InlineData(160.0f, 25)]
    public void CalculateFallDamage_MatchesThresholdAndScalingFormula(float fallPx, int expectedDamage)
    {
        Assert.Equal(expectedDamage, RunEconomyState.CalculateFallDamage(fallPx));
    }

    [Theory]
    [InlineData(MapNodeKind.NormalBattle, 35)]
    [InlineData(MapNodeKind.EliteBattle, 55)]
    [InlineData(MapNodeKind.BossBattle, 90)]
    public void GetClearCoinReward_ReturnsExpectedBountyPerNodeKind(MapNodeKind kind, int expectedCoins)
    {
        Assert.Equal(expectedCoins, RunEconomyState.GetClearCoinReward(kind));
    }
}
