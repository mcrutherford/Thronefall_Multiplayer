using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ThronefallMP.Patches;
using Xunit;

namespace ThronefallMP.Tests;

public class WeaponMarksTests
{
    private readonly TaggedObject _mine = Enemy();
    private readonly TaggedObject _theirs = Enemy();
    private readonly TaggedObject _both = Enemy();
    private readonly List<TaggedObject> _my;
    private readonly List<TaggedObject> _their;

    public WeaponMarksTests()
    {
        _my = new List<TaggedObject> { _mine, _both };
        _their = new List<TaggedObject> { _theirs, _both };
        // The game has tagged them all.
        foreach (var enemy in new[] { _mine, _theirs, _both })
        {
            SetTag(enemy, true);
        }
    }

    private static TaggedObject Enemy()
    {
        var enemy = (TaggedObject)RuntimeHelpers.GetUninitializedObject(typeof(TaggedObject));
        Bits.SetValue(enemy, 1L << (int)TagManager.ETag.EnemyOwned);
        return enemy;
    }

    private static readonly FieldInfo Bits =
        typeof(TaggedObject).GetField("tagBitfield", BindingFlags.NonPublic | BindingFlags.Instance)!;

    // As the mod does it in the game, where Harmony can reach the field.
    private static void SetTag(TaggedObject enemy, bool marked)
    {
        const long mark = 1L << (int)TagManager.ETag.VodooCursed;
        var bits = (long)Bits.GetValue(enemy)!;
        Bits.SetValue(enemy, marked ? bits | mark : bits & ~mark);
    }

    private static bool IsMarked(TaggedObject enemy) => enemy.Contains(TagManager.ETag.VodooCursed);

    private void Look(List<TaggedObject> own) => WeaponMarks.Show(new[] { _my, _their }, own, SetTag);

    [Fact]
    public void EachKingSeesOnlyTheirOwnMarks()
    {
        Look(_my);
        Assert.Equal((true, false, true), (IsMarked(_mine), IsMarked(_theirs), IsMarked(_both)));
        Look(_their);
        Assert.Equal((false, true, true), (IsMarked(_mine), IsMarked(_theirs), IsMarked(_both)));
    }

    [Fact]
    public void AKingWithoutMarksSeesNone()
    {
        Look(new List<TaggedObject>());
        Assert.Equal((false, false, false), (IsMarked(_mine), IsMarked(_theirs), IsMarked(_both)));
    }

    [Fact]
    public void MyMarksOutlastTheOthersAbility()
    {
        Look(_their);
        // What the ability does: the tag comes off everyone it had marked, and its list is empty.
        foreach (var enemy in _their)
        {
            SetTag(enemy, false);
        }

        _their.Clear();
        Look(_my);
        Assert.Equal((true, false, true), (IsMarked(_mine), IsMarked(_theirs), IsMarked(_both)));
    }

    // The game takes a tag off once. It was off already when the other king's ability came first.
    [Fact]
    public void NoMarkIsLeftBehindAfterBothAbilities()
    {
        _their.Clear();
        Look(_my);
        _my.Clear();
        Look(_their);
        Assert.Equal((false, true, false), (IsMarked(_mine), IsMarked(_theirs), IsMarked(_both)));
    }

    [Fact]
    public void OtherTagsStay()
    {
        Look(_their);
        Look(_my);
        Assert.All(new[] { _mine, _theirs, _both }, enemy => Assert.True(enemy.Contains(TagManager.ETag.EnemyOwned)));
    }
}
