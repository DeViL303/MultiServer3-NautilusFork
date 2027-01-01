#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>Writes a posed <see cref="AvatarModel"/> as GLB: one mesh per part, with skin tone, hair colour, make-up and eye colour in the textures.</summary>
    internal static class AvatarExport
    {
        public static byte[] Glb(AvatarModel model, AvatarFile a, string name)
        {
            var scene = new ExportScene { Name = name };
            var textures = new Dictionary<(AvatarTexture, AvatarTexture, Vector3), int>();
            var materials = new Dictionary<(int, int, string), int>();
            Vector3 Rgb(int id) { var (r, g, b) = a.GetColour(id); return new Vector3(r, g, b) / 255f; }

            int Texture(string stem, AvatarTexture t, AvatarTexture alpha, Vector3 tint, bool grey)
            {
                var key = (t, alpha, tint);
                if (textures.TryGetValue(key, out int at)) return at;
                scene.Textures.Add(new ExportTexture { Name = stem, Ext = "png", Mime = "image/png", Bytes = ImageCodec.EncodePng(Paint(t, alpha, tint, grey)) });
                return textures[key] = scene.Textures.Count - 1;
            }

            var skin = SkinTint(model);
            var used = new Dictionary<string, int>();
            foreach (var m in model.Meshes)
            {
                if (m.Surface == AvatarSurface.EyeCover) continue;      // the wet shine over the eyes needs the game's shader
                string part = m.Surface.ToString();
                used[part] = used.TryGetValue(part, out int n) ? n + 1 : 1;
                if (n > 0) part += "_" + (n + 1);
                bool hair = m.Surface == AvatarSurface.Hair || m.Surface == AvatarSurface.FacialHair;
                bool cloth = m.Surface == AvatarSurface.Cloth, seeThrough = cloth && m.Blend != AvatarBlend.Solid && m.Blend != AvatarBlend.CutOut;
                var colour = m.OnlyGlows ? m.Glow : m.Surface == AvatarSurface.HeadSkin ? model.Skin.Head : m.Surface == AvatarSurface.Eye ? model.Skin.Eye : m.Colour;
                var tint = hair ? Rgb(m.Surface == AvatarSurface.Hair ? 82 : 91) : m.Surface == AvatarSurface.BodySkin ? skin : m.Surface == AvatarSurface.Lashes ? new Vector3(0.05f) : Vector3.One;
                int c = colour == null ? -1 : Texture(part + "_C", colour, cloth && m.Blend == AvatarBlend.Solid ? null : m.Alpha, tint, hair), nm = m.Normal == null ? -1 : Texture(part + "_N", m.Normal, null, Vector3.One, false);
                bool cut = cloth ? m.Blend == AvatarBlend.CutOut : m.CutOut || m.Alpha != null;
                string kind = m.OnlyGlows ? "emissive" : seeThrough ? "glass" : cut ? "alphatest" : "default";
                int glow = m.OnlyGlows ? c : -1;
                var (uvOffset, uvScale) = m.Animation?.At(0) ?? (Vector2.Zero, Vector2.One);      // a flipbook's first frame
                if (!materials.TryGetValue((c, nm, kind), out int mat))
                {
                    scene.Materials.Add(new ExportMaterial { Name = part, Kind = kind, AlphaRef = cloth && m.AlphaRef > 0 ? m.AlphaRef : 0.4, Emissive = glow < 0 ? (int?)null : glow, Colour = c < 0 ? (int?)null : c, Normal = nm < 0 ? (int?)null : nm });
                    materials[(c, nm, kind)] = mat = scene.Materials.Count - 1;
                }
                scene.Meshes.Add(new ExportMesh
                {
                    Name = part, Material = mat, Tris = m.Tris,
                    P = m.P.SelectMany(v => new[] { v.X, v.Y, v.Z }).ToArray(), N = m.N.SelectMany(v => new[] { v.X, v.Y, v.Z }).ToArray(), UV = m.UV.Select(v => v * uvScale + uvOffset).SelectMany(v => new[] { v.X, v.Y }).ToArray(),
                });
            }
            return HmExport.WriteGlb(scene);
        }

        /// <summary>The colour of the body's skin, for a picture's own numbers (not linear light).</summary>
        internal static Vector3 SkinTint(AvatarModel model)
        {
            var skin = model.Skin.BodyTint;
            return new Vector3((float)Math.Pow(skin.X, 1 / 2.2), (float)Math.Pow(skin.Y, 1 / 2.2), (float)Math.Pow(skin.Z, 1 / 2.2));
        }

        /// <summary>A texture as it looks on the avatar: coloured, and with the holes of its alpha map.</summary>
        internal static RgbaImage Paint(AvatarTexture t, AvatarTexture alpha, Vector3 tint, bool grey)
        {
            int w = t.Width, h = t.Height;
            var d = (byte[])t.Pixels.Clone();
            if (tint != Vector3.One)
                for (int i = 0; i < d.Length; i += 4)
                {
                    // the same sums as on screen, kept in the picture
                    float r = d[i], g = d[i + 1], b = d[i + 2];
                    if (grey) r = g = b = (r + g + b) / 3 * 1.54f;
                    d[i] = Clamp(r * tint.X); d[i + 1] = Clamp(g * tint.Y); d[i + 2] = Clamp(b * tint.Z);
                }
            if (alpha != null)
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++) d[(y * w + x) * 4 + 3] = alpha.Pixels[(y * alpha.Height / h * alpha.Width + x * alpha.Width / w) * 4];
            return new RgbaImage(w, h, d);
        }

        private static byte Clamp(float v) => (byte)Math.Max(0, Math.Min(255, v + 0.5f));
    }
}
