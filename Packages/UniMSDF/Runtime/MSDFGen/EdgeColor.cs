using System;

namespace UniMSDF.MSDFGenCSharp {
    /// <summary>Edge color specifies which color channels an edge belongs to.</summary>
    [Flags]
    public enum EdgeColor : byte {
        Black = 0b000,
        Red = 0b001,
        Green = 0b010,
        Yellow = 0b011,
        Blue = 0b100,
        Magenta = 0b101,
        Cyan = 0b110,
        White = 0b111,
    }

    /// <summary>Strategy for edge coloring (MSDF only).</summary>
    public enum EdgeColoringStrategy : byte {
        Manual,
        Simple,
        ByDistance,
        InkTrap,
    }
}
