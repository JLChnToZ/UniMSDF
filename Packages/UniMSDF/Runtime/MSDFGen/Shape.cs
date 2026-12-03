using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {
    public enum YAxisOrientation { YUpward, YDownward }

    /// <summary>Vector shape representation.</summary>
    public struct Shape : IDisposable {
        private const float cornerDotEpsilon = 0.000001f;
        private const float deconvergeOvershoot = 1.11111111111111111f;

        /// <summary>The list of contours the shape consists of.</summary>
        public NativeList<Contour> contours;

        /// <summary>Specifies whether Y increases downward (true) or upward (false).</summary>
        public readonly bool inverseYAxis;

        public Shape(Allocator allocator, bool inverseYAxis = false) {
            contours = new NativeList<Contour>(allocator);
            this.inverseYAxis = inverseYAxis;
        }

        public Contour AddContour(Allocator allocator) {
            var c = new Contour(allocator);
            contours.Add(c);
            return c;
        }

        public void Add(Contour contour) => contours.Add(contour);

        /// <summary>Performs basic validation checks.</summary>
        public readonly bool Validate() {
            foreach (var contour in contours) {
                if (contour.edges.Length > 0) {
                    var corner = contour.edges[^1].Point(1);
                    foreach (var edge in contour.edges) {
                        if (lengthsq(abs(edge.Point(0) - corner)) > cornerDotEpsilon) return false;
                        corner = edge.Point(1);
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// Normalizes the shape geometry for distance field generation.
        /// Contours with a single edge are split into three, and convergent edge pairs are pushed apart.
        /// </summary>
        public void Normalize() {
            var span = contours.AsArray().AsSpan();
            for (int i = 0; i < span.Length; ++i) {
                ref var edges = ref span[i].edges;
                if (edges.Length == 1) {
                    edges[0].SplitInThirds(out var p0, out var p1, out var p2);
                    edges.Clear();
                    edges.Add(p0);
                    edges.Add(p1);
                    edges.Add(p2);
                } else if (edges.Length > 1) {
                    for (int j = 0; j < edges.Length; ++j) {
                        int prev = (j + edges.Length - 1) % edges.Length;
                        float2 prevDir = edges[prev].Direction(1).NormalizeNoZero();
                        float2 curDir = edges[j].Direction(0).NormalizeNoZero();
                        if (dot(prevDir, curDir) < ConvergentCurveOrdering.CornerDotEpsilon - 1) {
                            float eps = ConvergentCurveOrdering.CornerDotEpsilon;
                            float factor = deconvergeOvershoot * sqrt(1F - (eps - 1F) * (eps - 1F)) / (eps - 1F);
                            float2 axis = factor * (curDir - prevDir).NormalizeNoZero();
                            if (ConvergentCurveOrdering.Order(edges[prev], edges[j]) < 0)
                                axis = -axis;
                            var edgeSpan = edges.AsArray().AsSpan();
                            DeconvergeEdge(edgeSpan, prev, 1, axis.GetOrthogonal(true));
                            DeconvergeEdge(edgeSpan, j, 0, axis.GetOrthogonal(false));
                        }
                    }
                }
            }
        }

        /// <summary>Adjusts the bounding box to fit the shape.</summary>
        public readonly void Bound(ref float4 b) {
            foreach (var contour in contours)
                contour.Bound(ref b);
        }

        /// <summary>Adjusts the bounding box to fit the shape border's mitered corners.</summary>
        public readonly void BoundMiters(ref float4 b, float border, float miterLimit, int polarity) {
            foreach (var contour in contours)
                contour.BoundMiters(ref b, border, miterLimit, polarity);
        }

        /// <summary>Computes the minimum bounding box that fits the shape, optionally with a border.</summary>
        public float4 GetBounds(float border = 0f, float miterLimit = 0f, int polarity = 0) {
            var b = MathUtils.Bound();
            Bound(ref b);
            if (border > 0) {
                b.xy -= border; b.zw += border;
                if (miterLimit > 0)
                    BoundMiters(ref b, border, miterLimit, polarity);
            }
            return b;
        }

        /// <summary>Outputs the scanline that intersects the shape at y.</summary>
        public void GetScanline(ref NativeScanline line, float y) {
            using var intersections = new NativeList<NativeScanline.Intersection>(8, Allocator.Temp);
            Span<float> x = stackalloc float[3];
            Span<int> dy = stackalloc int[3];
            var contours = this.contours.AsArray().AsSpan();
            foreach (var contour in contours) {
                foreach (var edge in contour.edges) {
                    int n = edge.ScanlineIntersections(x, dy, y);
                    for (int i = 0; i < n; ++i)
                        intersections.Add(new NativeScanline.Intersection { x = x[i], direction = dy[i] });
                }
            }
            line.SetIntersections(intersections);
        }

        /// <summary>Returns the total number of edge segments.</summary>
        public int EdgeCount() {
            int total = 0;
            var contours = this.contours.AsArray().AsSpan();
            foreach (var c in contours) total += c.edges.Length;
            return total;
        }

        /// <summary>
        /// Assumes contours are unoriented (even-odd fill rule) and attempts to orient them
        /// to conform to the non-zero winding rule.
        /// </summary>
        public void OrientContours(Allocator allocator = Allocator.Temp) {
            const float Ratio = 0.5f * (2.2360679774997896964f - 1f); // (sqrt(5)-1)/2 ≈ 0.618
            int n = this.contours.Length;
            using var orientations = new NativeArray<int>(n, allocator);
            using var intersections = new NativeList<IntersectionRecord>(16, allocator);

            Span<float> xs = stackalloc float[3];
            Span<int> dys = stackalloc int[3];

            var contours = this.contours.AsArray().AsSpan();
            for (int i = 0; i < n; ++i) {
                ref var edges = ref contours[i].edges;
                if (orientations[i] != 0 || edges.Length == 0) continue;

                float y0 = edges[0].Point(0).y;
                float y1 = y0;
                foreach (var edge in edges) { y1 = edge.Point(1).y; if (y0 != y1) break; }
                foreach (var edge in edges) { y1 = edge.Point(Ratio).y; if (y0 != y1) break; }
                float y = lerp(y0, y1, Ratio);

                for (int j = 0; j < n; ++j) {
                    ref var otherEdges = ref contours[j].edges;
                    foreach (var edge in otherEdges) {
                        int count = edge.ScanlineIntersections(xs, dys, y);
                        for (int k = 0; k < count; ++k)
                            intersections.Add(new IntersectionRecord { x = xs[k], dir = dys[k], idx = j });
                    }
                }

                if (intersections.Length > 0) {
                    intersections.Sort(new IntersectionRecordByX());
                    var intersectionSpan = intersections.AsArray().AsSpan();
                    for (int j = 1; j < intersectionSpan.Length; ++j)
                        if (intersectionSpan[j].x == intersectionSpan[j - 1].x) {
                            intersectionSpan[j - 1].dir = 0;
                            intersectionSpan[j].dir = 0;
                        }
                    var orientationSpan = orientations.AsSpan();
                    for (int j = 0; j < intersectionSpan.Length; ++j) {
                        var rec = intersectionSpan[j];
                        if (rec.dir != 0)
                            orientationSpan[rec.idx] += 2 * ((j & 1) ^ (rec.dir > 0 ? 1 : 0)) - 1;
                    }
                    intersections.Clear();
                }
            }

            for (int i = 0; i < n; ++i)
                if (orientations[i] < 0)
                    this.contours[i].Reverse();
        }

        private struct IntersectionRecord {
            public float x;
            public int dir;
            public int idx;
        }

        private readonly struct IntersectionRecordByX : IComparer<IntersectionRecord> {
            public int Compare(IntersectionRecord a, IntersectionRecord b) => a.x.CompareTo(b.x);
        }

        private static void DeconvergeEdge(Span<EdgeSegment> edges, int idx, int param, float2 vector) {
            ref var e = ref edges[idx];
            switch (e.type) {
                case EdgeSegmentType.Quadratic:
                    e = e.Cubic;
                    goto case EdgeSegmentType.Cubic;
                case EdgeSegmentType.Cubic:
                    if (param == 0) e.p1 += length(e.p1 - e.p0) * vector;
                    else e.p2 += length(e.p2 - e.p3) * vector;
                    break;
            }
        }

        public void Dispose() {
            for (int i = 0; i < contours.Length; i++)
                contours[i].edges.Dispose();
            contours.Dispose();
        }
    }
}
