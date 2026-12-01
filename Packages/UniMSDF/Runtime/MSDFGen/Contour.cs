using Unity.Collections;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>A single closed contour of a shape.</summary>
    public struct Contour {
        /// <summary>The sequence of edges that make up the contour.</summary>
        public NativeList<EdgeSegment> edges;

        public Contour(Allocator allocator) => edges = new NativeList<EdgeSegment>(allocator);

        public void Add(EdgeSegment edge) => edges.Add(edge);

        public readonly void Bound(ref float4 b) {
            foreach (var edge in edges)
                edge.Bound(ref b);
        }

        public readonly void BoundMiters(ref float4 b,
            float border, float miterLimit, int polarity) {
            if (edges.Length == 0) return;
            float2 prevDir = normalize(edges[^1].Direction(1));
            foreach (var edge in edges) {
                float2 dir = normalize(-edge.Direction(0));
                if (polarity * MathUtils.Cross(prevDir, dir) >= 0) {
                    float miterLength = miterLimit;
                    float q = 0.5f * (1 - dot(prevDir, dir));
                    if (q > 0)
                        miterLength = min(rsqrt(q), miterLimit);
                    float2 miter = edge.Point(0) + border * miterLength * normalize(prevDir + dir);
                    b = MathUtils.Bound(b, miter);
                }
                prevDir = normalize(edge.Direction(1));
            }
        }

        /// <summary>Computes the winding of the contour. Returns 1 if positive, -1 if negative.</summary>
        public int Winding() {
            float total = 0;
            switch (edges.Length) {
                case 0: return 0;
                case 1: {
                        var a = edges[0].Point(0);
                        var b = edges[0].Point(1f / 3f);
                        var c = edges[0].Point(2f / 3f);
                        total += MathUtils.Shoelace(a, b) + MathUtils.Shoelace(b, c) + MathUtils.Shoelace(c, a);
                        break;
                    }
                case 2: {
                        var a = edges[0].Point(0);
                        var b = edges[0].Point(0.5f);
                        var c = edges[1].Point(0);
                        var d = edges[1].Point(0.5f);
                        total += MathUtils.Shoelace(a, b) + MathUtils.Shoelace(b, c) + MathUtils.Shoelace(c, d) + MathUtils.Shoelace(d, a);
                        break;
                    }
                default: {
                        var prev = edges[^1].Point(0);
                        foreach (var edge in edges) {
                            var cur = edge.Point(0);
                            total += MathUtils.Shoelace(prev, cur);
                            prev = cur;
                        }
                        break;
                    }
            }
            return MathUtils.SignToInt(total);
        }

        /// <summary>Reverses the sequence of edges on the contour.</summary>
        public void Reverse() {
            var edges = this.edges.AsArray().AsSpan();
            for (int i = edges.Length / 2; i > 0; --i)
                (edges[^i], edges[i - 1]) = (edges[i - 1], edges[^i]);
            for (int i = 0; i < edges.Length; ++i)
                edges[i].Reverse();
        }
    }
}
