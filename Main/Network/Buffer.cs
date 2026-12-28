using System;
using System.Text;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Utils;
using UnityEngine;

namespace ThronefallMP.Network;

// The bytes of a message. Numbers are written lowest byte first. Reading past the end gives zeros and sets LastReadFailed.
public class Buffer
{
    public byte[] Data;
    public int ReadHead;
    public int WriteHead;
    public bool LastReadFailed;

    public Buffer()
        : this(32)
    {}

    public Buffer(int capacity)
    {
        Data = new byte[capacity];
    }

    public void Write(byte value) => WriteNumber(value, sizeof(byte));
    public void Write(bool value) => WriteNumber(value ? 1u : 0u, sizeof(byte));
    public void Write(ushort value) => WriteNumber(value, sizeof(ushort));
    public void Write(int value) => WriteNumber((uint)value, sizeof(int));
    public void Write(uint value) => WriteNumber(value, sizeof(uint));
    public void Write(ulong value) => WriteNumber(value, sizeof(ulong));
    public void Write(float value) => Write(BitConverter.SingleToInt32Bits(value));
    public void Write(PacketId value) => Write((byte)value);
    public void Write(Equipment value) => Write((byte)value);
    public void Write(CSteamID value) => Write(value.m_SteamID);

    public void Write(IdentifierData value)
    {
        Write((byte)value.Type);
        Write(value.Id);
    }

    public void Write(Vector3 value)
    {
        Write(value.x);
        Write(value.y);
        Write(value.z);
    }

    public void Write(Quaternion value)
    {
        Write(value.x);
        Write(value.y);
        Write(value.z);
        Write(value.w);
    }

    public void Write(string value)
    {
        var output = Encoding.UTF8.GetBytes(value ?? "");
        Write((ushort)output.Length);
        EnsureSize(output.Length);
        output.CopyTo(Data, WriteHead);
        WriteHead += output.Length;
    }

    private void WriteNumber(ulong value, int size)
    {
        EnsureSize(size);
        for (var i = 0; i < size; ++i)
        {
            Data[WriteHead++] = (byte)(value >> (8 * i));
        }
    }

    private void EnsureSize(int extra)
    {
        if (WriteHead + extra > Data.Length)
        {
            // Doubling once is not enough for a long text.
            Array.Resize(ref Data, Math.Max(Data.Length * 2, WriteHead + extra));
        }
    }

    public byte ReadByte() => (byte)ReadNumber(sizeof(byte), "byte");
    public bool ReadBoolean() => ReadNumber(sizeof(byte), "bool") != 0;
    public ushort ReadUInt16() => (ushort)ReadNumber(sizeof(ushort), "ushort");
    public int ReadInt32() => (int)ReadNumber(sizeof(int), "int");
    public uint ReadUInt32() => (uint)ReadNumber(sizeof(uint), "uint");
    public ulong ReadUInt64() => ReadNumber(sizeof(ulong), "ulong");
    public float ReadFloat() => BitConverter.Int32BitsToSingle(ReadInt32());
    public PacketId ReadPacketId() => (PacketId)ReadByte();
    public Equipment ReadEquipment() => (Equipment)ReadByte();
    public CSteamID ReadSteamID() => new(ReadUInt64());

    public IdentifierData ReadIdentifierData()
    {
        return CanRead(sizeof(byte) + sizeof(ushort), "identifier")
            ? new IdentifierData { Type = (IdentifierType)ReadByte(), Id = ReadUInt16() }
            : IdentifierData.Invalid;
    }

    public Vector3 ReadVector3()
    {
        return CanRead(3 * sizeof(float), "vector") ? new Vector3(ReadFloat(), ReadFloat(), ReadFloat()) : default;
    }

    public Quaternion ReadQuaternion()
    {
        return CanRead(4 * sizeof(float), "quaternion")
            ? new Quaternion(ReadFloat(), ReadFloat(), ReadFloat(), ReadFloat())
            : default;
    }

    public string ReadString()
    {
        var start = ReadHead;
        var size = ReadUInt16();
        if (LastReadFailed || !CanRead(size, "text"))
        {
            ReadHead = start;
            return "";
        }

        var output = Encoding.UTF8.GetString(Data, ReadHead, size);
        ReadHead += size;
        return output;
    }

    private ulong ReadNumber(int size, string what)
    {
        if (!CanRead(size, what))
        {
            return 0;
        }

        ulong value = 0;
        for (var i = 0; i < size; ++i)
        {
            value |= (ulong)Data[ReadHead++] << (8 * i);
        }

        return value;
    }

    private bool CanRead(int size, string what)
    {
        LastReadFailed = ReadHead + size > Data.Length;
        if (LastReadFailed)
        {
            Plugin.Log.LogInfoFiltered("Buffer", $"No {what} left to read at {ReadHead} of {Data.Length}");
        }

        return !LastReadFailed;
    }
}
