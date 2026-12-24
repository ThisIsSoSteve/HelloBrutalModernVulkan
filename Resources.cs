using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.Strings;

namespace HelloBrutalModernVulkan;

[StructLayout(LayoutKind.Sequential)]
public struct Vertex()
{
    public float3 Position = new(0);
    public float3 Color = new(1);
    public float3 Normal = new(0);
    public float2 UV = new(0);
}

public struct Mesh()
{
    public required string Name;
    public SubMesh[] SubMeshes = [];
}

public struct SubMesh()
{
    public int VertexStart;
    public int VertexCount;
    public int IndexStart;
    public int IndexCount;
    public uint MaterialId;
}

public enum ImageUsage
{
    Unknown,
    SRGB,
    NonColour
}

public struct Image
{
    public int Width;
    public int Height;
    public int Channels;
    public ImageUsage Usage = ImageUsage.Unknown;
    public byte[]? Data;
    public uint GpuImageId;
    public string? SourcePath; 

    public Image()
    {
        
    }

}

public class Node
{
    private bool dirty = true;
    private float3 translation = float3.Zero;
    public float3 Translation
    {
        get { return translation; }
        set
        {
            translation = value;
            dirty = true;
        }
    }

    private float3 scale = float3.One;
    public float3 Scale
    {
        get { return scale; }
        set
        {
            scale = value;
            dirty = true;
        }
    }

    floatQuat rotation = floatQuat.Identity;
    public floatQuat Rotation
    {
        get { return rotation; }
        set
        {
            rotation = value;
            dirty = true;
        }
    }

    float4x4 transform = float4x4.Identity;
    public float4x4 Transform
    {
        get
        {
            if (dirty)
            {
                var matScale = float4x4.CreateScale(scale);
                var matRotate = float4x4.CreateFromQuaternion(rotation);
                var matTranslate = float4x4.CreateTranslation(translation);
                transform = matScale * matRotate * matTranslate;
                dirty = false;
            }
            return transform;
        }
        set
        {
            float4x4.Decompose(
                value,
                out scale,
                out rotation,
                out translation
            );
            transform = value;
            dirty = false;
        }
    }

    public string Name = "NotSet";
    public uint MeshId;
    public uint ParentId;
    public uint NextSiblingId;
    public uint FirstChildId;
    public uint LightId;
}

public class NodeWorld
{
    List<Node> nodes;
    public readonly int maxNodes;

    public NodeWorld(uint maxNodes)
    {
        this.maxNodes = (int)maxNodes;
        nodes = new List<Node>(this.maxNodes);
    }

    public (Node, uint) CreateNode()
    {
        if (nodes.Count >= maxNodes) return (new Node(), 0);
        nodes.Add(new Node());
        var nodeId = nodes.Count;
        return (nodes[nodeId - 1], (uint)nodeId);
    }

    public Node GetNode(uint nodeId)
    {
        return nodes[(int)nodeId - 1];
    }
}

public enum CameraType
{
    Orbit,
    FirstPerson
}

public class Camera
{
    public CameraType Type = CameraType.FirstPerson;
    public float FovY = 65.0f;
    public float NearPlane = 0.01f;
    public float FarPlane = 1000.0f;
    public float3 Forward = new(0, 0, -1);
    public float3 Right = new(1, 0, 0);
    public float3 Up = new(0, 1, 0);
    public float Distance = 10;
    public float Yaw = 0;
    public float Pitch = 0;

    public Camera()
    {
    }
}

public struct Material
{
    public float4 BaseColour = new(1, 1, 1, 1);
    public float Roughness;
    public uint BaseColourTextureIndex;
    public uint MetallicRoughnessTextureIndex;
    public Material()
    {
    }
}

public struct Texture
{
    //public String8 Name ;
    public uint ImageId;
    public uint SamplerId;


};

public enum LightType
{
    Directional,
    Point,
    Spot
}

public struct Light
{
    public LightType Type = LightType.Point;
    public float3 Position = new(0);
    public float3 Colour = new(1.0f);
    public float3 Direction = new(0,0,-1.0f);
    public float Intensity = 100.0f;
    public float IntensityFactor = 1.0f;
    public float Range = 30.0f;
    public float InnerConeAngle;
    public float OuterConeAngle = MathF.PI / 4;

    public Light()
    {
    }
}
