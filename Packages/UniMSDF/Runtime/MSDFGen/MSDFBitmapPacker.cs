using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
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

        public static bool CanPack(GraphicsFormat format, int logicalChannels) {
            if (logicalChannels < 1 || logicalChannels > 4 ||
                GraphicsFormatUtility.IsCompressedFormat(format) ||
                GraphicsFormatUtility.IsDepthFormat(format))
                return false;
            int components = (int)GraphicsFormatUtility.GetComponentCount(format);
            if (components < logicalChannels) return false;
            int blockSize = checked((int)GraphicsFormatUtility.GetBlockSize(format));
            int bytes = blockSize / components;
            return bytes == 1 || bytes == 2 || bytes == 4;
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
                if (GraphicsFormatUtility.IsFloatFormat(format)) {
                    using var packed = Pack<ushort>(bitmap, components, FloatToHalf);
                    texture.SetPixelData(packed, mipLevel);
                } else {
                    using var packed = Pack<ushort>(bitmap, components, v => (ushort)round(65535f * saturate(v)));
                    texture.SetPixelData(packed, mipLevel);
                }
            } else {
                using var packed = Pack<float>(bitmap, components, v => v);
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

        private static float SampleBilinear(
            NativeFloatBitmap source,
            float x,
            float y,
            int channel) {
            int x0 = (int)floor(x);
            int y0 = (int)floor(y);
            int x1 = x0 + 1;
            int y1 = y0 + 1;
            float tx = x - x0;
            float ty = y - y0;
            x0 = clamp(x0, 0, source.width - 1);
            x1 = clamp(x1, 0, source.width - 1);
            y0 = clamp(y0, 0, source.height - 1);
            y1 = clamp(y1, 0, source.height - 1);
            return lerp(
                lerp(source[x0, y0, channel], source[x1, y0, channel], tx),
                lerp(source[x0, y1, channel], source[x1, y1, channel], tx),
                ty);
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
