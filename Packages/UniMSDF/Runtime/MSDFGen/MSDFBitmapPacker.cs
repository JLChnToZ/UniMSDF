using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>Converts a logical floating-point distance bitmap into Unity pixel storage.</summary>
    public static class MSDFBitmapPacker {
        public static NativeFloatBitmap Resize(
            NativeFloatBitmap source,
            int width,
            int height,
            MSDFResizeAlgorithm algorithm,
            Allocator allocator = Allocator.TempJob) {
            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width), "Resize dimensions must be positive.");
            var result = new NativeFloatBitmap(width, height, source.channels, allocator);
            try {
                float scaleX = (float)source.width / width;
                float scaleY = (float)source.height / height;
                for (int y = 0; y < height; ++y) {
                    float sourceY = (y + 0.5f) * scaleY - 0.5f;
                    for (int x = 0; x < width; ++x) {
                        float sourceX = (x + 0.5f) * scaleX - 0.5f;
                        for (int channel = 0; channel < source.channels; ++channel) {
                            result[x, y, channel] = algorithm == MSDFResizeAlgorithm.Bilinear ?
                                SampleBilinear(source, sourceX, sourceY, channel) :
                                SampleMitchell(source, sourceX, sourceY, channel);
                        }
                    }
                }
                return result;
            } catch {
                result.Dispose();
                throw;
            }
        }

        public static NativeFloatBitmap ResizeMip(
            NativeFloatBitmap source,
            int width,
            int height,
            SDFMipFilter filter,
            Allocator allocator = Allocator.TempJob) {
            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width), "Resize dimensions must be positive.");
            if (width > source.width || height > source.height)
                throw new ArgumentException("Mipmap resizing cannot increase bitmap dimensions.");
            if (filter != SDFMipFilter.Box && filter != SDFMipFilter.Kaiser)
                throw new ArgumentOutOfRangeException(nameof(filter), "A mipmap filter must be Box or Kaiser.");
            if (filter == SDFMipFilter.Kaiser)
                return ResizeKaiser(source, width, height, allocator);

            var result = new NativeFloatBitmap(width, height, source.channels, allocator);
            try {
                float scaleX = (float)source.width / width;
                float scaleY = (float)source.height / height;
                for (int y = 0; y < height; ++y) {
                    for (int x = 0; x < width; ++x) {
                        for (int channel = 0; channel < source.channels; ++channel) {
                            result[x, y, channel] =
                                SampleBox(source, x, y, channel, scaleX, scaleY);
                        }
                    }
                }
                return result;
            } catch {
                result.Dispose();
                throw;
            }
        }

        public static bool CanPack(GraphicsFormat format, int logicalChannels) {
            if (logicalChannels < 1 || logicalChannels > 4) return false;
            int components = format switch {
                GraphicsFormat.R8_UNorm or GraphicsFormat.R16_UNorm or
                GraphicsFormat.R16_SFloat or GraphicsFormat.R32_SFloat => 1,
                GraphicsFormat.R8G8_UNorm or GraphicsFormat.R16G16_UNorm or
                GraphicsFormat.R16G16_SFloat or GraphicsFormat.R32G32_SFloat => 2,
                GraphicsFormat.R8G8B8_UNorm or GraphicsFormat.R16G16B16_UNorm or
                GraphicsFormat.R16G16B16_SFloat or GraphicsFormat.R32G32B32_SFloat => 3,
                GraphicsFormat.R8G8B8A8_UNorm or GraphicsFormat.R16G16B16A16_UNorm or
                GraphicsFormat.R16G16B16A16_SFloat or GraphicsFormat.R32G32B32A32_SFloat => 4,
                _ => 0,
            };
            return components >= logicalChannels;
        }

        public static void ValidateFormat(GraphicsFormat format, int logicalChannels) {
            if (!CanPack(format, logicalChannels))
                throw new ArgumentException(
                    $"Graphics format {format} cannot represent {logicalChannels} logical channel(s) " +
                    "as portable 8-bit, 16-bit, or 32-bit linear pixels.",
                    nameof(format));
        }

        public static void SetPixels(Texture2D texture, NativeFloatBitmap bitmap, int mipLevel = 0) {
            if (texture == null) throw new ArgumentNullException(nameof(texture));
            if (mipLevel < 0 || mipLevel >= texture.mipmapCount)
                throw new ArgumentOutOfRangeException(nameof(mipLevel));
            int expectedWidth = max(1, texture.width >> mipLevel);
            int expectedHeight = max(1, texture.height >> mipLevel);
            if (expectedWidth != bitmap.width || expectedHeight != bitmap.height)
                throw new ArgumentException("Bitmap dimensions do not match the texture mip.", nameof(bitmap));

            GraphicsFormat format = texture.graphicsFormat;
            ValidateFormat(format, bitmap.channels);
            int components = (int)GraphicsFormatUtility.GetComponentCount(format);
            int bytesPerComponent = checked((int)GraphicsFormatUtility.GetBlockSize(format)) / components;
            if (bytesPerComponent == 1) {
                using var packed = Pack<byte>(bitmap, components, PixelFloatToByte);
                texture.SetPixelData(packed, mipLevel);
            } else if (bytesPerComponent == 2) {
                if (GraphicsFormatUtility.IsHalfFormat(format)) {
                    using var packed = Pack<ushort>(bitmap, components, FloatToHalf);
                    texture.SetPixelData(packed, mipLevel);
                } else {
                    using var packed = Pack<ushort>(bitmap, components, FloatToUnorm16);
                    texture.SetPixelData(packed, mipLevel);
                }
            } else {
                using var packed = Pack<float>(bitmap, components, Identity);
                texture.SetPixelData(packed, mipLevel);
            }
        }

        private static NativeArray<T> Pack<T>(
            NativeFloatBitmap bitmap,
            int components,
            Func<float, T> convert) where T : unmanaged {
            var result = new NativeArray<T>(
                bitmap.width * bitmap.height * components,
                Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);
            try {
                for (int y = 0; y < bitmap.height; ++y) {
                    for (int x = 0; x < bitmap.width; ++x) {
                        int source = bitmap.PixelIndex(x, y);
                        int destination = (y * bitmap.width + x) * components;
                        for (int channel = 0; channel < components; ++channel) {
                            float value = channel < bitmap.channels ?
                                ValidatePixel(bitmap.data[source + channel]) :
                                bitmap.channels == 1 ?
                                    ValidatePixel(bitmap.data[source]) :
                                    channel == 3 ? 1f : 0f;
                            result[destination + channel] = convert(value);
                        }
                    }
                }
                return result;
            } catch {
                result.Dispose();
                throw;
            }
        }

        private static float ValidatePixel(float value) {
            if (!isfinite(value))
                throw new InvalidOperationException("Distance field generation produced a NaN or infinite pixel.");
            return value;
        }

        private static byte PixelFloatToByte(float value) =>
            unchecked((byte)~(int)(255.5f - 255f * saturate(value)));

        private static ushort FloatToUnorm16(float value) =>
            (ushort)round(65535f * saturate(value));

        private static float Identity(float value) => value;

        private static float SampleBilinear(
            NativeFloatBitmap source,
            float x,
            float y,
            int channel) {
            float2 position = float2(x, y);
            int2 coordinate0 = (int2)floor(position);
            int2 coordinate1 = coordinate0 + 1;
            float2 fraction = position - coordinate0;
            coordinate0 = clamp(coordinate0, 0, int2(source.width - 1, source.height - 1));
            coordinate1 = clamp(coordinate1, 0, int2(source.width - 1, source.height - 1));
            return lerp(
                lerp(
                    source[coordinate0.x, coordinate0.y, channel],
                    source[coordinate1.x, coordinate0.y, channel],
                    fraction.x),
                lerp(
                    source[coordinate0.x, coordinate1.y, channel],
                    source[coordinate1.x, coordinate1.y, channel],
                    fraction.x),
                fraction.y);
        }

        private static float SampleBox(
            NativeFloatBitmap source,
            int x,
            int y,
            int channel,
            float scaleX,
            float scaleY) {
            float left = x * scaleX;
            float right = (x + 1) * scaleX;
            float bottom = y * scaleY;
            float top = (y + 1) * scaleY;
            float total = 0f;
            for (int sy = (int)floor(bottom); sy < (int)ceil(top); ++sy) {
                float weightY = min(top, sy + 1f) - max(bottom, sy);
                for (int sx = (int)floor(left); sx < (int)ceil(right); ++sx) {
                    float weightX = min(right, sx + 1f) - max(left, sx);
                    total += source[sx, sy, channel] * weightX * weightY;
                }
            }
            return total / (scaleX * scaleY);
        }

        private static NativeFloatBitmap ResizeKaiser(
            NativeFloatBitmap source,
            int width,
            int height,
            Allocator allocator) {
            NativeFloatBitmap intermediate = default;
            NativeFloatBitmap result = default;
            try {
                intermediate = new NativeFloatBitmap(
                    width, source.height, source.channels, allocator);
                result = new NativeFloatBitmap(width, height, source.channels, allocator);
                KaiserKernel[] horizontalKernels =
                    CreateKaiserKernels(source.width, width);
                KaiserKernel[] verticalKernels =
                    CreateKaiserKernels(source.height, height);

                for (int y = 0; y < source.height; ++y) {
                    for (int x = 0; x < width; ++x) {
                        KaiserKernel kernel = horizontalKernels[x];
                        for (int channel = 0; channel < source.channels; ++channel) {
                            float value = 0f;
                            for (int tap = 0; tap < kernel.weights.Length; ++tap)
                                value += source[kernel.start + tap, y, channel] *
                                    kernel.weights[tap];
                            intermediate[x, y, channel] = value;
                        }
                    }
                }

                for (int y = 0; y < height; ++y) {
                    KaiserKernel kernel = verticalKernels[y];
                    for (int x = 0; x < width; ++x) {
                        for (int channel = 0; channel < source.channels; ++channel) {
                            float value = 0f;
                            for (int tap = 0; tap < kernel.weights.Length; ++tap)
                                value += intermediate[x, kernel.start + tap, channel] *
                                    kernel.weights[tap];
                            result[x, y, channel] = value;
                        }
                    }
                }
                return result;
            } catch {
                if (result.data.IsCreated) result.Dispose();
                throw;
            } finally {
                if (intermediate.data.IsCreated) intermediate.Dispose();
            }
        }

        private static KaiserKernel[] CreateKaiserKernels(
            int sourceSize,
            int destinationSize) {
            var kernels = new KaiserKernel[destinationSize];
            float scale = max(1f, (float)sourceSize / destinationSize);
            float support = 3f * scale;
            for (int destination = 0; destination < destinationSize; ++destination) {
                float center = (destination + 0.5f) * sourceSize / destinationSize;
                int start = max(0, (int)ceil(center - support - 0.5f));
                int end = min(sourceSize - 1, (int)floor(center + support - 0.5f));
                var weights = new float[end - start + 1];
                float total = 0f;
                for (int sourceIndex = start; sourceIndex <= end; ++sourceIndex) {
                    float distance =
                        (sourceIndex + 0.5f - center) / scale;
                    float weight = KaiserWeight(distance);
                    weights[sourceIndex - start] = weight;
                    total += weight;
                }
                if (total != 0f) {
                    for (int index = 0; index < weights.Length; ++index)
                        weights[index] /= total;
                }
                kernels[destination] = new KaiserKernel(start, weights);
            }
            return kernels;
        }

        private static float KaiserWeight(float distance) {
            const float support = 3f;
            const float beta = 4f;
            float normalized = abs(distance) / support;
            if (normalized >= 1f) return 0f;
            float argument = beta * sqrt(1f - normalized * normalized);
            float window = ModifiedBesselI0(argument) / ModifiedBesselI0(beta);
            float scaledDistance = distance * Mathf.PI;
            float sinc = abs(scaledDistance) < 0.000001f ?
                1f : (float)(Math.Sin(scaledDistance) / scaledDistance);
            return sinc * window;
        }

        private readonly struct KaiserKernel {
            public readonly int start;
            public readonly float[] weights;

            public KaiserKernel(int start, float[] weights) {
                this.start = start;
                this.weights = weights;
            }
        }

        private static float ModifiedBesselI0(float value) {
            float halfSquared = value * value * 0.25f;
            float term = 1f;
            float sum = 1f;
            for (int index = 1; index <= 12; ++index) {
                term *= halfSquared / (index * index);
                sum += term;
            }
            return sum;
        }

        private static float SampleMitchell(
            NativeFloatBitmap source,
            float x,
            float y,
            int channel) {
            int xBase = (int)floor(x);
            int yBase = (int)floor(y);
            float result = 0f;
            float weight = 0f;
            for (int sy = yBase - 1; sy <= yBase + 2; ++sy) {
                float wy = MitchellWeight(y - sy);
                int sampleY = clamp(sy, 0, source.height - 1);
                for (int sx = xBase - 1; sx <= xBase + 2; ++sx) {
                    float w = wx(sx - x) * wy;
                    result += w * source[clamp(sx, 0, source.width - 1), sampleY, channel];
                    weight += w;
                }
            }
            return weight != 0f ? result / weight : SampleBilinear(source, x, y, channel);
        }

        private static float wx(float value) => MitchellWeight(value);

        private static float MitchellWeight(float value) {
            value = abs(value);
            const float b = 1f / 3f;
            const float c = 1f / 3f;
            float value2 = value * value;
            float value3 = value2 * value;
            if (value < 1f)
                return ((12f - 9f * b - 6f * c) * value3 +
                        (-18f + 12f * b + 6f * c) * value2 +
                        6f - 2f * b) / 6f;
            if (value < 2f)
                return ((-b - 6f * c) * value3 +
                        (6f * b + 30f * c) * value2 +
                        (-12f * b - 48f * c) * value +
                        8f * b + 24f * c) / 6f;
            return 0f;
        }

        private static ushort FloatToHalf(float value) {
            value = saturate(value);
            int bits = BitConverter.SingleToInt32Bits(value);
            int sign = (bits >> 16) & 0x8000;
            int exponent = (bits >> 23) & 0xff;
            int fraction = bits & 0x7fffff;
            if (exponent == 255) return (ushort)(sign | 0x7c00);
            int halfExponent = exponent - 127 + 15;
            if (halfExponent >= 0x1f) return (ushort)(sign | 0x7c00);
            if (halfExponent <= 0) {
                if (halfExponent < -10) return (ushort)sign;
                fraction |= 0x800000;
                int shift = 14 - halfExponent;
                int half = fraction >> shift;
                if (((fraction >> (shift - 1)) & 1) != 0) ++half;
                return (ushort)(sign | half);
            }
            int roundedFraction = fraction + 0x1000;
            if ((roundedFraction & 0x800000) != 0) {
                roundedFraction = 0;
                ++halfExponent;
            }
            if (halfExponent >= 0x1f) return (ushort)(sign | 0x7c00);
            return (ushort)(sign | (halfExponent << 10) | ((roundedFraction >> 13) & 0x3ff));
        }
    }
}
