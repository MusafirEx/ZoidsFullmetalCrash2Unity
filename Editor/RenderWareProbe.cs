using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    /// <summary>Read-only RenderWare chunk metadata diagnostics; not a geometry or texture decoder.</summary>
    public static class RenderWareProbe
    {
        const int MaxChunks = 50000;
        const int MaxDepth = 64;
        const int MaxTreeLines = 160;
        const int MaxMetadataLines = 60;
        const uint Struct = 0x01;
        const uint Geometry = 0x0F;
        const uint Clump = 0x10;
        const uint TextureDictionary = 0x16;
        const uint Animation = 0x1B;

        static readonly Dictionary<uint, string> Names = new Dictionary<uint, string>
        {
            {0x01, "Struct"}, {0x02, "String"}, {0x03, "Extension"},
            {0x06, "Texture"}, {0x07, "Material"}, {0x08, "MaterialList"},
            {0x0E, "FrameList"}, {0x0F, "Geometry"}, {0x10, "Clump"},
            {0x14, "Atomic"}, {0x15, "TextureNative"}, {0x16, "TextureDictionary"},
            {0x1A, "GeometryList"}, {0x1B, "Animation"}, {0x1F, "RightToRender"},
            {0x116, "Skin"}, {0x11E, "HAnim"}, {0x11F, "UserData"}, {0x120, "MaterialEffects"},
            {0x50E, "BinMesh"}, {0x510, "NativeData"}, {0x253F2FE, "FrameName"}
        };

        // Only known container chunks are descended into.
        // Struct and unknown/plugin payloads are opaque unless explicitly summarized.
        static readonly HashSet<uint> Containers = new HashSet<uint>
        {
            0x03, 0x06, 0x07, 0x08, 0x0E, 0x0F, 0x10, 0x14, 0x15, 0x16, 0x1A
        };

        public static bool Supports(string name) => ExpectedType(name) != 0;

        static uint ExpectedType(string name)
        {
            string ext = Path.GetExtension(name ?? "").ToLowerInvariant();
            switch (ext)
            {
                case ".dff": return Clump;
                case ".txd": return TextureDictionary;
                case ".anm": return Animation;
                default: return 0;
            }
        }

        static string Label(uint type) =>
            Names.TryGetValue(type, out string label) ? label : "UnknownPluginOrSection";

        static uint U32(byte[] bytes, int offset) => FormatProbe.ReadU32(bytes, offset, true);

        public static string Inspect(byte[] payload, string filename)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (payload.Length < 12) throw new InvalidDataException("Truncated RenderWare header.");
            uint expected = ExpectedType(filename);
            if (expected == 0) throw new InvalidDataException("Unsupported RenderWare extension.");
            uint root = U32(payload, 0);
            uint length = U32(payload, 4);
            uint stamp = U32(payload, 8);
            if (root != expected)
                throw new InvalidDataException("Unexpected root chunk 0x" + root.ToString("X") + " for " + filename);
            if ((long)length + 12 != payload.Length)
                throw new InvalidDataException("Root chunk size does not equal the decoded payload size.");

            var walker = new Walker(payload);
            walker.Walk(0, payload.Length, 0, 0, null);
            var sb = new StringBuilder();
            sb.AppendLine(filename);
            sb.AppendLine("RenderWare: little-endian chunk headers; root " + Label(root) +
                " (0x" + root.ToString("X") + "); body " + length + " bytes");
            sb.AppendLine("Library stamp 0x" + stamp.ToString("X8") + "; decoded version " + DecodeVersion(stamp));
            sb.AppendLine("Chunks validated: " + walker.Count);
            sb.AppendLine("Chunk type counts:");
            foreach (var pair in walker.Counts)
                sb.AppendLine("  " + Label(pair.Key) + " (0x" + pair.Key.ToString("X") + "): " + pair.Value);
            sb.AppendLine("Geometry totals (declared): geometries=" + walker.GeometryCount + ", native=" + walker.NativeGeometryCount + ", triangles=" + walker.Triangles + ", vertices=" + walker.Vertices);
            sb.AppendLine("Native metadata checks:");
            foreach (var pair in walker.NativeChecks) sb.AppendLine("  " + pair.Key + ": " + pair.Value);
            sb.Append(walker.NativeDetails);
            sb.AppendLine("Metadata observations (not decoded meshes or textures):");
            sb.Append(walker.Metadata);
            if (walker.MetadataCount > MaxMetadataLines)
                sb.AppendLine("Metadata output capped.");
            sb.AppendLine("Chunk hierarchy (offset, size, library stamp):");
            sb.Append(walker.Tree);
            if (walker.Count > MaxTreeLines) sb.AppendLine("Tree output capped; counts include all traversed chunks.");
            return sb.ToString();
        }

        public static string DecodeVersion(uint stamp)
        {
            uint rw = (stamp & 0xFFFF0000u) == 0
                ? stamp << 8
                : (((stamp >> 14) & 0x3FF00u) + 0x30000u) | ((stamp >> 16) & 0x3Fu);
            return ((rw >> 16) & 0xFu) + "." + ((rw >> 12) & 0xFu) + "." +
                ((rw >> 8) & 0xFu) + "." + (rw & 0x3Fu);
        }

        sealed class GeometryContext { public int Splits = -1; }

        sealed class Walker
        {
            readonly byte[] data;
            public int Count;
            public int MetadataCount;
            public readonly SortedDictionary<uint, int> Counts = new SortedDictionary<uint, int>();
            public readonly StringBuilder Tree = new StringBuilder();
            public readonly StringBuilder Metadata = new StringBuilder();
            public readonly StringBuilder NativeDetails = new StringBuilder();
            public readonly SortedDictionary<string, int> NativeChecks = new SortedDictionary<string, int>();
            public int GeometryCount, NativeGeometryCount;
            public long Triangles, Vertices;
            readonly Dictionary<string, int> samples = new Dictionary<string, int>();

            public Walker(byte[] data) { this.data = data; }

            public void Walk(int begin, int end, int depth, uint parent, GeometryContext geometry)
            {
                if (depth > MaxDepth) throw new InvalidDataException("RenderWare nesting limit exceeded.");
                int cursor = begin;
                while (cursor < end)
                {
                    if (end - cursor < 12)
                        throw new InvalidDataException("Truncated child chunk at 0x" + cursor.ToString("X"));
                    uint type = U32(data, cursor);
                    uint size = U32(data, cursor + 4);
                    uint stamp = U32(data, cursor + 8);
                    long nextLong = (long)cursor + 12 + size;
                    if (nextLong > end)
                        throw new InvalidDataException("Chunk at 0x" + cursor.ToString("X") + " exceeds its parent.");
                    int next = (int)nextLong;
                    if (++Count > MaxChunks) throw new InvalidDataException("RenderWare chunk limit exceeded.");
                    Counts.TryGetValue(type, out int existing);
                    Counts[type] = existing + 1;
                    if (Count <= MaxTreeLines)
                    {
                        Tree.Append(' ', depth * 2).Append(Label(type)).Append(" [0x")
                            .Append(type.ToString("X")).Append("] @ 0x").Append(cursor.ToString("X"))
                            .Append(" size ").Append(size).Append(" stamp 0x").AppendLine(stamp.ToString("X8"));
                    }
                    Observe(type, parent, cursor + 12, (int)size, stamp, geometry);
                    if (Containers.Contains(type) && size > 0)
                        Walk(cursor + 12, next, depth + 1, type, type == Geometry ? new GeometryContext() : geometry);
                    cursor = next;
                }
            }

            void AddMetadata(string value)
            {
                if (++MetadataCount <= MaxMetadataLines) Metadata.AppendLine("  " + value);
            }

            string RawWords(int start, int size, int maxWords)
            {
                var sb = new StringBuilder();
                for (int i = 0; i < Math.Min(size / 4, maxWords); i++)
                {
                    if (i != 0) sb.Append(' ');
                    sb.Append("0x").Append(U32(data, start + i * 4).ToString("X8"));
                }
                return sb.ToString();
            }

            void RecordNative(string kind, Func<string> describe)
            {
                string value;
                bool success = true;
                try { value = describe(); }
                catch (Exception ex) when (ex is InvalidDataException || ex is OverflowException || ex is ArgumentOutOfRangeException)
                { success = false; value = ex.Message; }
                string key = kind + (success ? " parsed" : " not validated");
                NativeChecks.TryGetValue(key, out int old); NativeChecks[key] = old + 1;
                samples.TryGetValue(key, out int shown); samples[key] = shown + 1;
                if (shown < 4) NativeDetails.AppendLine("  " + key + ": " + value);
            }

            void Observe(uint type, uint parent, int p, int size, uint stamp, GeometryContext geometry)
            {
                string at = " @0x" + (p - 12).ToString("X");
                if (type == Struct)
                {
                    if (size >= 4 && (parent == Clump || parent == 0x0E || parent == 0x1A || parent == 0x08))
                        AddMetadata(Label(parent) + at + " declared count = " + U32(data, p));
                    if (parent == Geometry && size >= 16)
                    {
                        uint flags = U32(data, p);
                        GeometryCount++;
                        if ((flags & 0x01000000u) != 0) NativeGeometryCount++;
                        Triangles += U32(data, p + 4); Vertices += U32(data, p + 8);
                        AddMetadata("Geometry" + at + " flags=0x" + flags.ToString("X8") +
                            "; native flag=" + ((flags & 0x01000000u) != 0) +
                            "; declared triangles=" + U32(data, p + 4) +
                            "; vertices=" + U32(data, p + 8) +
                            "; morph targets=" + U32(data, p + 12));
                    }
                    if (parent == 0x14 && size >= 8)
                        AddMetadata("Atomic" + at + " frame index=" + U32(data, p) + "; geometry index=" + U32(data, p + 4));
                    if (parent == TextureDictionary && size >= 4)
                        AddMetadata("TextureDictionary" + at + " first word (raw)=0x" + U32(data, p).ToString("X8") +
                            "; low16=" + (U32(data, p) & 0xFFFFu) + "; high16=" + (U32(data, p) >> 16));
                    if (parent == 0x15 && size >= 4)
                    {
                        AddMetadata("TextureNative struct" + at + " first words (raw): " + RawWords(p, size, 4));
                        RecordNative("Texture", () => GameCubeNativeMetadata.Texture(data, p, size, stamp));
                    }
                }
                else if (type == Animation || type == 0x510 || type == 0x116 || type == 0x11E || type == 0x50E)
                {
                    AddMetadata(Label(type) + at + " first words (raw): " + RawWords(p, size, 6));
                    if (type == 0x50E && geometry != null && size >= 8)
                    {
                        uint count = U32(data, p + 4);
                        geometry.Splits = count <= int.MaxValue ? (int)count : -1;
                    }
                    if (type == 0x510) RecordNative("Geometry", () => GameCubeNativeMetadata.Geometry(data, p, size, geometry == null ? -1 : geometry.Splits));
                    if (type == 0x116) RecordNative("Skin", () => GameCubeNativeMetadata.Skin(data, p, size));
                    if (type == Animation) RecordNative("Animation", () => GameCubeNativeMetadata.Animation(data, p, size));
                    if (type == 0x11E && size >= 12 && U32(data, p + 8) > 0)
                        RecordNative("HAnim hierarchy", () => GameCubeNativeMetadata.HAnim(data, p, size));
                }
            }
        }
    }
}
