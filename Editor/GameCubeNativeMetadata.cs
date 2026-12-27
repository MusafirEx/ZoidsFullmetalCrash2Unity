using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    /// <summary>Generic RenderWare/GameCube header inspection. Does not decode mesh or image data.</summary>
    public static class GameCubeNativeMetadata
    {
        static uint LE(byte[] data, int offset) => FormatProbe.ReadU32(data, offset, true);
        static uint BE(byte[] data, int offset) => FormatProbe.ReadU32(data, offset, false);
        static int BE16(byte[] data, int offset) => (data[offset] << 8) | data[offset + 1];

        static void Check(byte[] data, int p, int size, int minimum)
        {
            if (data == null || p < 0 || size < minimum || (long)p + size > data.Length)
                throw new InvalidDataException("Truncated or invalid native metadata range.");
        }

        // Native geometry and skin extensions wrap a little-endian Struct chunk.
        // The native platform identifier in that struct is little-endian.
        static int WrappedGameCube(byte[] data, int p, int size, out int bodySize)
        {
            Check(data, p, size, 16);
            uint declared = LE(data, p + 4);
            if (LE(data, p) != 1 || declared < 4 || declared > size - 12)
                throw new InvalidDataException("Native extension has an unsupported inner Struct header.");
            uint platform = LE(data, p + 12);
            if (platform != 6)
                throw new InvalidDataException("Native extension platform " + platform + " is not GameCube.");
            bodySize = (int)declared - 4;
            return p + 16;
        }

        public static string Geometry(byte[] data, int p, int size, int splitCount)
        {
            int body = WrappedGameCube(data, p, size, out int bodySize);
            Check(data, body, bodySize, 20);
            uint header = LE(data, body);
            uint nativeBytes = LE(data, body + 4);
            if (header < 12 || (long)header + nativeBytes + 8 > bodySize)
                throw new InvalidDataException("Native geometry header/data sizes exceed Struct.");
            int h = body + 8;
            int sections = checked((int)BE(data, h + 8));
            if (sections < 1 || sections > 64 || splitCount < 0 || splitCount > 4096)
                throw new InvalidDataException("Unsupported native section or BinMesh split count.");
            long descriptorBytes = (long)header - 12 - 8L * splitCount;
            if (descriptorBytes < 8L * sections || descriptorBytes % sections != 0)
                throw new InvalidDataException("Native geometry descriptor layout does not match section and split counts.");
            int stride = (int)(descriptorBytes / sections);
            if (stride > 64)
                throw new InvalidDataException("Unrecognized native section descriptor size.");
            var text = new StringBuilder("GameCube geometry: header ").Append(header)
                .Append(", data ").Append(nativeBytes).Append(" bytes; sections=").Append(sections)
                .Append(", descriptor stride=").Append(stride).Append(", splits=").Append(splitCount);
            int at = h + 12;
            for (int i = 0; i < sections; i++, at += stride)
            {
                uint offset = BE(data, at);
                int kind = data[at + 4];
                int entryStride = data[at + 5];
                int storageType = data[at + 6];
                if (offset > nativeBytes || entryStride == 0)
                    throw new InvalidDataException("Native section offset/stride out of bounds.");
                text.Append(" | ").Append(SectionName(kind)).Append("(0x").Append(kind.ToString("X"))
                    .Append(") offset=").Append(offset).Append(", stride=").Append(entryStride)
                    .Append(", storage=").Append(storageType);
            }
            for (int i = 0; i < splitCount; i++, at += 8)
            {
                uint offset = BE(data, at);
                uint count = BE(data, at + 4);
                if ((long)offset + count > nativeBytes)
                    throw new InvalidDataException("Display-list range exceeds native data.");
                if (i < 4)
                    text.Append(" | display-list ").Append(i).Append(" offset=").Append(offset)
                        .Append(", bytes=").Append(count);
            }
            if (splitCount > 4) text.Append(" | additional display-list ranges validated");
            return text.ToString();
        }

        public static string Skin(byte[] data, int p, int size)
        {
            int body = WrappedGameCube(data, p, size, out int bodySize);
            Check(data, body, bodySize, 4);
            int bones = data[body], used = data[body + 1], weights = data[body + 2];
            if (used > bones || weights > 4 || 4 + used > bodySize)
                throw new InvalidDataException("Native skin header has unsupported counts.");
            return "GameCube skin: bones=" + bones + ", used bones=" + used +
                ", max weights per vertex=" + weights + ", native bytes=" + bodySize;
        }

        static string SectionName(int kind)
        {
            switch (kind)
            {
                case 9: return "Position";
                case 10: return "Normal";
                case 11: return "Color";
                case 13: return "UV0";
                case 14: return "UV1";
                default: return "Other";
            }
        }

        static string FixedAscii(byte[] data, int p, int size)
        {
            var text = new StringBuilder();
            for (int i = 0; i < size && data[p + i] != 0; i++)
            {
                int value = data[p + i];
                text.Append(value >= 32 && value < 127 ? (char)value : '?');
            }
            return text.ToString();
        }

        // RenderWare >= 3.3.0.2 GameCube texture header, big-endian native fields.
        // Outer chunk headers remain little-endian.
        public static string Texture(byte[] data, int p, int size, uint stamp)
        {
            Check(data, p, size, 104);
            if (BE(data, p) != 6)
                throw new InvalidDataException("Native texture platform is not GameCube.");
            uint version = (stamp & 0xFFFF0000u) == 0 ? stamp << 8 :
                (((stamp >> 14) & 0x3FF00u) + 0x30000u) | ((stamp >> 16) & 0x3Fu);
            if (version < 0x33002u)
                throw new InvalidDataException("Older native texture header layout is not yet supported.");
            int width = BE16(data, p + 92), height = BE16(data, p + 94);
            int depth = data[p + 96], levels = data[p + 97], format = data[p + 98];
            int paletteType = unchecked((sbyte)data[p + 99]);
            uint alpha = BE(data, p + 100);
            if (width < 1 || height < 1 || levels < 1 || levels > 16)
                throw new InvalidDataException("Native texture dimensions or mip count are invalid.");
            string label;
            int blockW, blockH, bits;
            switch (format)
            {
                case 0: label = "I4"; blockW = 8; blockH = 8; bits = 4; break;
                case 1: label = "I8"; blockW = 8; blockH = 4; bits = 8; break;
                case 2: label = "IA4"; blockW = 8; blockH = 4; bits = 8; break;
                case 3: label = "IA8"; blockW = 4; blockH = 4; bits = 16; break;
                case 4: label = "RGB565"; blockW = 4; blockH = 4; bits = 16; break;
                case 5: label = "RGB5A3"; blockW = 4; blockH = 4; bits = 16; break;
                case 6: label = "RGBA8"; blockW = 4; blockH = 4; bits = 32; break;
                case 8: label = "C4"; blockW = 8; blockH = 8; bits = 4; break;
                case 9: label = "C8"; blockW = 8; blockH = 4; bits = 8; break;
                case 14: label = "CMPR"; blockW = 8; blockH = 8; bits = 4; break;
                default: throw new InvalidDataException("Unrecognized native texture format " + format);
            }
            int paletteBytes = format == 8 ? 32 : format == 9 ? 512 : 0;
            int pixelField = 104 + paletteBytes;
            if (size < pixelField + 4) throw new InvalidDataException("Native texture palette or pixel length is truncated.");
            uint declared = BE(data, p + pixelField);
            if (declared > size - pixelField - 4)
                throw new InvalidDataException("Native pixel length exceeds Struct.");
            long expected = 0;
            for (int mip = 0; mip < levels; mip++)
            {
                int w = Math.Max(1, width >> mip), h = Math.Max(1, height >> mip);
                long aw = ((w + blockW - 1) / blockW) * (long)blockW;
                long ah = ((h + blockH - 1) / blockH) * (long)blockH;
                expected += aw * ah * bits / 8;
            }
            return "GameCube texture: name=" + FixedAscii(data, p + 24, 32) +
                ", mask=" + FixedAscii(data, p + 56, 32) + ", " + width + "x" + height +
                ", depth=" + depth + ", mip levels=" + levels + ", format=" + label +
                ", palette type=" + paletteType + ", alpha field=" + alpha +
                ", packed pixel bytes=" + declared + ", expected tiled bytes=" + expected +
                ", match=" + (expected == declared);
        }

        public static string Animation(byte[] data, int p, int size)
        {
            Check(data, p, size, 20);
            uint version = LE(data, p), type = LE(data, p + 4), frames = LE(data, p + 8);
            uint flags = LE(data, p + 12);
            float duration = BitConverter.ToSingle(BitConverter.GetBytes(LE(data, p + 16)), 0);
            if (float.IsNaN(duration) || float.IsInfinity(duration) || duration < 0)
                throw new InvalidDataException("Invalid animation duration.");
            bool exact=20L+36L*frames==size;
            string summary="Animation: version=0x" + version.ToString("X") + ", type=" + type +
                ", keyframes=" + frames + ", flags=0x" + flags.ToString("X") +
                ", duration=" + duration.ToString("R", CultureInfo.InvariantCulture) + " s" +
                (type == 1 ? ", 36-byte keyframe budget matches=" + exact : ", keyframe layout unverified");
            if(version==0x100&&type==1&&exact)
            {
                if(frames==0||frames>250000)
                    return summary+" | candidate record audit skipped (empty or above 250000 records).";
                return summary+" | "+AuditTypeOneRecords(data,p+20,(int)frames,duration);
            }
            return summary;
        }

        static bool Finite(float value) => !float.IsNaN(value)&&!float.IsInfinity(value);

        static float FloatLE(byte[] data,int p) => BitConverter.IsLittleEndian?
            BitConverter.ToSingle(data,p):BitConverter.ToSingle(BitConverter.GetBytes(LE(data,p)),0);

        // Candidate standard HAnim type-1 stream: time, quaternion, translation, previous link.
        // Inspect aggregate consistency only. Do not assume that a graph maps to DFF bone order.
        static string AuditTypeOneRecords(byte[] data,int start,int count,float duration)
        {
            var times=new float[count];
            var links=new uint[count];
            double tolerance=0.0001*Math.Max(1.0,duration);
            int timeValid=0,atZero=0,atEnd=0,unitQuat=0,finiteTranslations=0;
            for(int i=0;i<count;i++)
            {
                int p=start+i*36;
                float time=times[i]=FloatLE(data,p);
                if(Finite(time)&&time>=-tolerance&&time<=duration+tolerance)
                {
                    timeValid++;
                    if(Math.Abs(time)<=tolerance) atZero++;
                    if(Math.Abs((double)time-duration)<=tolerance) atEnd++;
                }
                double qNorm=0;
                bool qFinite=true;
                for(int j=0;j<4;j++)
                {
                    float q=FloatLE(data,p+4+4*j);
                    qFinite&=Finite(q);
                    qNorm+=(double)q*q;
                }
                if(qFinite&&Math.Abs(qNorm-1.0)<=0.02) unitQuat++;
                if(Finite(FloatLE(data,p+20))&&Finite(FloatLE(data,p+24))&&Finite(FloatLE(data,p+28)))
                    finiteTranslations++;
                links[i]=LE(data,p+32);
            }
            string header="candidate time-first records: time in duration="+timeValid+"/"+count+
                ", at zero="+atZero+", at end="+atEnd+", near-unit quaternions="+unitQuat+"/"+count+
                ", finite translations="+finiteTranslations+"/"+count;
            return header+" | "+AuditPreviousLinks(times,links,false,timeValid==count,tolerance)+
                " | "+AuditPreviousLinks(times,links,true,timeValid==count,tolerance)+
                (duration>2*tolerance && count%2==0 && timeValid==count && atZero==count/2 && atEnd==count/2
                    ? " | "+AuditEndpointPairs(times,links,duration,tolerance) : "")+
                " | Cycle counts are track candidates, not verified bone bindings.";
        }

        // Some streams have only start/end records, not closed predecessor cycles.
        // Check whether the end records point bijectively to start records; report
        // only aggregate evidence, without reconstructing a track or mapping a bone.
        static string AuditEndpointPairs(float[] times,uint[] raw,float duration,double tolerance)
        {
            int zeroSentinels=0, allOnesSentinels=0, endCount=0;
            int indexPairs=0,indexUnique=0,offsetPairs=0,offsetUnique=0;
            var indexSeen=new bool[raw.Length]; var offsetSeen=new bool[raw.Length];
            for(int i=0;i<raw.Length;i++)
            {
                if(Math.Abs(times[i])<=tolerance)
                {
                    if(raw[i]==0) zeroSentinels++;
                    if(raw[i]==uint.MaxValue) allOnesSentinels++;
                    continue;
                }
                if(Math.Abs((double)times[i]-duration)>tolerance) continue;
                endCount++;
                uint value=raw[i];
                if(value<(uint)raw.Length && Math.Abs(times[(int)value])<=tolerance)
                {
                    indexPairs++;
                    if(!indexSeen[(int)value]) { indexSeen[(int)value]=true; indexUnique++; }
                }
                if(value%36==0 && value/36<(uint)raw.Length && Math.Abs(times[(int)(value/36)])<=tolerance)
                {
                    offsetPairs++;
                    if(!offsetSeen[(int)(value/36)]) { offsetSeen[(int)(value/36)]=true; offsetUnique++; }
                }
            }
            return "endpoint-only candidate: end-to-start index="+indexPairs+"/"+endCount+" unique="+indexUnique+
                ", offset="+offsetPairs+"/"+endCount+" unique="+offsetUnique+
                ", start raw 0="+zeroSentinels+", start raw FFFFFFFF="+allOnesSentinels;
        }

        static string AuditPreviousLinks(float[] times,uint[] raw,bool byteOffsets,bool validTimes,double tolerance)
        {
            int count=raw.Length,inRange=0,unique=0;
            var previous=new int[count];
            var targetSeen=new bool[count];
            for(int i=0;i<count;i++)
            {
                uint value=raw[i];
                if(byteOffsets)
                {
                    if(value%36!=0) continue;
                    value/=36;
                }
                if(value>=(uint)count) continue;
                previous[i]=(int)value;
                inRange++;
                if(!targetSeen[(int)value]) { targetSeen[(int)value]=true; unique++; }
            }
            string summary=(byteOffsets?"36-byte offsets":"record indices")+": links in range="+inRange+"/"+count+
                ", unique predecessor targets="+unique;
            if(inRange!=count||unique!=count)
                return summary+", not a one-to-one link graph";

            var visited=new bool[count];
            int cycles=0,minKeys=count,maxKeys=0,nonchronological=0;
            for(int i=0;i<count;i++)
            {
                if(visited[i]) continue;
                int node=i,keys=0,wraps=0;
                float minTime=float.PositiveInfinity,maxTime=float.NegativeInfinity;
                do
                {
                    visited[node]=true;
                    keys++;
                    int prior=previous[node];
                    if(validTimes)
                    {
                        minTime=Math.Min(minTime,times[node]);
                        maxTime=Math.Max(maxTime,times[node]);
                        if(times[prior]>times[node]+tolerance) wraps++;
                    }
                    node=prior;
                }
                while(!visited[node]);
                cycles++;
                minKeys=Math.Min(minKeys,keys);
                maxKeys=Math.Max(maxKeys,keys);
                if(validTimes&&(wraps>1||(maxTime-minTime>tolerance&&wraps!=1))) nonchronological++;
            }
            return summary+", cycles="+cycles+", keys per cycle="+minKeys+".."+maxKeys+
                (validTimes?", nonchronological cycles="+nonchronological:", time validation unavailable");
        }

        public static string HAnim(byte[] data, int p, int size)
        {
            Check(data, p, size, 12);
            uint version = LE(data, p), id = LE(data, p + 4), nodes = LE(data, p + 8);
            if (nodes == 0) return "HAnim node id=" + id + ", version=0x" + version.ToString("X");
            Check(data, p, size, 20);
            if (20L + 12L * nodes > size) throw new InvalidDataException("HAnim hierarchy entries truncated.");
            return "HAnim hierarchy: root ID=" + id + ", nodes=" + nodes +
                ", flags=0x" + LE(data, p + 12).ToString("X") + ", key size=" + LE(data, p + 16);
        }
    }
}
