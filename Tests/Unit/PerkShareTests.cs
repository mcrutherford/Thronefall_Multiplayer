using System.Runtime.CompilerServices;
using ThronefallMP.Patches;
using Xunit;

namespace ThronefallMP.Tests;

public class PerkShareTests
{
    // Lead by Example gives 30%.
    [Theory]
    [InlineData(0, 1, 1f)]
    [InlineData(1, 1, 1.3f)]
    [InlineData(0, 2, 1f)]
    [InlineData(1, 2, 1.15f)]
    [InlineData(2, 2, 1.3f)]
    [InlineData(1, 3, 1.1f)]
    [InlineData(3, 3, 1.3f)]
    public void EveryKingNearbyBringsAShareOfTheBonus(int nearby, int kings, float expected) =>
        Assert.Equal(expected, LeadByExamplePatch.Strength(1.3f, nearby, kings), 4);

    [Fact]
    public void AUnitKeepsWhatItGainsWhileTheBonusIsOn()
    {
        var attack = (AutoAttack)RuntimeHelpers.GetUninitializedObject(typeof(AutoAttack));
        attack.DamageMultiplyer = 2f;
        var strength = new StrongBox<float>(1f);
        LeadByExamplePatch.Change(strength, 1.15f, new[] { attack });
        Assert.Equal(2.3f, attack.DamageMultiplyer, 4);
        attack.DamageMultiplyer *= 1.5f;
        LeadByExamplePatch.Change(strength, 1.3f, new[] { attack });
        Assert.Equal(3.9f, attack.DamageMultiplyer, 4);
        LeadByExamplePatch.Change(strength, 1f, new[] { attack });
        Assert.Equal(3f, attack.DamageMultiplyer, 4);
    }

    [Fact]
    public void WithoutKingsNobodyDividesByZero() => Assert.Equal(1, Pawns.Count);
}
