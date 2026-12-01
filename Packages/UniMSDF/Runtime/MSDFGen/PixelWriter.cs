using Unity.Mathematics;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>Strategy interface for writing a distance value into a pixel. Implement as a zero-size struct for static dispatch.</summary>
    public interface IPixelWriter<TDist> {
        void Write(NativeFloatBitmap output, int x, int physRow, TDist dist, DistanceMapping mapping);
    }

    /// <summary>Single-channel SDF pixel writer.</summary>
    public struct SDFPixelWriter : IPixelWriter<float> {
        public readonly void Write(NativeFloatBitmap output, int x, int physRow, float d, DistanceMapping mapping) =>
            output[x, physRow, 0] = mapping.Map(d);
    }

    /// <summary>Three-channel MSDF pixel writer.</summary>
    public struct MSDFPixelWriter : IPixelWriter<float3> {
        public readonly void Write(NativeFloatBitmap output, int x, int physRow, float3 d, DistanceMapping mapping) {
            output[x, physRow, 0] = mapping.Map(d.x);
            output[x, physRow, 1] = mapping.Map(d.y);
            output[x, physRow, 2] = mapping.Map(d.z);
        }
    }

    /// <summary>Four-channel MTSDF pixel writer.</summary>
    public struct MTSDFPixelWriter : IPixelWriter<float4> {
        public readonly void Write(NativeFloatBitmap output, int x, int physRow, float4 d, DistanceMapping mapping) {
            output[x, physRow, 0] = mapping.Map(d.x);
            output[x, physRow, 1] = mapping.Map(d.y);
            output[x, physRow, 2] = mapping.Map(d.z);
            output[x, physRow, 3] = mapping.Map(d.w);
        }
    }
}
