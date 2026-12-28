using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Network;
using ThronefallMP.Network.Packets;
using ThronefallMP.Network.Packets.Administration;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Network.Sync;
using UnityEngine;
using Xunit;
using Buffer = ThronefallMP.Network.Buffer;

namespace ThronefallMP.Tests;

public class PacketTests
{
    public static TheoryData<PacketId> Packets()
    {
        var data = new TheoryData<PacketId>();
        foreach (var id in PacketHandler.Known.Where(id => id != PacketId.Combined))
        {
            data.Add(id);
        }

        return data;
    }

    // Send and Receive are written by hand and have to agree on every field, its order and its size.
    [Theory]
    [MemberData(nameof(Packets))]
    public void ArrivesAsItWasSent(PacketId id)
    {
        var sent = Create(id);
        new Filler().Fill(sent);
        if (sent is DayNightPacket dawn)
        {
            // The rest is about the night that has ended.
            dawn.Timestate = DayNightCycle.Timestate.Day;
        }

        var received = Create(id);
        var reader = Transfer(sent, received);

        Assert.False(reader.LastReadFailed);
        Assert.Equal(reader.Data.Length, reader.ReadHead);
        AssertSame(sent, received, id.ToString());
    }

    // Packets are created anew for each message, but Receive must not depend on what a packet held before.
    [Theory]
    [MemberData(nameof(Packets))]
    public void EmptyPacketArrivesEmpty(PacketId id)
    {
        var sent = Create(id);
        foreach (var field in Fields(sent.GetType()).Where(f => f.FieldType == typeof(string)))
        {
            field.SetValue(sent, "");
        }

        if (sent is ApprovalPacket approval)
        {
            // Not sent: the receiver compares the versions.
            approval.SameVersion = true;
        }

        var received = Create(id);
        new Filler().Fill(received);
        Transfer(sent, received);

        AssertSame(sent, received, id.ToString());
    }

    [Fact]
    public void CombinedPacketKeepsItsParts()
    {
        var filler = new Filler();
        var sent = new CombinedPacket { InnerPacketType = PacketId.SyncHp };
        for (var i = 0; i < 3; ++i)
        {
            var part = Create(PacketId.SyncHp);
            filler.Fill(part);
            sent.Packets.Add(part);
        }

        var received = new CombinedPacket();
        var reader = Transfer(sent, received);

        Assert.Equal(reader.Data.Length, reader.ReadHead);
        Assert.Equal(sent.Packets.Count, received.Packets.Count);
        for (var i = 0; i < sent.Packets.Count; ++i)
        {
            AssertSame(sent.Packets[i], received.Packets[i], $"part {i}");
        }
    }

    private static BasePacket Create(PacketId id) => PacketHandler.Create(id);

    private static Buffer Transfer(BasePacket sent, BasePacket received)
    {
        var writer = new Buffer();
        sent.Send(writer);
        var reader = new Buffer(writer.WriteHead);
        Array.Copy(writer.Data, reader.Data, writer.WriteHead);
        received.Receive(reader);
        return reader;
    }

    private static IEnumerable<FieldInfo> Fields(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => !f.IsInitOnly || IsList(f.FieldType));

    private static bool IsList(Type type) => typeof(IList).IsAssignableFrom(type) && type.IsGenericType;

    private static bool IsValue(Type type) =>
        type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(CSteamID) ||
        type == typeof(IdentifierData) || type == typeof(Vector3) || type == typeof(Quaternion);

    private static void AssertSame(object expected, object actual, string path)
    {
        if (expected == null || IsValue(expected.GetType()))
        {
            Assert.True(Equals(expected, actual), $"{path}: sent {expected}, received {actual}");
            return;
        }

        if (expected is IList list)
        {
            var other = (IList)actual;
            Assert.True(list.Count == other.Count, $"{path}: sent {list.Count} entries, received {other.Count}");
            for (var i = 0; i < list.Count; ++i)
            {
                AssertSame(list[i], other[i], $"{path}[{i}]");
            }

            return;
        }

        foreach (var field in Fields(expected.GetType()))
        {
            AssertSame(field.GetValue(expected), field.GetValue(actual), $"{path}.{field.Name}");
        }
    }

    // A different value for every field, each of which survives the rounding of the smaller formats.
    private class Filler
    {
        private int _next = 1;

        public void Fill(object target)
        {
            foreach (var field in Fields(target.GetType()))
            {
                if (IsList(field.FieldType))
                {
                    var list = (IList)(field.GetValue(target) ?? Activator.CreateInstance(field.FieldType));
                    for (var i = 0; i < 3; ++i)
                    {
                        list.Add(Value(field.FieldType.GetGenericArguments()[0]));
                    }

                    if (!field.IsInitOnly)
                    {
                        field.SetValue(target, list);
                    }
                }
                else
                {
                    field.SetValue(target, Value(field.FieldType));
                }
            }
        }

        private object Value(Type type)
        {
            var n = _next++;
            if (type.IsEnum)
            {
                var values = Enum.GetValues(type);
                return values.GetValue(n % values.Length);
            }

            if (type == typeof(bool)) return true;
            if (type == typeof(float)) return 0.5f;
            if (type == typeof(string)) return $"Größe {n} 王";
            if (type == typeof(CSteamID)) return new CSteamID(76561198000000000UL + (ulong)n);
            if (type == typeof(IdentifierData)) return new IdentifierData { Type = IdentifierType.Enemy, Id = (ushort)(300 + n) };
            if (type == typeof(Vector3)) return new Vector3(n + 0.5f, -n, 0.25f);
            if (type == typeof(Quaternion)) return new Quaternion(0.5f, -0.5f, 0.5f, 0.5f);
            if (type.IsPrimitive) return Convert.ChangeType(n, type);
            var value = Activator.CreateInstance(type);
            Fill(value);
            return value;
        }
    }
}

public class PacketRegistryTests
{
    // The order is the wire format, and two versions must be able to tell each other that they differ. New ones go to
    // the end of the list, here too.
    [Fact]
    public void IdsNeverMove()
    {
        var expected = new[]
        {
            "Approval", "Disconnect", "PeerSync", "SyncPing", "SyncPong", "SyncPingInfo", "SyncLevelData", "SyncResource",
            "SyncPlayer", "SyncPlayerInput", "SyncAllyPathfinder", "SyncEnemyPathfinder", "SyncPosition", "SyncHp",
            "Combined", "DayNight", "EnemySpawn", "DamageFeedback", "RequestLevel", "RestartLevel", "Resign",
            "TeleportPlayer", "WeaponRequest", "WeaponResponse", "BuildOrUpgrade", "CancelBuild", "CommandAdd",
            "CommandHoldPosition", "CommandPlace", "ConfirmBuild", "ManualAttack", "Victory", "LockTarget", "BossSpawn",
            "LoadoutOpen", "LoadoutSelection", "LoadoutWeapon", "LoadoutClose", "LoadoutStateRequest", "HostUnlocks",
            "BoostBuilding", "DeathSpawn", "TogglePath", "LoadoutReady", "Outfit", "PowerUp", "Bolt", "EnemyMove",
            "SelectUnits"
        };
        Assert.Equal(expected, Enum.GetValues<PacketId>().OrderBy(id => (int)id).Select(id => id.ToString()));
    }

    [Fact]
    public void EveryIdHasItsPacket()
    {
        foreach (var id in Enum.GetValues<PacketId>().Where(id => id != PacketId.SyncPlayer))
        {
            Assert.True(PacketHandler.Create(id) != null, $"{id} is not registered in PacketHandler");
            Assert.Equal(id, PacketHandler.Create(id).TypeID);
        }
    }

    [Fact]
    public void UnknownIdsAreIgnored()
    {
        Assert.Null(PacketHandler.Create((PacketId)9999));
    }

    // Until the password was right nothing else may be handled, and afterwards an approval would add the player again.
    [Fact]
    public void OnlyAnApprovalComesFromAStranger()
    {
        foreach (var id in PacketHandler.Known)
        {
            Assert.Equal(id == PacketId.Approval, PacketHandler.MayBeSentBy(false, id));
            Assert.Equal(id != PacketId.Approval, PacketHandler.MayBeSentBy(true, id));
        }
    }

    // One registered with a sync that does not know it would arrive and do nothing.
    [Fact]
    public void EveryPacketIsHandled()
    {
        var syncs = typeof(Plugin).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && (t.IsSubclassOf(typeof(BaseSync)) || t.IsSubclassOf(typeof(BaseTargetSync))))
            .Select(Activator.CreateInstance).ToList();
        foreach (var id in PacketHandler.Known.Where(id => id != PacketId.Combined))
        {
            var packet = PacketHandler.Create(id);
            var handlers = (PacketHandler.HasHandler(id) ? 1 : 0) +
                           syncs.Count(s => s is BaseSync a ? a.CanHandle(packet) : ((BaseTargetSync)s).CanHandle(packet));
            Assert.True(handlers == 1, $"{id} is handled {handlers} times");
        }
    }
}
