#nullable disable
using System;
using System.Collections.Generic;
using System.Numerics;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// Moving textures, as the game does them (Model::CalcMaterials, UVScrollAnim, UVFrameAnim): a material's extra attributes either
    /// scroll its texture at a steady speed, or show one cell of a grid of frames after the other. Scrolling wins when both are there.
    /// </summary>
    public sealed class UvAnimation
    {
        private static readonly uint ScrollUId = HmCore.HashName("textureScrollU"), ScrollVId = HmCore.HashName("textureScrollV"), FpsId = HmCore.HashName("frameAnimFPS"),
            OffsetId = HmCore.HashName("frameAnimOffset"), NumXId = HmCore.HashName("frameAnimNumX"), NumYId = HmCore.HashName("frameAnimNumY");
        private const uint CountId = 0x95104209;       // number of frames; its name isn't known

        public float ScrollU, ScrollV;      // textures a second
        public float Fps, Start;            // frames a second, first frame
        public int Columns = 4, Rows = 4, Count;

        /// <summary>The animation in a material's extra attributes, or null.</summary>
        public static UvAnimation From(IEnumerable<(uint Hash, uint Value)> extra)
        {
            if (extra == null) return null;
            var v = new Dictionary<uint, float>();
            foreach (var (h, bits) in extra) { float f = BitConverter.Int32BitsToSingle(unchecked((int)bits)); if (!float.IsNaN(f) && !float.IsInfinity(f)) v[h] = f; }
            float Get(uint id, float other) => v.TryGetValue(id, out float f) ? f : other;
            var a = new UvAnimation { ScrollU = Get(ScrollUId, 0), ScrollV = Get(ScrollVId, 0) };
            if (a.ScrollU != 0 || a.ScrollV != 0) return a;
            a.Fps = Get(FpsId, 0);
            if (a.Fps == 0) return null;
            a.Start = Get(OffsetId, 0);
            a.Columns = Math.Max(1, (int)Get(NumXId, 4));
            a.Rows = Math.Max(1, (int)Get(NumYId, 4));
            a.Count = (int)Get(CountId, 0);
            if (a.Count <= 0) a.Count = a.Columns * a.Rows;
            return a;
        }

        /// <summary>Where the texture is at a time in seconds: uv * Scale + Offset.</summary>
        public (Vector2 Offset, Vector2 Scale) At(double time)
        {
            if (Fps == 0) return (new Vector2((float)(time * ScrollU % 1), (float)(time * ScrollV % 1)), Vector2.One);
            long i = (long)(time * Fps + Start) % Count;
            if (i < 0) i += Count;
            var scale = new Vector2(1f / Columns, 1f / Rows);
            return (new Vector2(i % Columns * scale.X, i / Columns * scale.Y), scale);
        }

        public override string ToString() => Fps == 0 ? $"scrolls {ScrollU:0.###}, {ScrollV:0.###} a second" : $"{Count} frames ({Columns} x {Rows}) at {Fps:0.##} a second";
    }

    /// <summary>How a surface is laid over what is behind it (Material::BlendMode, from the material's flags and blend factors).</summary>
    internal enum AvatarBlend { Solid, CutOut, Alpha, Add, AddAlpha, AlphaReady, Multiply }

    internal static class AvatarMaterial
    {
        public static readonly uint Colour = HmCore.HashName("colourMap"), Normal = HmCore.HashName("normalMap"), Alpha = HmCore.HashName("alphaMap"), Emissive = HmCore.HashName("emissiveMap"), Specular = HmCore.HashName("specularMap");
        private static readonly uint Env = HmCore.HashName("envMap"), Reflect = HmCore.HashName("reflectMap");
        /// <summary>Mirrors its surroundings.</summary>
        public static bool Reflects(HmMaterial m) => m.Textures.Exists(t => t.Slot == Env || t.Slot == Reflect);
        public static readonly uint HairType = HmCore.HashName("hair"), SkinType = HmCore.HashName("skin"), EmissiveType = HmCore.HashName("emissive"), GlassType = HmCore.HashName("glass");
        private const uint GlassType2 = 0x7F05531A;

        public static bool IsGlass(uint type) => type == GlassType || type == GlassType2;

        public static AvatarBlend BlendOf(HmMaterial m)
        {
            if ((m.Flags & 1) == 0) return (m.Flags & 2) != 0 ? AvatarBlend.CutOut : AvatarBlend.Solid;
            switch (m.BlendSrc)
            {
                case 0x302: return m.BlendDst == 1 ? AvatarBlend.AddAlpha : AvatarBlend.Alpha;
                case 1: return m.BlendDst == 1 ? AvatarBlend.Add : m.BlendDst == 0x303 ? AvatarBlend.AlphaReady : AvatarBlend.Alpha;
                case 0x306: return m.BlendDst == 0 ? AvatarBlend.Multiply : AvatarBlend.Alpha;
                case 0: return m.BlendDst == 0x300 ? AvatarBlend.Multiply : AvatarBlend.Alpha;
                default: return AvatarBlend.Alpha;
            }
        }
    }

    /// <summary>One texture that OBJECT.XML gives a material: found by material type, shading group and map name (0 = any).</summary>
    internal struct AvatarOverride
    {
        public uint Type, Group, Slot;
        public string File;         // or, for a texture the game paints itself, Generated's name
        public string Generated;
    }
}
