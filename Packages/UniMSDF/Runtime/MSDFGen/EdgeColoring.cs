using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>
    /// Edge coloring assigns colors to the edges of a shape for multi-channel SDF generation.
    /// Edge colors must be assigned before calling GenerateMSDF or GenerateMTSDF.
    /// </summary>
    public static class EdgeColoring {
        private const int edgeLengthPrecision = 4;

        private static bool IsCorner(float2 aDir, float2 bDir, float crossThreshold) =>
            dot(aDir, bDir) <= 0 || abs(MathUtils.Cross(aDir, bDir)) > crossThreshold;

        private static float EstimateEdgeLength(in EdgeSegment edge) {
            float len = 0;
            float2 prev = edge.Point(0);
            for (int i = 1; i <= edgeLengthPrecision; ++i) {
                float2 cur = edge.Point(1f / edgeLengthPrecision * i);
                len += length(cur - prev);
                prev = cur;
            }
            return len;
        }

        private static int SymmetricalTrichotomy(int position, int n) =>
            (int)(3 + 2.875F * position / (n - 1) - 1.4375F + 0.5F) - 3;

        private static int SeedExtract2(ref ulong seed) { int v = (int)(seed & 1); seed >>= 1; return v; }
        private static int SeedExtract3(ref ulong seed) { int v = (int)(seed % 3); seed /= 3; return v; }

        // Inline lookup: { -1, 0, 1, 0, 2, 2, 1, 0 } — maps a bitmask of available colors to the first available color index.
        private static int FirstPossibleColor(int mask) => mask switch {
            1 => 0, 2 => 1, 3 => 0, 4 => 2, 5 => 2, 6 => 1, _ => 0
        };

        private static EdgeColor InitColor(ref ulong seed) => SeedExtract3(ref seed) switch {
            0 => EdgeColor.Cyan, 1 => EdgeColor.Magenta, _ => EdgeColor.Yellow
        };

        private static void SwitchColor(ref EdgeColor color, ref ulong seed) {
            int shifted = (int)color << (1 + SeedExtract2(ref seed));
            color = (EdgeColor)((shifted | (shifted >> 3)) & (int)EdgeColor.White);
        }

        private static void SwitchColor(ref EdgeColor color, ref ulong seed, EdgeColor banned) {
            EdgeColor combined = color & banned;
            if (combined == EdgeColor.Red || combined == EdgeColor.Green || combined == EdgeColor.Blue) {
                color = combined ^ EdgeColor.White;
                return;
            }
            SwitchColor(ref color, ref seed);
        }

        /// <summary>
        /// Assigns colors to edges of the shape in accordance to the multi-channel distance field technique.
        /// May split some edges if necessary.
        /// </summary>
        /// <param name="shape">The shape whose edges will be colored.</param>
        /// <param name="angleThreshold">Maximum angle (radians) to be considered a corner. Typical value: 3 (~172°).</param>
        /// <param name="seed">Optional seed for color selection randomization.</param>
        /// <param name="allocator">Allocator for temporary native collections.</param>
        public static void EdgeColoringSimple(in Shape shape, float angleThreshold, ulong seed = 0, Allocator allocator = Allocator.Temp) {
            float crossThreshold = sin(angleThreshold);
            EdgeColor color = InitColor(ref seed);
            using var corners = new NativeList<int>(allocator);

            var contours = shape.contours.AsArray().AsSpan();
            for (int i = 0; i < contours.Length; ++i) {
                ref var edges = ref contours[i].edges;
                if (edges.Length == 0) continue;

                corners.Clear();
                float2 prevDirection = edges[^1].Direction(1);
                for (int index = 0; index < edges.Length; ++index) {
                    if (IsCorner(prevDirection.NormalizeNoZero(), edges[index].Direction(0).NormalizeNoZero(), crossThreshold))
                        corners.Add(index);
                    prevDirection = edges[index].Direction(1);
                }

                switch (corners.Length) {
                    case 0: // Smooth contour — all edges get the same color
                        SwitchColor(ref color, ref seed);
                        var edgesArray = edges.AsArray().AsSpan();
                        for (int _i = 0; _i < edges.Length; _i++)
                            edgesArray[_i].color = color;
                        break;
                    case 1: // "Teardrop" case — single corner
                        Span<EdgeColor> colors = stackalloc EdgeColor[3];
                        SwitchColor(ref color, ref seed);
                        colors[0] = color;
                        colors[1] = EdgeColor.White;
                        SwitchColor(ref color, ref seed);
                        colors[2] = color;
                        int corner = corners[0];
                        int m = edges.Length;

                        if (m >= 3) {
                            for (int j = 0; j < m; ++j) {
                                int idx = (corner + j) % m;
                                var e = edges[idx]; e.color = colors[1 + SymmetricalTrichotomy(j, m)]; edges[idx] = e;
                            }
                        } else if (m >= 1) {
                            Span<EdgeSegment> parts = stackalloc EdgeSegment[7];
                            edges[0].SplitInThirds(out parts[0 + 3 * corner], out parts[1 + 3 * corner], out parts[2 + 3 * corner]);

                            if (m >= 2) {
                                edges[1].SplitInThirds(out parts[3 - 3 * corner], out parts[4 - 3 * corner], out parts[5 - 3 * corner]);
                                parts[0].color = parts[1].color = colors[0];
                                parts[2].color = parts[3].color = colors[1];
                                parts[4].color = parts[5].color = colors[2];
                            } else {
                                parts[0].color = colors[0];
                                parts[1].color = colors[1];
                                parts[2].color = colors[2];
                            }

                            edges.Clear();
                            for (int j = 0; j < (m >= 2 ? 6 : 3); ++j)
                                edges.Add(parts[j]);
                        }
                        break;
                    default: // Multiple corners
                        int cornerCount = corners.Length;
                        int spline = 0;
                        int start = corners[0];
                        m = edges.Length;
                        SwitchColor(ref color, ref seed);
                        EdgeColor initialColor = color;
                        edgesArray = edges.AsArray().AsSpan();
                        for (int j = 0; j < m; ++j) {
                            int index = (start + j) % m;
                            if (spline + 1 < cornerCount && corners[spline + 1] == index) {
                                ++spline;
                                SwitchColor(ref color, ref seed, (EdgeColor)((spline == cornerCount - 1 ? 1 : 0) * (int)initialColor));
                            }
                            edgesArray[index].color = color;
                        }
                        break;
                }
            }
        }

        struct CornerInfo {
            public int index;
            public float prevEdgeLengthEstimate;
            public bool minor;
            public EdgeColor color;
        }

        /// <summary>
        /// Assigns colors to edges using the "ink trap" variant that handles minor corners.
        /// </summary>
        public static void EdgeColoringInkTrap(in Shape shape, float angleThreshold, ulong seed = 0, Allocator allocator = Allocator.Temp) {
            float crossThreshold = sin(angleThreshold);
            EdgeColor color = InitColor(ref seed);
            var contours = shape.contours.AsArray().AsSpan();
            using var corners = new NativeList<CornerInfo>(allocator);
            for (int i = 0; i < contours.Length; ++i) {
                ref var edges = ref contours[i].edges;
                if (edges.Length == 0) continue;
                corners.Clear();
                float splineLength = 0;
                float2 prevDirection = edges[^1].Direction(1);
                for (int j = 0; j < edges.Length; j++) {
                    if (IsCorner(prevDirection.NormalizeNoZero(), edges[j].Direction(0).NormalizeNoZero(), crossThreshold)) {
                        corners.Add(new CornerInfo { index = j, prevEdgeLengthEstimate = splineLength, minor = false, color = EdgeColor.Black });
                        splineLength = 0;
                    }
                    splineLength += EstimateEdgeLength(edges[j]);
                    prevDirection = edges[j].Direction(1);
                }
                switch (corners.Length) {
                    case 0:
                        SwitchColor(ref color, ref seed);
                        var edgesArray = edges.AsArray().AsSpan();
                        for (int _i = 0; _i < edges.Length; _i++)
                            edgesArray[_i].color = color;
                        break;
                    case 1:
                        Span<EdgeColor> colors = stackalloc EdgeColor[3];
                        SwitchColor(ref color, ref seed);
                        colors[0] = color;
                        colors[1] = EdgeColor.White;
                        SwitchColor(ref color, ref seed);
                        colors[2] = color;
                        int corner = corners[0].index;
                        int m = edges.Length;
                        if (m >= 3) {
                            for (int j = 0; j < m; j++) {
                                int idx = (corner + j) % m;
                                var e = edges[idx]; e.color = colors[1 + SymmetricalTrichotomy(j, m)]; edges[idx] = e;
                            }
                        } else if (m >= 1) {
                            Span<EdgeSegment> parts = stackalloc EdgeSegment[7];
                            edges[0].SplitInThirds(out parts[0 + 3 * corner], out parts[1 + 3 * corner], out parts[2 + 3 * corner]);
                            if (m >= 2) {
                                edges[1].SplitInThirds(out parts[3 - 3 * corner], out parts[4 - 3 * corner], out parts[5 - 3 * corner]);
                                parts[0].color = parts[1].color = colors[0];
                                parts[2].color = parts[3].color = colors[1];
                                parts[4].color = parts[5].color = colors[2];
                            } else {
                                parts[0].color = colors[0];
                                parts[1].color = colors[1];
                                parts[2].color = colors[2];
                            }
                            edges.Clear();
                            for (int j = 0; j < (m >= 2 ? 6 : 3); j++)
                                edges.Add(parts[j]);
                        }
                        break;
                    default:
                        var cornerArray = corners.AsArray().AsSpan();
                        int cornerCount = corners.Length;
                        int majorCornerCount = cornerCount;
                        if (cornerCount > 3) {
                            // Accumulate remaining spline length into first corner
                            cornerArray[0].prevEdgeLengthEstimate += splineLength;
                            // Mark minor corners (local minima in length)
                            for (int j = 0; j < cornerCount; j++) {
                                if (cornerArray[j].prevEdgeLengthEstimate > cornerArray[(j + 1) % cornerCount].prevEdgeLengthEstimate &&
                                    cornerArray[(j + 1) % cornerCount].prevEdgeLengthEstimate < cornerArray[(j + 2) % cornerCount].prevEdgeLengthEstimate) {
                                    cornerArray[(j + 1) % cornerCount].minor = true;
                                    majorCornerCount--;
                                }
                            }
                        }
                        EdgeColor initialColor = EdgeColor.Black;
                        for (int j = 0; j < cornerCount; j++) {
                            if (!cornerArray[j].minor) {
                                --majorCornerCount;
                                SwitchColor(ref color, ref seed, majorCornerCount == 0 ? initialColor : EdgeColor.Black);
                                cornerArray[j].color = color;
                                if (initialColor == EdgeColor.Black)
                                    initialColor = color;
                            }
                        }
                        for (int j = 0; j < cornerCount; j++) {
                            if (cornerArray[j].minor) {
                                EdgeColor nextColor = cornerArray[(j + 1) % cornerCount].color;
                                cornerArray[j].color = (color & nextColor) ^ EdgeColor.White;
                            } else
                                color = cornerArray[j].color;
                        }
                        int spline = 0;
                        int start = cornerArray[0].index;
                        color = cornerArray[0].color;
                        m = edges.Length;
                        edgesArray = edges.AsArray().AsSpan();
                        for (int j = 0; j < m; j++) {
                            int idx = (start + j) % m;
                            if (spline + 1 < cornerCount && cornerArray[spline + 1].index == idx)
                                color = cornerArray[++spline].color;
                            edgesArray[idx].color = color;
                        }
                        break;
                }
            }
        }

        private const int EdgeDistancePrecision = 16;
        private const int MaxRecolorSteps = 16;

        private static float EdgeToEdgeDistance(in EdgeSegment a, in EdgeSegment b, int precision) {
            if (a.Point(0).Equals(b.Point(0)) || a.Point(0).Equals(b.Point(1)) || a.Point(1).Equals(b.Point(0)) || a.Point(1).Equals(b.Point(1)))
                return 0;
            float iFac = 1f / precision;
            float minDist = length(b.Point(0) - a.Point(0));
            for (int i = 0; i <= precision; i++) {
                float t = iFac * i;
                float d = abs(a.GetSignedDistance(b.Point(t), out _).distance);
                if (d < minDist) minDist = d;
            }
            for (int i = 0; i <= precision; i++) {
                float t = iFac * i;
                float d = abs(b.GetSignedDistance(a.Point(t), out _).distance);
                if (d < minDist) minDist = d;
            }
            return minDist;
        }

        private static float SplineToSplineDistance(Span<EdgeSegment> segs, int aStart, int aEnd, int bStart, int bEnd, int precision) {
            float minDist = float.PositiveInfinity;
            for (int ai = aStart; ai < aEnd; ai++)
                for (int bi = bStart; bi < bEnd && minDist > 0; bi++) {
                    float d = EdgeToEdgeDistance(in segs[ai], in segs[bi], precision);
                    if (d < minDist) minDist = d;
                }
            return minDist;
        }

        private static int VertexPossibleColors(Span<int> coloring, Span<int> edgeVec, int vertexCount) {
            int used = 0;
            for (int i = 0; i < vertexCount; i++)
                if (edgeVec[i] != 0 && coloring[i] >= 0)
                    used |= 1 << coloring[i];
            return 7 & ~used;
        }

        private static void UncolorSameNeighbors(NativeQueue<int> uncolored, Span<int> coloring, Span<int> edgeMatrix, int vertex, int vertexCount) {
            for (int i = vertex + 1; i < vertexCount; i++)
                if (edgeMatrix[vertex * vertexCount + i] != 0 && coloring[i] == coloring[vertex]) {
                    coloring[i] = -1;
                    uncolored.Enqueue(i);
                }
            for (int i = 0; i < vertex; i++)
                if (edgeMatrix[vertex * vertexCount + i] != 0 && coloring[i] == coloring[vertex]) {
                    coloring[i] = -1;
                    uncolored.Enqueue(i);
                }
        }

        private static bool TryAddEdge(Span<int> coloring, Span<int> edgeMatrix, int vertexCount, int va, int vb, Span<int> coloringBuf, Allocator allocator) {
            edgeMatrix[va * vertexCount + vb] = 1;
            edgeMatrix[vb * vertexCount + va] = 1;
            if (coloring[va] != coloring[vb]) return true;

            // Build edge vector for vb
            using var ev = new NativeArray<int>(vertexCount, allocator);
            var evi = ev.AsSpan();
            for (int i = 0; i < vertexCount; i++) evi[i] = edgeMatrix[vb * vertexCount + i];
            int bPossible = VertexPossibleColors(coloring, evi, vertexCount);
            if (bPossible != 0) {
                coloring[vb] = FirstPossibleColor(bPossible);
                return true;
            }

            coloring.CopyTo(coloringBuf);
            using var queue = new NativeQueue<int>(allocator);
            coloringBuf[vb] = FirstPossibleColor(7 & ~(1 << coloringBuf[va]));
            // shadow local coloring
            Span<int> lc = coloringBuf;
            UncolorSameNeighbors(queue, lc, edgeMatrix, vb, vertexCount);
            int step = 0;
            while (queue.Count > 0 && step < MaxRecolorSteps) {
                int vi = queue.Dequeue();
                for (int i = 0; i < vertexCount; i++) evi[i] = edgeMatrix[vi * vertexCount + i];
                int possible = VertexPossibleColors(lc, evi, vertexCount);
                if (possible != 0) {
                    lc[vi] = FirstPossibleColor(possible);
                    continue;
                }
                do {
                    lc[vi] = step++ % 3;
                } while (edgeMatrix[vi * vertexCount + va] != 0 && lc[vi] == lc[va]);
                UncolorSameNeighbors(queue, lc, edgeMatrix, vi, vertexCount);
            }
            if (queue.Count > 0) {
                edgeMatrix[va * vertexCount + vb] = 0;
                edgeMatrix[vb * vertexCount + va] = 0;
                return false;
            }
            coloringBuf.CopyTo(coloring);
            return true;
        }

        private static void ColorSecondDegreeGraph(Span<int> coloring, Span<int> edgeMatrix, int vertexCount, ulong seed) {
            for (int i = 0; i < vertexCount; i++) {
                int possible = 7;
                for (int j = 0; j < i; j++)
                    if (edgeMatrix[i * vertexCount + j] != 0)
                        possible &= ~(1 << coloring[j]);
                coloring[i] = possible switch {
                    1 => 0,
                    2 => 1,
                    3 => SeedExtract2(ref seed),
                    4 => 2,
                    5 => (1 - SeedExtract2(ref seed)) * 2,
                    6 => SeedExtract2(ref seed) + 1,
                    _ => (SeedExtract3(ref seed) + i) % 3,
                };
            }
        }

        /// <summary>
        /// Assigns colors by computing distances between splines to minimize color conflicts.
        /// </summary>
        public static void EdgeColoringByDistance(in Shape shape, float angleThreshold, ulong seed = 0, Allocator allocator = Allocator.Temp) {
            float crossThreshold = sin(angleThreshold);
            using var edgeSegments = new NativeList<EdgeSegment>(allocator);
            using var edgeLocations = new NativeList<EdgeLocation>(allocator);
            using var splineStarts = new NativeList<int>(allocator);
            using var corners = new NativeList<int>(allocator);

            var contours = shape.contours.AsArray().AsSpan();
            for (int i = 0; i < contours.Length; ++i) {
                ref var edges = ref contours[i].edges;
                if (edges.Length == 0) continue;

                corners.Clear();
                float2 prevDirection = edges[^1].Direction(1);
                for (int j = 0; j < edges.Length; j++) {
                    if (IsCorner(prevDirection.NormalizeNoZero(), edges[j].Direction(0).NormalizeNoZero(), crossThreshold))
                        corners.Add(j);
                    prevDirection = edges[j].Direction(1);
                }

                splineStarts.Add(edgeSegments.Length);

                switch (corners.Length) {
                    case 0:
                        for (int j = 0; j < edges.Length; ++j) {
                            edgeSegments.Add(edges[j]);
                            edgeLocations.Add(new EdgeLocation(i, j));
                        }
                        break;
                    case 1:
                        int corner = corners[0];
                        int m = edges.Length;
                        if (m >= 3) {
                            var edgesArray = edges.AsArray().AsSpan();
                            for (int j = 0; j < m; j++) {
                                if (j == m / 2) splineStarts.Add(edgeSegments.Length);
                                int idx2 = (corner + j) % m;
                                if (SymmetricalTrichotomy(j, m) != 0) {
                                    edgeSegments.Add(edges[idx2]);
                                    edgeLocations.Add(new EdgeLocation(i, idx2));
                                } else
                                    edgesArray[idx2].color = EdgeColor.White;
                            }
                        } else if (m >= 1) {
                            Span<EdgeSegment> parts = stackalloc EdgeSegment[7];
                            edges[0].SplitInThirds(out parts[0 + 3 * corner], out parts[1 + 3 * corner], out parts[2 + 3 * corner]);
                            if (m >= 2) {
                                edges[1].SplitInThirds(out parts[3 - 3 * corner], out parts[4 - 3 * corner], out parts[5 - 3 * corner]);
                                edgeSegments.Add(parts[0]); edgeSegments.Add(parts[1]);
                                edgeLocations.Add(new EdgeLocation(i, 0)); edgeLocations.Add(new EdgeLocation(i, 1));
                                parts[2].color = parts[3].color = EdgeColor.White;
                                splineStarts.Add(edgeSegments.Length);
                                edgeSegments.Add(parts[4]); edgeSegments.Add(parts[5]);
                                edgeLocations.Add(new EdgeLocation(i, 4)); edgeLocations.Add(new EdgeLocation(i, 5));
                            } else {
                                edgeSegments.Add(parts[0]);
                                edgeLocations.Add(new EdgeLocation(i, 0));
                                parts[1].color = EdgeColor.White;
                                splineStarts.Add(edgeSegments.Length);
                                edgeSegments.Add(parts[2]);
                                edgeLocations.Add(new EdgeLocation(i, 2));
                            }
                            edges.Clear();
                            for (int j = 0; j < (m >= 2 ? 6 : 3); j++)
                                edges.Add(parts[j]);
                        }
                        break;
                    default:
                        int cornerCount = corners.Length;
                        int spline = 0;
                        int start = corners[0];
                        m = edges.Length;
                        for (int j = 0; j < m; j++) {
                            int idx = (start + j) % m;
                            if (spline + 1 < cornerCount && corners[spline + 1] == idx) {
                                splineStarts.Add(edgeSegments.Length);
                                ++spline;
                            }
                            edgeSegments.Add(edges[idx]);
                            edgeLocations.Add(new EdgeLocation(i, idx));
                        }

                        break;
                }
            }
            splineStarts.Add(edgeSegments.Length);

            int segmentCount = edgeSegments.Length;
            int splineCount = splineStarts.Length - 1;
            if (splineCount == 0) return;

            // Build NxN distance matrix
            using var distanceStorage = new NativeArray<float>(splineCount * splineCount, allocator);
            var distanceStorageArray = distanceStorage.AsSpan();
            var segArray = edgeSegments.AsArray().AsSpan();
            for (int i = 0; i < splineCount; i++) {
                distanceStorageArray[i * splineCount + i] = -1;
                for (int j = i + 1; j < splineCount; j++) {
                    float d = SplineToSplineDistance(segArray, splineStarts[i], splineStarts[i + 1], splineStarts[j], splineStarts[j + 1], EdgeDistancePrecision);
                    distanceStorageArray[i * splineCount + j] = d;
                    distanceStorageArray[j * splineCount + i] = d;
                }
            }

            // Build sorted list of graph edge indices
            using var graphEdgeIndices = new NativeList<int>(allocator);
            for (int i = 0; i < splineCount; i++)
                for (int j = i + 1; j < splineCount; j++)
                    graphEdgeIndices.Add(i * splineCount + j);
            graphEdgeIndices.Sort(new DistanceStorageComparer(distanceStorage));

            using var edgeMatrix = new NativeArray<int>(splineCount * splineCount, allocator);
            using var coloring = new NativeArray<int>(splineCount, allocator);
            using var rollback = new NativeArray<int>(splineCount, allocator);

            int nextEdge = 0;
            var edgeMatrixArray = edgeMatrix.AsSpan();
            // Process zero-distance edges
            for (; nextEdge < graphEdgeIndices.Length && distanceStorage[graphEdgeIndices[nextEdge]] == 0; nextEdge++) {
                int elem = graphEdgeIndices[nextEdge];
                int row = elem / splineCount;
                int col = elem % splineCount;
                edgeMatrixArray[row * splineCount + col] = 1;
                edgeMatrixArray[col * splineCount + row] = 1;
            }

            ColorSecondDegreeGraph(coloring, edgeMatrix, splineCount, seed);

            // Process remaining edges
            for (; nextEdge < graphEdgeIndices.Length; nextEdge++) {
                int elem = graphEdgeIndices[nextEdge];
                TryAddEdge(coloring, edgeMatrixArray, splineCount, elem / splineCount, elem % splineCount, rollback, allocator);
            }

            // Assign colors
            int splineIdx = -1;
            for (int i = 0; i < segmentCount; i++) {
                if (splineStarts[splineIdx + 1] == i) splineIdx++;
                var color = coloring[splineIdx] switch { 0 => EdgeColor.Red, 1 => EdgeColor.Green, _ => EdgeColor.Blue };
                segArray[i].color = color;
                EdgeLocation location = edgeLocations[i];
                var targetContour = shape.contours[location.contour];
                var targetEdge = targetContour.edges[location.edge];
                targetEdge.color = color;
                targetContour.edges[location.edge] = targetEdge;
            }
        }

        private readonly struct EdgeLocation {
            public readonly int contour;
            public readonly int edge;

            public EdgeLocation(int contour, int edge) {
                this.contour = contour;
                this.edge = edge;
            }
        }

        readonly struct DistanceStorageComparer : IComparer<int> {
            private readonly NativeArray<float> distances;

            public DistanceStorageComparer(NativeArray<float> distances) {
                this.distances = distances;
            }

            public int Compare(int a, int b) {
                float da = distances[a];
                float db = distances[b];
                return da.CompareTo(db);
            }
        }
    }
}
