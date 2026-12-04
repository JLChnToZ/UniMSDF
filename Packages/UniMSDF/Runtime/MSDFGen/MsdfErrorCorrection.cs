using System;
using Unity.Collections;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>
    /// Implements the MSDF error correction pass that fixes texel artifacts.
    /// Ported from MSDFErrorCorrection.cpp by Viktor Chlumsky.
    /// </summary>
    public struct MsdfErrorCorrection : IDisposable {
        private const float artifactTEpsilon = 0.01f;
        private const float protectionRadiusTolerance = 1.001f;
        private NativeArray<StencilFlags> stencil;
        private readonly int width;
        private readonly int height;
        private readonly SDFTransformation transformation;
        private float minDeviationRatio;
        private float minImproveRatio;

        public MsdfErrorCorrection(NativeFloatBitmap sdf, SDFTransformation transformation, Allocator allocator) {
            width = sdf.width;
            height = sdf.height;
            stencil = new NativeArray<StencilFlags>(width * height, allocator);
            this.transformation = transformation;
            minDeviationRatio = ErrorCorrectionConfig.defaultMinDeviationRatio;
            minImproveRatio = ErrorCorrectionConfig.defaultMinImproveRatio;
        }

        public void Dispose() => stencil.Dispose();

        public void SetMinDeviationRatio(float v) => minDeviationRatio = v;
        public void SetMinImproveRatio(float v) => minImproveRatio = v;

        // Physical row index in stencil/bitmap for a given logical y
        private readonly int PhysRow(int logY, bool invY) => invY ? height - 1 - logY : logY;

        // Returns the median of 3 floats
        private static float Med(ReadOnlySpan<float> p) => MathUtils.Median(p[0], p[1], p[2]);

        // Bilinear interpolation at logical position pos
        private static void InterpolateLogical(NativeFloatBitmap sdf, float2 pos, bool invY, Span<float> result) {
            float2 pixel = clamp(pos, 0f, float2(sdf.width, sdf.height)) - 0.5f;
            int2 coordinate0 = (int2)floor(pixel);
            int2 coordinate1 = coordinate0 + 1;
            float2 fraction = pixel - coordinate0;
            coordinate0 = clamp(coordinate0, 0, int2(sdf.width - 1, sdf.height - 1));
            coordinate1 = clamp(coordinate1, 0, int2(sdf.width - 1, sdf.height - 1));
            int l = coordinate0.x;
            int b = coordinate0.y;
            int r = coordinate1.x;
            int t = coordinate1.y;
            int physB = invY ? sdf.height - 1 - b : b;
            int physT = invY ? sdf.height - 1 - t : t;
            for (int i = 0; i < 3 && i < sdf.channels; i++)
                result[i] = lerp(
                    lerp(sdf[l, physB, i], sdf[r, physB, i], fraction.x),
                    lerp(sdf[l, physT, i], sdf[r, physT, i], fraction.x),
                    fraction.y);
        }

        // Mark four corner texels around a shape corner as protected
        public void ProtectCorners(Shape shape) {
            var s = stencil.AsSpan();
            bool invY = shape.inverseYAxis;
            foreach (var contour in shape.contours) {
                if (contour.edges.Length == 0) continue;
                var prevEdge = contour.edges[^1];
                foreach (var edge in contour.edges) {
                    int commonColor = (int)(prevEdge.color & edge.color);
                    // Color changes = corner
                    if ((commonColor & (commonColor - 1)) == 0) {
                        int2 coordinate = (int2)floor(
                            transformation.Project(edge.Point(0)) - 0.5f);
                        int2 nextCoordinate = coordinate + 1;
                        int l = coordinate.x;
                        int b = coordinate.y;
                        int rr = nextCoordinate.x;
                        int tt = nextCoordinate.y;
                        if (l < width && b < height && rr >= 0 && tt >= 0) {
                            if (l >= 0 && b >= 0) s[PhysRow(b, invY) * width + l] |= StencilFlags.Protected;
                            if (rr < width && b >= 0) s[PhysRow(b, invY) * width + rr] |= StencilFlags.Protected;
                            if (l >= 0 && tt < height) s[PhysRow(tt, invY) * width + l] |= StencilFlags.Protected;
                            if (rr < width && tt < height) s[PhysRow(tt, invY) * width + rr] |= StencilFlags.Protected;
                        }
                    }
                    prevEdge = edge;
                }
            }
        }

        // Mark texels near edges as protected (3-channel variant)
        public void ProtectEdges(NativeFloatBitmap sdf) {
            var s = stencil.AsSpan();
            Span<float> left = stackalloc float[3], right = stackalloc float[3];
            Span<float> bottom = stackalloc float[3], top2 = stackalloc float[3];
            Span<float> lb = stackalloc float[3], rb = stackalloc float[3], lt = stackalloc float[3], rt2 = stackalloc float[3];

            float delta1 = transformation.distanceMapping.MapDelta(1);
            float3 radius = protectionRadiusTolerance * float3(
                length(transformation.UnprojectVector(float2(delta1, 0f))),
                length(transformation.UnprojectVector(float2(0f, delta1))),
                length(transformation.UnprojectVector(float2(delta1))));
            float hRadius = radius.x;
            for (int pr = 0; pr < height; pr++) {
                GetPixel3(sdf, 0, pr, left);
                GetPixel3(sdf, 1, pr, right);
                for (int x = 0; x < width - 1; x++) {
                    float lm = Med(left), rm = Med(right);
                    if (abs(lm - 0.5f) + abs(rm - 0.5f) < hRadius) {
                        int mask = EdgeBetweenTexels(left, right);
                        if (mask != 0) {
                            if (IsExtremeChannel(left, lm, mask)) s[pr * width + x] |= StencilFlags.Protected;
                            if (IsExtremeChannel(right, rm, mask)) s[pr * width + x + 1] |= StencilFlags.Protected;
                        }
                    }
                    CopyPixel(right, left);
                    if (x + 2 < width) GetPixel3(sdf, x + 2, pr, right);
                }
            }

            // Vertical pairs
            float vRadius = radius.y;
            for (int pr = 0; pr < height - 1; pr++) {
                for (int x = 0; x < width; x++) {
                    GetPixel3(sdf, x, pr, bottom);
                    GetPixel3(sdf, x, pr + 1, top2);
                    float bm = Med(bottom), tm = Med(top2);
                    if (abs(bm - 0.5f) + abs(tm - 0.5f) < vRadius) {
                        int mask = EdgeBetweenTexels(bottom, top2);
                        if (mask != 0) {
                            if (IsExtremeChannel(bottom, bm, mask)) s[pr * width + x] |= StencilFlags.Protected;
                            if (IsExtremeChannel(top2, tm, mask)) s[(pr + 1) * width + x] |= StencilFlags.Protected;
                        }
                    }
                }
            }

            // Diagonal pairs
            float dRadius = radius.z;
            for (int pr = 0; pr < height - 1; pr++) {
                GetPixel3(sdf, 0, pr, lb);
                GetPixel3(sdf, 1, pr, rb);
                GetPixel3(sdf, 0, pr + 1, lt);
                GetPixel3(sdf, 1, pr + 1, rt2);
                for (int x = 0; x < width - 1; x++) {
                    float mlb = Med(lb), mrb = Med(rb), mlt = Med(lt), mrt = Med(rt2);
                    if (abs(mlb - 0.5f) + abs(mrt - 0.5f) < dRadius) {
                        int mask = EdgeBetweenTexels(lb, rt2);
                        if (mask != 0) {
                            if (IsExtremeChannel(lb, mlb, mask)) s[pr * width + x] |= StencilFlags.Protected;
                            if (IsExtremeChannel(rt2, mrt, mask)) s[(pr + 1) * width + x + 1] |= StencilFlags.Protected;
                        }
                    }
                    if (abs(mrb - 0.5f) + abs(mlt - 0.5f) < dRadius) {
                        int mask = EdgeBetweenTexels(rb, lt);
                        if (mask != 0) {
                            if (IsExtremeChannel(rb, mrb, mask)) s[pr * width + x + 1] |= StencilFlags.Protected;
                            if (IsExtremeChannel(lt, mlt, mask)) s[(pr + 1) * width + x] |= StencilFlags.Protected;
                        }
                    }
                    CopyPixel(rb, lb); CopyPixel(rt2, lt);
                    if (x + 2 < width) {
                        GetPixel3(sdf, x + 2, pr, rb);
                        GetPixel3(sdf, x + 2, pr + 1, rt2);
                    }
                }
            }
        }

        public void ProtectAll() {
            var s = stencil.AsSpan();
            for (int i = 0; i < s.Length; i++) s[i] |= StencilFlags.Protected;
        }

        // Shape-independent error detection
        public void FindErrors(NativeFloatBitmap sdf) {
            var s = stencil.AsSpan();
            float delta1 = transformation.distanceMapping.MapDelta(1);
            float3 span = minDeviationRatio * float3(
                length(transformation.UnprojectVector(float2(delta1, 0f))),
                length(transformation.UnprojectVector(float2(0f, delta1))),
                length(transformation.UnprojectVector(float2(delta1))));
            float hSpan = span.x;
            float vSpan = span.y;
            float dSpan = span.z;

            Span<float> c = stackalloc float[3], nb = stackalloc float[3];
            Span<float> l2 = stackalloc float[3], b2 = stackalloc float[3], r2 = stackalloc float[3], t2 = stackalloc float[3];
            for (int pr = 0; pr < height; pr++) {
                for (int x = 0; x < width; x++) {
                    GetPixel3(sdf, x, pr, c);
                    float cm = Med(c);
                    bool pf = (s[pr * width + x] & StencilFlags.Protected) != 0;
                    bool hasError = false;
                    if (!hasError && x > 0) { GetPixel3(sdf, x - 1, pr, nb); hasError = HasLinearArtifact(cm, c, nb, hSpan, pf); }
                    if (!hasError && pr > 0) { GetPixel3(sdf, x, pr - 1, nb); hasError = HasLinearArtifact(cm, c, nb, vSpan, pf); }
                    if (!hasError && x < width - 1) { GetPixel3(sdf, x + 1, pr, nb); hasError = HasLinearArtifact(cm, c, nb, hSpan, pf); }
                    if (!hasError && pr < height - 1) { GetPixel3(sdf, x, pr + 1, nb); hasError = HasLinearArtifact(cm, c, nb, vSpan, pf); }
                    if (!hasError) {
                        bool hasL = x > 0; bool hasBel = pr > 0;
                        bool hasR2 = x < width - 1; bool hasT2 = pr < height - 1;
                        if (hasL) GetPixel3(sdf, x - 1, pr, l2);
                        if (hasBel) GetPixel3(sdf, x, pr - 1, b2);
                        if (hasR2) GetPixel3(sdf, x + 1, pr, r2);
                        if (hasT2) GetPixel3(sdf, x, pr + 1, t2);
                        if (!hasError && hasL && hasBel) { GetPixel3(sdf, x - 1, pr - 1, nb); hasError = HasDiagonalArtifact(cm, c, l2, b2, nb, dSpan, pf); }
                        if (!hasError && hasR2 && hasBel) { GetPixel3(sdf, x + 1, pr - 1, nb); hasError = HasDiagonalArtifact(cm, c, r2, b2, nb, dSpan, pf); }
                        if (!hasError && hasL && hasT2) { GetPixel3(sdf, x - 1, pr + 1, nb); hasError = HasDiagonalArtifact(cm, c, l2, t2, nb, dSpan, pf); }
                        if (!hasError && hasR2 && hasT2) { GetPixel3(sdf, x + 1, pr + 1, nb); hasError = HasDiagonalArtifact(cm, c, r2, t2, nb, dSpan, pf); }
                    }
                    if (hasError) s[pr * width + x] |= StencilFlags.Error;
                }
            }
        }

        // Shape-aware error detection using perpendicular distance finder
        public void FindErrorsWithShape(NativeFloatBitmap sdf, Shape shape, bool overlapSupport) {
            if (overlapSupport)
                FindErrorsWithShape<OverlappingContourCombiner<PerpendicularDistanceSelector, float>, PerpendicularDistanceSelector>(sdf, shape);
            else
                FindErrorsWithShape<SimpleContourCombiner<PerpendicularDistanceSelector, float>, PerpendicularDistanceSelector>(sdf, shape);
        }

        private void FindErrorsWithShape<TCombiner, TSelector>(NativeFloatBitmap sdf, Shape shape)
            where TCombiner : unmanaged, IContourCombiner<TSelector, float>
            where TSelector : unmanaged, IEdgeSelector<TSelector, float> {
            bool invY = shape.inverseYAxis;
            float delta1 = transformation.distanceMapping.MapDelta(1);
            float3 span = minDeviationRatio * float3(
                length(transformation.UnprojectVector(float2(delta1, 0f))),
                length(transformation.UnprojectVector(float2(0f, delta1))),
                length(transformation.UnprojectVector(float2(delta1))));
            float hSpan = span.x;
            float vSpan = span.y;
            float dSpan = span.z;

            // Build the distance finder
            using var finder = new ShapeDistanceFinder<TCombiner, TSelector, float>(shape);

            float2 texelSize = transformation.UnprojectVector(float2(1f, 1f));

            Span<float> c = stackalloc float[3], nb = stackalloc float[3], l2 = stackalloc float[3], b2 = stackalloc float[3];
            Span<float> r2 = stackalloc float[3], t2 = stackalloc float[3];
            Span<float> oldMSD = stackalloc float[3];

            var s = stencil.AsSpan();
            int xDir = 1;
            for (int logY = 0; logY < height; logY++) {
                int physRow = PhysRow(logY, invY);
                int x = xDir < 0 ? width - 1 : 0;
                for (int col = 0; col < width; col++, x += xDir) {
                    if ((s[physRow * width + x] & StencilFlags.Error) != 0) continue;

                    GetPixel3(sdf, x, physRow, c);
                    float cm = Med(c);
                    bool pf = (s[physRow * width + x] & StencilFlags.Protected) != 0;

                    float2 shapeCoord = transformation.Unproject(float2(x + 0.5f, logY + 0.5f));
                    float2 sdfCoord = float2(x + 0.5f, logY + 0.5f);

                    var checker = new ShapeArtifactChecker<TCombiner, TSelector>(
                        sdf, invY, c, pf, shapeCoord, sdfCoord, texelSize, in finder, transformation.distanceMapping, minImproveRatio, oldMSD
                    );

                    bool hasL = x > 0; bool hasBel = logY > 0;
                    bool hasR2 = x < width - 1; bool hasT2 = logY < height - 1;
                    int rowB = hasBel ? PhysRow(logY - 1, invY) : 0, rowT = hasT2 ? PhysRow(logY + 1, invY) : 0;
                    if (hasL) GetPixel3(sdf, x - 1, physRow, l2);
                    if (hasBel) GetPixel3(sdf, x, rowB, b2);
                    if (hasR2) GetPixel3(sdf, x + 1, physRow, r2);
                    if (hasT2) GetPixel3(sdf, x, rowT, t2);

                    bool hasError =
                        (hasL && HasLinearArtifactShape(in checker, cm, c, l2, float2(-1f, 0f), hSpan)) ||
                        (hasBel && HasLinearArtifactShape(in checker, cm, c, b2, float2(0f, -1f), vSpan)) ||
                        (hasR2 && HasLinearArtifactShape(in checker, cm, c, r2, float2(1f, 0f), hSpan)) ||
                        (hasT2 && HasLinearArtifactShape(in checker, cm, c, t2, float2(0f, 1f), vSpan));
                    if (!hasError) {
                        if (!hasError && hasL && hasBel) { GetPixel3(sdf, x - 1, rowB, nb); hasError = HasDiagonalArtifactShape(in checker, cm, c, l2, b2, nb, float2(-1f, -1f), dSpan); }
                        if (!hasError && hasR2 && hasBel) { GetPixel3(sdf, x + 1, rowB, nb); hasError = HasDiagonalArtifactShape(in checker, cm, c, r2, b2, nb, float2(1f, -1f), dSpan); }
                        if (!hasError && hasL && hasT2) { GetPixel3(sdf, x - 1, rowT, nb); hasError = HasDiagonalArtifactShape(in checker, cm, c, l2, t2, nb, float2(-1f, 1f), dSpan); }
                        if (!hasError && hasR2 && hasT2) { GetPixel3(sdf, x + 1, rowT, nb); hasError = HasDiagonalArtifactShape(in checker, cm, c, r2, t2, nb, float2(1f, 1f), dSpan); }
                    }
                    if (hasError)
                        s[physRow * width + x] |= StencilFlags.Error;
                }
                xDir = -xDir;
            }
        }

        // Replace errored texels with median
        public readonly void Apply(ref NativeFloatBitmap sdf) {
            var s = stencil.AsSpan();
            for (int pr = 0; pr < height; pr++) {
                for (int x = 0; x < width; x++) {
                    if ((s[pr * width + x] & StencilFlags.Error) != 0) {
                        float m = MathUtils.Median(sdf[x, pr, 0], sdf[x, pr, 1], sdf[x, pr, 2]);
                        sdf[x, pr, 0] = m;
                        sdf[x, pr, 1] = m;
                        sdf[x, pr, 2] = m;
                    }
                }
            }
        }

        // Entry point called from MsdfGen
        public static void ApplyToShape(ref NativeFloatBitmap sdf, in Shape shape, in SDFTransformation transformation, MSDFGeneratorConfig? config, Allocator allocator = Allocator.Temp) {
            var ec2 = config.HasValue ? config.Value.errorCorrection : ErrorCorrectionConfig.Default;
            if (ec2.errorCorrectionMode == ErrorCorrectionConfig.Mode.Disabled ||
                sdf.width < 2 || sdf.height < 2)
                return;

            using var ec = new MsdfErrorCorrection(sdf, transformation, allocator);
            ec.SetMinDeviationRatio(ec2.minDeviationRatio);
            ec.SetMinImproveRatio(ec2.minImproveRatio);

            switch (ec2.errorCorrectionMode) {
                case ErrorCorrectionConfig.Mode.EdgePriority:
                    ec.ProtectCorners(shape);
                    ec.ProtectEdges(sdf);
                    break;
                case ErrorCorrectionConfig.Mode.EdgeOnly:
                    ec.ProtectAll();
                    break;
            }

            if (ec2.distCheck == ErrorCorrectionConfig.DistanceCheckMode.DoNotCheckDistance ||
               (ec2.distCheck == ErrorCorrectionConfig.DistanceCheckMode.CheckDistanceAtEdge &&
                ec2.errorCorrectionMode != ErrorCorrectionConfig.Mode.EdgeOnly)) {
                ec.FindErrors(sdf);
                if (ec2.distCheck == ErrorCorrectionConfig.DistanceCheckMode.CheckDistanceAtEdge)
                    ec.ProtectAll();
            }

            if (ec2.distCheck == ErrorCorrectionConfig.DistanceCheckMode.AlwaysCheckDistance ||
                ec2.distCheck == ErrorCorrectionConfig.DistanceCheckMode.CheckDistanceAtEdge) {
                bool overlap = config.HasValue ? config.Value.overlapSupport : true;
                ec.FindErrorsWithShape(sdf, shape, overlap);
            }

            ec.Apply(ref sdf);
        }

        // ── Helpers ─────────────────────────────────────────────────────────────────

        private static bool GetPixel3(NativeFloatBitmap sdf, int x, int pr, Span<float> result) {
            int idx = sdf.PixelIndex(x, pr);
            result[0] = sdf.data[idx];
            result[1] = sdf.data[idx + 1];
            result[2] = sdf.data[idx + 2];
            return true;
        }

        private static void CopyPixel(ReadOnlySpan<float> src, Span<float> dst) {
            dst[0] = src[0]; dst[1] = src[1]; dst[2] = src[2];
        }

        private static bool EdgeBetweenTexelsChannel(ReadOnlySpan<float> a, ReadOnlySpan<float> b, int ch) {
            float denom = a[ch] - b[ch];
            if (denom == 0) return false;
            float t = (a[ch] - 0.5f) / denom;
            if (t > 0 && t < 1) {
                float3 interpolated = lerp(ToFloat3(a), ToFloat3(b), t);
                return MathUtils.Median(interpolated.x, interpolated.y, interpolated.z) ==
                    interpolated[ch];
            }
            return false;
        }

        private static int EdgeBetweenTexels(ReadOnlySpan<float> a, ReadOnlySpan<float> b) {
            return (int)EdgeColor.Red * (EdgeBetweenTexelsChannel(a, b, 0) ? 1 : 0) +
                   (int)EdgeColor.Green * (EdgeBetweenTexelsChannel(a, b, 1) ? 1 : 0) +
                   (int)EdgeColor.Blue * (EdgeBetweenTexelsChannel(a, b, 2) ? 1 : 0);
        }

        private static bool IsExtremeChannel(ReadOnlySpan<float> msd, float m, int mask) {
            return ((mask & (int)EdgeColor.Red) != 0 && msd[0] != m) ||
                   ((mask & (int)EdgeColor.Green) != 0 && msd[1] != m) ||
                   ((mask & (int)EdgeColor.Blue) != 0 && msd[2] != m);
        }

        private static float InterpolatedMedianLinear(ReadOnlySpan<float> a, ReadOnlySpan<float> b, float t)
            => Median(lerp(ToFloat3(a), ToFloat3(b), t));

        private static float InterpolatedMedianBilinear(ReadOnlySpan<float> a, ReadOnlySpan<float> l, ReadOnlySpan<float> q, float t)
            => Median(t * (t * ToFloat3(q) + ToFloat3(l)) + ToFloat3(a));

        private static float InterpolatedMedianBilinear(float a0, float a1, float a2, float l0, float l1, float l2, float q0, float q1, float q2, float t)
            => Median(
                t * (t * float3(q0, q1, q2) + float3(l0, l1, l2)) +
                float3(a0, a1, a2));

        private static float3 ToFloat3(ReadOnlySpan<float> value) =>
            float3(value[0], value[1], value[2]);

        private static float Median(float3 value) =>
            MathUtils.Median(value.x, value.y, value.z);

        // ── BaseArtifactClassifier ────────────────────────────────────────────────

        private static int RangeTest(float span, bool protectedFlags, float at, float bt, float xt, float am, float bm, float xm) {
            if ((am > 0.5f && bm > 0.5f && xm <= 0.5f) ||
                (am < 0.5f && bm < 0.5f && xm >= 0.5f) ||
                (!protectedFlags && MathUtils.Median(am, bm, xm) != xm)) {
                float axSpan = (xt - at) * span;
                float bxSpan = (bt - xt) * span;
                if (!(xm >= am - axSpan && xm <= am + axSpan && xm >= bm - bxSpan && xm <= bm + bxSpan))
                    return 3; // CANDIDATE | ARTIFACT
                return 1; // CANDIDATE
            }
            return 0;
        }

        private static bool HasLinearArtifactInner(float span, bool protectedFlags, float am, float bm, ReadOnlySpan<float> a, ReadOnlySpan<float> b, float dA, float dB) {
            float denom = dA - dB;
            if (denom == 0) return false;
            float t = dA / denom;
            if (t > artifactTEpsilon && t < 1 - artifactTEpsilon) {
                float xm = InterpolatedMedianLinear(a, b, t);
                int flags = RangeTest(span, protectedFlags, 0, 1, t, am, bm, xm);
                return (flags & 2) != 0;
            }
            return false;
        }

        private static bool HasLinearArtifact(float am, ReadOnlySpan<float> a, ReadOnlySpan<float> b, float span, bool protectedFlags) {
            float bm = MathUtils.Median(b[0], b[1], b[2]);
            return abs(am - 0.5f) >= abs(bm - 0.5f) && (
                HasLinearArtifactInner(span, protectedFlags, am, bm, a, b, a[1] - a[0], b[1] - b[0]) ||
                HasLinearArtifactInner(span, protectedFlags, am, bm, a, b, a[2] - a[1], b[2] - b[1]) ||
                HasLinearArtifactInner(span, protectedFlags, am, bm, a, b, a[0] - a[2], b[0] - b[2]));
        }

        private static bool HasDiagonalArtifactInner(float span, bool protectedFlags, float am, float dm, ReadOnlySpan<float> a, float l0, float l1, float l2, float q0, float q1, float q2, float dA, float dBC, float dD, float tEx0, float tEx1) {
            int solutions = EquationSolver.SolveQuadratic(out float ti0, out float ti1, dD - dBC + dA, dBC - 2 * dA, dA);
            if (solutions >= 1 && ti0 > artifactTEpsilon && ti0 < 1 - artifactTEpsilon) {
                float xm = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, ti0);
                int rangeFlags = RangeTest(span, protectedFlags, 0, 1, ti0, am, dm, xm);
                if (tEx0 > 0 && tEx0 < 1) {
                    float tEnd0 = 0, tEnd1 = 1; float em0 = am, em1 = dm;
                    if (tEx0 > ti0) { tEnd1 = tEx0; em1 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx0); } else { tEnd0 = tEx0; em0 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx0); }
                    rangeFlags |= RangeTest(span, protectedFlags, tEnd0, tEnd1, ti0, em0, em1, xm);
                }
                if (tEx1 > 0 && tEx1 < 1) {
                    float tEnd0 = 0, tEnd1 = 1; float em0 = am, em1 = dm;
                    if (tEx1 > ti0) { tEnd1 = tEx1; em1 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx1); } else { tEnd0 = tEx1; em0 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx1); }
                    rangeFlags |= RangeTest(span, protectedFlags, tEnd0, tEnd1, ti0, em0, em1, xm);
                }
                if ((rangeFlags & 2) != 0) return true;
            }
            if (solutions >= 2 && ti1 > artifactTEpsilon && ti1 < 1 - artifactTEpsilon) {
                float xm = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, ti1);
                int rangeFlags = RangeTest(span, protectedFlags, 0, 1, ti1, am, dm, xm);
                if (tEx0 > 0 && tEx0 < 1) {
                    float tEnd0 = 0, tEnd1 = 1; float em0 = am, em1 = dm;
                    if (tEx0 > ti1) { tEnd1 = tEx0; em1 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx0); } else { tEnd0 = tEx0; em0 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx0); }
                    rangeFlags |= RangeTest(span, protectedFlags, tEnd0, tEnd1, ti1, em0, em1, xm);
                }
                if (tEx1 > 0 && tEx1 < 1) {
                    float tEnd0 = 0, tEnd1 = 1; float em0 = am, em1 = dm;
                    if (tEx1 > ti1) { tEnd1 = tEx1; em1 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx1); } else { tEnd0 = tEx1; em0 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx1); }
                    rangeFlags |= RangeTest(span, protectedFlags, tEnd0, tEnd1, ti1, em0, em1, xm);
                }
                if ((rangeFlags & 2) != 0) return true;
            }
            return false;
        }

        private static bool HasDiagonalArtifact(float am, ReadOnlySpan<float> a, ReadOnlySpan<float> b, ReadOnlySpan<float> c2, ReadOnlySpan<float> d, float span, bool protectedFlags) {
            float dm = MathUtils.Median(d[0], d[1], d[2]);
            if (abs(am - 0.5f) >= abs(dm - 0.5f)) {
                float3 av = ToFloat3(a);
                float3 abc = av - ToFloat3(b) - ToFloat3(c2);
                float3 lv = -av - abc;
                float3 qv = ToFloat3(d) + abc;
                float3 tEx = -0.5f * lv / qv;
                return HasDiagonalArtifactInner(span, protectedFlags, am, dm, a, lv.x, lv.y, lv.z, qv.x, qv.y, qv.z, a[1] - a[0], b[1] - b[0] + c2[1] - c2[0], d[1] - d[0], tEx.x, tEx.y) ||
                       HasDiagonalArtifactInner(span, protectedFlags, am, dm, a, lv.x, lv.y, lv.z, qv.x, qv.y, qv.z, a[2] - a[1], b[2] - b[1] + c2[2] - c2[1], d[2] - d[1], tEx.y, tEx.z) ||
                       HasDiagonalArtifactInner(span, protectedFlags, am, dm, a, lv.x, lv.y, lv.z, qv.x, qv.y, qv.z, a[0] - a[2], b[0] - b[2] + c2[0] - c2[2], d[0] - d[2], tEx.z, tEx.x);
            }
            return false;
        }

        // Shape-aware versions using ShapeArtifactChecker
        private static bool HasLinearArtifactShape<TCombiner, TSelector>(in ShapeArtifactChecker<TCombiner, TSelector> checker, float am, ReadOnlySpan<float> a, ReadOnlySpan<float> b, float2 direction, float span)
            where TCombiner : unmanaged, IContourCombiner<TSelector, float>
            where TSelector : unmanaged, IEdgeSelector<TSelector, float> {
            float bm = MathUtils.Median(b[0], b[1], b[2]);
            if (abs(am - 0.5f) < abs(bm - 0.5f)) return false;
            return HasLinearArtifactInnerShape(in checker, am, bm, a, b, direction, span, a[1] - a[0], b[1] - b[0]) ||
                   HasLinearArtifactInnerShape(in checker, am, bm, a, b, direction, span, a[2] - a[1], b[2] - b[1]) ||
                   HasLinearArtifactInnerShape(in checker, am, bm, a, b, direction, span, a[0] - a[2], b[0] - b[2]);
        }

        private static bool HasLinearArtifactInnerShape<TCombiner, TSelector>(in ShapeArtifactChecker<TCombiner, TSelector> checker, float am, float bm, ReadOnlySpan<float> a, ReadOnlySpan<float> b, float2 direction, float span, float dA, float dB)
            where TCombiner : unmanaged, IContourCombiner<TSelector, float>
            where TSelector : unmanaged, IEdgeSelector<TSelector, float> {
            float denom = dA - dB;
            if (denom == 0) return false;
            float t = dA / denom;
            if (t > artifactTEpsilon && t < 1 - artifactTEpsilon) {
                float xm = InterpolatedMedianLinear(a, b, t);
                int flags = RangeTest(span, checker.protectedFlags, 0, 1, t, am, bm, xm);
                return checker.Evaluate(t, xm, flags, direction);
            }
            return false;
        }

        private static bool HasDiagonalArtifactShape<TCombiner, TSelector>(in ShapeArtifactChecker<TCombiner, TSelector> checker, float am, ReadOnlySpan<float> a, ReadOnlySpan<float> b, ReadOnlySpan<float> c2, ReadOnlySpan<float> d, float2 direction, float span)
            where TCombiner : unmanaged, IContourCombiner<TSelector, float>
            where TSelector : unmanaged, IEdgeSelector<TSelector, float> {
            float dm = MathUtils.Median(d[0], d[1], d[2]);
            if (abs(am - 0.5f) < abs(dm - 0.5f)) return false;
            float3 av = ToFloat3(a);
            float3 abc = av - ToFloat3(b) - ToFloat3(c2);
            float3 lv = -av - abc;
            float3 qv = ToFloat3(d) + abc;
            float3 tEx = -0.5f * lv / qv;
            return HasDiagonalArtifactInnerShape(in checker, am, dm, a, lv.x, lv.y, lv.z, qv.x, qv.y, qv.z, direction, span, a[1] - a[0], b[1] - b[0] + c2[1] - c2[0], d[1] - d[0], tEx.x, tEx.y) ||
                   HasDiagonalArtifactInnerShape(in checker, am, dm, a, lv.x, lv.y, lv.z, qv.x, qv.y, qv.z, direction, span, a[2] - a[1], b[2] - b[1] + c2[2] - c2[1], d[2] - d[1], tEx.y, tEx.z) ||
                   HasDiagonalArtifactInnerShape(in checker, am, dm, a, lv.x, lv.y, lv.z, qv.x, qv.y, qv.z, direction, span, a[0] - a[2], b[0] - b[2] + c2[0] - c2[2], d[0] - d[2], tEx.z, tEx.x);
        }

        private static bool HasDiagonalArtifactInnerShape<TCombiner, TSelector>(in ShapeArtifactChecker<TCombiner, TSelector> checker, float am, float dm, ReadOnlySpan<float> a, float l0, float l1, float l2, float q0, float q1, float q2, float2 direction, float span, float dA, float dBC, float dD, float tEx0, float tEx1)
            where TCombiner : unmanaged, IContourCombiner<TSelector, float>
            where TSelector : unmanaged, IEdgeSelector<TSelector, float> {
            int solutions = EquationSolver.SolveQuadratic(out float ti0, out float ti1, dD - dBC + dA, dBC - 2 * dA, dA);
            if (solutions >= 1 && ti0 > artifactTEpsilon && ti0 < 1 - artifactTEpsilon) {
                float xm = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, ti0);
                int rangeFlags = RangeTest(span, checker.protectedFlags, 0, 1, ti0, am, dm, xm);
                if (tEx0 > 0 && tEx0 < 1) {
                    float tEnd0 = 0, tEnd1 = 1; float em0 = am, em1 = dm;
                    if (tEx0 > ti0) { tEnd1 = tEx0; em1 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx0); } else { tEnd0 = tEx0; em0 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx0); }
                    rangeFlags |= RangeTest(span, checker.protectedFlags, tEnd0, tEnd1, ti0, em0, em1, xm);
                }
                if (tEx1 > 0 && tEx1 < 1) {
                    float tEnd0 = 0, tEnd1 = 1; float em0 = am, em1 = dm;
                    if (tEx1 > ti0) { tEnd1 = tEx1; em1 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx1); } else { tEnd0 = tEx1; em0 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx1); }
                    rangeFlags |= RangeTest(span, checker.protectedFlags, tEnd0, tEnd1, ti0, em0, em1, xm);
                }
                if (checker.Evaluate(ti0, xm, rangeFlags, direction)) return true;
            }
            if (solutions >= 2 && ti1 > artifactTEpsilon && ti1 < 1 - artifactTEpsilon) {
                float xm = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, ti1);
                int rangeFlags = RangeTest(span, checker.protectedFlags, 0, 1, ti1, am, dm, xm);
                if (tEx0 > 0 && tEx0 < 1) {
                    float tEnd0 = 0, tEnd1 = 1; float em0 = am, em1 = dm;
                    if (tEx0 > ti1) { tEnd1 = tEx0; em1 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx0); } else { tEnd0 = tEx0; em0 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx0); }
                    rangeFlags |= RangeTest(span, checker.protectedFlags, tEnd0, tEnd1, ti1, em0, em1, xm);
                }
                if (tEx1 > 0 && tEx1 < 1) {
                    float tEnd0 = 0, tEnd1 = 1; float em0 = am, em1 = dm;
                    if (tEx1 > ti1) { tEnd1 = tEx1; em1 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx1); } else { tEnd0 = tEx1; em0 = InterpolatedMedianBilinear(a[0], a[1], a[2], l0, l1, l2, q0, q1, q2, tEx1); }
                    rangeFlags |= RangeTest(span, checker.protectedFlags, tEnd0, tEnd1, ti1, em0, em1, xm);
                }
                if (checker.Evaluate(ti1, xm, rangeFlags, direction)) return true;
            }
            return false;
        }

        // Helper struct for shape-aware artifact evaluation
        private ref struct ShapeArtifactChecker<TCombiner, TSelector>
            where TCombiner : unmanaged, IContourCombiner<TSelector, float>
            where TSelector : unmanaged, IEdgeSelector<TSelector, float> {
            private readonly NativeFloatBitmap sdf;
            private readonly bool invY;
            private readonly ReadOnlySpan<float> msd;
            public readonly bool protectedFlags;
            private readonly float2 shapeCoord;
            private readonly float2 sdfCoord;
            private readonly float2 texelSize;
            private readonly ShapeDistanceFinder<TCombiner, TSelector, float> distFinder;
            private readonly DistanceMapping distanceMapping;
            private readonly float minImproveRatio;
            private Span<float> oldMSD;

            public ShapeArtifactChecker(NativeFloatBitmap sdf, bool invY, ReadOnlySpan<float> msd, bool protectedFlags, float2 shapeCoord, float2 sdfCoord, float2 texelSize, in ShapeDistanceFinder<TCombiner, TSelector, float> distFinder, DistanceMapping distanceMapping, float minImproveRatio, Span<float> oldMSD) {
                this.sdf = sdf;
                this.invY = invY;
                this.msd = msd;
                this.protectedFlags = protectedFlags;
                this.shapeCoord = shapeCoord;
                this.sdfCoord = sdfCoord;
                this.texelSize = texelSize;
                this.distFinder = distFinder;
                this.distanceMapping = distanceMapping;
                this.minImproveRatio = minImproveRatio;
                this.oldMSD = oldMSD;
            }

            public bool Evaluate(float t, float m, int flags, float2 direction) {
                if ((flags & 1) != 0) { // CANDIDATE
                    if ((flags & 2) != 0) return true; // ARTIFACT
                    float2 tVector = t * direction;
                    InterpolateLogical(sdf, sdfCoord + tVector, invY, oldMSD);
                    float aWeight = (1 - abs(tVector.x)) * (1 - abs(tVector.y));
                    float aPSD = MathUtils.Median(msd[0], msd[1], msd[2]);
                    float3 updated =
                        ToFloat3(oldMSD) + aWeight * (aPSD - ToFloat3(msd));
                    float oldPSD = MathUtils.Median(oldMSD[0], oldMSD[1], oldMSD[2]);
                    float newPSD = Median(updated);
                    float refPSD = distanceMapping.Map(distFinder.Distance(shapeCoord + tVector * texelSize));
                    return minImproveRatio * abs(newPSD - refPSD) < abs(oldPSD - refPSD);
                }
                return false;
            }
        }

        [Flags]
        enum StencilFlags : byte {
            None = 0,
            Error = 1,
            Protected = 2
        }
    }
}

