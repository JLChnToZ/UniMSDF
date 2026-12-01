using System;
using NUnit.Framework;
using UniMSDF.MSDFGenCSharp;
using DistanceRange = UniMSDF.MSDFGenCSharp.Range;

namespace UniMSDF.Tests {
    public sealed class DistanceMappingTests {
        [Test]
        public void DefaultMapping_IsIdentity() {
            var mapping = default(DistanceMapping);

            Assert.That(mapping.Map(-2.5f), Is.EqualTo(-2.5f));
            Assert.That(mapping.MapDelta(1.25f), Is.EqualTo(1.25f));
        }

        [Test]
        public void RangeMapping_MapsBoundsAndZero() {
            var mapping = new DistanceMapping(new DistanceRange(-2f, 6f));

            Assert.That(mapping.Map(-2f), Is.EqualTo(0f).Within(1e-6f));
            Assert.That(mapping.Map(2f), Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(mapping.Map(6f), Is.EqualTo(1f).Within(1e-6f));
        }

        [TestCase(0f)]
        [TestCase(-1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void Range_RejectsInvalidSymmetricalWidth(float width) {
            Assert.Throws<ArgumentException>(() => new DistanceRange(width));
        }

        [Test]
        public void Range_RejectsReversedAndNonFiniteBounds() {
            Assert.Throws<ArgumentException>(() => new DistanceRange(1f, 1f));
            Assert.Throws<ArgumentException>(() => new DistanceRange(2f, 1f));
            Assert.Throws<ArgumentException>(() => new DistanceRange(float.NaN, 1f));
            Assert.Throws<ArgumentException>(() => new DistanceRange(-1f, float.PositiveInfinity));
        }
    }
}
