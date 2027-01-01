#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>One line of the animation lists: what the game plays for an emote, a dance, a pose, a mood ...</summary>
    internal sealed class AvatarMove
    {
        public bool IsFace;
        public string Group, Name;
        public bool Loop;                       // goes on until something else is chosen; otherwise it plays once and rests a moment
        public string[] Clips, Intro;           // played on top of each other; Intro comes first, once
        public string FaceClip, FaceIntro;      // the face the game puts with it
        public string Key => Group + "|" + Name;
    }

    /// <summary>
    /// The game's own avatar animations: dependencies\avatar\animations\male.zip and female.zip, the .ANI files of the two rig objects
    /// (00000000-00000000-00000010-00000000 and -00000001) with index.tsv, made from their repertoire and emote lists.
    /// </summary>
    internal sealed class AvatarAnimations
    {
        /// <summary>A clip with its joints (or face controls) by name.</summary>
        internal sealed class Clip
        {
            public float Duration;
            public Dictionary<uint, AniItem> Items = new Dictionary<uint, AniItem>();
        }

        private static readonly Lazy<AvatarAnimations>[] All = new[] { false, true }.Select(f => new Lazy<AvatarAnimations>(() => new AvatarAnimations(f))).ToArray();
        public static AvatarAnimations For(bool female) => All[female ? 1 : 0].Value;

        public readonly List<AvatarMove> Body = new List<AvatarMove>(), Face = new List<AvatarMove>();
        private readonly string _path;
        private readonly Dictionary<string, Clip> _clips = new Dictionary<string, Clip>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Standing and sitting around, and the face that goes with it.</summary>
        public readonly string Idle, IdleFace;

        private AvatarAnimations(bool female)
        {
            _path = Path.Combine(AvatarClothing.DataFolder, "animations", female ? "female.zip" : "male.zip");
            string x = female ? "F" : "M";
            Idle = $"NS_STA_{x}_01"; IdleFace = $"F_NS_STA_{x}_01";
            try
            {
                byte[] index = Read("index.tsv");
                if (index == null) return;
                foreach (string line in Encoding.UTF8.GetString(index).Split('\n'))
                {
                    string[] p = line.TrimEnd('\r').Split('\t');
                    if (p.Length < 5) continue;
                    // the lower body first: the upper body's clip has the last word on what both have
                    string[] Files(string s) => s.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries).OrderBy(c => c.EndsWith("_LB", StringComparison.Ordinal) ? 0 : 1).ToArray();
                    string At(int i) => i < p.Length && p[i].Length > 0 ? p[i] : null;
                    (p[0] == "face" ? Face : Body).Add(new AvatarMove { IsFace = p[0] == "face", Group = p[1], Name = p[2], Loop = p[3] == "loop", Clips = Files(p[4]), Intro = Files(At(5) ?? ""), FaceClip = At(6), FaceIntro = At(7) });
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { DebugLog.Error("Avatar animations", _path, ex); }
        }

        private byte[] Read(string name)
        {
            if (!File.Exists(_path)) return null;
            using (var z = ZipFile.OpenRead(_path))
            {
                var e = z.GetEntry(name);
                if (e == null) return null;
                using (var s = e.Open()) using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
            }
        }

        private static Clip Make(byte[] ani)
        {
            var a = HmAnimation.Read(ani);
            var c = new Clip { Duration = Math.Max(0.05f, a.Duration) };
            foreach (var i in a.Items) c.Items[i.Hash] = i;
            return c;
        }

        private int _put;
        /// <summary>Takes in a clip that isn't the game's own, for the preview, and gives the name to use for it.</summary>
        public string Put(byte[] ani)
        {
            if (ani == null) return null;
            var c = Make(ani);
            lock (_clips) { string name = "~" + ++_put % 200; _clips[name] = c; return name; }
        }

        /// <summary>A clip by its file name without .ANI, or null.</summary>
        public Clip Get(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            lock (_clips)
            {
                if (_clips.TryGetValue(name, out var c)) return c;
                try
                {
                    byte[] d = Read(name + ".ANI");
                    if (d != null) c = Make(d);
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { DebugLog.Error("Avatar animations", name, ex); }
                return _clips[name] = c;
            }
        }
    }

    /// <summary>What the avatar in the preview is doing: a body and a face animation, and where they are at a given moment.</summary>
    internal sealed class AvatarMotion
    {
        private const double Fade = 0.25, Rest = 1.2;       // seconds: into and out of an emote, and between two rounds of it

        private readonly AvatarAnimations _from;
        public readonly AvatarMove Body, Face;
        private readonly bool _match;

        /// <summary>body null: stands still. face null: still too, or with match the one the game plays with the body's.</summary>
        public AvatarMotion(AvatarAnimations from, AvatarMove body, AvatarMove face, bool match) { _from = from; Body = body; Face = face; _match = match && face == null; }

        public bool Moves => Body != null || Face != null;
        public bool MovesFace => Face != null || (_match && Body != null);

        private struct Layer { public AvatarAnimations.Clip Clip; public double Time; public float Weight; }

        private double Longest(IEnumerable<string> clips) => clips.Select(_from.Get).Where(c => c != null).Select(c => (double)c.Duration).DefaultIfEmpty(0).Max();
        private static double Round(double t, double length) => length <= 0 ? 0 : t % length;
        private static float Smooth(double x) { x = Math.Max(0, Math.Min(1, x)); return (float)(x * x * (3 - 2 * x)); }

        private List<Layer> _layers = new List<Layer>();

        private void Add(string name, double time, float weight, bool wrap)
        {
            var c = _from.Get(name);
            if (c != null && weight > 0) _layers.Add(new Layer { Clip = c, Time = wrap ? Round(time, c.Duration) : Math.Min(time, c.Duration), Weight = weight });
        }

        /// <summary>How much of a once-only animation shows: it comes and goes softly.</summary>
        private static float Shown(double t, double length) => t >= length ? 0 : Smooth(t / Fade) * Smooth((length - t) / Fade);

        /// <summary>Where every joint is after this many seconds; null for a joint no clip moves, and for no body animation at all.</summary>
        public Func<uint, AvatarRig.JointPose?> Joints(double time)
        {
            if (Body == null) return null;
            _layers = new List<Layer>();
            // an emote made while sitting: the seat is its first clip
            bool seated = Body.Clips.Length > 1 && !Body.Clips[0].EndsWith("_LB", StringComparison.Ordinal) && !Body.Clips[0].EndsWith("_UB", StringComparison.Ordinal);
            string ground = seated ? Body.Clips[0] : _from.Idle;
            var top = seated ? Body.Clips.Skip(1).ToArray() : Body.Clips;
            Add(ground, time, 1, true);
            double intro = Longest(Body.Intro);
            if (Body.Loop)
            {
                if (time < intro) foreach (string c in Body.Intro) Add(c, time, Smooth(time / Fade), false);
                else foreach (string c in top) Add(c, time - intro, intro > 0 ? 1 : Smooth(time / Fade), true);
            }
            else
            {
                double length = Longest(top), t = Round(time, length + Rest);
                foreach (string c in top) Add(c, t, Shown(t, length), false);
            }
            return Joint;
        }

        private AvatarRig.JointPose? Joint(uint hash)
        {
            AvatarRig.JointPose? found = null;
            foreach (var l in _layers)
            {
                if (!l.Clip.Items.TryGetValue(hash, out var item)) continue;
                var p = PoseOf(item, l.Time);
                if (found == null || l.Weight >= 1)
                {
                    var under = found ?? default;
                    p.Q = p.Q ?? under.Q; p.T = p.T ?? under.T; p.S = p.S ?? under.S;
                    found = p;
                }
                else
                {
                    var u = found.Value;
                    found = new AvatarRig.JointPose
                    {
                        Q = p.Q == null || u.Q == null ? p.Q ?? u.Q : Quaternion.Slerp(Quaternion.Normalize(u.Q.Value), Quaternion.Normalize(p.Q.Value), l.Weight),
                        T = p.T == null || u.T == null ? p.T ?? u.T : Vector3.Lerp(u.T.Value, p.T.Value, l.Weight),
                        S = p.S == null || u.S == null ? p.S ?? u.S : Vector3.Lerp(u.S.Value, p.S.Value, l.Weight),
                    };
                }
            }
            return found;
        }

        internal static AvatarRig.JointPose PoseOf(AniItem item, double time)
        {
            var p = new AvatarRig.JointPose();
            double[] r = item.Get(HmAnimation.HRotate)?.Evaluate(time), t = item.Get(HmAnimation.HTranslate)?.Evaluate(time), s = item.Get(HmAnimation.HScale)?.Evaluate(time);
            if (r != null && r.Length >= 4 && r.Any(x => x != 0)) p.Q = new Quaternion((float)r[0], (float)r[1], (float)r[2], (float)r[3]);
            if (t != null) p.T = new Vector3((float)t[0], (float)t[1], (float)t[2]);
            if (s != null) p.S = new Vector3((float)s[0], (float)s[1], (float)s[2]);
            return p;
        }

        /// <summary>The face controls (blink, open, frown ...) after this many seconds, or null for a still face.</summary>
        public Dictionary<uint, Vector2> Controls(double time)
        {
            if (!MovesFace) return null;
            var d = new Dictionary<uint, Vector2>();
            void Mix(string name, double t, float weight, bool wrap)
            {
                var c = _from.Get(name);
                if (c == null || weight <= 0) return;
                t = wrap ? Round(t, c.Duration) : Math.Min(t, c.Duration);
                foreach (var i in c.Items)
                {
                    var v = i.Value.Get(HmAnimation.HTranslate)?.Evaluate(t);
                    if (v == null) continue;
                    d.TryGetValue(i.Key, out var under);
                    d[i.Key] = Vector2.Lerp(under, new Vector2((float)v[0], (float)v[1]), weight);
                }
            }
            Mix(_from.IdleFace, time, 1, true);         // blinks now and then
            if (Face != null)
            {
                double length = Longest(Face.Clips);
                if (Face.Loop) Mix(Face.Clips[0], time, Smooth(time / Fade), true);
                else { double t = Round(time, length + Rest); Mix(Face.Clips[0], t, Shown(t, length), false); }
            }
            else if (Body.FaceClip != null)
            {
                double intro = Longest(Body.Intro);
                if (Body.Loop && time < intro) Mix(Body.FaceIntro ?? _from.IdleFace, time, Smooth(time / Fade), false);
                else if (Body.Loop) Mix(Body.FaceClip, time - intro, Smooth((time - intro) / Fade), true);
                else
                {
                    bool seated = Body.Clips.Length > 1 && !Body.Clips[0].EndsWith("_LB", StringComparison.Ordinal) && !Body.Clips[0].EndsWith("_UB", StringComparison.Ordinal);
                    double length = Longest(seated ? Body.Clips.Skip(1) : Body.Clips), t = Round(time, length + Rest);
                    bool idle = Body.FaceClip == _from.IdleFace;
                    if (!idle) Mix(Body.FaceClip, t, Shown(t, length), false);
                }
            }
            return d;
        }
    }
}
