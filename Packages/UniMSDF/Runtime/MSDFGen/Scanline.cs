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
}
