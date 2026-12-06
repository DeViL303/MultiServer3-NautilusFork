#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// Small Havok MOPP compiler for hkpSimpleMeshShape triangle IDs.
    ///
    /// It emits a conservative axis-aligned BVH subset (FILTER, SPLIT/SPLIT16 and LEAF).
    /// The instruction encodings and branch/filter semantics follow the public MOPP bytecode
    /// reference in PyNifly's docs/mopp_format.md. It intentionally does not emit diagonal splits,
    /// shared-subtree jumps, RESCALE or output-base compression.
    /// </summary>
    internal static class HkxMoppCompiler
    {
        private const int MaxCodeBytes = 0x00FFFFFF;
        private const int MaxJump16 = 0xFFFF;
        private const int AxisSplitBase = 0x10;
        private const int AxisSplit16Base = 0x23;
        private const int AxisFilterBase = 0x26;
        private const int CoveragePointsPerTriangle = 7; // 3 vertices + centroid + 3 edge midpoints
        private const int QuantizersPerPoint = 3; // floor, ceiling, nearest

        internal sealed class Result
        {
            public byte[] Code;
            public double[] HeaderValues;
        }

        private sealed class TriangleBounds
        {
            public int Id;
            public int[] Min = new int[3];
            public int[] MaxExclusive = new int[3];
            public double[] Center = new double[3];
        }

        public static Result Compile(IList<HkxJsonVector3> vertices, IList<int[]> triangles)
        {
            if (vertices == null || vertices.Count < 3)
                throw new InvalidDataException("MOPP generation requires at least three mesh vertices.");
            if (triangles == null || triangles.Count == 0)
                throw new InvalidDataException("MOPP generation requires at least one triangle.");
            if (triangles.Count > 0xFFFFFF)
                throw new NotSupportedException("MOPP output IDs are limited to 24 bits in this compiler.");
            if (triangles.Count > 100000)
                throw new NotSupportedException("MOPP regeneration is currently limited to 100,000 triangles to bound compile and verification cost.");
            if (vertices.Any(v => v == null || double.IsNaN(v.X) || double.IsInfinity(v.X) ||
                double.IsNaN(v.Y) || double.IsInfinity(v.Y) || double.IsNaN(v.Z) || double.IsInfinity(v.Z)))
                throw new InvalidDataException("MOPP generation requires finite mesh vertex coordinates.");

            // Simple-mesh vertices are serialized as IEEE-754 single precision VECTOR4 values.
            // Compile and verify against those exact coordinates, not higher-precision JSON
            // doubles, otherwise the MOPP can describe subtly different geometry after export.
            var serializedVertices = new List<HkxJsonVector3>(vertices.Count);
            foreach (var vertex in vertices)
            {
                float x = (float)vertex.X;
                float y = (float)vertex.Y;
                float z = (float)vertex.Z;
                if (float.IsNaN(x) || float.IsInfinity(x) ||
                    float.IsNaN(y) || float.IsInfinity(y) || float.IsNaN(z) || float.IsInfinity(z))
                    throw new InvalidDataException("MOPP vertex coordinates must be representable as finite float32 values.");
                serializedVertices.Add(new HkxJsonVector3(x, y, z));
            }
            vertices = serializedVertices;

            var mins = new double[3];
            var maxs = new double[3];
            for (int axis = 0; axis < 3; axis++)
            {
                Func<HkxJsonVector3, double> get;
                if (axis == 0) get = v => v.X;
                else if (axis == 1) get = v => v.Y;
                else get = v => v.Z;
                mins[axis] = vertices.Min(get);
                maxs[axis] = vertices.Max(get);
            }

            // hkpMoppCode::CodeInfo stores origin.xyz and quantisation scale in offset.w.
            // Home's existing samples use scale = 254 * 65536 / largest mesh extent.
            var origin = new double[3];
            for (int axis = 0; axis < 3; axis++) origin[axis] = (float)mins[axis];
            double largestDim = Math.Max(maxs[0] - origin[0], Math.Max(maxs[1] - origin[1], maxs[2] - origin[2]));
            if (double.IsNaN(largestDim) || double.IsInfinity(largestDim) || largestDim <= 1e-9)
                throw new InvalidDataException("MOPP mesh bounds have no usable spatial extent.");

            float scaleFloat = (float)(254.0 * 65536.0 / largestDim);
            if (float.IsNaN(scaleFloat) || float.IsInfinity(scaleFloat) || scaleFloat <= 0)
                throw new InvalidDataException("MOPP quantisation scale is invalid.");
            double scale = scaleFloat;
            double qScale = scale / 65536.0;

            var bounds = new List<TriangleBounds>(triangles.Count);
            for (int triIndex = 0; triIndex < triangles.Count; triIndex++)
            {
                int[] tri = triangles[triIndex];
                if (tri == null || tri.Length < 3 || tri.Take(3).Any(index => index < 0 || index >= vertices.Count))
                    throw new InvalidDataException($"MOPP triangle {triIndex} has an invalid vertex index.");

                var b = new TriangleBounds { Id = triIndex };
                for (int axis = 0; axis < 3; axis++)
                {
                    double[] values = tri.Take(3).Select(index => Coordinate(vertices[index], axis)).ToArray();
                    double lo = values.Min();
                    double hi = values.Max();
                    double qLo = (lo - origin[axis]) * qScale;
                    double qHi = (hi - origin[axis]) * qScale;

                    // Expand by one byte around the quantised triangle AABB. This absorbs
                    // integer conversion and float round-off at triangle edges.
                    int qMin = ClampByte((int)Math.Floor(qLo) - 1);
                    int qMax = ClampByte((int)Math.Ceiling(qHi) + 1);
                    if (qMax <= qMin)
                    {
                        if (qMin < 255) qMax = qMin + 1;
                        else { qMin = 254; qMax = 255; }
                    }
                    b.Min[axis] = qMin;
                    b.MaxExclusive[axis] = qMax;
                    b.Center[axis] = (values[0] + values[1] + values[2]) / 3.0;
                }
                bounds.Add(b);
            }

            byte[] tree = BuildSubtree(bounds);
            var code = new List<byte>(tree.Length + 9);

            // Root filters establish the complete quantised mesh bounds. The largest dimension
            // reaches 254, and the upper filter is exclusive, so its value is 255.
            for (int axis = 2; axis >= 0; axis--)
            {
                int hi = bounds.Max(t => t.MaxExclusive[axis]);
                hi = Math.Max(1, Math.Min(255, hi));
                code.Add((byte)(AxisFilterBase + axis));
                code.Add(0);
                code.Add((byte)hi);
            }
            code.AddRange(tree);

            if (code.Count > MaxCodeBytes)
                throw new NotSupportedException($"Generated MOPP code is too large ({code.Count} bytes).");

            var result = new Result
            {
                Code = code.ToArray(),
                HeaderValues = new[] { origin[0], origin[1], origin[2], scale }
            };
            Verify(result, vertices, triangles);
            return result;
        }

        private static byte[] BuildSubtree(List<TriangleBounds> items)
        {
            if (items == null || items.Count == 0)
                throw new InvalidDataException("MOPP compiler encountered an empty BVH branch.");
            if (items.Count == 1)
            {
                TriangleBounds t = items[0];
                var leaf = new List<byte>(16);
                for (int axis = 0; axis < 3; axis++)
                {
                    leaf.Add((byte)(AxisFilterBase + axis));
                    leaf.Add((byte)t.Min[axis]);
                    leaf.Add((byte)t.MaxExclusive[axis]);
                }
                AppendLeaf(leaf, t.Id);
                return leaf.ToArray();
            }

            int axisToSplit = ChooseSplitAxis(items);
            var ordered = items.OrderBy(t => t.Center[axisToSplit]).ThenBy(t => t.Id).ToList();
            int half = ordered.Count / 2;
            var leftItems = ordered.Take(half).ToList();
            var rightItems = ordered.Skip(half).ToList();
            byte[] left = BuildSubtree(leftItems);
            byte[] right = BuildSubtree(rightItems);

            int leftUpper = leftItems.Max(t => t.MaxExclusive[axisToSplit]);
            int rightLower = rightItems.Min(t => t.Min[axisToSplit]);
            leftUpper = ClampByte(leftUpper);
            rightLower = ClampByte(rightLower);

            // If branch AABBs overlap, the split intentionally visits both branches in the
            // overlap zone. If they are separated, the gap visits neither branch.
            if (left.Length <= byte.MaxValue)
            {
                var node = new List<byte>(4 + left.Length + right.Length)
                {
                    (byte)(AxisSplitBase + axisToSplit),
                    (byte)leftUpper,
                    (byte)rightLower,
                    (byte)left.Length
                };
                node.AddRange(left);
                node.AddRange(right);
                return node.ToArray();
            }

            if (left.Length > MaxJump16)
                throw new NotSupportedException("A MOPP left subtree exceeds the 16-bit split-jump range.");
            var wide = new List<byte>(7 + left.Length + right.Length)
            {
                (byte)(AxisSplit16Base + axisToSplit),
                (byte)leftUpper,
                (byte)rightLower,
                0, 0, // left child begins immediately after the Split16 instruction
                (byte)(left.Length >> 8),
                (byte)left.Length
            };
            wide.AddRange(left);
            wide.AddRange(right);
            return wide.ToArray();
        }

        private static int ChooseSplitAxis(IList<TriangleBounds> items)
        {
            int bestAxis = 0;
            double bestSpread = double.NegativeInfinity;
            for (int axis = 0; axis < 3; axis++)
            {
                double lo = items.Min(t => t.Center[axis]);
                double hi = items.Max(t => t.Center[axis]);
                double spread = hi - lo;
                if (spread > bestSpread)
                {
                    bestSpread = spread;
                    bestAxis = axis;
                }
            }
            return bestAxis;
        }

        private static void AppendLeaf(List<byte> output, int triangleId)
        {
            if (triangleId < 0 || triangleId > 0xFFFFFF)
                throw new NotSupportedException("MOPP triangle output ID is outside the 24-bit range.");
            if (triangleId <= 31)
                output.Add((byte)(0x30 + triangleId));
            else if (triangleId <= 0xFF)
            {
                output.Add(0x50);
                output.Add((byte)triangleId);
            }
            else if (triangleId <= 0xFFFF)
            {
                output.Add(0x51);
                output.Add((byte)(triangleId >> 8));
                output.Add((byte)triangleId);
            }
            else
            {
                output.Add(0x52);
                output.Add((byte)(triangleId >> 16));
                output.Add((byte)(triangleId >> 8));
                output.Add((byte)triangleId);
            }
        }

        private static void Verify(Result result, IList<HkxJsonVector3> vertices, IList<int[]> triangles)
        {
            if (result?.Code == null || result.Code.Length == 0 || result.HeaderValues == null || result.HeaderValues.Length != 4)
                throw new InvalidDataException("MOPP compiler produced an empty or malformed result.");
            ValidateInstructionStream(result.Code, triangles.Count);

            double qScale = result.HeaderValues[3] / 65536.0;
            // The verification budget is cumulative across every coverage probe below.
            // Each triangle contributes seven sample points and each point is walked with
            // three quantizers (floor, ceiling, nearest): 21 independent MOPP executions.
            // The old budget allowed 512 instructions per triangle total, which was too
            // small for spatially overlapping BVH branches and rejected valid trees even
            // though every individual walk was finite and within its own code-size bound.
            long instructionBudget = Math.Min(100000000L,
                10000L + (long)triangles.Count * 512L * CoveragePointsPerTriangle * QuantizersPerPoint);
            for (int triIndex = 0; triIndex < triangles.Count; triIndex++)
            {
                int[] tri = triangles[triIndex];
                var samples = new List<double[]>
                {
                    new[] { vertices[tri[0]].X, vertices[tri[0]].Y, vertices[tri[0]].Z },
                    new[] { vertices[tri[1]].X, vertices[tri[1]].Y, vertices[tri[1]].Z },
                    new[] { vertices[tri[2]].X, vertices[tri[2]].Y, vertices[tri[2]].Z },
                    new[]
                    {
                        (vertices[tri[0]].X + vertices[tri[1]].X + vertices[tri[2]].X) / 3.0,
                        (vertices[tri[0]].Y + vertices[tri[1]].Y + vertices[tri[2]].Y) / 3.0,
                        (vertices[tri[0]].Z + vertices[tri[1]].Z + vertices[tri[2]].Z) / 3.0
                    }
                };
                for (int i = 0; i < 3; i++)
                    samples.Add(new[]
                    {
                        (Coordinate(vertices[tri[i]], 0) + Coordinate(vertices[tri[(i + 1) % 3]], 0)) * 0.5,
                        (Coordinate(vertices[tri[i]], 1) + Coordinate(vertices[tri[(i + 1) % 3]], 1)) * 0.5,
                        (Coordinate(vertices[tri[i]], 2) + Coordinate(vertices[tri[(i + 1) % 3]], 2)) * 0.5
                    });

                foreach (var sample in samples)
                {
                    var qVariants = new[] { 0, 1, 2 };
                    foreach (int quantizer in qVariants)
                    {
                        var q = new int[3];
                        for (int axis = 0; axis < 3; axis++)
                        {
                            double raw = (sample[axis] - result.HeaderValues[axis]) * qScale;
                            int value = quantizer == 0 ? (int)Math.Floor(raw) :
                                quantizer == 1 ? (int)Math.Ceiling(raw) : (int)Math.Floor(raw + 0.5);
                            q[axis] = Math.Max(0, Math.Min(254, value));
                        }
                        var found = ExecutePoint(result.Code, q, ref instructionBudget);
                        if (!found.Contains(triIndex))
                            throw new InvalidDataException($"Generated MOPP tree failed to return triangle {triIndex} for a tested point on or inside its triangle bounds.");
                        if (found.Any(id => id < 0 || id >= triangles.Count))
                            throw new InvalidDataException("Generated MOPP tree returned an invalid triangle output ID.");
                    }
                }
            }
        }

        private static void ValidateInstructionStream(byte[] code, int triangleCount)
        {
            int pc = 0;
            while (pc < code.Length)
            {
                int op = code[pc];
                int length;
                if (0x10 <= op && op <= 0x12)
                {
                    length = 4;
                    EnsureRange(code, pc, length);
                    int target = checked(pc + length + code[pc + 3]);
                    if (target >= code.Length) throw new InvalidDataException("MOPP split has an out-of-range right-child jump.");
                }
                else if (0x23 <= op && op <= 0x25)
                {
                    length = 7;
                    EnsureRange(code, pc, length);
                    int left = (code[pc + 3] << 8) | code[pc + 4];
                    int right = (code[pc + 5] << 8) | code[pc + 6];
                    if (checked(pc + length + left) >= code.Length || checked(pc + length + right) >= code.Length)
                        throw new InvalidDataException("MOPP Split16 has an out-of-range child jump.");
                }
                else if (0x26 <= op && op <= 0x28)
                {
                    length = 3;
                    EnsureRange(code, pc, length);
                    if (code[pc + 1] >= code[pc + 2]) throw new InvalidDataException("MOPP FILTER has an empty or inverted range.");
                }
                else if (0x30 <= op && op <= 0x4F)
                {
                    int id = op - 0x30;
                    if (id >= triangleCount) throw new InvalidDataException("MOPP LEAF references a missing triangle.");
                    length = 1;
                }
                else if (op == 0x50 || op == 0x51 || op == 0x52)
                {
                    length = op == 0x50 ? 2 : op == 0x51 ? 3 : 4;
                    EnsureRange(code, pc, length);
                    int id = op == 0x50 ? code[pc + 1] : op == 0x51 ?
                        (code[pc + 1] << 8) | code[pc + 2] :
                        (code[pc + 1] << 16) | (code[pc + 2] << 8) | code[pc + 3];
                    if (id >= triangleCount) throw new InvalidDataException("MOPP LEAF references a missing triangle.");
                }
                else
                {
                    throw new NotSupportedException($"Generated MOPP code contains unsupported opcode 0x{op:X2} at 0x{pc:X}.");
                }
                pc = checked(pc + length);
            }
            if (pc != code.Length) throw new InvalidDataException("MOPP instruction stream ends in a partial instruction.");
        }

        private static HashSet<int> ExecutePoint(byte[] code, int[] q, ref long instructionBudget)
        {
            var found = new HashSet<int>();
            var pending = new Stack<int>();
            pending.Push(0);
            int globalSteps = 0;
            while (pending.Count > 0)
            {
                int pc = pending.Pop();
                int steps = 0;
                while (pc < code.Length)
                {
                    if (++steps > code.Length + 4 || ++globalSteps > code.Length * 8 || --instructionBudget < 0)
                        throw new InvalidDataException("MOPP branch execution exceeded the safe instruction budget.");
                    int op = code[pc];
                    if (0x26 <= op && op <= 0x28)
                    {
                        int axis = op - 0x26;
                        if (q[axis] < code[pc + 1] || q[axis] >= code[pc + 2]) break;
                        pc += 3;
                        continue;
                    }
                    if (0x10 <= op && op <= 0x12)
                    {
                        int axis = op - 0x10;
                        int end = pc + 4;
                        int right = end + code[pc + 3];
                        bool leftHit = q[axis] < code[pc + 1];
                        bool rightHit = q[axis] >= code[pc + 2];
                        if (leftHit && rightHit) { pending.Push(right); pc = end; continue; }
                        if (leftHit) { pc = end; continue; }
                        if (rightHit) { pc = right; continue; }
                        break;
                    }
                    if (0x23 <= op && op <= 0x25)
                    {
                        int axis = op - 0x23;
                        int end = pc + 7;
                        int left = end + (code[pc + 3] << 8) + code[pc + 4];
                        int right = end + (code[pc + 5] << 8) + code[pc + 6];
                        bool leftHit = q[axis] < code[pc + 1];
                        bool rightHit = q[axis] >= code[pc + 2];
                        if (leftHit && rightHit) { pending.Push(right); pc = left; continue; }
                        if (leftHit) { pc = left; continue; }
                        if (rightHit) { pc = right; continue; }
                        break;
                    }
                    if (0x30 <= op && op <= 0x4F)
                    {
                        found.Add(op - 0x30);
                        break;
                    }
                    if (op == 0x50) { found.Add(code[pc + 1]); break; }
                    if (op == 0x51) { found.Add((code[pc + 1] << 8) | code[pc + 2]); break; }
                    if (op == 0x52)
                    {
                        found.Add((code[pc + 1] << 16) | (code[pc + 2] << 8) | code[pc + 3]);
                        break;
                    }
                    throw new InvalidDataException($"MOPP verifier encountered opcode 0x{op:X2} outside the generated subset.");
                }
            }
            return found;
        }

        private static void EnsureRange(byte[] bytes, int offset, int length)
        {
            if (offset < 0 || length < 0 || offset > bytes.Length - length)
                throw new InvalidDataException("MOPP instruction is truncated.");
        }

        private static int ClampByte(int value) => Math.Max(0, Math.Min(255, value));
        private static double Coordinate(HkxJsonVector3 value, int axis) => axis == 0 ? value.X : axis == 1 ? value.Y : value.Z;
    }
}
