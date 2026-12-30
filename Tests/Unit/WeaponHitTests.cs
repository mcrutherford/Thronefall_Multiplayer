using System;
using System.Runtime.CompilerServices;
using ThronefallMP.Patches;
using Xunit;

namespace ThronefallMP.Tests;

public class WeaponHitTests : IDisposable
{
    private readonly TaggedObject _me = Somebody();
    private readonly TaggedObject _friend = Somebody();

    private static TaggedObject Somebody() => (TaggedObject)RuntimeHelpers.GetUninitializedObject(typeof(TaggedObject));

    public void Dispose() => WeaponHit.End(null);

    [Fact]
    public void AHitIsAnothersForEverybodyButItsKing()
    {
        WeaponHit.Begin(_friend);
        Assert.True(WeaponHit.IsByAnother(_me));
        Assert.False(WeaponHit.IsByAnother(_friend));
    }

    [Fact]
    public void AHitInsideAHitDoesNotReplaceIt()
    {
        WeaponHit.Begin(_me);
        var before = WeaponHit.Begin(_friend);
        Assert.True(WeaponHit.IsByAnother(_me));
        WeaponHit.End(before);
        Assert.False(WeaponHit.IsByAnother(_me));
        Assert.True(WeaponHit.IsByAnother(_friend));
    }

    [Fact]
    public void AHitThatNamesNobodyBelongsToTheOneAroundIt()
    {
        WeaponHit.Begin(_friend);
        var before = WeaponHit.Begin(null);
        Assert.True(WeaponHit.IsByAnother(_me));
        Assert.False(WeaponHit.IsByAnother(_friend));
        WeaponHit.End(before);
        Assert.True(WeaponHit.IsByAnother(_me));
    }

    // The game's own rule then.
    [Fact]
    public void AHitOfNobodyIsNotAnothers()
    {
        WeaponHit.Begin(null);
        Assert.False(WeaponHit.IsByAnother(_me));
    }

    [Fact]
    public void NothingIsLeftAfterTheHit()
    {
        WeaponHit.End(WeaponHit.Begin(_friend));
        Assert.False(WeaponHit.IsByAnother(_me));
    }
}
