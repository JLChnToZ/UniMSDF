using NUnit.Framework;
using static Unity.Mathematics.math;
using UniMSDF.MSDFGenCSharp;

namespace UniMSDF.Tests {
    public sealed class EdgeSegmentTests {
        [Test]
        public void PerpendicularDistance_PastEnd_UsesEndPointAndForwardDirection() {
            var edge = EdgeSegment.Create(float2(0f, 0f), float2(1f, 0f));
            var distance = new SignedDistance(5f, 0f);

            edge.DistanceToPerpendicularDistance(ref distance, float2(3f, 1f), 2f);

            Assert.That(abs(distance.distance), Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void PerpendicularDistance_PastEnd_IgnoresPointsBehindEnd() {
            var edge = EdgeSegment.Create(float2(0f, 0f), float2(1f, 0f));
            var distance = new SignedDistance(5f, 0f);

            edge.DistanceToPerpendicularDistance(ref distance, float2(0.5f, 1f), 2f);

            Assert.That(distance.distance, Is.EqualTo(5f));
        }

        [Test]
        public void PerpendicularSelector_FindsEdgeFarFromOrigin() {
            var edges = new[] {
                EdgeSegment.Create(float2(100f, 0f), float2(110f, 0f)),
                EdgeSegment.Create(float2(110f, 0f), float2(110f, 10f)),
                EdgeSegment.Create(float2(110f, 10f), float2(100f, 10f)),
                EdgeSegment.Create(float2(100f, 10f), float2(100f, 0f)),
            };
            var selector = new PerpendicularDistanceSelector();
            selector.Reset(float2(1f, 5f));
            for (int i = 0; i < edges.Length; i++) {
                var cache = new EdgeCache();
                selector.AddEdge(ref cache, edges[(i + 3) % 4], edges[i], edges[(i + 1) % 4]);
            }

            Assert.That(abs(selector.GetDistance()), Is.EqualTo(99f).Within(1e-3f));
        }
    }
}
