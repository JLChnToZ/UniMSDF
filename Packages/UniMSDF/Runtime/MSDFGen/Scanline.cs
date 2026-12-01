using System;
using System.Collections.Generic;
using Unity.Collections;
using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>Fill rule dictates how intersection total is interpreted during rasterization.</summary>
    public enum FillRule {
        NonZero,
        Odd,
        Positive,
        Negative,
    }

    /// <summary>Represents a horizontal scanline intersecting a shape. Backed by native collections for Burst/Job compatibility.</summary>
    public struct NativeScanline : IDisposable {
        public struct Intersection {
            public float x;
            public int direction;
        }

        private NativeList<Intersection> intersections;
        private int lastIndex;

        public NativeScanline(Allocator allocator) {
            intersections = new NativeList<Intersection>(allocator);
            lastIndex = 0;
        }

        public static bool InterpretFillRule(int intersections, FillRule fillRule) {
            switch (fillRule) {
                case FillRule.NonZero: return intersections != 0;
                case FillRule.Odd: return (intersections & 1) != 0;
                case FillRule.Positive: return intersections > 0;
                case FillRule.Negative: return intersections < 0;
                default: return false;
            }
        }

        public static float Overlap(ref NativeScanline a, ref NativeScanline b, float xFrom, float xTo, FillRule fillRule) {
            float total = 0;
            bool aInside = false, bInside = false;
            int ai = 0, bi = 0;
            float ax = a.intersections.Length > 0 ? a.intersections[ai].x : xTo;
            float bx = b.intersections.Length > 0 ? b.intersections[bi].x : xTo;

            while (ax < xFrom || bx < xFrom) {
                float xNext = min(ax, bx);
                if (ax == xNext && ai < a.intersections.Length) { aInside = InterpretFillRule(a.intersections[ai].direction, fillRule); ax = ++ai < a.intersections.Length ? a.intersections[ai].x : xTo; }
                if (bx == xNext && bi < b.intersections.Length) { bInside = InterpretFillRule(b.intersections[bi].direction, fillRule); bx = ++bi < b.intersections.Length ? b.intersections[bi].x : xTo; }
            }

            float x = xFrom;
            while (ax < xTo || bx < xTo) {
                float xNext = min(ax, bx);
                if (aInside == bInside) total += xNext - x;
                if (ax == xNext && ai < a.intersections.Length) { aInside = InterpretFillRule(a.intersections[ai].direction, fillRule); ax = ++ai < a.intersections.Length ? a.intersections[ai].x : xTo; }
                if (bx == xNext && bi < b.intersections.Length) { bInside = InterpretFillRule(b.intersections[bi].direction, fillRule); bx = ++bi < b.intersections.Length ? b.intersections[bi].x : xTo; }
                x = xNext;
            }
            if (aInside == bInside) total += xTo - x;
            return total;
        }

        public void SetIntersections(NativeList<Intersection> src) {
            intersections.Clear();
            intersections.AddRange(src.AsArray());
            Preprocess();
        }

        public int CountIntersections(float x) => MoveTo(x) + 1;

        public int SumIntersections(float x) {
            int index = MoveTo(x);
            return index >= 0 ? intersections[index].direction : 0;
        }

        public bool Filled(float x, FillRule fillRule) => InterpretFillRule(SumIntersections(x), fillRule);

        private void Preprocess() {
            lastIndex = 0;
            if (intersections.Length > 0) {
                intersections.Sort(new IntersectionByXComparer());
                int totalDirection = 0;
                for (int i = 0; i < intersections.Length; ++i) {
                    totalDirection += intersections[i].direction;
                    var item = intersections[i];
                    item.direction = totalDirection;
                    intersections[i] = item;
                }
            }
        }

        private int MoveTo(float x) {
            if (intersections.Length == 0) return -1;
            int index = lastIndex;
            if (x < intersections[index].x) {
                do {
                    if (index == 0) { lastIndex = 0; return -1; }
                    --index;
                } while (x < intersections[index].x);
            } else {
                while (index < intersections.Length - 1 && x >= intersections[index + 1].x)
                    ++index;
            }
            lastIndex = index;
            return index;
        }

        public void Dispose() => intersections.Dispose();

        struct IntersectionByXComparer : IComparer<Intersection> {
            public int Compare(Intersection a, Intersection b) => a.x.CompareTo(b.x);
        }
    }

    /// <summary>Managed rasterization and sign correction built on shape scanlines.</summary>
    public static class ScanlineProcessing {
        public static void Rasterize(
            in Shape shape,
            NativeArray<float> output,
            int width,
            int height,
            in Projection projection,
            FillRule fillRule = FillRule.NonZero,
            Allocator allocator = Allocator.Temp) {
            if (output.Length != width * height)
                throw new ArgumentException("Output length must equal width * height.", nameof(output));
            if (width <= 0 || height <= 0)
                throw new ArgumentException("Raster dimensions must be positive.");
            var mutableShape = shape;
            var scanline = new NativeScanline(allocator);
            try {
                for (int logicalY = 0; logicalY < height; ++logicalY) {
                    int physicalY = mutableShape.inverseYAxis ? height - 1 - logicalY : logicalY;
                    mutableShape.GetScanline(ref scanline, projection.UnprojectY(logicalY + 0.5f));
                    for (int x = 0; x < width; ++x) {
                        float shapeX = projection.UnprojectX(x + 0.5f);
                        output[physicalY * width + x] = scanline.Filled(shapeX, fillRule) ? 1f : 0f;
                    }
                }
            } finally {
                scanline.Dispose();
            }
        }

        /// <summary>
        /// Corrects mapped distance signs to agree with a shape rasterization.
        /// Values are reflected around the mapped zero value.
        /// </summary>
        public static void CorrectDistanceSigns(
            ref NativeFloatBitmap distanceField,
            in Shape shape,
            in SDFTransformation transformation,
            FillRule fillRule = FillRule.NonZero,
            Allocator allocator = Allocator.Temp) {
            if (distanceField.channels < 1)
                throw new ArgumentException("Distance field must have at least one channel.", nameof(distanceField));
            float zero = transformation.distanceMapping.Map(0f);
            var mutableShape = shape;
            var scanline = new NativeScanline(allocator);
            try {
                for (int logicalY = 0; logicalY < distanceField.height; ++logicalY) {
                    int physicalY = mutableShape.inverseYAxis ?
                        distanceField.height - 1 - logicalY :
                        logicalY;
                    mutableShape.GetScanline(ref scanline,
                        transformation.UnprojectY(logicalY + 0.5f));
                    for (int x = 0; x < distanceField.width; ++x) {
                        bool filled = scanline.Filled(
                            transformation.UnprojectX(x + 0.5f), fillRule);
                        float representative = distanceField[x, physicalY, 0];
                        if (distanceField.channels >= 3)
                            representative = Median3(representative,
                                distanceField[x, physicalY, 1],
                                distanceField[x, physicalY, 2]);
                        if (filled != (representative >= zero)) {
                            int index = distanceField.PixelIndex(x, physicalY);
                            int valueChannels = distanceField.channels;
                            for (int channel = 0; channel < valueChannels; ++channel)
                                distanceField.data[index + channel] =
                                    2f * zero - distanceField.data[index + channel];
                        }
                    }
                }
            } finally {
                scanline.Dispose();
            }
        }

        private static float Median3(float a, float b, float c) {
            if (a > b) (a, b) = (b, a);
            if (b > c) b = c;
            return max(a, b);
        }
    }
}
