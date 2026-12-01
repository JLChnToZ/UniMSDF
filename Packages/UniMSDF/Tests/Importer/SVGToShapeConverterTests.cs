using System;
using NUnit.Framework;
using Unity.Collections;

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
                () => SVGToShapeConverter.Convert(
                    "<svg><path d='M0 0L1 0'></svg", out _, Allocator.Temp));
        }
    }
}
