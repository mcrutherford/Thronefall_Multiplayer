using ThronefallMP.Patches;
using Xunit;

namespace ThronefallMP.Tests;

public class PerkTextTests
{
    [Theory]
    [InlineData(2, "+133%.")]
    [InlineData(3, "+89%.")]
    [InlineData(4, "+67%.")]
    public void PowerTowerShowsWhatOneKingBrings(int kings, string expected) =>
        Assert.StartsWith($"Faster by {expected} If several", PerkTextPatch.Describe(PerkTextPatch.PowerTower, "Faster by +266%.", kings, "266%"));

    [Theory]
    [InlineData(2, "+15%")]
    [InlineData(3, "+10%")]
    [InlineData(4, "+7.5%")]
    public void LeadByExampleToo(int kings, string expected) =>
        Assert.StartsWith($"{expected} damage. The", PerkTextPatch.Describe(PerkTextPatch.LeadByExample, "+30% damage.", kings, "+30%"));

    [Fact]
    public void TheRingSaysWhoRevivesTheUnits()
    {
        Assert.Equal(
            "You are revived immediately. The first king revived this way each night also revives all of your dead units.",
            PerkTextPatch.Describe(
                PerkTextPatch.Ring, "You are revived immediately and all of your dead units are revived with you.", 2, null));
        // Another language, or a text the game has changed.
        Assert.StartsWith("Sofort zurück. With several kings, only", PerkTextPatch.Describe(PerkTextPatch.Ring, "Sofort zurück.", 2, null));
    }

    [Theory]
    [InlineData(PerkTextPatch.PowerTower)]
    [InlineData(PerkTextPatch.LeadByExample)]
    [InlineData(PerkTextPatch.Ring)]
    public void AloneTheTextStays(string perk)
    {
        Assert.Equal("By 266%.", PerkTextPatch.Describe(perk, "By 266%.", 1, "266%"));
        Assert.Equal("By 266%.", PerkTextPatch.Describe(perk, "By 266%.", 0, "266%"));
    }
}
