using Unity.Collections;
using Unity.Mathematics;

namespace UniMSDF.MSDFGenCSharp {
    public ref struct ShapeDistanceFinder<TCombiner, TSelector, TDist>
        where TCombiner : unmanaged, IContourCombiner<TSelector, TDist>
        where TSelector : unmanaged, IEdgeSelector<TSelector, TDist> 
        where TDist : unmanaged {
        private readonly Shape shape;
        private TCombiner combiner;
        private readonly NativeArray<EdgeCache> edgeCache;

        public ShapeDistanceFinder(in Shape shape, Allocator allocator = Allocator.Temp) {
            this.shape = shape;
            combiner = default;
            combiner.Initialize(shape, allocator);
            edgeCache = new NativeArray<EdgeCache>(shape.EdgeCount(), allocator);
        }

        public TDist Distance(float2 origin) {
            combiner.Reset(origin);
            int cacheIdx = 0;
            var contours = shape.contours.AsArray().AsSpan();
            var edgeCache = this.edgeCache.AsSpan();
            for (int ci = 0; ci < contours.Length; ci++) {
                ref var edges = ref contours[ci].edges;
                if (edges.Length == 0) continue;
                int edgeCount = edges.Length;
                var prevEdge = edgeCount >= 2 ? edges[edgeCount - 2] : edges[0];
                var curEdge = edges[edgeCount - 1];
                for (int ei = 0; ei < edgeCount; ei++) {
                    var nextEdge = edges[ei];
                    combiner.AddEdge(ci, ref edgeCache[cacheIdx++], in prevEdge, in curEdge, in nextEdge);
                    prevEdge = curEdge;
                    curEdge = nextEdge;
                }
            }
            return combiner.GetDistance();
        }

        public static TDist OneShotDistance(in Shape shape, float2 origin) {
            var combiner = new TCombiner();
            combiner.Initialize(shape);
            combiner.Reset(origin);
            var contours = shape.contours.AsArray().AsSpan();
            for (int ci = 0; ci < contours.Length; ci++) {
                ref var edges = ref contours[ci].edges;
                if (edges.Length == 0) continue;
                int edgeCount = edges.Length;
                var prevEdge = edgeCount >= 2 ? edges[edgeCount - 2] : edges[0];
                var curEdge = edges[edgeCount - 1];
                for (int ei = 0; ei < edgeCount; ei++) {
                    var nextEdge = edges[ei];
                    var dummy = new EdgeCache();
                    combiner.AddEdge(ci, ref dummy, in prevEdge, in curEdge, in nextEdge);
                    prevEdge = curEdge;
                    curEdge = nextEdge;
                }
            }
            return combiner.GetDistance();
        }

        public readonly void Dispose() {
            edgeCache.Dispose();
            combiner.Dispose();
        }
    }
}
