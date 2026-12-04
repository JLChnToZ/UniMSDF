using System;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

namespace UniMSDF.Tests {
    public sealed class SVGToShapeConverterTests {
        [Test]
        public void Convert_BuildsShapeFromSvgPath() {
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 16 12'>" +
                "<path d='M 2 2 H 14 V 10 H 2 Z' /></svg>";

            using var shape = SVGToShapeConverter.Convert(
                svg, out var size, Allocator.Temp);

            Assert.That(size.x, Is.EqualTo(16f));
            Assert.That(size.y, Is.EqualTo(12f));
            Assert.That(shape.contours.Length, Is.EqualTo(1));
            Assert.That(shape.EdgeCount(), Is.EqualTo(4));
            Assert.That(shape.Validate(), Is.True);
        }

        [Test]
        public void Convert_SupportsPrimitiveGeometryAndNestedTransforms() {
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg' width='20' height='20'>" +
                "<g transform='translate(2 3)'><circle cx='5' cy='5' r='3'/></g>" +
                "<rect x='10' y='10' width='8' height='6' rx='2'/>" +
                "</svg>";

            using var shape = SVGToShapeConverter.Convert(
                svg, out _, Allocator.Temp);

            Assert.That(shape.contours.Length, Is.EqualTo(2));
            Assert.That(shape.EdgeCount(), Is.GreaterThanOrEqualTo(12));
            Assert.That(shape.Validate(), Is.True);
        }

        [Test]
        public void Convert_ComposesViewAndNestedAffineTransforms() {
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg' width='100' height='80' viewBox='10 20 50 40'>" +
                "<g transform='translate(3 5)'><rect x='1' y='2' width='3' height='2' " +
                "transform='matrix(2 1 -1 3 4 -2)'/></g></svg>";

            using var shape = SVGToShapeConverter.Convert(svg, out _, Allocator.Temp);

            AssertVertices(shape, new[] {
                new float2(-6, -20), new float2(6, -14),
                new float2(2, -2), new float2(-10, -8),
            });
        }

        [Test]
        public void Convert_ComposesTransformListInSvgOrder() {
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg' width='100' height='100'>" +
                "<rect width='2' height='1' transform='translate(10 20) scale(2 3) rotate(90)'/>" +
                "</svg>";

            using var shape = SVGToShapeConverter.Convert(svg, out _, Allocator.Temp);

            AssertVertices(shape, new[] {
                new float2(10, 20), new float2(10, 26),
                new float2(8, 26), new float2(8, 20),
            });
        }

        private static void AssertVertices(MSDFGenCSharp.Shape shape, float2[] expected) {
            Assert.That(shape.contours.Length, Is.EqualTo(1));
            var edges = shape.contours[0].edges;
            Assert.That(edges.Length, Is.EqualTo(expected.Length));
            foreach (var vertex in expected) {
                bool found = false;
                foreach (var edge in edges) {
                    if (math.lengthsq(edge.Point(0) - vertex) < 1e-8f) {
                        found = true;
                        break;
                    }
                }
                Assert.That(found, Is.True, $"Missing vertex {vertex}");
            }
        }

        [Test]
        public void Convert_ReportsUnresolvedDimensions() {
            const string svg =
                "<svg xmlns='http://www.w3.org/2000/svg'>" +
                "<path d='M0 0L1 0L1 1Z'/></svg>";

            using var shape = SVGToShapeConverter.Convert(
                svg, out var size, Allocator.Temp);

            Assert.That(float.IsNaN(size.x), Is.True);
            Assert.That(float.IsNaN(size.y), Is.True);
            Assert.That(shape.Validate(), Is.True);
        }

        [Test]
        public void Convert_RejectsMalformedXml() {
            Assert.Throws<System.Xml.XmlException>(
                new ConvertInvocation(
                    "<svg><path d='M0 0L1 0'></svg").Invoke);
        }

        private sealed class ConvertInvocation {
            private readonly string svg;

            public ConvertInvocation(string svg) {
                this.svg = svg;
            }

            public void Invoke() {
                SVGToShapeConverter.Convert(svg, out _, Allocator.Temp).Dispose();
            }
        }
    }
}
