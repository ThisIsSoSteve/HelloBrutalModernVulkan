using System.Runtime.InteropServices;
using Brutal.Numerics;

namespace HelloTriangle;

[StructLayout(LayoutKind.Sequential)]
public struct Vertex()
{
    public float2 Position = new(0);
    public float3 Color = new(1);
    public float3 Normal = new(0);
    public float2 uv = new(0);
}

public struct Mesh()
{
    public required string Name;
    public SubMesh[] SubMeshes = [];
}

public struct SubMesh()
{
    public ulong VertexStart = 0;
    public ulong VertexCount = 0;
    public ulong IndexStart = 0;
    public uint MaterialId = 0;
}

public struct Image
{
    public int Width;
    public int Height;
    public int Channels;
    public byte[] Data;
}