#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>The plain avatar as something to copy a rig from: all of its skin and clothes at the rest pose on the body's skeleton, with the joints' weights and the face's movements.</summary>
    internal sealed class RigBody
    {
        public sealed class Part
        {
            public AvatarSurface Surface;
            public Vector3[] P, N;
            public int[] Tris, J;
            public float[] W;
            public List<HmBlendShape> Shapes;
            public int[] HeadJ; public float[] HeadW;      // parts of the head: on the head's own skeleton
            public Vector3[] Fat, Thin;                    // to the heaviest and the thinnest body
        }
        public bool Female;
        public HmSkeletonFile Skeleton;
        public Vector3[] Joint;                     // where each joint is
        public HmSkeletonFile HeadSkeleton;
        public Vector3 HeadAt;                      // where the head's skeleton is in the body's
        public int[] EyeJoint = new int[2];         // left and right, on the head's skeleton
        public Vector3[] EyeAt = new Vector3[2];
        public readonly List<Part> Parts = new List<Part>();

        private static readonly Lazy<RigBody>[] Both = new[] { false, true }.Select(f => new Lazy<RigBody>(() => AvatarModel.RigBodyOf(f))).ToArray();
        public static RigBody Of(bool female) => Both[female ? 1 : 0].Value;

        public int Index(string joint) => Skeleton.IndexOf(HmCore.HashName(joint));
        public Vector3 At(string joint) => Joint[Index(joint)];
    }

    /// <summary>An imported model that the avatar's preview shows in place of the avatar.</summary>
    internal sealed class AvatarGuest
    {
        private readonly List<AvatarMesh> _meshes;
        private readonly Vector3 _face;
        private readonly float _size;
        public AvatarGuest(RigFit rig, List<RigFit.Fitted> parts) { _meshes = AvatarModel.Guests(rig, parts); _face = rig.FaceMiddle; _size = rig.FaceSize; }
        public void Pose(AvatarModel m, AvatarFile a, AvatarMotion motion, double time) => m.PoseGuests(a, _meshes, motion, time, _face, _size);
    }

    internal sealed partial class AvatarModel
    {
        internal static RigBody RigBodyOf(bool female)
        {
            var m = new AvatarModel(female, 1, 1, true);
            var a = new AvatarFile { Rig = female ? AvatarFile.FemaleRig : AvatarFile.MaleRig };
            m.Dress(a);
            m.Skin.Paint(a, false);
            var o = new RigBody { Female = female, Skeleton = m._body.File, Joint = HmSkeleton.BindWorld(m._body.File).Select(x => new Vector3((float)x[12], (float)x[13], (float)x[14])).ToArray() };
            m._separate = true;
            var own = m.Fixed(a, SuitLive.None);
            for (int i = 0; i < own.Count; i++)
            {
                var (p, from) = (own[i], m.Meshes[i]);
                Vector3[] Move(string name) { var d = new Vector3[p.P.Length]; var s = from.Shapes.FirstOrDefault(x => x.Name == HmCore.HashName(name)); if (s != null) for (int k = 0; k < s.Vertices.Length; k++) d[s.Vertices[k]] = new Vector3(s.Offsets[3 * k], s.Offsets[3 * k + 1], s.Offsets[3 * k + 2]); return d; }
                o.Parts.Add(new RigBody.Part { HeadJ = from.OnFaceSkeleton ? from.J : null, HeadW = from.OnFaceSkeleton ? from.W : null, Fat = Move("fatshape"), Thin = Move("thinshape"), Surface = Enum.Parse<AvatarSurface>(p.Part), P = p.P, N = p.N, Tris = p.Tris, J = p.J, W = p.W, Shapes = p.Shapes });
            }
            o.HeadSkeleton = m._face.File;
            var rest = HmSkeleton.BindWorld(m._face.File).Select(x => new Vector3((float)x[12], (float)x[13], (float)x[14])).ToArray();
            o.HeadAt = o.At("head") - rest[m._face.File.IndexOf(HeadJoint)];
            for (int e = 0; e < 2; e++) { o.EyeJoint[e] = m._face.File.IndexOf(e == 0 ? 0x2c1b109a : 0x162cb0fcu); o.EyeAt[e] = rest[o.EyeJoint[e]] + o.HeadAt; }
            return o;
        }
        private bool _separate;                      // RigBodyOf: leave the parts as they are

        /// <summary>An imported model on the avatar's skeleton, as something the preview can wear.</summary>
        internal static List<AvatarMesh> Guests(RigFit rig, List<RigFit.Fitted> parts) => parts.Select(f =>
        {
            var m = Looks(rig, f.From, f.P, f.N);
            m.J = f.J; m.W = f.W; m.Shapes = f.Shapes;
            if (f.Tris != null) m.Tris = f.Tris;
            m.StillP = new Vector3[f.P.Length]; m.StillN = new Vector3[f.P.Length];
            m.Weld = Weld(m.RestP);
            m.RestSmooth = Smooth(m.RestP, m.Tris, m.Weld);
            return m;
        }).ToList();

        /// <summary>The model as it is in its file, scaled by this much, for the rig editor.</summary>
        internal static List<AvatarMesh> Unposed(RigFit rig, float by) => rig.Parts.Where(p => p.Used).Select(p => { var m = Looks(rig, p, p.P.Select(v => v * by).ToArray(), p.N); m.P = m.RestP; m.N = m.RestN; return m; }).ToList();

        private static AvatarMesh Looks(RigFit rig, RigFit.Part part, Vector3[] p, Vector3[] n)
        {
            AvatarTexture Picture(int i)
            {
                if (i < 0 || i >= rig.Doc.Images.Count) return null;
                lock (rig.Pictures)
                {
                    if (rig.Pictures.TryGetValue(i, out var t)) return t;
                    var img = rig.Doc.Images[i].Rgba;
                    return rig.Pictures[i] = img == null ? null : new AvatarTexture(img.Width > 1024 || img.Height > 1024 ? Dds.Resize(img, Math.Min(1024, img.Width), Math.Min(1024, img.Height)) : img);
                }
            }
            var s = part.Source;
            var mat = s.Material >= 0 && s.Material < rig.Doc.Materials.Count ? rig.Doc.Materials[s.Material] : null;
            var colour = Picture(mat != null && mat.Textures.TryGetValue("colourMap", out int c) ? c : -1);
            if (colour == null && mat != null) colour = new AvatarTexture(RgbaImage.Solid(4, 4, mat.BaseColor.Select((v, k) => k == 3 ? (byte)255 : (byte)Math.Max(0, Math.Min(255, v * 255))).ToArray()));
            bool holes = mat != null && mat.AlphaMode != "OPAQUE" && colour != null && colour.HasHoles;
            return new AvatarMesh
            {
                Surface = AvatarSurface.Cloth, RestP = p, RestN = n, Tris = part.Tris, Shapes = new List<HmBlendShape>(), Colour = colour, CutOut = holes, Blend = holes ? AvatarBlend.CutOut : AvatarBlend.Solid, AlphaRef = 0.5f,
                UV = s.U.Select(u => new Vector2((float)u.U, (float)(rig.Doc.DefaultFlipV ? 1 - u.V : u.V))).ToArray(),
            };
        }

        /// <summary>The avatar's skeleton wearing nothing but these, standing or moving.</summary>
        internal void PoseGuests(AvatarFile a, List<AvatarMesh> guests, AvatarMotion motion, double time, Vector3? face = null, float size = 1)
        {
            Meshes = guests; _hideHead = true; _dressed = null;
            Pose(a, false);
            if (motion != null) Pose(a, false, motion, time);
            if (face != null && _body.WorldOf(HeadJoint) is { } head) FaceCentre = head.Translation + face.Value;
            Size = size;
        }
        internal void GuestsGone() { Meshes = new List<AvatarMesh>(); _dressed = null; _hideHead = false; }
    }
}
