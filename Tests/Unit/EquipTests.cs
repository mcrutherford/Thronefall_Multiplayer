using System;
using System.Linq;
using Xunit;

namespace ThronefallMP.Tests;

public class EquipTests
{
    // Everything without a fixed id is numbered from 128 at the start of the game.
    [Fact]
    public void FixedIdsStayBelowTheOthers() =>
        Assert.All(Enum.GetValues<Equipment>(), e => Assert.InRange((int)e, 0, 127));

    [Fact]
    public void NoTwoNamesShareAnId()
    {
        var doubled = Equip.NameToEquip.GroupBy(p => p.Value).Where(g => g.Key != Equipment.Invalid && g.Count() > 1);

        Assert.Empty(doubled.Select(g => $"{g.Key}: {string.Join(", ", g.Select(p => p.Key))}"));
    }

    // Counted as a perk, a weapon went to every player.
    [Theory]
    [InlineData("Long Bow")]
    [InlineData("Light Spear")]
    [InlineData("Heavy Sword")]
    [InlineData("Lightning Wand")]
    [InlineData("Battle Axe")]
    [InlineData("Blood Wand")]
    [InlineData("Cursed Blowpipe")]
    [InlineData("Falchion and Trap")]
    [InlineData("Potion Vials")]
    public void WeaponsBelongToOnePlayer(string name)
    {
        Assert.True(Equip.NameToEquip.TryGetValue(name, out var equipment), $"{name} has no id");
        Assert.Contains(equipment, Equip.Weapons);
    }
}
