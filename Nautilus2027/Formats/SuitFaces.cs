#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// The movement of a face in an animation from another program, for the avatar: how much of each face shape there is over time, and the turns of the eye and jaw bones, become the face
    /// controls that Home's own face animations move (AvatarRigData has what each does). What the file doesn't move goes on as in Home's own idle face; Home adds the blinking by itself.
    /// </summary>
    internal static class ForeignFaces
    {
        private const uint LookControl = 0xa4a512b3;       // both eyes: x to the avatar's left, y up; 25 degrees at the end

        /// <summary>What Home's movements are made of in this file, and whether its left and right are the other way round.</summary>
        internal sealed class Names { public Dictionary<string, List<string>> Of = new Dictionary<string, List<string>>(); public bool Swapped; }

        public static bool Moves(HmAnimClip c) => c?.Shapes != null && c.Shapes.Values.Any(s => s.Moves);

        /// <summary>
        /// Some programs write the face as an animation of its own beside the body's, and another one for the teeth or the lashes: they are put together again when they are equally
        /// long and have the same name, or when there is only one body they can belong to.
        /// </summary>
        public static void Join(GltfAnimDoc doc)
        {
            string Plain(string n) => Regex.Replace((n ?? "").Split('|').FirstOrDefault(p => p.Trim().Length > 0) ?? "", @"([._ ]?\d+|key|shape_?keys?|action|face|[._ ])+$", "", RegexOptions.IgnoreCase).ToLowerInvariant();
            bool Long(HmAnimClip a, HmAnimClip b) => Math.Abs(a.Duration - b.Duration) < 0.05f + 0.02f * a.Duration;
            void Into(HmAnimClip to, HmAnimClip from) { to.Shapes ??= new Dictionary<string, ShapeCurve>(); foreach (var s in from.Shapes) ShapeCurve.Add(to.Shapes, s.Key, s.Value); }
            foreach (var f in doc.FaceOnly.ToList())
            {
                var body = doc.Clips.Where(c => Long(c.Clip, f.Clip) && Plain(c.Name) == Plain(f.Name)).Select(c => c.Clip).FirstOrDefault() ?? (doc.Clips.Count == 1 && Long(doc.Clips[0].Clip, f.Clip) ? doc.Clips[0].Clip : null);
                if (body == null) continue;
                Into(body, f.Clip); doc.FaceOnly.Remove(f);
            }
            for (int i = 0; i < doc.FaceOnly.Count; i++)
                for (int k = doc.FaceOnly.Count - 1; k > i; k--)
                    if (Long(doc.FaceOnly[i].Clip, doc.FaceOnly[k].Clip) && Plain(doc.FaceOnly[i].Name) == Plain(doc.FaceOnly[k].Name)) { Into(doc.FaceOnly[i].Clip, doc.FaceOnly[k].Clip); doc.FaceOnly.RemoveAt(k); }
        }

        /// <summary>null when the shapes that the file moves are none that Home has.</summary>
        public static Names Read(string file, IEnumerable<HmAnimClip> clips)
        {
            var moved = new HashSet<string>(clips.Where(c => c.Shapes != null).SelectMany(c => c.Shapes.Keys));
            if (moved.Count == 0) return null;
            var parts = ModelConverter.LoadSource(file).Collect("full");
            var names = new Names();
            names.Of = FaceNames.Sources(parts, out names.Swapped);
            foreach (string k in names.Of.Keys.ToList()) { names.Of[k] = names.Of[k].Where(moved.Contains).ToList(); if (names.Of[k].Count == 0) names.Of.Remove(k); }
            return names.Of.Count > 0 || moved.Any(m => Look(m) != null) ? names : null;
        }

        /// <summary>Which way a shape turns an eye: ARKit's eyeLookOutLeft and the like, VRM's lookLeft. Left is the avatar's left.</summary>
        private static (float X, float Y, char Eye)? Look(string shape)
        {
            var m = Regex.Match(Regex.Replace(shape, "[^A-Za-z]", "").ToLowerInvariant(), "^(?:.*?)(?:eyes?)?look(in|out|up|down|left|right)(left|right|l|r)?$");
            if (!m.Success) return null;
            char eye = m.Groups[2].Success ? m.Groups[2].Value[0] : ' ';
            switch (m.Groups[1].Value)
            {
                case "up": return (0, 1, eye);
                case "down": return (0, -1, eye);
                case "left": return (1, 0, eye);
                case "right": return (-1, 0, eye);
                default: return eye == ' ' ? null : ((float, float, char)?)(m.Groups[1].Value == "out" == (eye == 'l') ? 1 : -1, 0, eye);
            }
        }

        /// <summary>The face animation that goes with a clip, as an ANI; null when nothing in its face moves.</summary>
        public static byte[] Ani(HmAnimClip clip, HmSkeletonFile bones, Names names, bool female, float length)
        {
            var wanted = new Dictionary<uint, Func<double, float>>();
            ShapeCurve C(string n) => clip.Shapes.TryGetValue(n, out var c) ? c : null;
            if (names != null && clip.Shapes != null)
                foreach (var kv in names.Of)
                {
                    var from = kv.Value.Select(C).Where(c => c != null).ToList();
                    if (from.Count > 0) wanted[HmCore.HashName(kv.Key)] = t => Math.Min(1, Math.Max(0, (float)from.Average(c => c.At(t))));
                }
            // where the eyes look
            var looks = clip.Shapes?.Where(s => s.Value.Moves).Select(s => (Way: Look(s.Key), Curve: s.Value)).Where(s => s.Way != null).ToList();
            Func<double, Vector2> look = null;
            if (looks != null && looks.Count > 0)
            {
                int eyes = Math.Max(1, looks.Select(l => l.Way.Value.Eye).Distinct().Count());
                look = t => { var v = Vector2.Zero; foreach (var (way, c) in looks) v += new Vector2(names?.Swapped == true ? -way.Value.X : way.Value.X, way.Value.Y) * (float)c.At(t) / eyes; return v; };
            }
            var (eyeBones, jawBone) = ByBones(clip, bones);
            look ??= eyeBones;
            uint open = HmCore.HashName("jawopen");
            if (jawBone != null && !wanted.ContainsKey(open)) wanted[open] = jawBone;
            if (wanted.Count == 0 && look == null) return null;

            // what goes on under it
            byte[] idle = SuitAnimations.OwnFile(female, female ? "F_NS_STA_F_01" : "F_NS_STA_M_01");
            if (idle == null) return null;
            var under = HmAnimation.Read(idle);
            var rules = AvatarRig.For(female).FaceShapes();
            const double Fps = 30;
            int frames = Math.Max(2, (int)Math.Round(length * Fps) + 1);
            double step = length / (frames - 1.0);
            var made = new HmAnimClip { Duration = length };
            foreach (var own in under.Items)
            {
                var mine = rules.Where(r => r.Control == own.Hash && wanted.ContainsKey(r.Shape)).Select(r => (r.How, Of: wanted[r.Shape])).ToList();
                Func<double, Vector2> at;
                if (own.Hash == LookControl && look != null) at = look;
                else if (own.Hash != LookControl && mine.Count > 0)
                    at = t =>
                    {
                        float W(int how) { float w = 0; foreach (var m in mine) if (m.How == how) w = Math.Max(w, m.Of(t)); return w; }
                        var v = new Vector2(W(0) - W(1), W(2) - W(3));
                        // a pair is one point: y says how much, x how it is shared out between right and left
                        float r = W(4) - W(6), l = W(5) - W(7);
                        if (r * l < 0) { if (Math.Abs(r) > Math.Abs(l)) l = 0; else r = 0; }
                        if (Math.Abs(r + l) > 1e-4f) v = new Vector2((l - r) / (l + r), (l + r) / 2);
                        return v;
                    };
                else
                {
                    var c = own.Get(HmAnimation.HTranslate);
                    at = c == null ? (Func<double, Vector2>)(t => Vector2.Zero) : t => { var v = c.Evaluate(under.Duration > 0 ? t % under.Duration : 0); return new Vector2((float)v[0], (float)v[1]); };
                }
                var p = Enumerable.Range(0, frames).Select(n => Vector2.Clamp(at(n * step), -Vector2.One, Vector2.One)).ToArray();
                var ch = new AniChannel { Name = HmAnimation.HTranslate };
                if (p.All(v => Vector2.Distance(v, p[0]) < 0.004f)) ch.Constant = new double[] { p[0].X, p[0].Y, 0, 0 };
                else
                    for (int n = 0; n < frames; n++)
                    {
                        int a = Math.Max(0, n - 1), b = Math.Min(frames - 1, n + 1);
                        var g = (p[b] - p[a]) / (float)((b - a) * step);
                        ch.Keys.Add(new AniKey { T = n * step, V = new double[] { p[n].X, p[n].Y, 0, 0 }, G = new double[] { g.X, g.Y, 0, 0 } });
                    }
                var item = new AniItem { Hash = own.Hash };
                item.Channels.Add(ch);
                made.Items.Add(item);
            }
            AniKeyReducer.Reduce(made, 2);
            return HmAnimation.Write(made, HmAnimation.AniEncoding.Packed);
        }

        /// <summary>Faces that are moved by bones: where both eyes look, and how far the jaw is open.</summary>
        private static (Func<double, Vector2> Eyes, Func<double, float> Jaw) ByBones(HmAnimClip clip, HmSkeletonFile bones)
        {
            if (bones == null || clip.Items.Count == 0) return (null, null);
            var kinds = BoneNames.Of(bones.Joints.Select(j => j.Label ?? j.Name).ToList(), bones.Joints.Select(j => (int)j.Parent).ToList());
            Quaternion Q(double[] q) => Quaternion.Normalize(new Quaternion((float)q[0], (float)q[1], (float)q[2], (float)q[3]));
            var world = new Quaternion[bones.Joints.Count]; var at = new Vector3[world.Length];
            for (int i = 0; i < world.Length; i++)
            {
                var j = bones.Joints[i]; var t = new Vector3((float)j.T[0], (float)j.T[1], (float)j.T[2]);
                world[i] = j.Parent < 0 ? Q(j.Q) : Quaternion.Normalize(world[j.Parent] * Q(j.Q)); at[i] = j.Parent < 0 ? t : at[j.Parent] + Vector3.Transform(t, world[j.Parent]);
            }
            int First(BodyBone b, char s) => Array.FindIndex(kinds, k => k.Bone == b && (s == '*' || k.Side == s));
            int la = First(BodyBone.UpperArm, 'l'), ra = First(BodyBone.UpperArm, 'r'), head = First(BodyBone.Head, '*'), neck = First(BodyBone.Neck, '*');
            if (la < 0 || ra < 0 || head < 0 || neck < 0) return (null, null);
            Vector3 left = Vector3.Normalize(at[la] - at[ra]), up = at[head] - at[neck]; up = Vector3.Normalize(up - left * Vector3.Dot(up, left)); var ahead = Vector3.Cross(left, up);
            // the turn of a bone against the one it hangs on, seen from the front of the body
            Func<double, Vector2> Turn(int i)
            {
                if (i < 0) return null;
                var j = bones.Joints[i]; var c = clip.Item(j.Hash)?.Get(HmAnimation.HRotate);
                if (c == null || c.IsConstant) return null;
                var on = j.Parent < 0 ? Quaternion.Identity : world[j.Parent]; var rest = world[i];
                return t =>
                {
                    var way = Vector3.Transform(ahead, Quaternion.Normalize(on * Q(c.Evaluate(t)) * Quaternion.Conjugate(rest)));
                    return new Vector2((float)Math.Atan2(Vector3.Dot(way, left), Vector3.Dot(way, ahead)), (float)Math.Asin(Math.Max(-1, Math.Min(1, Vector3.Dot(way, up))))) * (float)(180 / Math.PI);
                };
            }
            var eyes = new[] { Turn(First(BodyBone.Eye, 'l')), Turn(First(BodyBone.Eye, 'r')) }.Where(e => e != null).ToList();
            var jaw = Turn(First(BodyBone.Jaw, '*'));
            return (eyes.Count == 0 ? null : t => eyes.Aggregate(Vector2.Zero, (v, e) => v + e(t)) / (eyes.Count * 25f), jaw == null ? null : t => Math.Max(0, Math.Min(1, -jaw(t).Y / 22f)));
        }

        /// <summary>Home's idle body for a clip that only has a face: it goes round a whole number of times, so both start again together.</summary>
        public static HmAnimClip Still(bool female, float length)
        {
            byte[] d = SuitAnimations.OwnFile(female, female ? "NS_STA_F_01" : "NS_STA_M_01");
            if (d == null) return null;
            var c = HmAnimation.Read(d);
            double rounds = Math.Max(1, Math.Round(length / c.Duration)), fast = rounds * c.Duration / length;
            int frames = Math.Max(2, (int)Math.Round(length * 30) + 1);
            double step = length / (frames - 1.0);
            foreach (var ch in c.Items.SelectMany(i => i.Channels).Where(x => !x.IsConstant))
            {
                var v = Enumerable.Range(0, frames).Select(n => ch.Evaluate(n == frames - 1 ? c.Duration : n * step * fast % c.Duration)).ToArray();
                if (ch.Name == HmAnimation.HRotate) for (int n = 1; n < frames; n++) if (v[n].Zip(v[n - 1], (a, b) => a * b).Sum() < 0) v[n] = v[n].Select(x => -x).ToArray();
                ch.Keys = v.Select((x, n) => { int a = Math.Max(0, n - 1), b = Math.Min(frames - 1, n + 1); return new AniKey { T = n * step, V = x, G = x.Select((_, k) => (v[b][k] - v[a][k]) / ((b - a) * step)).ToArray() }; }).ToList();
            }
            c.Duration = length; c.Locomotion = null; c.HasLocomotion = false;
            AniKeyReducer.Reduce(c, 2);
            return c;
        }
    }
}
