#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// Turns avatar settings into joint positions and blend shape weights the way the game's head rig does (AvatarRigData). Each
    /// joint value is its rest value plus every setting's share; a setting pulls with one amount below 0 and another above.
    /// </summary>
    internal sealed class AvatarRig
    {
        private struct Pull { public int Setting; public float Below, Above; }

        private sealed class Channel
        {
            public char Kind;                       // r, t, s
            public uint Joint;
            public Vector3 Rest;
            public Quaternion Orientation = Quaternion.Identity;
            public readonly List<Pull>[] Pulls = { null, null, null };
            public bool FaceOnly;                   // moves in face animations only: eyes, jaw, tongue
        }

        /// <summary>What one face animation control does to a shape's weight or to one axis of a joint.</summary>
        private struct FaceMove { public char Kind; public uint Target; public int Axis; public (int How, float Amount)[] Parts; }

        private readonly Dictionary<uint, List<FaceMove>> _face = new Dictionary<uint, List<FaceMove>>();
        private static readonly string[] Hows = { "x+", "x-", "y+", "y-", "y+l", "y+r", "y-l", "y-r" };

        /// <summary>A control is a point between -1 and 1 both ways; for paired ones, x says how much goes to the left and to the right.</summary>
        private static float Share(int how, Vector2 at)
        {
            switch (how)
            {
                case 0: return Math.Max(at.X, 0);
                case 1: return Math.Max(-at.X, 0);
                case 2: return Math.Max(at.Y, 0);
                case 3: return Math.Max(-at.Y, 0);
                case 4: return Math.Min(1, Math.Max(at.Y, 0) * (1 - at.X));
                case 5: return Math.Min(1, Math.Max(at.Y, 0) * (1 + at.X));
                case 6: return Math.Min(1, Math.Max(-at.Y, 0) * (1 - at.X));
                default: return Math.Min(1, Math.Max(-at.Y, 0) * (1 + at.X));
            }
        }

        public struct JointPose { public Quaternion? Q; public Vector3? T, S; }

        private readonly List<Channel> _channels = new List<Channel>();
        private readonly List<(uint Shape, List<Pull> Pulls)> _shapes = new List<(uint, List<Pull>)>();

        private static readonly Lazy<AvatarRig> MaleRig = new Lazy<AvatarRig>(() => new AvatarRig("male")), FemaleRig = new Lazy<AvatarRig>(() => new AvatarRig("female"));
        public static AvatarRig For(bool female) => (female ? FemaleRig : MaleRig).Value;

        private static readonly uint FatShape = Home.HmCore.HashName("fatshape"), ThinShape = Home.HmCore.HashName("thinshape");

        private AvatarRig(string body)
        {
            float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
            Vector3 V(string s) { var p = s.Split(','); return new Vector3(F(p[0]), F(p[1]), F(p[2])); }
            List<Pull> Pulls(string[] p, int from)
            {
                var l = new List<Pull>();
                for (int i = from; i < p.Length; i++) { var x = p[i].Split(':'); l.Add(new Pull { Setting = int.Parse(x[0], CultureInfo.InvariantCulture), Below = F(x[1]), Above = F(x[2]) }); }
                return l;
            }
            bool mine = false;
            Channel last = null;
            foreach (string raw in AvatarRigData.Text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line[0] == '@') { mine = line == "@" + body; continue; }
                if (!mine) continue;
                string[] p = line.Split(' ');
                switch (p[0])
                {
                    case "r": case "t": case "s":
                        last = new Channel { Kind = p[0][0], Joint = Convert.ToUInt32(p[1], 16), Rest = V(p[2]) };
                        if (p.Length > 3 && p[3][0] == 'o') last.Orientation = Euler(V(p[3].Substring(1)));
                        last.FaceOnly = p[p.Length - 1] == "face";
                        _channels.Add(last);
                        break;
                    case "a":
                        // a control-hash target how:amount ...; target: b shape-hash, or r / t / s joint-hash .axis
                        uint control = Convert.ToUInt32(p[1], 16);
                        if (!_face.TryGetValue(control, out var moves)) _face[control] = moves = new List<FaceMove>();
                        var move = new FaceMove { Kind = p[2][0], Target = Convert.ToUInt32(p[2].Substring(1, 8), 16), Axis = p[2][0] == 'b' ? 0 : p[2][10] - 'x', Parts = new (int, float)[p.Length - 3] };
                        for (int i = 3; i < p.Length; i++) { var x = p[i].Split(':'); move.Parts[i - 3] = (Array.IndexOf(Hows, x[0]), F(x[1])); }
                        moves.Add(move);
                        break;
                    case "b": _shapes.Add((Convert.ToUInt32(p[1], 16), Pulls(p, 2))); break;
                    default: last.Pulls[p[0][0] - 'x'] = Pulls(p, 1); break;
                }
            }
        }

        /// <summary>Degrees about x, then y, then z.</summary>
        private static Quaternion Euler(Vector3 deg)
        {
            const float R = (float)(Math.PI / 180);
            return Quaternion.CreateFromAxisAngle(Vector3.UnitZ, deg.Z * R) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, deg.Y * R) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, deg.X * R);
        }

        /// <summary>more: what the Revamped EBOOT adds to some of the settings, or null.</summary>
        private static float Sum(List<Pull> pulls, AvatarFile a, Dictionary<int, float> more)
        {
            if (pulls == null) return 0;
            float sum = 0;
            foreach (var p in pulls) { float v = a.Get(p.Setting) / 100f; if (more != null && more.TryGetValue(p.Setting, out float extra)) v += extra; sum += v * (v < 0 ? p.Below : p.Above); }
            return sum;
        }

        private static float Sum(in FaceMove m, Vector2 at)
        {
            float sum = 0;
            foreach (var (how, amount) in m.Parts) sum += Share(how, at) * amount;
            return sum;
        }

        /// <summary>face: the face animation's controls, or null for a still face.</summary>
        public Dictionary<uint, JointPose> Joints(AvatarFile a, Dictionary<uint, Vector2> face = null, AvatarExtras.Effect effect = null)
        {
            Dictionary<(char, uint), Vector3> more = null;
            if (face != null)
            {
                more = new Dictionary<(char, uint), Vector3>();
                foreach (var c in face)
                    if (_face.TryGetValue(c.Key, out var moves))
                        foreach (var m in moves)
                        {
                            if (m.Kind == 'b') continue;
                            float w = Sum(m, c.Value);
                            more.TryGetValue((m.Kind, m.Target), out var v);
                            if (m.Axis == 0) v.X += w; else if (m.Axis == 1) v.Y += w; else v.Z += w;
                            more[(m.Kind, m.Target)] = v;
                        }
            }
            var d = new Dictionary<uint, JointPose>();
            foreach (var c in _channels)
            {
                if (c.FaceOnly && more == null) continue;
                var v = c.Rest + new Vector3(Sum(c.Pulls[0], a, effect?.Rig), Sum(c.Pulls[1], a, effect?.Rig), Sum(c.Pulls[2], a, effect?.Rig));
                if (more != null && more.TryGetValue((c.Kind, c.Joint), out var extra)) v += extra;
                d.TryGetValue(c.Joint, out var j);
                if (c.Kind == 'r') j.Q = c.Orientation * Euler(v);
                else if (c.Kind == 't') j.T = v;
                else j.S = v;
                d[c.Joint] = j;
            }
            return d;
        }

        public Dictionary<uint, float> Shapes(AvatarFile a, Dictionary<uint, Vector2> face = null, AvatarExtras.Effect effect = null)
        {
            var d = new Dictionary<uint, float>();
            foreach (var (shape, pulls) in _shapes) { float w = Sum(pulls, a, effect?.Rig); if (Math.Abs(w) > 1e-4f) d[shape] = w; }
            float build = a.Get(9) / 100f;      // Hub::Actor::SetFatness
            if (build > 0) d[FatShape] = build;
            else if (build < 0) d[ThinShape] = -build;
            if (effect != null) AvatarBust.Weights(effect, d);
            if (face != null)
                foreach (var c in face)
                    if (_face.TryGetValue(c.Key, out var moves))
                        foreach (var m in moves)
                        {
                            float w = m.Kind == 'b' ? Sum(m, c.Value) : 0;
                            if (Math.Abs(w) < 1e-4f) continue;
                            d.TryGetValue(m.Target, out float under);
                            d[m.Target] = under + w;
                        }
            return d;
        }

        /// <summary>Which shape each face control moves, and by which part of it (Share).</summary>
        public List<(uint Control, int How, uint Shape)> FaceShapes() => _face.SelectMany(c => c.Value.Where(m => m.Kind == 'b').SelectMany(m => m.Parts.Where(p => p.Amount > 0).Select(p => (c.Key, p.How, m.Target)))).ToList();

        /// <summary>The shapes that face animations move (the others belong to the face settings).</summary>
        public HashSet<uint> AnimatedShapes() => new HashSet<uint>(_face.Values.SelectMany(l => l).Where(m => m.Kind == 'b').Select(m => m.Target));

        /// <summary>
        /// Every way of a face control that turns a joint and also moves shapes: the control at its end, and how much of each shape goes with it there
        /// and at the other end. A model without the face's joints can have the joint's movement in those shapes (AvatarSuit.cs).
        /// </summary>
        public List<(Dictionary<uint, Vector2> At, List<(uint Shape, float Here, float Opposite)> Shapes)> JointMoves()
        {
            var o = new List<(Dictionary<uint, Vector2>, List<(uint, float, float)>)>();
            foreach (var c in _face)
            {
                if (c.Value.All(m => m.Kind == 'b')) continue;
                foreach (var end in new[] { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY })
                {
                    if (!c.Value.Any(m => m.Kind != 'b' && Sum(m, end) != 0)) continue;
                    var shapes = c.Value.Where(m => m.Kind == 'b').Select(m => (m.Target, Sum(m, end), Sum(m, -end))).Where(s => s.Item2 > 0).ToList();
                    if (shapes.Count > 0) o.Add((new Dictionary<uint, Vector2> { [c.Key] = end }, shapes));
                }
            }
            return o;
        }

        /// <summary>The whole avatar's scale for its height setting (at most 5% either way).</summary>
        public static float HeightScale(AvatarFile a) => 1 + 0.05f * Math.Max(-1, Math.Min(1, a.Get(10) / 100f));
    }
}
