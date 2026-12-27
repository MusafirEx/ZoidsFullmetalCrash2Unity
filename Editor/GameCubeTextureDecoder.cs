using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace MusafirEx.ZoidsFullmetalCrash2Unity
{
    public static class GameCubeTextureDecoder
    {
        public sealed class Image
        {
            public string Name;
            public int Width, Height;
            public bool HasAlpha;
            public Color32[] Pixels; // Unity bottom-up row order.
            public Texture2D CreateTexture()
            {
                var t = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
                t.name = Name;
                t.SetPixels32(Pixels);
                t.Apply(false);
                return t;
            }
        }

        static byte Expand(int v, int max) => (byte)((v * 255 + max/2) / max);
        static Color32 PaletteColor(int v, int type)
        {
            switch (type)
            {
                case 1: return new Color32(Expand((v>>11)&31,31), Expand((v>>5)&63,63), Expand(v&31,31), 255);
                case 2:
                    if ((v & 0x8000) != 0)
                        return new Color32(Expand((v>>10)&31,31), Expand((v>>5)&31,31), Expand(v&31,31),255);
                    return new Color32(Expand((v>>8)&15,15), Expand((v>>4)&15,15), Expand(v&15,15), Expand((v>>12)&7,7));
                default: throw new InvalidDataException("Only RGB565 and RGB5A3 palettes are currently supported.");
            }
        }

        public static List<Image> Decode(byte[] data)
        {
            var r = new RwImportReader(data);
            var root = r.Root(0x16);
            var header = r.First(root, 1);
            r.Need(header.Start,4,header.End);
            int count = data[header.Start] | (data[header.Start+1]<<8);
            var images = new List<Image>();
            long totalPixels = 0;
            foreach (var child in r.Children(root))
            {
                if (child.Type != 0x15) continue;
                var s = r.First(child, 1);
                int p = s.Start;
                GameCubeNativeMetadata.Texture(data,p,s.Size,s.Stamp);
                int w=r.U16(p+92,s.End), h=r.U16(p+94,s.End);
                int levels=data[p+97], fmt=data[p+98], paletteType=unchecked((sbyte)data[p+99]);
                bool indexed=fmt==8||fmt==9, direct=fmt==4||fmt==5;
                if(!indexed&&!direct)
                    throw new InvalidDataException("Only GameCube C4, C8, RGB565 and RGB5A3 textures are supported.");
                if(direct&&(data[p+96]!=16||paletteType!=-1))
                    throw new InvalidDataException("Direct 16-bit GameCube texture has inconsistent depth or palette fields.");
                totalPixels += (long)w*h;
                if (w>4096 || h>4096 || totalPixels>16777216) throw new InvalidDataException("Texture decode pixel limit exceeded.");
                int entries=fmt==8?16:fmt==9?256:0;
                int bw=indexed?8:4,bh=fmt==8?8:4;
                var palette=new Color32[entries];
                for(int i=0;i<entries;i++) palette[i]=PaletteColor(r.U16(p+104+2*i,s.End),paletteType);
                int sizeAt=p+104+entries*2, payload=sizeAt+4, bytes=r.Int(sizeAt,false,s.End);
                long mipBytes=0;
                for(int i=0;i<levels;i++)
                {
                    int mw=Math.Max(1,w>>i),mh=Math.Max(1,h>>i);
                    mipBytes+=((mw+bw-1)/bw)*(long)((mh+bh-1)/bh)*32;
                }
                if(mipBytes!=bytes) throw new InvalidDataException("Tiled mip byte budget mismatch.");
                r.Need(payload,bytes,s.End);
                var colors=new Color32[w*h];
                int t=payload;
                for(int y=0;y<h;y+=bh)
                    for(int x=0;x<w;x+=bw)
                    {
                        for(int dy=0;dy<bh;dy++)
                            for(int dx=0;dx<bw;dx++)
                            {
                                int i=dy*bw+dx;
                                if(x+dx>=w||y+dy>=h) continue;
                                Color32 color;
                                if(direct)
                                {
                                    // Each 4×4 tile contains 16 big-endian color words.
                                    // RGB565/RGB5A3 use the same color encodings as their TLUT counterparts.
                                    int value=(data[t+2*i]<<8)|data[t+2*i+1];
                                    color=PaletteColor(value,fmt==4?1:2);
                                }
                                else
                                {
                                    int index=fmt==9?data[t+i]:((data[t+i/2]>>((i%2==0)?4:0))&15);
                                    color=palette[index];
                                }
                                colors[(h-1-y-dy)*w+x+dx]=color;
                            }
                        t+=32;
                    }
                images.Add(new Image { Name=r.Name(p+24,32,s.End),Width=w,Height=h,
                    HasAlpha=r.U32(p+100,false,s.End)!=0,Pixels=colors });
            }
            if(images.Count!=count) throw new InvalidDataException("Texture dictionary count mismatch.");
            return images;
        }
    }
}
