using System;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Utils;
using UnityEngine;
using Xunit;
using Buffer = ThronefallMP.Network.Buffer;
using Half = ThronefallMP.Utils.Half;

namespace ThronefallMP.Tests;

public class BufferTests
{
    [Fact]
    public void ReadsBackTheLimitsOfEveryType()
    {
        var buffer = new Buffer();
        buffer.Write(byte.MaxValue);
        buffer.Write(ushort.MaxValue);
        buffer.Write(int.MinValue);
        buffer.Write(uint.MaxValue);
        buffer.Write(long.MinValue);
        buffer.Write(ulong.MaxValue);
        buffer.Write(float.MinValue);
        buffer.Write(true);
        buffer.Write(false);
        buffer.Write(new CSteamID(ulong.MaxValue));
        buffer.Write(new IdentifierData { Type = IdentifierType.Enemy, Id = ushort.MaxValue });

        Assert.Equal(byte.MaxValue, buffer.ReadByte());
        Assert.Equal(ushort.MaxValue, buffer.ReadUInt16());
        Assert.Equal(int.MinValue, buffer.ReadInt32());
        Assert.Equal(uint.MaxValue, buffer.ReadUInt32());
        Assert.Equal(long.MinValue, buffer.ReadInt64());
        Assert.Equal(ulong.MaxValue, buffer.ReadUInt64());
        Assert.Equal(float.MinValue, buffer.ReadFloat());
        Assert.True(buffer.ReadBoolean());
        Assert.False(buffer.ReadBoolean());
        Assert.Equal(ulong.MaxValue, buffer.ReadSteamID().m_SteamID);
        Assert.Equal(new IdentifierData { Type = IdentifierType.Enemy, Id = ushort.MaxValue }, buffer.ReadIdentifierData());
        Assert.False(buffer.LastReadFailed);
        Assert.Equal(buffer.WriteHead, buffer.ReadHead);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Living Room Acct")]
    [InlineData("Größe 王 👑")]
    public void ReadsBackText(string text)
    {
        var buffer = new Buffer(1);
        buffer.Write(text);

        Assert.Equal(text, buffer.ReadString());
        Assert.Equal(buffer.WriteHead, buffer.ReadHead);
    }

    [Fact]
    public void GrowsWithoutLosingWhatIsInIt()
    {
        var buffer = new Buffer(1);
        for (var i = 0; i < 5000; ++i)
        {
            buffer.Write(i);
        }

        for (var i = 0; i < 5000; ++i)
        {
            Assert.Equal(i, buffer.ReadInt32());
        }
    }

    // A message from another version or a broken one must not throw or read somebody else's memory.
    [Fact]
    public void ReportsReadingPastTheEnd()
    {
        var buffer = new Buffer(2);
        buffer.Write((ushort)7);

        Assert.Equal(7, buffer.ReadUInt16());
        buffer.ReadUInt64();
        Assert.True(buffer.LastReadFailed);
    }

    [Fact]
    public void HalvesKeepPositionsToAFewCentimetres()
    {
        var buffer = new Buffer();
        var position = new Vector3(121.23f, 7.41f, -90.52f);
        buffer.Write(position, half: true);

        var read = buffer.ReadVector3Half();

        Assert.InRange(Math.Abs(read.x - position.x), 0f, 0.05f);
        Assert.InRange(Math.Abs(read.y - position.y), 0f, 0.05f);
        Assert.InRange(Math.Abs(read.z - position.z), 0f, 0.05f);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    [InlineData(-2.5f)]
    [InlineData(65504f)]
    public void HalfKeepsExactValues(float value) => Assert.Equal(value, HalfHelper.HalfToSingle((Half)value));
}

public class IdentifierTests
{
    [Fact]
    public void SameTypeAndIdAreOneKey()
    {
        var a = new IdentifierData { Type = IdentifierType.Ally, Id = 12 };
        var b = new IdentifierData { Type = IdentifierType.Ally, Id = 12 };

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void TypesWithTheSameIdAreDifferent()
    {
        var ally = new IdentifierData { Type = IdentifierType.Ally, Id = 12 };
        var enemy = new IdentifierData { Type = IdentifierType.Enemy, Id = 12 };

        Assert.NotEqual(ally, enemy);
        Assert.NotEqual(ally.GetHashCode(), enemy.GetHashCode());
    }
}
