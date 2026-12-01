using System;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>Configuration of the MSDF error correction pass.</summary>
    [Serializable]
    public struct ErrorCorrectionConfig {
        public const float defaultMinDeviationRatio = 1.11111111111111111f;
        public const float defaultMinImproveRatio = 1.11111111111111111f;

        public enum Mode {
            Disabled,
            Indiscriminate,
            EdgePriority,
            EdgeOnly,
        }

        public enum DistanceCheckMode {
            DoNotCheckDistance,
            CheckDistanceAtEdge,
            AlwaysCheckDistance,
        }

        public Mode errorCorrectionMode;
        public DistanceCheckMode distCheck;
        public float minDeviationRatio;
        public float minImproveRatio;

        public ErrorCorrectionConfig(bool _) {
            errorCorrectionMode = Mode.EdgePriority;
            distCheck = DistanceCheckMode.CheckDistanceAtEdge;
            minDeviationRatio = defaultMinDeviationRatio;
            minImproveRatio = defaultMinImproveRatio;
        }

        public static ErrorCorrectionConfig Default => new ErrorCorrectionConfig(true);
    }

    /// <summary>Configuration of the distance field generator algorithm.</summary>
    public struct SDFGeneratorConfig {
        /// <summary>
        /// Whether to use the version of the algorithm that supports overlapping contours with the same winding.
        /// May be set to false to improve performance when no such contours are present.
        /// </summary>
        public bool overlapSupport;

        public SDFGeneratorConfig(bool overlapSupport = true) {
            this.overlapSupport = overlapSupport;
        }

        public static SDFGeneratorConfig Default => new SDFGeneratorConfig(true);
    }

    /// <summary>Configuration of the multi-channel distance field generator algorithm.</summary>
    public struct MSDFGeneratorConfig {
        public bool overlapSupport;
        public ErrorCorrectionConfig errorCorrection;
        public EdgeColoringStrategy edgeColoring;
        public float edgeColoringAngleThreshold;
        public ulong edgeColoringSeed;

        public MSDFGeneratorConfig(
            bool overlapSupport = true,
            ErrorCorrectionConfig? errorCorrection = null,
            EdgeColoringStrategy edgeColoring = EdgeColoringStrategy.Simple,
            float edgeColoringAngleThreshold = 3.0f,
            ulong edgeColoringSeed = 0) {
            this.overlapSupport = overlapSupport;
            this.errorCorrection = errorCorrection ?? ErrorCorrectionConfig.Default;
            this.edgeColoring = edgeColoring;
            this.edgeColoringAngleThreshold = edgeColoringAngleThreshold;
            this.edgeColoringSeed = edgeColoringSeed;
        }

        public static MSDFGeneratorConfig Default {
            get {
                return new MSDFGeneratorConfig(
                    true,
                    ErrorCorrectionConfig.Default,
                    EdgeColoringStrategy.Simple,
                    3.0f,
                    0
                );
            }
        }
    }
}
