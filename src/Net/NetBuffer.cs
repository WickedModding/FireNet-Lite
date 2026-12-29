using System;
using System.IO;
using System.Text;
#if !NET_TEST_STANDALONE
using UnityEngine;
#endif

namespace UltrakillFullMP.Net
{
    public struct NetVec3
    {
        public float X;
        public float Y;
        public float Z;

        public NetVec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

#if !NET_TEST_STANDALONE
        public static implicit operator NetVec3(Vector3 v) => new NetVec3(v.x, v.y, v.z);
        public static implicit operator Vector3(NetVec3 v) => new Vector3(v.X, v.Y, v.Z);
#endif
    }

    public struct NetQuat
    {
        public float X;
        public float Y;
        public float Z;
        public float W;

        public NetQuat(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public static NetQuat Identity => new NetQuat(0f, 0f, 0f, 1f);

#if !NET_TEST_STANDALONE
        public static implicit operator NetQuat(Quaternion q) => new NetQuat(q.x, q.y, q.z, q.w);
        public static implicit operator Quaternion(NetQuat q) => new Quaternion(q.X, q.Y, q.Z, q.W);
#endif
    }

    public struct NetColor32
    {
        public byte R;
        public byte G;
        public byte B;
        public byte A;

        public NetColor32(byte r, byte g, byte b, byte a)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }

#if !NET_TEST_STANDALONE
        public static implicit operator NetColor32(Color32 c) => new NetColor32(c.r, c.g, c.b, c.a);
        public static implicit operator Color32(NetColor32 c) => new Color32(c.R, c.G, c.B, c.A);
#endif
    }

    public static class Crc32
    {
        private static readonly uint[] Table = BuildTable();

        private static uint[] BuildTable()
        {
            uint[] table = new uint[256];
            const uint poly = 0xEDB88320u;
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++)
                {
                    if ((c & 1u) != 0u)
                        c = poly ^ (c >> 1);
                    else
                        c >>= 1;
                }
                table[i] = c;
            }
            return table;
        }

        public static uint Compute(byte[] buffer, int offset, int count)
        {
            uint crc = 0xFFFFFFFFu;
            int end = offset + count;
            for (int i = offset; i < end; i++)
            {
                crc = Table[(crc ^ buffer[i]) & 0xFFu] ^ (crc >> 8);
            }
            return ~crc;
        }
    }

    public sealed class NetWriter
    {
        private byte[] _buffer;
        private int _pos;

        public byte[] Buffer => _buffer;
        public int Length => _pos;

        public NetWriter(int initialCapacity = 128)
        {
            _buffer = new byte[Math.Max(16, initialCapacity)];
            _pos = 0;
        }

        public void Reset()
        {
            _pos = 0;
        }

        public void Reset(int minCapacity)
        {
            if (_buffer.Length < minCapacity)
            {
                _buffer = new byte[NextPow2(minCapacity)];
            }
            _pos = 0;
        }

        private void EnsureCapacity(int extra)
        {
            int needed = _pos + extra;
            if (needed <= _buffer.Length)
                return;
            int newCap = Math.Max(_buffer.Length * 2, NextPow2(needed));
            byte[] next = new byte[newCap];
            System.Buffer.BlockCopy(_buffer, 0, next, 0, _pos);
            _buffer = next;
        }

        private static int NextPow2(int v)
        {
            int p = 16;
            while (p < v && p > 0) p <<= 1;
            return p > 0 ? p : v;
        }

        public byte[] ToArray()
        {
            byte[] copy = new byte[_pos];
            if (_pos > 0)
                System.Buffer.BlockCopy(_buffer, 0, copy, 0, _pos);
            return copy;
        }

        public void WriteByte(byte v)
        {
            EnsureCapacity(1);
            _buffer[_pos++] = v;
        }

        public void WriteBool(bool v)
        {
            WriteByte(v ? (byte)1 : (byte)0);
        }

        public void WriteShort(short v)
        {
            WriteUShort((ushort)v);
        }

        public void WriteUShort(ushort v)
        {
            EnsureCapacity(2);
            _buffer[_pos++] = (byte)(v & 0xFF);
            _buffer[_pos++] = (byte)((v >> 8) & 0xFF);
        }

        public void WriteInt(int v)
        {
            WriteUInt((uint)v);
        }

        public void WriteUInt(uint v)
        {
            EnsureCapacity(4);
            _buffer[_pos++] = (byte)(v & 0xFF);
            _buffer[_pos++] = (byte)((v >> 8) & 0xFF);
            _buffer[_pos++] = (byte)((v >> 16) & 0xFF);
            _buffer[_pos++] = (byte)((v >> 24) & 0xFF);
        }

        public void WriteLong(long v)
        {
            WriteULong((ulong)v);
        }

        public void WriteULong(ulong v)
        {
            EnsureCapacity(8);
            for (int i = 0; i < 8; i++)
            {
                _buffer[_pos++] = (byte)((v >> (i * 8)) & 0xFF);
            }
        }

        public void WriteFloat(float v)
        {
            uint bits = SingleToUInt32Bits(v);
            WriteUInt(bits);
        }

        public void WriteDouble(double v)
        {
            ulong bits = (ulong)BitConverter.DoubleToInt64Bits(v);
            WriteULong(bits);
        }

        public void WriteString(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                WriteUShort(0);
                return;
            }
            int byteCount = Encoding.UTF8.GetByteCount(value);
            if (byteCount > 65535)
            {
                byte[] truncated = Encoding.UTF8.GetBytes(value);
                WriteUShort(65535);
                WriteRawBytes(truncated, 0, 65535);
                return;
            }
            WriteUShort((ushort)byteCount);
            EnsureCapacity(byteCount);
            Encoding.UTF8.GetBytes(value, 0, value.Length, _buffer, _pos);
            _pos += byteCount;
        }

        public void WriteBytes(byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                WriteInt(0);
                return;
            }
            WriteInt(data.Length);
            WriteRawBytes(data, 0, data.Length);
        }

        public void WriteBytes(byte[] data, int offset, int count)
        {
            if (data == null || count <= 0)
            {
                WriteInt(0);
                return;
            }
            WriteInt(count);
            WriteRawBytes(data, offset, count);
        }

        public void WriteRawBytes(byte[] data, int offset, int count)
        {
            if (count <= 0)
                return;
            EnsureCapacity(count);
            System.Buffer.BlockCopy(data, offset, _buffer, _pos, count);
            _pos += count;
        }

        public void WriteNetVec3(NetVec3 v)
        {
            WriteFloat(v.X);
            WriteFloat(v.Y);
            WriteFloat(v.Z);
        }

        public void WriteNetQuat(NetQuat q)
        {
            WriteFloat(q.X);
            WriteFloat(q.Y);
            WriteFloat(q.Z);
            WriteFloat(q.W);
        }

        // Smallest-three quaternion packing into 4 bytes (~0.001 rad precision, exact 0/identity via 1022 steps).
        public void WriteNetQuatCompact(NetQuat q)
        {
            float lenSq = q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W;
            if (lenSq < 1e-8f)
            {
                WriteUInt((3u << 30) | (511u << 20) | (511u << 10) | 511u);
                return;
            }
            float inv = 1f / (float)Math.Sqrt(lenSq);
            float x = q.X * inv;
            float y = q.Y * inv;
            float z = q.Z * inv;
            float w = q.W * inv;

            int maxIdx = 0;
            float maxAbs = Math.Abs(x);
            if (Math.Abs(y) > maxAbs) { maxAbs = Math.Abs(y); maxIdx = 1; }
            if (Math.Abs(z) > maxAbs) { maxAbs = Math.Abs(z); maxIdx = 2; }
            if (Math.Abs(w) > maxAbs) { maxIdx = 3; }

            float sign = (maxIdx == 0 ? x : maxIdx == 1 ? y : maxIdx == 2 ? z : w) < 0f ? -1f : 1f;
            float a, b, c;
            switch (maxIdx)
            {
                case 0: a = y * sign; b = z * sign; c = w * sign; break;
                case 1: a = x * sign; b = z * sign; c = w * sign; break;
                case 2: a = x * sign; b = y * sign; c = w * sign; break;
                default: a = x * sign; b = y * sign; c = z * sign; break;
            }

            const float invRange = 1f / 1.41421356f; // 1 / sqrt(2)
            uint qa = Quantize10(a * invRange + 0.5f);
            uint qb = Quantize10(b * invRange + 0.5f);
            uint qc = Quantize10(c * invRange + 0.5f);
            uint packed = ((uint)maxIdx << 30) | (qa << 20) | (qb << 10) | qc;
            WriteUInt(packed);
        }

        private static uint Quantize10(float t)
        {
            if (t < 0f) t = 0f;
            else if (t > 1f) t = 1f;
            return (uint)Math.Round(t * 1022f);
        }

        public void WriteNetColor32(NetColor32 c)
        {
            EnsureCapacity(4);
            _buffer[_pos++] = c.R;
            _buffer[_pos++] = c.G;
            _buffer[_pos++] = c.B;
            _buffer[_pos++] = c.A;
        }

#if !NET_TEST_STANDALONE
        public void WriteVector3(Vector3 v)
        {
            WriteFloat(v.x);
            WriteFloat(v.y);
            WriteFloat(v.z);
        }

        public void WriteQuaternion(Quaternion q)
        {
            WriteFloat(q.x);
            WriteFloat(q.y);
            WriteFloat(q.z);
            WriteFloat(q.w);
        }

        public void WriteQuaternionCompact(Quaternion q)
        {
            WriteNetQuatCompact(new NetQuat(q.x, q.y, q.z, q.w));
        }

        public void WriteColor32(Color32 c)
        {
            WriteNetColor32(new NetColor32(c.r, c.g, c.b, c.a));
        }
#endif

        public static void WriteUIntAt(byte[] buf, int offset, uint v)
        {
            buf[offset] = (byte)(v & 0xFF);
            buf[offset + 1] = (byte)((v >> 8) & 0xFF);
            buf[offset + 2] = (byte)((v >> 16) & 0xFF);
            buf[offset + 3] = (byte)((v >> 24) & 0xFF);
        }

        public static void WriteUShortAt(byte[] buf, int offset, ushort v)
        {
            buf[offset] = (byte)(v & 0xFF);
            buf[offset + 1] = (byte)((v >> 8) & 0xFF);
        }

        private static unsafe uint SingleToUInt32Bits(float v)
        {
            return *(uint*)&v;
        }
    }

    public sealed class NetReader
    {
        private byte[] _buffer;
        private int _pos;
        private int _end;

        public int Position => _pos;
        public int Remaining => _end - _pos;

        public NetReader(byte[] buffer, int offset, int count)
        {
            _buffer = buffer;
            _pos = offset;
            _end = offset + count;
        }

        public NetReader(byte[] buffer) : this(buffer, 0, buffer.Length) { }

        public void Reset(byte[] buffer, int offset, int count)
        {
            _buffer = buffer;
            _pos = offset;
            _end = offset + count;
        }

        public bool CanRead(int bytes) => (_end - _pos) >= bytes;

        private void Check(int bytes)
        {
            if (_end - _pos < bytes)
                throw new EndOfStreamException($"NetReader underflow: need {bytes}, remaining {_end - _pos}");
        }

        public byte ReadByte()
        {
            Check(1);
            return _buffer[_pos++];
        }

        public bool ReadBool()
        {
            return ReadByte() != 0;
        }

        public short ReadShort()
        {
            return (short)ReadUShort();
        }

        public ushort ReadUShort()
        {
            Check(2);
            ushort v = (ushort)(_buffer[_pos] | (_buffer[_pos + 1] << 8));
            _pos += 2;
            return v;
        }

        public int ReadInt()
        {
            return (int)ReadUInt();
        }

        public uint ReadUInt()
        {
            Check(4);
            uint v = (uint)(_buffer[_pos]
                | (_buffer[_pos + 1] << 8)
                | (_buffer[_pos + 2] << 16)
                | (_buffer[_pos + 3] << 24));
            _pos += 4;
            return v;
        }

        public long ReadLong()
        {
            return (long)ReadULong();
        }

        public ulong ReadULong()
        {
            Check(8);
            ulong v = 0UL;
            for (int i = 0; i < 8; i++)
            {
                v |= ((ulong)_buffer[_pos + i]) << (i * 8);
            }
            _pos += 8;
            return v;
        }

        public float ReadFloat()
        {
            uint bits = ReadUInt();
            return UInt32BitsToSingle(bits);
        }

        public double ReadDouble()
        {
            ulong bits = ReadULong();
            return BitConverter.Int64BitsToDouble((long)bits);
        }

        public string ReadString()
        {
            ushort len = ReadUShort();
            if (len == 0)
                return string.Empty;
            Check(len);
            string s = Encoding.UTF8.GetString(_buffer, _pos, len);
            _pos += len;
            return s;
        }

        public byte[] ReadBytes()
        {
            int len = ReadInt();
            if (len < 0 || len > 1024 * 1024)
                throw new InvalidDataException($"Invalid byte array length {len}");
            if (len == 0)
                return Array.Empty<byte>();
            Check(len);
            byte[] data = new byte[len];
            System.Buffer.BlockCopy(_buffer, _pos, data, 0, len);
            _pos += len;
            return data;
        }

        public byte[] ReadRemainingBytes()
        {
            int rem = Remaining;
            if (rem <= 0)
                return Array.Empty<byte>();
            byte[] data = new byte[rem];
            System.Buffer.BlockCopy(_buffer, _pos, data, 0, rem);
            _pos += rem;
            return data;
        }

        public NetVec3 ReadNetVec3()
        {
            return new NetVec3(ReadFloat(), ReadFloat(), ReadFloat());
        }

        public NetQuat ReadNetQuat()
        {
            return new NetQuat(ReadFloat(), ReadFloat(), ReadFloat(), ReadFloat());
        }

        public NetQuat ReadNetQuatCompact()
        {
            uint packed = ReadUInt();
            int maxIdx = (int)(packed >> 30);
            const float range = 1.41421356f;
            float a = (((packed >> 20) & 0x3FFu) / 1022f - 0.5f) * range;
            float b = (((packed >> 10) & 0x3FFu) / 1022f - 0.5f) * range;
            float c = ((packed & 0x3FFu) / 1022f - 0.5f) * range;
            float dSq = 1f - (a * a + b * b + c * c);
            float d = dSq > 0f ? (float)Math.Sqrt(dSq) : 0f;
            switch (maxIdx)
            {
                case 0: return new NetQuat(d, a, b, c);
                case 1: return new NetQuat(a, d, b, c);
                case 2: return new NetQuat(a, b, d, c);
                default: return new NetQuat(a, b, c, d);
            }
        }

        public NetColor32 ReadNetColor32()
        {
            Check(4);
            NetColor32 c = new NetColor32(_buffer[_pos], _buffer[_pos + 1], _buffer[_pos + 2], _buffer[_pos + 3]);
            _pos += 4;
            return c;
        }

#if !NET_TEST_STANDALONE
        public Vector3 ReadVector3()
        {
            return new Vector3(ReadFloat(), ReadFloat(), ReadFloat());
        }

        public Quaternion ReadQuaternion()
        {
            return new Quaternion(ReadFloat(), ReadFloat(), ReadFloat(), ReadFloat());
        }

        public Quaternion ReadQuaternionCompact()
        {
            NetQuat q = ReadNetQuatCompact();
            return new Quaternion(q.X, q.Y, q.Z, q.W);
        }

        public Color32 ReadColor32()
        {
            NetColor32 c = ReadNetColor32();
            return new Color32(c.R, c.G, c.B, c.A);
        }
#endif

        public static uint ReadUIntAt(byte[] buf, int offset)
        {
            return (uint)(buf[offset]
                | (buf[offset + 1] << 8)
                | (buf[offset + 2] << 16)
                | (buf[offset + 3] << 24));
        }

        public static ushort ReadUShortAt(byte[] buf, int offset)
        {
            return (ushort)(buf[offset] | (buf[offset + 1] << 8));
        }

        private static unsafe float UInt32BitsToSingle(uint bits)
        {
            return *(float*)&bits;
        }
    }
}
