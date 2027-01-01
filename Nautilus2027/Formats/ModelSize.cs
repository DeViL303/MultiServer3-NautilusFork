#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// How big a model is in Home, where one unit is a metre: for the height next to Scale %, the height box of the bones question (Shared\RigWindow.cs) and the line in the report.
    /// </summary>
    public sealed class ModelSize
    {
        /// <summary>As tall as an avatar: Home's own are 1.82 m (male) and 1.74 m (female).</summary>
        public const double Avatar = 1.80;

        private (V3 Lo, V3 Hi)? _full, _bare;       // with the sizes of the file's nodes, and without them (see HmConvert.Plan)
        private Func<(V3, V3)?> _readBare;

        public static ModelSize Of(string file)
        {
            if (!string.Equals(Path.GetExtension(file), ".mdl", StringComparison.OrdinalIgnoreCase)) return Of(ModelConverter.LoadSource(file));
            byte[] d = File.ReadAllBytes(file);
            var model = LegacyMdl04Reader.LooksLike(d) ? LegacyMdl04Reader.Read(d, out _) : HmCore.ReadMdl(d, false);
            return Of(model);
        }

        public static ModelSize Of(HmModel model) => new ModelSize
        {
            _full = Around(model.Meshes.Select(m => HmCore.MeshAttribute(m, HmCore.HPosition)).Where(p => p != null).SelectMany(p => p.Select(v => new V3(v[0], v[1], v[2])))),
        };

        public static ModelSize Of(SourceDoc doc)
        {
            (V3, V3)? Read(string mode) => Around(doc.Collect(mode).Where(p => p.Tris.Count > 0).SelectMany(p => p.P));
            return new ModelSize { _full = Read("full"), _readBare = () => Read("noscale") };
        }

        private static (V3, V3)? Around(IEnumerable<V3> points)
        {
            double a = double.MaxValue, b = a, c = a, x = double.MinValue, y = x, z = x;
            foreach (var p in points)
            {
                if (p.X < a) a = p.X; if (p.Y < b) b = p.Y; if (p.Z < c) c = p.Z;
                if (p.X > x) x = p.X; if (p.Y > y) y = p.Y; if (p.Z > z) z = p.Z;
            }
            return x < a ? null : (new V3(a, b, c), new V3(x, y, z));
        }

        private static V3 Times((V3 Lo, V3 Hi) box, double by) => new V3((box.Hi.X - box.Lo.X) * by, (box.Hi.Y - box.Lo.Y) * by, (box.Hi.Z - box.Lo.Z) * by);

        /// <summary>Width, height and length in metres when converted to MDL at this Scale %; null for a model without points.</summary>
        public V3? At(double percent)
        {
            if (_full == null) return null;
            var full = Times(_full.Value, percent / 100);
            bool Likely(V3 v) => Math.Max(v.X, Math.Max(v.Y, v.Z)) is > 0.05 and < 200;       // the same rule as HmConvert.Plan
            if (_readBare == null || Likely(full)) return full;
            _bare ??= _readBare();
            return _bare != null && Times(_bare.Value, percent / 100) is V3 bare && Likely(bare) ? bare : full;
        }

        /// <summary>The Scale % that makes it this tall, as near as two decimals and the limits of Scale % go; null for something flat.</summary>
        public double? PercentFor(double height)
        {
            if (_full == null || !(height > 0)) return null;
            double tall = _full.Value.Hi.Y - _full.Value.Lo.Y;
            return tall < 1e-6 ? null : Math.Round(Math.Clamp(100 * height / tall, HmScale.MinPercent, HmScale.MaxPercent), 2);
        }

        /// <summary>So big or small that the file was surely made in other units.</summary>
        public bool Odd(double percent) => At(percent) is V3 v && Math.Max(v.X, Math.Max(v.Y, v.Z)) is > 10 or < 0.1;

        /// <summary>1.80 m, 45 cm, 8 mm</summary>
        public static string Text(double metres) => metres >= 0.995 ? metres.ToString(metres < 100 ? "0.00" : "#,0", CultureInfo.InvariantCulture) + " m"
            : metres >= 0.0095 ? (100 * metres).ToString("0.#", CultureInfo.InvariantCulture) + " cm" : (1000 * metres).ToString("0.##", CultureInfo.InvariantCulture) + " mm";

        public static string Text(V3 size) => $"{Text(size.Y)} tall, {Text(size.X)} wide and {Text(size.Z)} long";
    }
}
