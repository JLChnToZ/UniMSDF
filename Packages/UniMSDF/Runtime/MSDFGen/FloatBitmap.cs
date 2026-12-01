using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>
    /// A 2D bitmap of floating-point values with a configurable number of channels per pixel.
    /// Backed by a <see cref="NativeArray{T}"/> for Burst/Job compatibility.
    /// Pixel layout: <c>data[(y * width + x) * channels + channel]</c>.
    /// </summary>
    public struct NativeFloatBitmap : IDisposable {
        public readonly int width;
        public readonly int height;
        public readonly int channels;
        public NativeArray<float> data;

        public NativeFloatBitmap(int width, int height, int channels, Allocator allocator) {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));
            this.width = width;
            this.height = height;
            this.channels = channels;
            data = new NativeArray<float>(width * height * channels, allocator, NativeArrayOptions.UninitializedMemory);
        }

        /// <summary>Creates a non-owning view over an existing NativeArray. Do not call Dispose on views.</summary>
        internal NativeFloatBitmap(int width, int height, int channels, NativeArray<float> existingData) {
            this.width = width;
            this.height = height;
            this.channels = channels;
            data = existingData;
        }

        /// <summary>Returns the base index of the pixel at the given coordinates.</summary>
        public readonly int PixelIndex(int x, int y) => (y * width + x) * channels;

        /// <summary>Gets/sets a single channel value at the given pixel.</summary>
        public readonly ref float this[int x, int y, int channel] => ref data.AsSpan()[PixelIndex(x, y) + channel];

        public void Dispose() => data.Dispose();
    }
}
