using System;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {
    public enum EdgeSegmentType : byte {
        Invalid = 0,
        Linear = 1,
        Quadratic = 2,
        Cubic = 3,
    }

    /// <summary>
    /// A single edge segment of a shape contour (tagged-union struct).
    /// </summary>
    public struct EdgeSegment {
        // Iterative cubic curve search parameters.
        private const int cubicSearchStarts = 4;
        private const int cubicSearchSteps = 4;
        public readonly EdgeSegmentType type;
        public EdgeColor color;
        public float2 p0, p1, p2, p3;

        // ── Constructors ──────────────────────────────────────────────────────────

        public EdgeSegment(float2 p0, float2 p1, EdgeColor color = EdgeColor.White) {
            type = EdgeSegmentType.Linear;
            this.color = color;
            this.p0 = p0;
            this.p1 = p1;
            p2 = default;
            p3 = default;
        }

        public EdgeSegment(float2 p0, float2 p1, float2 p2, EdgeColor color = EdgeColor.White) {
            type = EdgeSegmentType.Quadratic;
            this.color = color;
            this.p0 = p0;
            this.p1 = p1;
            this.p2 = p2;
            p3 = default;
        }

        public EdgeSegment(float2 p0, float2 p1, float2 p2, float2 p3, EdgeColor color = EdgeColor.White) {
            type = EdgeSegmentType.Cubic;
            this.color = color;
            this.p0 = p0;
            this.p1 = p1;
            this.p2 = p2;
            this.p3 = p3;
        }

        // ── Static factories ──────────────────────────────────────────────────────

        public static EdgeSegment Create(float2 p0, float2 p1, EdgeColor color = EdgeColor.White) =>
            new EdgeSegment(p0, p1, color);

        public static EdgeSegment Create(float2 p0, float2 p1, float2 p2, EdgeColor color = EdgeColor.White) {
            if (MathUtils.Cross(p1 - p0, p2 - p1) == 0)
                return new EdgeSegment(p0, p2, color);
            return new EdgeSegment(p0, p1, p2, color);
        }

        public static EdgeSegment Create(float2 p0, float2 p1, float2 p2, float2 p3, EdgeColor color = EdgeColor.White) {
            float2 p12 = p2 - p1;
            if (MathUtils.Cross(p1 - p0, p12) == 0 &&
                MathUtils.Cross(p12, p3 - p2) == 0)
                return new EdgeSegment(p0, p3, color);
            float2 mid = 1.5f * p1 - 0.5f * p0;
            if (all(mid == 1.5f * p2 - 0.5f * p3))
                return new EdgeSegment(p0, mid, p3, color);
            return new EdgeSegment(p0, p1, p2, p3, color);
        }


        // ── Point / Direction ─────────────────────────────────────────────────────

        public readonly float2 Point(float param) {
            switch (type) {
                case EdgeSegmentType.Linear:
                    return lerp(p0, p1, param);
                case EdgeSegmentType.Quadratic:
                    return lerp(lerp(p0, p1, param), lerp(p1, p2, param), param);
                case EdgeSegmentType.Cubic:
                    float2 p12 = lerp(p1, p2, param);
                    return lerp(lerp(lerp(p0, p1, param), p12, param), lerp(p12, lerp(p2, p3, param), param), param);
                default:
                    return default;
            }
        }

        public readonly float2 Direction(float param) {
            switch (type) {
                case EdgeSegmentType.Linear:
                    return p1 - p0;
                case EdgeSegmentType.Quadratic:
                    float2 tangent = lerp(p1 - p0, p2 - p1, param);
                    if (tangent.IsZero()) return p2 - p0;
                    return tangent;
                case EdgeSegmentType.Cubic:
                    tangent = lerp(lerp(p1 - p0, p2 - p1, param), lerp(p2 - p1, p3 - p2, param), param);
                    if (tangent.IsZero()) {
                        if (param == 0) return p2 - p0;
                        if (param == 1) return p3 - p1;
                    }
                    return tangent;
                default:
                    return default;
            }
        }

        public readonly float2 DirectionChange(float param) => type switch {
            EdgeSegmentType.Linear => default,
            EdgeSegmentType.Quadratic => (p2 - p1) - (p1 - p0),
            EdgeSegmentType.Cubic => lerp((p2 - p1) - (p1 - p0), (p3 - p2) - (p2 - p1), param),
            _ => default,
        };

        // ── Signed Distance ───────────────────────────────────────────────────────

        public readonly SignedDistance GetSignedDistance(float2 origin, out float param) {
            switch (type) {
                case EdgeSegmentType.Linear:
                    return GetSignedDistanceLinear(origin, out param);
                case EdgeSegmentType.Quadratic:
                    return GetSignedDistanceQuadratic(origin, out param);
                case EdgeSegmentType.Cubic:
                    return GetSignedDistanceCubic(origin, out param);
                default:
                    param = 0;
                    return SignedDistance.negativeInfinity;
            }
        }

        private readonly SignedDistance GetSignedDistanceLinear(float2 origin, out float param) {
            float2 aq = origin - p0;
            float2 ab = p1 - p0;
            param = dot(aq, ab) / lengthsq(ab);
            float2 eq = (param > 0.5f ? p1 : p0) - origin;
            float endpointDistanceSq = lengthsq(eq);
            if (param > 0 && param < 1) {
                float orthoDistance = dot(ab.GetOrthonormal(false), aq);
                if (orthoDistance * orthoDistance < endpointDistanceSq)
                    return new SignedDistance(orthoDistance, 0);
            }
            return new SignedDistance(
                MathUtils.NonZeroSign(MathUtils.Cross(aq, ab)) * sqrt(endpointDistanceSq),
                abs(dot(ab.NormalizeNoZero(), eq.NormalizeNoZero())));
        }

        private readonly SignedDistance GetSignedDistanceQuadratic(float2 origin, out float param) {
            float2 qa = p0 - origin;
            float2 ab = p1 - p0;
            float2 br = p2 - p1 - ab;
            float a = dot(br, br);
            float b = 3 * dot(ab, br);
            float c = 2 * dot(ab, ab) + dot(qa, br);
            float d = dot(qa, ab);
            int solutions = EquationSolver.SolveCubic(out float t0, out float t1, out float t2, a, b, c, d);

            float2 epDir = Direction(0);
            float minDistance = MathUtils.NonZeroSign(MathUtils.Cross(epDir, qa)) * length(qa);
            param = -dot(qa, epDir) / dot(epDir, epDir);
            {
                float distanceSq = lengthsq(p2 - origin);
                if (distanceSq < minDistance * minDistance) {
                    epDir = Direction(1);
                    minDistance = MathUtils.NonZeroSign(MathUtils.Cross(epDir, p2 - origin)) * sqrt(distanceSq);
                    param = dot(origin - p1, epDir) / dot(epDir, epDir);
                }
            }
            if (solutions >= 1) GetSignedDistanceQuadraticSolution(in qa, in ab, in br, ref minDistance, ref param, t0);
            if (solutions >= 2) GetSignedDistanceQuadraticSolution(in qa, in ab, in br, ref minDistance, ref param, t1);
            if (solutions >= 3) GetSignedDistanceQuadraticSolution(in qa, in ab, in br, ref minDistance, ref param, t2);
            if (param >= 0 && param <= 1)
                return new SignedDistance(minDistance, 0);
            if (param < 0.5f)
                return new SignedDistance(minDistance, abs(dot(Direction(0).NormalizeNoZero(), qa.NormalizeNoZero())));
            return new SignedDistance(minDistance, abs(dot(Direction(1).NormalizeNoZero(), (p2 - origin).NormalizeNoZero())));
        }

        private readonly void GetSignedDistanceQuadraticSolution(in float2 qa, in float2 ab, in float2 br, ref float minDistance, ref float param, float t) {
            if (t <= 0 || t >= 1) return;
            float2 qe = qa + 2 * t * ab + t * t * br;
            float distanceSq = lengthsq(qe);
            if (distanceSq > minDistance * minDistance) return;
            minDistance = MathUtils.NonZeroSign(MathUtils.Cross(ab + t * br, qe)) * sqrt(distanceSq);
            param = t;
        }

        private readonly SignedDistance GetSignedDistanceCubic(float2 origin, out float param) {
            float2 qa = p0 - origin;
            float2 ab = p1 - p0;
            float2 br = p2 - p1 - ab;
            float2 @as = (p3 - p2) - (p2 - p1) - br;

            float2 epDir = Direction(0);
            float minDistance = MathUtils.NonZeroSign(MathUtils.Cross(epDir, qa)) * length(qa);
            param = -dot(qa, epDir) / lengthsq(epDir);
            {
                float distanceSq = lengthsq(p3 - origin);
                if (distanceSq < minDistance * minDistance) {
                    epDir = Direction(1);
                    minDistance = MathUtils.NonZeroSign(MathUtils.Cross(epDir, p3 - origin)) * sqrt(distanceSq);
                    param = dot(epDir - (p3 - origin), epDir) / lengthsq(epDir);
                }
            }

            for (int i = 0; i <= cubicSearchStarts; ++i) {
                float t = 1f / cubicSearchStarts * i;
                float2 qe = qa + 3 * t * ab + 3 * t * t * br + t * t * t * @as;
                float2 d1 = 3 * ab + 6 * t * br + 3 * t * t * @as;
                float2 d2 = 6 * br + 6 * t * @as;
                float improvedT = t - dot(qe, d1) / (lengthsq(d1) + dot(qe, d2));
                if (improvedT > 0 && improvedT < 1) {
                    int remainingSteps = cubicSearchSteps;
                    do {
                        t = improvedT;
                        qe = qa + 3 * t * ab + 3 * t * t * br + t * t * t * @as;
                        d1 = 3 * ab + 6 * t * br + 3 * t * t * @as;
                        if (--remainingSteps == 0) break;
                        d2 = 6 * br + 6 * t * @as;
                        improvedT = t - dot(qe, d1) / (lengthsq(d1) + dot(qe, d2));
                    } while (improvedT > 0 && improvedT < 1);

                    float distanceSq = lengthsq(qe);
                    if (distanceSq < minDistance * minDistance) {
                        minDistance = MathUtils.NonZeroSign(MathUtils.Cross(d1, qe)) * sqrt(distanceSq);
                        param = t;
                    }
                }
            }

            if (param >= 0 && param <= 1)
                return new SignedDistance(minDistance, 0);
            if (param < 0.5f)
                return new SignedDistance(minDistance, abs(dot(Direction(0).NormalizeNoZero(), qa.NormalizeNoZero())));
            return new SignedDistance(minDistance, abs(dot(Direction(1).NormalizeNoZero(), (p3 - origin).NormalizeNoZero())));
        }

        // ── DistanceToPerpendicularDistance ───────────────────────────────────────

        public readonly void DistanceToPerpendicularDistance(ref SignedDistance distance, float2 origin, float param) {
            if (param < 0) {
                float2 dir = Direction(0).NormalizeNoZero();
                float2 aq = origin - Point(0);
                if (dot(aq, dir) < 0)
                    ApplyPerpendicular(ref distance, MathUtils.Cross(aq, dir));
            } else if (param > 1) {
                float2 dir = Direction(1).NormalizeNoZero();
                float2 bq = origin - Point(1);
                if (dot(bq, dir) > 0)
                    ApplyPerpendicular(ref distance, MathUtils.Cross(bq, dir));
            }
        }

        private static void ApplyPerpendicular(ref SignedDistance distance, float perpendicularDistance) {
            if (abs(perpendicularDistance) <= abs(distance.distance)) {
                distance.distance = perpendicularDistance;
                distance.dot = 0;
            }
        }

        // ── ScanlineIntersections ─────────────────────────────────────────────────

        public readonly int ScanlineIntersections(Span<float> x, Span<int> dy, float y) => type switch {
            EdgeSegmentType.Linear => ScanlineIntersectionsLinear(x, dy, y),
            EdgeSegmentType.Quadratic => ScanlineIntersectionsQuadratic(x, dy, y),
            EdgeSegmentType.Cubic => ScanlineIntersectionsCubic(x, dy, y),
            _ => 0,
        };

        private readonly int ScanlineIntersectionsLinear(Span<float> x, Span<int> dy, float y) {
            if ((y < p0.y || y >= p1.y) && (y < p1.y || y >= p0.y)) return 0;
            float param = (y - p0.y) / (p1.y - p0.y);
            x[0] = lerp(p0.x, p1.x, param);
            dy[0] = MathUtils.SignToInt(p1.y - p0.y);
            return 1;
        }

        private readonly int ScanlineIntersectionsQuadratic(Span<float> x, Span<int> dy, float y) {
            int total = 0;
            int nextDY = y > p0.y ? 1 : -1;
            x[total] = p0.x;
            if (p0.y == y) {
                if (p0.y < p1.y || (p0.y == p1.y && p0.y < p2.y))
                    dy[total++] = 1;
                else
                    nextDY = 1;
            }
            {
                float2 ab = p1 - p0;
                float2 br = p2 - p1 - ab;
                int solutions = EquationSolver.SolveQuadratic(out float ts0, out float ts1, br.y, 2 * ab.y, p0.y - y);
                if (solutions >= 2 && ts0 > ts1) {
                    (ts1, ts0) = (ts0, ts1);
                }
                if (solutions >= 1 && total < 2 && ts0 >= 0 && ts0 <= 1) {
                    x[total] = p0.x + 2 * ts0 * ab.x + ts0 * ts0 * br.x;
                    if (nextDY * (ab.y + ts0 * br.y) >= 0) { dy[total++] = nextDY; nextDY = -nextDY; }
                }
                if (solutions >= 2 && total < 2 && ts1 >= 0 && ts1 <= 1) {
                    x[total] = p0.x + 2 * ts1 * ab.x + ts1 * ts1 * br.x;
                    if (nextDY * (ab.y + ts1 * br.y) >= 0) { dy[total++] = nextDY; nextDY = -nextDY; }
                }
            }
            if (p2.y == y) {
                if (nextDY > 0 && total > 0) { --total; nextDY = -1; }
                if ((p2.y < p1.y || (p2.y == p1.y && p2.y < p0.y)) && total < 2) {
                    x[total] = p2.x;
                    if (nextDY < 0) { dy[total++] = -1; nextDY = 1; }
                }
            }
            if (nextDY != (y >= p2.y ? 1 : -1)) {
                if (total > 0) --total;
                else {
                    if (abs(p2.y - y) < abs(p0.y - y)) x[total] = p2.x;
                    dy[total++] = nextDY;
                }
            }
            return total;
        }

        private readonly int ScanlineIntersectionsCubic(Span<float> x, Span<int> dy, float y) {
            int total = 0;
            int nextDY = y > p0.y ? 1 : -1;
            x[total] = p0.x;
            if (p0.y == y) {
                if (p0.y < p1.y || (p0.y == p1.y && (p0.y < p2.y || (p0.y == p2.y && p0.y < p3.y))))
                    dy[total++] = 1;
                else
                    nextDY = 1;
            }
            {
                float2 ab = p1 - p0;
                float2 br = p2 - p1 - ab;
                float2 @as = (p3 - p2) - (p2 - p1) - br;
                int solutions = EquationSolver.SolveCubic(out float tc0, out float tc1, out float tc2, @as.y, 3 * br.y, 3 * ab.y, p0.y - y);
                if (solutions >= 2 && tc0 > tc1) {
                    (tc1, tc0) = (tc0, tc1);
                }
                if (solutions >= 3 && tc1 > tc2) {
                    (tc2, tc1) = (tc1, tc2);
                    if (tc0 > tc1) (tc0, tc1) = (tc1, tc0);
                }
                ScanlineIntersectionsCubicSolution(in ab, in br, in @as, tc0, ref nextDY, ref total, x, dy);
                ScanlineIntersectionsCubicSolution(in ab, in br, in @as, tc1, ref nextDY, ref total, x, dy);
                ScanlineIntersectionsCubicSolution(in ab, in br, in @as, tc2, ref nextDY, ref total, x, dy);
            }
            if (p3.y == y) {
                if (nextDY > 0 && total > 0) { --total; nextDY = -1; }
                if ((p3.y < p2.y || (p3.y == p2.y && (p3.y < p1.y || (p3.y == p1.y && p3.y < p0.y)))) && total < 3) {
                    x[total] = p3.x;
                    if (nextDY < 0) { dy[total++] = -1; nextDY = 1; }
                }
            }
            if (nextDY != (y >= p3.y ? 1 : -1)) {
                if (total > 0) --total;
                else {
                    if (abs(p3.y - y) < abs(p0.y - y)) x[total] = p3.x;
                    dy[total++] = nextDY;
                }
            }
            return total;
        }

        private readonly void ScanlineIntersectionsCubicSolution(in float2 ab, in float2 br, in float2 @as, float tc, ref int nextDY, ref int total, Span<float> x, Span<int> dy) {
            if (total >= 3 || tc < 0 || tc > 1) return;
            x[total] = p0.x + 3 * tc * ab.x + 3 * tc * tc * br.x + tc * tc * tc * @as.x;
            if (nextDY * (ab.y + 2 * tc * br.y + tc * tc * @as.y) < 0) return;
            dy[total++] = nextDY;
            nextDY = -nextDY;
        }

        // ── Bound ─────────────────────────────────────────────────────────────────

        public readonly void Bound(ref float4 bounds) {
            switch (type) {
                case EdgeSegmentType.Linear:
                    bounds = MathUtils.Bound(bounds, p0);
                    bounds = MathUtils.Bound(bounds, p1);
                    break;
                case EdgeSegmentType.Quadratic:
                    bounds = MathUtils.Bound(bounds, p0);
                    bounds = MathUtils.Bound(bounds, p2);
                    float2 bot = (p1 - p0) - (p2 - p1);
                    if (bot.x != 0) {
                        float param = (p1.x - p0.x) / bot.x;
                        Bound(ref bounds, param);
                    }
                    if (bot.y != 0) {
                        float param = (p1.y - p0.y) / bot.y;
                        Bound(ref bounds, param);
                    }
                    break;
                case EdgeSegmentType.Cubic:
                    bounds = MathUtils.Bound(bounds, p0);
                    bounds = MathUtils.Bound(bounds, p3);
                    float2 a0 = p1 - p0;
                    float2 a1 = 2 * (p2 - p1 - a0);
                    float2 a2 = p3 - 3 * p2 + 3 * p1 - p0;
                    int solutions = EquationSolver.SolveQuadratic(out float px0, out float px1, a2.x, a1.x, a0.x);
                    if (solutions >= 1) Bound(ref bounds, px0);
                    if (solutions >= 2) Bound(ref bounds, px1);
                    solutions = EquationSolver.SolveQuadratic(out float py0, out float py1, a2.y, a1.y, a0.y);
                    if (solutions >= 1) Bound(ref bounds, py0);
                    if (solutions >= 2) Bound(ref bounds, py1);
                    break;
            }
        }

        private readonly void Bound(ref float4 bounds, float param) {
            if (param < 0 || param > 1) return;
            bounds = MathUtils.Bound(bounds, Point(param));
        }

        // ── Reverse / MovePoint ───────────────────────────────────────────────────

        public void Reverse() {
            switch (type) {
                case EdgeSegmentType.Linear: (p1, p0) = (p0, p1); break;
                case EdgeSegmentType.Quadratic: (p2, p0) = (p0, p2); break;
                case EdgeSegmentType.Cubic: (p3, p0, p1, p2) = (p0, p3, p2, p1); break;
            }
        }

        public void MoveStartPoint(float2 to) {
            switch (type) {
                case EdgeSegmentType.Linear:
                    p0 = to;
                    break;
                case EdgeSegmentType.Quadratic:
                    float2 origSDir = p0 - p1;
                    float2 origP1 = p1;
                    p1 += MathUtils.Cross(p0 - p1, to - p0) / MathUtils.Cross(p0 - p1, p2 - p1) * (p2 - p1);
                    p0 = to;
                    if (dot(origSDir, p0 - p1) < 0) p1 = origP1;
                    break;
                case EdgeSegmentType.Cubic:
                    p1 += to - p0;
                    p0 = to;
                    break;
            }
        }

        public void MoveEndPoint(float2 to) {
            switch (type) {
                case EdgeSegmentType.Linear:
                    p1 = to;
                    break;
                case EdgeSegmentType.Quadratic:
                    float2 origEDir = p2 - p1;
                    float2 origP1 = p1;
                    p1 += MathUtils.Cross(p2 - p1, to - p2) / MathUtils.Cross(p2 - p1, p0 - p1) * (p0 - p1);
                    p2 = to;
                    if (dot(origEDir, p2 - p1) < 0) p1 = origP1;
                    break;
                case EdgeSegmentType.Cubic:
                    p2 += to - p3;
                    p3 = to;
                    break;
            }
        }

        // ── SplitInThirds ─────────────────────────────────────────────────────────

        public void SplitInThirds(out EdgeSegment part0, out EdgeSegment part1, out EdgeSegment part2) {
            switch (type) {
                case EdgeSegmentType.Linear:
                    part0 = new EdgeSegment(p0, Point(1f / 3f), color);
                    part1 = new EdgeSegment(Point(1f / 3f), Point(2f / 3f), color);
                    part2 = new EdgeSegment(Point(2f / 3f), p1, color);
                    break;
                case EdgeSegmentType.Quadratic:
                    part0 = new EdgeSegment(p0, lerp(p0, p1, 1f / 3f), Point(1f / 3f), color);
                    part1 = new EdgeSegment(Point(1f / 3f),
                        lerp(lerp(p0, p1, 5f / 9f), lerp(p1, p2, 4f / 9f), 0.5f),
                        Point(2f / 3f), color);
                    part2 = new EdgeSegment(Point(2f / 3f), lerp(p1, p2, 2f / 3f), p2, color);
                    break;
                case EdgeSegmentType.Cubic:
                    part0 = new EdgeSegment(p0,
                        p0.Equals(p1) ? p0 : lerp(p0, p1, 1f / 3f),
                        lerp(lerp(p0, p1, 1f / 3f), lerp(p1, p2, 1f / 3f), 1f / 3f),
                        Point(1f / 3f), color
                    );
                    part1 = new EdgeSegment(Point(1f / 3f),
                        lerp(lerp(lerp(p0, p1, 1f / 3f), lerp(p1, p2, 1f / 3f), 1f / 3f),
                        lerp(lerp(p1, p2, 1f / 3f), lerp(p2, p3, 1f / 3f), 1f / 3f), 2f / 3f),
                        lerp(lerp(lerp(p0, p1, 2f / 3f), lerp(p1, p2, 2f / 3f), 2f / 3f),
                        lerp(lerp(p1, p2, 2f / 3f), lerp(p2, p3, 2f / 3f), 2f / 3f), 1f / 3f),
                        Point(2f / 3f), color
                    );
                    part2 = new EdgeSegment(Point(2f / 3f),
                        lerp(lerp(p1, p2, 2f / 3f), lerp(p2, p3, 2f / 3f), 2f / 3f),
                        p2.Equals(p3) ? p3 : lerp(p2, p3, 2f / 3f),
                        p3, color
                    );
                    break;
                default:
                    part0 = default;
                    part1 = default;
                    part2 = default;
                    break;
            }
        }

        // ── ConvertToCubic (Quadratic only) ───────────────────────────────────────

        public readonly EdgeSegment Cubic =>
            new EdgeSegment(p0, lerp(p0, p1, 2f / 3f), lerp(p1, p2, 1f / 3f), p2, color);
    }
}
