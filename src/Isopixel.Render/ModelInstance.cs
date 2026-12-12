using System.Runtime.InteropServices;

namespace Isopixel.Render;

/// <summary>One model instance as <c>Shaders/model.vert</c> reads it (std430, 32 bytes).</summary>
[StructLayout(LayoutKind.Sequential, Size = SIZE)]
public struct ModelInstance
{
    public const int SIZE = 32;

    /// <summary>Screen position (art pixels) of the entity's ground point.</summary>
    public float BaseX;
    public float BaseY;
    public float Depth;

    /// <summary>Rotation about the vertical axis, radians; 0 faces game +x.</summary>
    public float Yaw;
    public uint FrameA;
    public uint FrameB;
    public float Blend;
    public uint Tint;
}
