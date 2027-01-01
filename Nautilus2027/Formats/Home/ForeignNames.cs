#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Nautilus2027.Formats.Home
{
    /// <summary>Splits a name from a 3D program into words and finds its side: "mixamorig:LeftForeArm", "forearm.L", "DEF-forearm.L.001", "lForearmBend", "左ひじ".</summary>
    internal static class NameParts
    {
        public static List<string> Split(string name, out char side, bool shape = false)
        {
            side = ' ';
            string s = name ?? "";
            s = s.Substring(s.LastIndexOfAny(new[] { ':', '|' }) + 1);
            s = Regex.Replace(s, "[０-９]", m => ((char)(m.Value[0] - '０' + '0')).ToString());
            if (s.IndexOf('左') >= 0) { side = 'l'; s = s.Replace("左", ""); }
            else if (s.IndexOf('右') >= 0) { side = 'r'; s = s.Replace("右", ""); }
            var words = Regex.Matches(s, "[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+|[^\\x00-\\x7f]+").Select(m => m.Value).ToList();
            var o = new List<string>();
            for (int i = 0; i < words.Count; i++)
            {
                string w = words[i].ToLowerInvariant();
                bool edge = i == 0 || i == words.Count - 1 || !words.Skip(i + 1).Any(x => !char.IsDigit(x[0]));
                if (w == "left" || w == "right") { side = side == ' ' ? w[0] : side; continue; }
                if (w == "l" || w == "r")
                {
                    // "R_blink", "eyeBlink.L", "Eye_L_Look_Up", "Bip01 L Thigh"
                    if (side == ' ') { side = w[0]; continue; }
                    continue;
                }
                // "upperarmleft", "leftarm" (Home's own joints), "eyeblinkright"
                if (side == ' ' && w.Length > 6 && (w.StartsWith("left", StringComparison.Ordinal) || w.EndsWith("left", StringComparison.Ordinal))) { side = 'l'; w = w.StartsWith("left", StringComparison.Ordinal) ? w.Substring(4) : w.Substring(0, w.Length - 4); }
                else if (side == ' ' && w.Length > 7 && (w.StartsWith("right", StringComparison.Ordinal) || w.EndsWith("right", StringComparison.Ordinal))) { side = 'r'; w = w.StartsWith("right", StringComparison.Ordinal) ? w.Substring(5) : w.Substring(0, w.Length - 5); }
                else if (shape && w.Length >= 2 && edge && !char.IsLower(words[i][0]) && words[i].Length >= 3 && words[i].All(char.IsUpper) && side == ' ' && i > 0 && (words[i].EndsWith("L", StringComparison.Ordinal) || words[i].EndsWith("R", StringComparison.Ordinal))) { side = char.ToLowerInvariant(w[w.Length - 1]); w = w.Substring(0, w.Length - 1); }
                o.Add(w);
            }
            return o;
        }
    }

    // ------------------------------------------------------------------ bones

    public enum BodyBone
    {
        None, Hips, Spine, Neck, Head, Shoulder, UpperArm, Forearm, Hand, Thigh, Shin, Foot, Toe, Eye, Jaw,
        Thumb1, Thumb2, Thumb3, Index1, Index2, Index3, Middle1, Middle2, Middle3, Ring1, Ring2, Ring3, Pinky1, Pinky2, Pinky3,
    }

    /// <summary>
    /// What the bones of a skeleton from elsewhere are: Mixamo, Unity and VRM / VRoid, Unreal, Rigify and other Blender rigs, Maya, 3ds Max Biped, Source,
    /// Daz, Character Creator, MikuMikuDance, Second Life, XNALara and Home's own.
    /// </summary>
    public static class BoneNames
    {
        private static readonly HashSet<string> Skip = new HashSet<string>("mixamorig mixamo valve biped valvebiped bip cc base def org j c jnt joint jt bone bn bind skel skin sk character char rig genesis twist bend roll main m b g adj share d proto std human ragdoll seg deform".Split(' '));
        private static readonly HashSet<string> Not = new HashSet<string>("ik pole target ctrl control ctl con mch helper sec nub end offset weapon prop socket attach dummy fk aim lookat look tweak master widget hair skirt cape tail breast boob bust ear cloth physics".Split(' '));

        private static readonly Dictionary<string, BodyBone> Known = Make(
            (BodyBone.Hips, "hips hip pelvis lowerbody pelvisroot 下半身 cog"),
            (BodyBone.Spine, "spine chest torso waist upperchest abdomen abdomenlower abdomenupper chestlower chestupper ribcage stomach belly back upperbody spinelower spineupper spinemiddle spinemid lowerback upperback backlower backupper 上半身 lumbar thorax midspine"),
            (BodyBone.Neck, "neck necklower neckupper 首 headnecklower"),
            (BodyBone.Head, "head headneckupper 頭 skull"),
            (BodyBone.Shoulder, "shoulder clavicle collar collarbone clav scapula 肩 shoulderblade"),
            (BodyBone.UpperArm, "upperarm arm uparm shldr armupper bicep humerus 腕 腕捩 armup"),
            (BodyBone.Forearm, "forearm lowerarm elbow armlower lowarm lrarm armfore ひじ 肘 手捩 armelbow ulna radius armlow"),
            (BodyBone.Hand, "hand wrist 手首 armwrist armhand palm metacarpal carpal"),
            (BodyBone.Thigh, "thigh upperleg upleg legupper femur 足 legthigh legup"),
            (BodyBone.Shin, "shin calf lowerleg leg knee leglower lowleg lrleg crus tibia ひざ 膝 legknee leglow"),
            (BodyBone.Foot, "foot ankle 足首 legankle legfoot"),
            (BodyBone.Toe, "toe toes ball つま先 足先 legtoes legtoe football tiptoe toeball"),
            (BodyBone.Eye, "eye eyeball 目 faceeye eyes"),
            (BodyBone.Jaw, "jaw lowerjaw jawroot jawlower chin mandible 顎 あご jawmaster"));

        private static Dictionary<string, BodyBone> Make(params (BodyBone Bone, string Names)[] list)
        {
            var d = new Dictionary<string, BodyBone>();
            foreach (var (b, names) in list) foreach (string n in names.Split(' ')) d[n] = b;
            return d;
        }

        private static readonly (string Word, BodyBone First)[] Fingers =
        {
            ("thumb", BodyBone.Thumb1), ("親指", BodyBone.Thumb1), ("index", BodyBone.Index1), ("pointer", BodyBone.Index1), ("人指", BodyBone.Index1), ("人差指", BodyBone.Index1), ("middle", BodyBone.Middle1), ("mid", BodyBone.Middle1), ("中指", BodyBone.Middle1),
            ("ring", BodyBone.Ring1), ("薬指", BodyBone.Ring1), ("pinky", BodyBone.Pinky1), ("pink", BodyBone.Pinky1), ("little", BodyBone.Pinky1), ("小指", BodyBone.Pinky1),
        };

        /// <summary>One name by itself. Side: l, r or a space.</summary>
        public static (BodyBone Bone, char Side) Of(string name)
        {
            var words = NameParts.Split(name, out char side);
            if (words.Any(Not.Contains)) return (BodyBone.None, side);
            string digits = string.Concat(words.Where(w => char.IsDigit(w[0])).SkipWhile(d => words.Contains("bip") && words.IndexOf(d) == words.IndexOf("bip") + 1).Take(1));
            var letters = words.Where(w => !char.IsDigit(w[0]) && !Skip.Contains(w)).ToList();
            if (letters.Count == 0) return (BodyBone.None, side);
            if (words.Any(w => w == "metacarpal" || w == "palm")) return (side == ' ' ? BodyBone.None : BodyBone.Hand, side);
            foreach (var (word, first) in Fingers)
            {
                if (!letters.Any(l => l == word || l.StartsWith(word, StringComparison.Ordinal) && l.Length <= word.Length + 6)) continue;
                if (letters.Any(l => l == "toe" || l == "eye" || l == "lip" || l == "brow" || l == "spine" || l == "neck")) break;
                if (side == ' ') break;
                int at = letters.Contains("proximal") ? 1 : letters.Contains("intermediate") ? 2 : letters.Contains("distal") ? 3 : digits.Length > 0 ? int.Parse(digits.Substring(digits.Length - 1)) : 1;
                if (word.Length < 4 && word[0] > 0x7f || word == "人差指") at++;          // MikuMikuDance counts from 0 or 1; its first thumb joint is 0
                if (word != "親指" && word[0] > 0x7f) at--;
                return ((BodyBone)((int)first + Math.Max(0, Math.Min(2, at - 1))), side);
            }
            if (letters[0].StartsWith("finger", StringComparison.Ordinal) && side != ' ' && digits.Length > 0)
            {
                // Biped: Finger0, Finger01, Finger02 is the thumb, Finger1 ... the next one
                int which = digits[0] - '0', at = digits.Length > 1 ? digits[1] - '0' : 0;
                return which > 4 ? (BodyBone.Hand, side) : ((BodyBone)((int)BodyBone.Thumb1 + 3 * which + Math.Min(2, at)), side);
            }
            string key = string.Concat(letters);
            if (!Known.TryGetValue(key, out var bone) && !(letters.Count > 1 && Known.TryGetValue(string.Concat(letters.Skip(1)), out bone))) return (BodyBone.None, side);
            bool paired = bone >= BodyBone.Shoulder && bone <= BodyBone.Toe;
            if (bone == BodyBone.Hips && side != ' ' && key.StartsWith("hip", StringComparison.Ordinal)) return (BodyBone.Thigh, side);
            if (paired && side == ' ' || !paired && bone != BodyBone.Eye && side != ' ') return (BodyBone.None, side);
            return (bone, side);
        }

        /// <summary>All bones of a skeleton, seen together: some rigs call the upper arm "shoulder", and Rigify's spine goes up to the head.</summary>
        public static (BodyBone Bone, char Side)[] Of(IReadOnlyList<string> names, IReadOnlyList<int> parents)
        {
            var o = names.Select(n => Of(n)).ToArray();
            bool Has(BodyBone b) => o.Any(x => x.Bone == b);
            if (!Has(BodyBone.UpperArm))
                for (int i = 0; i < o.Length; i++)
                    if (o[i].Bone == BodyBone.Shoulder && Regex.IsMatch(names[i], "shoulder|肩", RegexOptions.IgnoreCase) && !Enumerable.Range(0, o.Length).Any(k => k != i && o[k] == o[i] && Up(k, i))) o[i].Bone = BodyBone.UpperArm;
            // is k below i?
            bool Up(int k, int i) { for (int p = parents[k], n = 0; p >= 0 && n < 512; p = parents[p], n++) if (p == i) return true; return false; }
            if (!Has(BodyBone.Head))
            {
                // Rigify: spine, spine.001 ... spine.006
                var spine = Enumerable.Range(0, o.Length).Where(i => o[i].Bone == BodyBone.Spine && Regex.IsMatch(names[i], "spine(\\.\\d{3})?$", RegexOptions.IgnoreCase)).OrderBy(i => names[i], StringComparer.Ordinal).ToList();
                if (spine.Count >= 5)
                {
                    if (!Has(BodyBone.Hips)) o[spine[0]].Bone = BodyBone.Hips;
                    o[spine[spine.Count - 1]].Bone = BodyBone.Head;
                    o[spine[spine.Count - 2]].Bone = BodyBone.Neck;
                    if (spine.Count >= 7) o[spine[spine.Count - 3]].Bone = BodyBone.Neck;
                }
            }
            if (!Has(BodyBone.Hips))
            {
                // the joint both legs hang from
                int l = Array.FindIndex(o, x => x == (BodyBone.Thigh, 'l')), r = Array.FindIndex(o, x => x == (BodyBone.Thigh, 'r'));
                if (l >= 0 && r >= 0) for (int p = parents[l]; p >= 0; p = parents[p]) if (Up(r, p)) { o[p] = (BodyBone.Hips, ' '); break; }
            }
            return o;
        }

        /// <summary>The program or kind of rig the names come from, for messages; null when it can't be told.</summary>
        public static string Maker(IEnumerable<string> names)
        {
            var l = names.ToList();
            bool Any(string p) => l.Any(n => Regex.IsMatch(n, p));
            return Any("^mixamorig") ? "Mixamo" : Any("^J_Bip_") ? "VRoid" : Any("^CC_Base_") ? "Character Creator" : Any("^ValveBiped") ? "Source" : Any("^Bip0?\\d+") ? "3ds Max Biped" : Any("^(DEF|ORG)-") || Any("^spine\\.00[1-6]$") ? "Rigify" :
                Any("左ひじ|左腕") ? "MikuMikuDance" : Any("^(lShldr|lForearm|l_forearm|abdomenLower)") ? "Daz" : Any("^mPelvis$") ? "Second Life" : Any("^(upperarm|calf|clavicle)_l$") ? "Unreal" : Any("^LeftUpperArm$|^LeftUpLeg$") ? "Unity / Maya" : null;
        }
    }

    // ------------------------------------------------------------------ face shapes

    /// <summary>
    /// Turns the face shapes of other programs into the ones Home moves (HmFaceShapes): Apple's ARKit set and what follows it (Ready Player Me, MetaHuman, VRChat face
    /// tracking, Character Creator 4), older Character Creator, Mixamo Fuse, Daz, VRM / VRoid, MikuMikuDance, the Oculus / VRChat mouth shapes and FACS numbers (AU12L).
    /// A shape for both sides is split where Home has two, and two sides are added where Home has one.
    /// </summary>
    internal static class FaceNames
    {
        // Home's movement: names from elsewhere without side, best first; after a "|" come the ones that are only roughly the same
        private static readonly (string Home, string Names)[] Table =
        {
            ("blink", "blink eyeblink eyesblink eyeclosed eyesclosed eyeclose eyesclose closeeye closeeyes au45 au43 lidcloser まばたき ウィンク ウインク wink au46 ウィンク2 ウインク2 eyelidclose eyelidsclosed | eyejoy 笑い eyesqueeze"),
            ("upperlidraiser", "eyewide eyeswide eyewiden eyeswiden eyespread au5 upperlidraiser eyeopenwide eyeopenswide びっくり eyesurprised eyelidupperup upperlidup lidraiser | eyeupperlidup 見開き"),
            ("lowerlidraiser", "eyesquint eyessquint squint eyesquintinner au7 lidtightener eyelidlowerup lowerlidraiser lowerlidup | eyefun eyesquintouter 下瞼上げ はぅ"),
            ("cheekraise", "cheeksquint cheekraise eyecheekraise au6 cheekraiser cheekup | cheekssquint"),
            ("eyesdown", "eyelookdown eyeslookdown lookdown eyedown eyesdown eyedownlook au64 | lookingdown"),
            ("lidslookup", "eyelookup eyeslookup lookup eyeup eyesup au63 | lookingup"),
            ("innerbrowraise", "browinnerup browraiseinner innerbrowraise browraisein au1 innerraiser browsin innerbrowup browinner | 困る browsorrow browsorrowful browsad browraise browup browsup browraiser browsurprised 上"),
            ("outerbrowraise", "browouterup browraiseouter outerbrowraise au2 outerraiser outerbrowup browouter | browraise browup browsup browraiser browsurprised 上"),
            ("browlowerer", "browdown browdrop browlowerer browlower browsdown au4 lowerer browcompress browpinch 真面目 | browangry 怒り 下 browmad browserious"),
            ("browsnarl", "browsnarl browlateral | browscrunch"),
            ("nosewrinkler", "nosesneer nosewrinkle nosewrinkler nosescrunch sneer au9 wrinkler nosecrinkle nosewrinkles | noseflare noseflareup"),
            ("upperlipraise", "mouthupperup mouthupupper upperlipup upperlipraise mouthupperlipraise au10 upperraiser lipupperup mouthupperlipup lipupperraise | mouthupperdeepen upperlipraiser"),
            ("lipcornerpuller", "mouthsmile smile mouthcornerpull lipcornerpull lipcornerpuller au12 cornerpuller mouthcornerup lipcornerup 口角上げ smilemouth mouthsmileopen | mouthfun mouthjoy mouthhappy mouthup にやり にっこり にやり2 mouthsmirk"),
            ("lipcornerdepress", "mouthfrown frown mouthcornerdepress lipcornerdepress lipcornerdepressor au15 cornerdepressor mouthcornerdown lipcornerdown mouthsad 口角下げ | mouthsorrow mouthangry mouthdown ∧ へ mouthshrug"),
            ("lipstretch", "mouthstretch lipstretch mouthwiden mouthwide lipstretcher au20 stretcher 口横広げ mouthlipstretch lipsstretch | mouthlarge いー wide mouthwidenclosed"),
            ("oo", "mouthfunnel funnel lipfunnel lipsfunnel au22 funneler u ou uw visemeu visemeou visemeuw vuw vu う mouthu mouthfunneler mouthfunnelul mouthlipsfunnel | o oh ow visemeo visemeoh visemeow vow vo お mouthowidth moutho mouthoshape tighto vtighto mouthwhistle whistle"),
            ("ee", "ee visemeee visemeiy viy vee iy visemei i ih visemeih vih い mouthi mouthee | e eh visemee veh え mouthe visemeeh vwide visemess visemech vaffricate mouthstretch mouthwiden mouthwide lipstretch lipstretcher"),
            ("pout", "mouthpucker pucker mouthpout pout lippucker lipspucker au18 puckerer mouthlipspurse mouthkiss kiss ω う口 mouthlipspurseul | mouthnarrow mouthsmall purse w visemew"),
            ("liptightener", "mouthpress liptightener mouthtighten mouthtightener lippress lipspress au24 au23 tightener presser mouthlipspress mouthpressu mouthtight | mouthclose pp visemepp visememb m vm visemem mouthplosive mouthblow vexplosive mouthlipstogether"),
            ("upperlipsuck", "mouthrollupper upperlipin upperlipsuck lipsuckupper mouthrollinupper mouthupperliprollin mouthupperinside au28 suck mouthrollin upperlipbite"),
            ("lowerlipsuck", "mouthrolllower lowerlipin lowerlipsuck lipsucklower mouthrollinlower mouthlowerliprollin mouthlowerinside au28 suck mouthrollin lowerlipbite | ff visemeff visemefv vf f fv dentallip vdentallip mouthlipsuck"),
            ("lowerlipdepress", "mouthlowerdown mouthdownlower lowerlipdown lowerlipdepress lowerlipdepressor mouthlowerlipdepress au16 lowerdepressor liplowerdown mouthlowerlipdown | lowerlipout mouthlowerlip"),
            ("jawopen", "jawopen mouthopen jawdrop jawdown au26 openmouth mouthopenwide jawdropwide ワ | au27 a aa ah visemeaa visemea vaa va vah あ moutha openjaw visemeah vopen jawrotate mouthwideopen"),
            ("jawout", "jawforward jawfwd jawthrust au29 jawforeward jawout mouthforward"),
            ("jawin", "jawbackward jawback jawin jawretract"),
        };
        // these are to the left or right, not on the left or right side
        private static readonly HashSet<string> MouthTo = new HashSet<string>("mouth midmouth lipswing mouthswing mouthshift lips mouthslide mouthmove".Split(' ')), JawTo = new HashSet<string>("jaw jawslide jawsideways jawshift jawmove jawside".Split(' '));
        private static readonly HashSet<string> Two = new HashSet<string>("blink upperlidraiser lowerlidraiser cheekraise innerbrowraise outerbrowraise browlowerer browsnarl nosewrinkler upperlipraise lipcornerpuller lipcornerdepress lipstretch".Split(' '));
        private static readonly HashSet<string> Skip = new HashSet<string>("fcl brw mth ectrl ctrl phm pbm mcm head face facial facs bs shape blendshape blend expressions expression expr morph morpher vrc vrchat ep hge jcm mesh body key exp arkit genesis female male mb std cc base m pose target fac lod left right div".Split(' '));

        private static readonly Dictionary<string, List<(string Home, int Rank)>> Known = Make();
        private static Dictionary<string, List<(string, int)>> Make()
        {
            var d = new Dictionary<string, List<(string, int)>>();
            foreach (var (home, names) in Table)
            {
                int rank = 0;
                foreach (string n in names.Split(' '))
                {
                    if (n == "|") { rank = 100; continue; }
                    if (!d.TryGetValue(n, out var l)) d[n] = l = new List<(string, int)>();
                    l.Add((home, rank++));
                }
            }
            return d;
        }

        private sealed class Found { public string Name, Home; public char Side; public int Rank; }

        private static IEnumerable<Found> Read(string name)
        {
            string raw = Regex.Replace(name ?? "", "\\.\\d{3}$", "");
            raw = Regex.Replace(raw, "_?div\\d+$", "", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, "^e?CTRLv(?=[A-Z])", "viseme_");
            // vroid: Fcl_EYE_Close_L, Fcl_MTH_A, Fcl_BRW_Angry; the ones for the whole face (Fcl_ALL_) are left alone
            if (Regex.IsMatch(raw, "^Fcl_(ALL|HA)_", RegexOptions.IgnoreCase)) yield break;
            raw = Regex.Replace(raw, "Fcl_MTH_", "Mouth_", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, "Fcl_BRW_", "Brow_", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, "Fcl_EYE_", "Eye_", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, "^vrc\\.v_|^vrc_v_|^v_", "viseme_", RegexOptions.IgnoreCase);
            // MetaHuman: mouthFunnelUL, mouthPressDR
            raw = Regex.Replace(raw, "(?<=(Funnel|Purse|Press|Towards|Tighten))[UD]([LR])$", "$2");
            var au = Regex.Match(raw, "AU[_ ]?0*(\\d{1,2})[_ ]?([LR])?(?![0-9A-Za-z])", RegexOptions.IgnoreCase);
            var words = NameParts.Split(raw, out char side, true);
            if (raw.EndsWith("ウィンク", StringComparison.Ordinal) || raw.EndsWith("ウインク", StringComparison.Ordinal) || Regex.IsMatch(raw, "^ウ[ィイ]ンク[2２]?$")) side = 'l';      // alone it means the left eye
            string key;
            if (au.Success) { key = "au" + au.Groups[1].Value; if (au.Groups[2].Success) side = char.ToLowerInvariant(au.Groups[2].Value[0]); }
            else
            {
                key = string.Concat(words.Where(w => !Skip.Contains(w) || words.Count == 1));
                if (Regex.IsMatch(key, "^[a-z]+\\d+$")) key = Regex.Replace(key, "\\d+$", "");
            }
            if (side != ' ' && (MouthTo.Contains(key) || JawTo.Contains(key)))
            {
                yield return new Found { Name = name, Home = (MouthTo.Contains(key) ? "lipswing" : "jaw") + (side == 'l' ? "left" : "right"), Side = ' ' };
                yield break;
            }
            if (!Known.TryGetValue(key, out var l) && !(key.EndsWith("s", StringComparison.Ordinal) && Known.TryGetValue(key.Substring(0, key.Length - 1), out l))) yield break;
            foreach (var (home, rank) in l) yield return new Found { Name = name, Home = home, Side = side, Rank = rank };
        }

        /// <summary>How many of Home's face movements these shape names stand for.</summary>
        public static int Count(IEnumerable<string> names) => Recipes(names.Distinct().ToList()).Count + names.Distinct().Count(n => HmFaceShapes.IsFace(HmCore.ParseHash(n)));

        // a Home shape and what it is made of; Half: only this side of it
        private static Dictionary<string, List<(string From, char Half)>> Recipes(List<string> names)
        {
            var found = names.Where(n => !HmFaceShapes.IsKnown(n)).SelectMany(Read).ToList();
            var o = new Dictionary<string, List<(string, char)>>();
            void Add(string home, List<(string, char)> from) { if (from != null && !names.Contains(home)) o[home] = from; }
            foreach (var g in found.GroupBy(f => f.Home))
            {
                var ranks = g.GroupBy(f => f.Rank).OrderBy(r => r.Key).ToList();
                List<(string, char)> Side(char s)
                {
                    foreach (var r in ranks)
                    {
                        var own = r.FirstOrDefault(f => f.Side == s);
                        if (own != null) return new List<(string, char)> { (own.Name, ' ') };
                        var both = r.FirstOrDefault(f => f.Side == ' ');
                        if (both != null) return new List<(string, char)> { (both.Name, s) };
                    }
                    return null;
                }
                List<(string, char)> Whole()
                {
                    foreach (var r in ranks)
                    {
                        var both = r.FirstOrDefault(f => f.Side == ' ');
                        if (both != null) return new List<(string, char)> { (both.Name, ' ') };
                        var l = r.FirstOrDefault(f => f.Side == 'l'); var rr = r.FirstOrDefault(f => f.Side == 'r');
                        if (l != null && rr != null) return new List<(string, char)> { (l.Name, ' '), (rr.Name, ' ') };
                    }
                    return null;
                }
                if (Two.Contains(g.Key)) { Add(g.Key + "_l", Side('l')); Add(g.Key + "_r", Side('r')); }
                if (g.Key == "eyesdown") Add("eyes_down_mlkteq", Whole());
                else if (g.Key == "lidslookup") Add("lids_lookup_afqhkbq", Whole());
                else if (!Two.Contains(g.Key) || g.Key == "upperlipraise") Add(g.Key, Whole());
            }
            return o;
        }

        /// <summary>
        /// The shapes of an avatar model under Home's names. Left is where x is above 0, as on the avatar, whichever way the program counts. Shapes that stand for nothing the game
        /// moves are left out.
        /// </summary>
        public static void Apply(List<SourcePart> parts, List<string> log) => Apply(parts, log, null);

        /// <summary>
        /// For animations: which of the file's shapes each of Home's movements follows. A shape that is one of Home's under another name isn't used a second time for one that is
        /// only roughly the same. The parts are changed.
        /// </summary>
        public static Dictionary<string, List<string>> Sources(List<SourcePart> parts, out bool swapped)
        {
            var names = parts.Where(p => p.Shapes != null).SelectMany(p => p.Shapes.Select(s => s.Name)).Distinct().ToList();
            var o = new Dictionary<string, List<string>>();
            swapped = Apply(parts, new List<string>(), o);
            foreach (string home in o.Keys.ToList())
            {
                string bare = home.EndsWith("_l", StringComparison.Ordinal) || home.EndsWith("_r", StringComparison.Ordinal) ? home.Substring(0, home.Length - 2) : home;
                o[home].RemoveAll(from => { var l = Read(from).ToList(); return l.Any(f => f.Rank < 100) && l.All(f => f.Home != bare || f.Rank >= 100) && l.Any(f => f.Home == bare); });
                if (o[home].Count == 0) o.Remove(home);
            }
            foreach (string n in names.Where(HmFaceShapes.IsKnown)) o[n] = new List<string> { n };
            return o;
        }

        private static bool Apply(List<SourcePart> parts, List<string> log, Dictionary<string, List<string>> became)
        {
            var names = parts.Where(p => p.Shapes != null).SelectMany(p => p.Shapes.Select(s => s.Name)).Distinct().ToList();
            var recipes = Recipes(names);
            if (recipes.Count == 0) return false;
            var weighed = new Dictionary<string, (double X, double Dx, double Wide)>();
            foreach (string n in names)
            {
                double sum = 0, x = 0, dx = 0, min = double.MaxValue, max = double.MinValue;
                foreach (var p in parts.Where(p => p.Shapes != null))
                    foreach (var s in p.Shapes.Where(s => s.Name == n))
                        foreach (var kv in s.Offsets)
                        {
                            double l = Math.Sqrt(kv.Value.X * kv.Value.X + kv.Value.Y * kv.Value.Y + kv.Value.Z * kv.Value.Z), px = p.P[kv.Key].X;
                            sum += l; x += l * px; dx += kv.Value.X; min = Math.Min(min, px); max = Math.Max(max, px);
                        }
                if (sum > 0) weighed[n] = (x / sum, dx, max - min);
            }
            // the other side's name?
            int wrong = 0, right = 0;
            foreach (var kv in recipes)
            {
                char side = kv.Key.EndsWith("_l", StringComparison.Ordinal) ? 'l' : kv.Key.EndsWith("_r", StringComparison.Ordinal) ? 'r' : ' ';
                if (side == ' ' || kv.Value[0].Half != ' ' || !weighed.TryGetValue(kv.Value[0].From, out var w) || Math.Abs(w.X) < 0.1 * w.Wide) continue;
                if (w.X > 0 == (side == 'l')) right++; else wrong++;
            }
            bool swap = wrong > right;
            string Turn(string home) => home.EndsWith("_l", StringComparison.Ordinal) ? home.Substring(0, home.Length - 1) + "r" : home.EndsWith("_r", StringComparison.Ordinal) ? home.Substring(0, home.Length - 1) + "l" : home;
            string TurnTo(string home) => home.EndsWith("left", StringComparison.Ordinal) ? home.Substring(0, home.Length - 4) + "right" : home.EndsWith("right", StringComparison.Ordinal) ? home.Substring(0, home.Length - 5) + "left" : home;
            var used = new HashSet<string>();
            foreach (var part in parts.Where(p => p.Shapes != null))
            {
                var by = part.Shapes.GroupBy(s => s.Name).ToDictionary(g => g.Key, g => g.First());
                var made = part.Shapes.Where(s => HmFaceShapes.IsKnown(s.Name)).ToList();
                foreach (var kv in recipes)
                {
                    string home = kv.Key;
                    var s = new SourceShape { Name = home };
                    foreach (var (from, half) in kv.Value)
                    {
                        if (!by.TryGetValue(from, out var src)) continue;
                        weighed.TryGetValue(from, out var w);
                        double soft = Math.Max(1e-6, 0.08 * w.Wide);
                        foreach (var o in src.Offsets)
                        {
                            double f = 1;
                            if (half != ' ')
                            {
                                double t = Math.Max(0, Math.Min(1, (part.P[o.Key].X / soft + 1) / 2));
                                f = t * t * (3 - 2 * t);
                                if (half == 'r') f = 1 - f;
                                if (f <= 0) continue;
                            }
                            s.Offsets.TryGetValue(o.Key, out var was);
                            s.Offsets[o.Key] = new V3(was.X + f * o.Value.X, was.Y + f * o.Value.Y, was.Z + f * o.Value.Z);
                        }
                    }
                    if (s.Offsets.Count == 0) continue;
                    bool one = kv.Value[0].Half == ' ';
                    if (swap && one) s.Name = Turn(home);
                    if ((home.StartsWith("jaw", StringComparison.Ordinal) || home.StartsWith("lipswing", StringComparison.Ordinal)) && TurnTo(home) != home && weighed.TryGetValue(kv.Value[0].From, out var way) && way.Dx != 0 && way.Dx > 0 != home.EndsWith("left", StringComparison.Ordinal)) s.Name = TurnTo(home);
                    if (made.Any(m => m.Name == s.Name)) continue;
                    made.Add(s);
                    if (became != null) became[s.Name] = kv.Value.Select(v => v.From).ToList();
                    foreach (var (from, _) in kv.Value) used.Add(from);
                }
                part.Shapes = made.Count > 0 ? made : null;
            }
            log.Add($"face shapes: {recipes.Count} of Home's movements were made from the file's: " + string.Join(", ", recipes.OrderBy(r => Array.IndexOf(HmFaceShapes.Names, r.Key)).Select(r => $"{(swap && r.Value[0].Half == ' ' ? Turn(r.Key) : r.Key)} from {string.Join(" + ", r.Value.Select(f => f.From))}")));
            if (swap) log.Add("left and right are the other way round in the file; the shapes were swapped to match the avatar");
            var rest = names.Where(n => !used.Contains(n) && !HmFaceShapes.IsKnown(n)).ToList();
            if (rest.Count > 0) log.Add($"left out, because nothing in the game moves them: {string.Join(", ", rest.Take(40))}{(rest.Count > 40 ? $" and {rest.Count - 40} more" : "")}");
            return swap;
        }
    }
}
