using System;
using Unity.Collections;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {
    public interface IContourCombiner<TSelector, TDist> : IDisposable
        where TSelector : unmanaged, IEdgeSelector<TSelector, TDist>
        where TDist : unmanaged {
        void Initialize(in Shape shape, Allocator allocator = Allocator.Temp);
        void Reset(in float2 p);
        void AddEdge(int contour, ref EdgeCache cache, in EdgeSegment prevEdge, in EdgeSegment edge, in EdgeSegment nextEdge);
        TDist GetDistance();
        float ResolveDistance(in TDist d);
    }

    public struct SimpleContourCombiner<TSelector, TDist> : IContourCombiner<TSelector, TDist>
        where TSelector : unmanaged, IEdgeSelector<TSelector, TDist>
        where TDist : unmanaged  {
        private TSelector shapeEdgeSelector;

        public readonly void Initialize(in Shape shape, Allocator allocator = Allocator.Temp) { }
        public void Reset(in float2 p) => shapeEdgeSelector.Reset(in p);
        public void AddEdge(int contour, ref EdgeCache cache, in EdgeSegment prevEdge, in EdgeSegment edge, in EdgeSegment nextEdge) =>
            shapeEdgeSelector.AddEdge(ref cache, in prevEdge, in edge, in nextEdge);
        public TDist GetDistance() => shapeEdgeSelector.GetDistance();
        public float ResolveDistance(in TDist d) => shapeEdgeSelector.ResolveDistance(in d);
        public readonly void Dispose() { }
    }

    public struct OverlappingContourCombiner<TSelector, TDist> : IContourCombiner<TSelector, TDist>
        where TSelector : unmanaged, IEdgeSelector<TSelector, TDist>
        where TDist : unmanaged  {
        private NativeArray<int> windings;
        private NativeArray<TSelector> edgeSelectors;
        private float2 p;

        public void Initialize(in Shape shape, Allocator allocator = Allocator.Temp) {
            int n = shape.contours.Length;
            windings = new NativeArray<int>(n, allocator);
            edgeSelectors = new NativeArray<TSelector>(n, allocator);
            for (int i = 0; i < n; i++) {
                windings[i] = shape.contours[i].Winding();
                edgeSelectors[i] = default;
            }
        }

        public void Reset(in float2 p) {
            this.p = p;
            var span = edgeSelectors.AsSpan();
            for (int i = 0, n = span.Length; i < n; i++)
                span[i].Reset(in p);
        }

        public void AddEdge(int contour, ref EdgeCache cache, in EdgeSegment prevEdge, in EdgeSegment edge, in EdgeSegment nextEdge) =>
            edgeSelectors.AsSpan()[contour].AddEdge(ref cache, in prevEdge, in edge, in nextEdge);

        public readonly TDist GetDistance() {
            var edgeSelectors = this.edgeSelectors.AsSpan();
            int contourCount = edgeSelectors.Length;
            TSelector shapeEdgeSelector = default, innerEdgeSelector = default, outerEdgeSelector = default;
            shapeEdgeSelector.Reset(in p);
            innerEdgeSelector.Reset(in p);
            outerEdgeSelector.Reset(in p);

            for (int i = 0; i < contourCount; i++) {
                TDist edgeDistance = edgeSelectors[i].GetDistance();
                shapeEdgeSelector.Merge(in edgeSelectors[i]);
                if (windings[i] > 0 && shapeEdgeSelector.ResolveDistance(in edgeDistance) >= 0)
                    innerEdgeSelector.Merge(in edgeSelectors[i]);
                if (windings[i] < 0 && shapeEdgeSelector.ResolveDistance(in edgeDistance) <= 0)
                    outerEdgeSelector.Merge(in edgeSelectors[i]);
            }

            TDist shapeDistance = shapeEdgeSelector.GetDistance();
            TDist innerDistance = innerEdgeSelector.GetDistance();
            TDist outerDistance = outerEdgeSelector.GetDistance();
            float innerScalarDistance = shapeEdgeSelector.ResolveDistance(in innerDistance);
            float outerScalarDistance = shapeEdgeSelector.ResolveDistance(in outerDistance);

            TDist distance;
            int winding;

            if (innerScalarDistance >= 0 && abs(innerScalarDistance) <= abs(outerScalarDistance)) {
                distance = innerDistance;
                winding = 1;
                for (int i = 0; i < contourCount; i++)
                    if (windings[i] > 0) {
                        TDist contourDistance = edgeSelectors[i].GetDistance();
                        float cd = shapeEdgeSelector.ResolveDistance(in contourDistance);
                        if (abs(cd) < abs(outerScalarDistance) && cd > shapeEdgeSelector.ResolveDistance(in distance))
                            distance = contourDistance;
                    }
            } else if (outerScalarDistance <= 0 && abs(outerScalarDistance) < abs(innerScalarDistance)) {
                distance = outerDistance;
                winding = -1;
                for (int i = 0; i < contourCount; i++)
                    if (windings[i] < 0) {
                        TDist contourDistance = edgeSelectors[i].GetDistance();
                        float cd = shapeEdgeSelector.ResolveDistance(in contourDistance);
                        if (abs(cd) < abs(innerScalarDistance) && cd < shapeEdgeSelector.ResolveDistance(in distance))
                            distance = contourDistance;
                    }
            } else
                return shapeDistance;

            for (int i = 0; i < contourCount; i++)
                if (windings[i] != winding) {
                    TDist contourDistance = edgeSelectors[i].GetDistance();
                    float cd = shapeEdgeSelector.ResolveDistance(in contourDistance);
                    float dd = shapeEdgeSelector.ResolveDistance(in distance);
                    if (cd * dd >= 0 && abs(cd) < abs(dd))
                        distance = contourDistance;
                }

            if (shapeEdgeSelector.ResolveDistance(in distance) == shapeEdgeSelector.ResolveDistance(in shapeDistance))
                distance = shapeDistance;
            return distance;
        }

        public readonly float ResolveDistance(in TDist d) =>
            edgeSelectors.Length > 0 ? edgeSelectors[0].ResolveDistance(in d) : 0;

        public void Dispose() {
            if (windings.IsCreated) windings.Dispose();
            if (edgeSelectors.IsCreated) edgeSelectors.Dispose();
        }
    }
}

