using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    // Bounded reader for little-endian RenderWare chunks and big-endian GX payloads.
    internal sealed class RwImportReader
    {
        internal struct Chunk
        {
            public uint Type, Stamp;
            public int Start, End;
            public int Size => End - Start;
        }

        internal readonly byte[] Data;
        internal RwImportReader(byte[] data)
        {
            if (data == null || data.Length > 64 * 1024 * 1024)
                throw new InvalidDataException("Input exceeds the 64 MiB importer limit.");
            Data = data;
        }
        internal void Need(int p, int n, int end)
        {
            if (p < 0 || n < 0 || end > Data.Length || (long)p + n > end)
                throw new InvalidDataException("Truncated RenderWare data at 0x" + p.ToString("X"));
        }
        internal uint U32(int p, bool little, int end)
        {
            Need(p, 4, end);
            return FormatProbe.ReadU32(Data, p, little);
        }
        internal int Int(int p, bool little, int end)
        {
            uint n = U32(p, little, end);
            if (n > int.MaxValue) throw new InvalidDataException("Integer out of range.");
            return (int)n;
        }
        internal int U16(int p, int end) { Need(p, 2, end); return (Data[p] << 8) | Data[p + 1]; }
        internal float Float(int p, bool little, int end)
        {
            float v = BitConverter.ToSingle(BitConverter.GetBytes(U32(p, little, end)), 0);
            if (float.IsNaN(v) || float.IsInfinity(v)) throw new InvalidDataException("Non-finite coordinate @0x" + p.ToString("X") + (little ? " (little-endian)." : " (big-endian)."));
            return v;
        }
        internal Vector3 Vec3(int p, bool little, int end) => new Vector3(Float(p, little, end), Float(p+4, little, end), Float(p+8, little, end));
        internal string Name(int p, int n, int end)
        {
            Need(p, n, end);
            int count = 0;
            while (count < n && Data[p + count] != 0) count++;
            return Encoding.UTF8.GetString(Data, p, count);
        }
        internal Chunk At(int p, int end)
        {
            Need(p, 12, end);
            int size = Int(p+4, true, end);
            Need(p+12, size, end);
            return new Chunk { Type=U32(p,true,end), Stamp=U32(p+8,true,end), Start=p+12, End=p+12+size };
        }
        internal Chunk Root(uint type)
        {
            var c = At(0, Data.Length);
            if (c.Type != type || c.End != Data.Length) throw new InvalidDataException("Unexpected root type or length.");
            return c;
        }
        internal List<Chunk> Children(Chunk parent)
        {
            var result = new List<Chunk>();
            for (int p = parent.Start; p < parent.End;)
            {
                if (result.Count >= 10000) throw new InvalidDataException("Too many child chunks.");
                var c = At(p, parent.End); result.Add(c); p = c.End;
            }
            return result;
        }
        internal Chunk First(Chunk parent, uint type)
        {
            foreach (var c in Children(parent)) if (c.Type == type) return c;
            throw new InvalidDataException("Missing chunk 0x" + type.ToString("X"));
        }
    }
}
