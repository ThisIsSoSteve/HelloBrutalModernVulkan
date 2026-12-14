using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal;
using Brutal.GltfApi;
using Brutal.Numerics;
using Brutal.Pointers;
using Brutal.Pointers.Extensions;
using Brutal.SdlApi;
using Brutal.ShaderCApi;
using Brutal.Strings;
using Brutal.TextureApi;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;
using static Brutal.GltfApi.Sampler;
using static Brutal.Logging.DefaultCategory;

namespace HelloBrutalModernVulkan;

public struct FrameConstants
{
    public ulong vertexBufferAddress;
    public ulong materialBufferAddress;
    public ulong renderItemsAddress;
}

public struct GPUImage
{
    public VkImage Image;
    public VkImageView ImageView;
    public VmaAllocation Allocation;
}

public struct GPUBuffer
{
    public VkBuffer Buffer;
    public VkDeviceAddress DeviceAddress;
    public VmaAllocation Allocation;
}

public unsafe struct FrameResources
{
    public VkCommandPool CommandPool { get; set; }
    public CommandBuffer CommandBuffer { get; set; }
    public VkSemaphore ImageAcquiredSemaphore { get; set; }
    public VkDescriptorSet DescriptorSet { get; set; }
    public GPUBuffer IndirectDrawBuffer { get; set; }
    public GPUBuffer RenderItemBuffer { get; set; }
    public VkDrawIndexedIndirectCommand* IndirectDrawPtr;
    public RenderItem* RenderItemPtr;
}

public struct RenderItem
{
    public float4x4 WVP;
    public float4x4 WorldMatrix;
    public uint materialIndex;
}

public struct Material
{
    public Material()
    {
    }

    public float4 BaseColour = new(1, 1, 1, 1);
    public uint TextureIndex;
}

public struct Texture
{
    public uint ImageId { get; set; }
    public uint SamplerId { get; set; }
};

public class VulkanRenderProperties
{
    public uint VulkanApiVersion { get; } = (uint)VulkanHelpers.Api.VERSION_1_4;
    private static nint _maxFramesInFlight { get; } = 2;
    public int MaxTextures { get; } = 1024;
    public nint MaxFramesInFlight { get; } = _maxFramesInFlight;
    public VkFormat SwapchainFormat { get; } = VkFormat.B8G8R8A8SRGB;
    public VkFormat DepthFormat { get; } = VkFormat.D32SFloat;
    public string ShadersFolder { get; } = "shaders";
    public string ModelsFolder { get; } = "models";

    // vulkan core
    public SdlWindow Window { get; set; }
    public uint Width { get; set; } = 640;
    public uint Height { get; set; } = 480;
    public bool Running { get; set; } = true;
    public ulong FrameIndex { get; set; }
    public nint NextSignalValue { get; set; } = _maxFramesInFlight + 1;

    public Instance? Instance { get; set; }
    public PhysicalDevice? PhysicalDevice { get; set; }
    public Device? Device { get; set; }
    public VkSurfaceKHR Surface { get; set; }
    public VmaAllocator? VmaAllocator { get; set; }

    // queue related
    public uint QueueFamilyIndex { get; set; } = uint.MaxValue;
    public Queue? Queue { get; set; }
    public VkCommandPool CommandPool { get; set; }

    // swapchain related
    public VkSwapchainKHR Swapchain { get; set; }
    public VkImage[]? SwapchainImages { get; set; }
    public VkImageView[]? SwapchainImageViews { get; set; }
    public VkSemaphore[]? RenderCompleteSemaphores { get; set; }
    public bool RequireSwapchainRecreate { get; set; }
    public uint SwapchainWidth { get; set; }
    public uint SwapchainHeight { get; set; }

    public VkImage DepthImage { get; set; }
    public VkImageView DepthImageView { get; set; }
    public VmaAllocation DepthImageAllocation { get; set; }

    // graphics pipeline related
    public VkPipelineLayout PipelineLayout { get; set; }
    public VkPipeline Pipeline { get; set; }

    // shader resources
    public VkShaderModule VertShader { get; set; }
    public VkShaderModule FragmentShader { get; set; }

    // frame and synchronization resources
    public VkSemaphore TimelineSemaphore { get; set; }
    public FrameResources[] FrameResources { get; } = new FrameResources[_maxFramesInFlight];


    //CPU Resources
    public List<Mesh> Meshes { get; set; } = [];
    public Vertex[] Vertices { get; set; } = [];
    public uint[] Indices { get; set; } = [];
    public int VertOffset { get; set; }
    public int IndexOffset { get; set; }

    //queue related
    //public int GfxQueueFamIdx { get; set; } = int.MaxValue;
    //public VkQueue GfxQueue { get; set; }

    //GPU Resources
    public uint WhitePixelImageId { get; set; }
    public uint VertexBufferId { get; set; }
    public uint IndexBufferId { get; set; }
    public uint MaterialBufferId { get; set; }

    public List<GPUImage> Images { get; set; } = [];
    public List<VkSampler> Samplers { get; set; } = [];
    public List<Texture> Textures { get; set; } = [];
    public List<GPUBuffer> Buffers { get; set; } = [];
    public List<Material> Materials { get; set; } = [];

    //descriptors
    public VkDescriptorSetLayout GlobalDSLayout { get; set; }
    public VkDescriptorSet GlobalDescSet { get; set; }
    public VkDescriptorPool DescPool { get; set; }

    //game nodes and scene data
    public NodeWorld NodeWorld { get; set; }
    public uint RootNodeId { get; set; }
    public uint LastRootNodeId { get; set; }
    public List<(Node, float4x4)> NodeRenderStack { get; set; }

    // camera related
    public float CameraDistance = 10;
    public float CameraYaw = MathF.PI / 2f;
    public float CameraPitch = 0;

}
public static class VulkanSetup
{
    private static readonly VulkanRenderProperties _application = new();
    public static void Init(uint width = 640, uint height = 480)
    {
        _application.Width = width;
        _application.Height = height;

        Sdl.Init.Initialize(SdlInitFlags.Video);

        _application.Window = Sdl.Video.CreateWindow(
            "Hello Brutal Modern Vulkan",
            (int)_application.Width,
            (int)_application.Height,
            SdlWindowFlags.Vulkan | SdlWindowFlags.Resizable);

        _application.NodeWorld = new NodeWorld(1024);
        _application.NodeRenderStack = new List<(Node, float4x4)>(128);

        InitVulkan();
    }

    public unsafe static void LoadData()
    {
        if (_application.Device is null)
        {
            throw new Exception("Load Data Device was null");
        }

        const int vertexBufferBytes = 64 * 1024 * 1024; //64MB vertex budget        
        const int indexBufferBytes = 32 * 1024 * 1024; //32MB vertex budget
        var totalVerts = vertexBufferBytes / Unsafe.SizeOf<Vertex>();
        var totalIndices = indexBufferBytes / sizeof(uint);
        _application.Vertices = new Vertex[totalVerts];
        //Array.Fill(_application.Vertices, new Vertex());
        _application.Indices = new uint[totalIndices];

        // fallback 1x1 white texture base color texture (0-index in tex array)
        var whitePixel = new Image
        {
            Width = 1,
            Height = 1,
            Channels = 4,
            Data = BitConverter.GetBytes(0xFFFFFFFF)//RGBA
        };

        var whiteImgCmdBuff = StartTransientCommandBuffer();
        var (whiteImageId, whiteStagingBuffer) = CreateImage(
            whiteImgCmdBuff,
            whitePixel.Data,
            (uint)whitePixel.Width,
            (uint)whitePixel.Height,
            4);

        _application.WhitePixelImageId = whiteImageId;
        SubmitTransientCommandBuffer(whiteImgCmdBuff);
        _application.VmaAllocator?.DestroyBuffer(
            whiteStagingBuffer.Buffer,
            whiteStagingBuffer.Allocation
        );

        var sampleInfo = new VkSamplerCreateInfo
        {
            MagFilter = VkFilter.Nearest,
            MinFilter = VkFilter.Nearest,
            AddressModeU = VkSamplerAddressMode.Repeat,
            AddressModeV = VkSamplerAddressMode.Repeat,
            AddressModeW = VkSamplerAddressMode.Repeat,
            CompareEnable = false
        };

        var sampler = _application.Device.CreateSampler(sampleInfo, null);
        _application.Samplers.Add(sampler);

        var whiteSamplerId = (uint)_application.Samplers.Count;

        _application.Textures.Add(
            new Texture
            {
                ImageId = _application.WhitePixelImageId,
                SamplerId = whiteSamplerId
            }
        );

        //todo: may need to remove later when i add the load materials function
        // _application.Materials =
        // [
        //     new Material { BaseColour = new (1, 1, 1, 1), TextureIndex = 0 }
        // ];


        LoadGltf("fox\\glTF\\Fox.gltf");
        //LoadGltf("box\\box.gltf");

        // scale root node
        var root = _application.NodeWorld.GetNode(_application.RootNodeId);
        //root.Rotation = floatQuat.CreateFromYawPitchRoll(90,0,10);
        var sub = _application.NodeWorld.GetNode(root.NextSiblingId);
        sub.Scale = new float3(0.05f, 0.05f, 0.05f);
        sub.Translation = new float3(0, -2, 0);
        //root.setTranslation(glm::vec3(0, 1, 0));

        var vertexBufferStage = CreateBuffer(
            VkBufferUsageFlags.TransferSrcBit,
            vertexBufferBytes,
            true,
            VmaMemoryUsage.Auto
        );

        var indexBufferStage = CreateBuffer(
            VkBufferUsageFlags.TransferSrcBit,
            indexBufferBytes,
            true,
            VmaMemoryUsage.Auto
        );

        var vertexBuffer = CreateBuffer(
            VkBufferUsageFlags.TransferDstBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            vertexBufferBytes,
            false,
            VmaMemoryUsage.Auto
            );

        _application.VertexBufferId = AddBuffer(vertexBuffer);
        MapCopyBufferData(vertexBufferStage, 0, _application.Vertices);

        var indexBuffer = CreateBuffer(
            VkBufferUsageFlags.IndexBufferBit | VkBufferUsageFlags.TransferDstBit,
            indexBufferBytes,
            false,
            VmaMemoryUsage.Auto
        );

        _application.IndexBufferId = AddBuffer(indexBuffer);
        MapCopyBufferData(indexBufferStage, 0, _application.Indices);

        //copy staged geo data to VRAM
        var geoCmdBuffer = StartTransientCommandBuffer();
        var buffCopyVerts = new VkBufferCopy
        {
            SrcOffset = ByteSize.Zero,
            DstOffset = ByteSize.Zero,
            Size = new ByteSize64(vertexBufferBytes)
        };

        geoCmdBuffer.CopyBuffer(
            vertexBufferStage.Buffer,
            vertexBuffer.Buffer,
            buffCopyVerts
        );

        var buffCopyIndices = new VkBufferCopy
        {
            SrcOffset = ByteSize.Zero,
            DstOffset = ByteSize.Zero,
            Size = new ByteSize64(indexBufferBytes)
        };

        geoCmdBuffer.CopyBuffer(
            indexBufferStage.Buffer,
            indexBuffer.Buffer,
            buffCopyIndices
        );

        SubmitTransientCommandBuffer(geoCmdBuffer);

        // delete staging geo buffers
        _application.VmaAllocator?.DestroyBuffer(vertexBufferStage.Buffer, vertexBufferStage.Allocation);
        _application.VmaAllocator?.DestroyBuffer(indexBufferStage.Buffer, indexBufferStage.Allocation);

        UpdateTextureDescriptors();

        //material buffer
        var matDataBytes = (ulong)_application.Materials.Count * (ulong)sizeof(Material);
        var matBuffer = CreateBuffer(
            VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            matDataBytes,
            true,
            VmaMemoryUsage.Auto
        );

        _application.MaterialBufferId = AddBuffer(matBuffer);
        MapCopyBufferData(matBuffer, 0, _application.Materials.ToArray());
    }

    public unsafe static void UpdateTextureDescriptors()
    {
        var imageDescriptors = new VkDescriptorImageInfo[_application.Textures.Count];
        for (int i = 0; i < _application.Textures.Count; i++)
        {
            var texture = _application.Textures[i];
            imageDescriptors[i] = new VkDescriptorImageInfo
            {
                Sampler = _application.Samplers[(int)texture.SamplerId - 1],
                ImageView = _application.Images[(int)texture.ImageId - 1].ImageView,
                ImageLayout = VkImageLayout.ShaderReadOnlyOptimal
            };
        }

        var descSetWrite = new VkWriteDescriptorSet
        {
            DstSet = _application.GlobalDescSet,
            DstBinding = 0,
            DstArrayElement = 0,
            DescriptorCount = imageDescriptors.Length,
            DescriptorType = VkDescriptorType.CombinedImageSampler,
            ImageInfo = imageDescriptors.AsPointer()
        };

        _application.Device?.UpdateDescriptorSets([descSetWrite], null);
    }

    public static void LoadGltf(string filePath)
    {
        var modelPath = Path.Combine(_application.ModelsFolder, filePath);
        Log.Info("Load Gltf: " + modelPath);
        using var loader = new GltfLoader(modelPath);

        var model = loader.GltfJson;

        var imageDir = Path.GetDirectoryName(modelPath);
        //Log.Info("modelPath: " +imageDir);

        var images = LoadImages(model, imageDir); // load images into RAM
        var imageIds = UploadImage(images); // load images into VRAM 

        var samplerIds = LoadSamplers(model);
        var textureIds = LoadTexture(model, imageIds, samplerIds);
        //Log.Info($"Number of Textures {_application.Textures.Count}");
        var materialIds = LoadMaterials(model, textureIds);
        var meshIds = LoadMeshes(loader, materialIds);

        Log.Info($"VertOffset: {_application.VertOffset}");
        Log.Info($"IndexOffset: {_application.IndexOffset}");

        foreach (var nodeIndex in model.Scenes[0].Nodes)
        {
            var nodeId = ImportNode(
                _application.NodeWorld,
                model,
                nodeIndex,
                0,
                _application.LastRootNodeId,
                meshIds);

            if (_application.RootNodeId == 0)
            {
                _application.RootNodeId = nodeId;
                _application.LastRootNodeId = nodeId;
            }
            else
            {
                _application.LastRootNodeId = nodeId;
            }

        }

        // Log.Info("gltf Scenes count " + gltf.Scenes.Length);
        // Log.Info("gltf Nodes count " + gltf.Scenes[0].Nodes.Length);
        // Log.Info("gltf Mesh name " + gltf.Meshes[0].Name);
        // Log.Info("gltf Image name " + gltf.Images[0].Name);
        // Log.Info("gltf Image count " + loader.LoadedImages.Length);
        //Log.Info("gltf Image H:" + loader.LoadedImages[0]?.FaceCount + ", W:" + loader.LoadedImages[0]?.Width);

    }

    public static uint[] LoadMaterials(Gltf model, uint[] textureIds)
    {
        if (model.Materials is null)
        {
            return [];
        }
        var materialIds = new uint[model.Materials.Length];

        for (int i = 0; i < materialIds.Length; i++)
        {
            var mat = model.Materials[i];
            _application.Materials.Add(
                new Material
                {
                    BaseColour = new float4(
                        mat.PbrMetallicRoughness.BaseColorFactor[0],
                        mat.PbrMetallicRoughness.BaseColorFactor[1],
                        mat.PbrMetallicRoughness.BaseColorFactor[2],
                        mat.PbrMetallicRoughness.BaseColorFactor[3]),
                    TextureIndex = mat.PbrMetallicRoughness.BaseColorTexture is not null ?
                            textureIds[mat.PbrMetallicRoughness.BaseColorTexture.Index] - 1 : 0
                }
            );
            materialIds[i] = (uint)_application.Materials.Count;
        }

        return materialIds;
    }

    public static uint[] UploadImage(Image[] images)
    {
        var commandBuffer = StartTransientCommandBuffer();
        var stagingBuffers = new GPUBuffer[images.Length];

        var imageIds = new uint[images.Length];
        for (int i = 0; i < images.Length; i++)
        {
            var image = images[i];
            if (image.Data is not null)
            {
                var (imageId, stagingBuffer) = CreateImage(
                   commandBuffer,
                   image.Data,
                   (uint)image.Width,
                   (uint)image.Height,
                   image.Channels);
                imageIds[i] = imageId;
                stagingBuffers[i] = stagingBuffer;
            }
            else
            {
                imageIds[i] = _application.WhitePixelImageId; // fallback to white pixel texture
            }
        }

        SubmitTransientCommandBuffer(commandBuffer);
        for (int i = 0; i < stagingBuffers.Length; i++)
        {
            _application.VmaAllocator?.DestroyBuffer(stagingBuffers[i].Buffer, stagingBuffers[i].Allocation);
        }

        return imageIds;
    }

    public static Image[] LoadImages(Gltf model, string path)
    {
        var images = new Image[model.Images?.Length ?? 0];

        for (int i = 0; i < images.Length; i++)
        {
            //var image = images[i];
            var imagePath = Path.Combine(path, model.Images[i].Uri);

            var loadedImage = Brutal.TextureApi.Stb.Loader
            .LoadFromFile(imagePath,
            new Brutal.TextureApi.Stb.Loader.LoadSettings
            {
                ForceChannels = 4,
                ForceDataType = Brutal.StbApi.Stb.DataType._8Bit
            });
            images[i].Data = loadedImage.Data.ToArray();
            images[i].Width = loadedImage.Width;
            images[i].Height = loadedImage.Height;
            images[i].Channels = loadedImage.Channels;

            if (images[i].Data is null)
            {
                Log.Error("Failed to load image: " + imagePath);
            }
            Log.Info(imagePath);
            Log.Info(images[i].Data.Length.ToString());
            Log.Info(images[i].Height.ToString());
            Log.Info(images[i].Width.ToString());
        }

        return images;
    }

    public static uint[] LoadTexture(Gltf model, uint[] imageIds, uint[] samplerIds)
    {
        if (model.Textures is null) return [];
        if (_application.Textures.Count + model.Textures.Length >= _application.MaxTextures)
        {
            throw new Exception("Exceeding max texture count");
        }
        var textureIds = new uint[model.Textures.Length];

        for (int i = 0; i < model.Textures.Length; i++)
        {
            var tex = model.Textures[i];
            if (tex is null) continue;

            _application.Textures.Add(
                new Texture
                {
                    ImageId = imageIds[tex.Source.Value],
                    SamplerId = samplerIds[tex.Sampler.Value]
                }
            );
            textureIds[i] = (uint)_application.Textures.Count;
        }

        return textureIds;
    }

    public static uint[] LoadSamplers(Gltf model)
    {
        if (model.Samplers is null || model.Samplers.Length == 0)
        {
            Log.Warning("model has no samplers");
            return [_application.Textures[0].SamplerId];
        }
        var samplerIds = new uint[model.Samplers.Length];

        var filterMap = new Dictionary<int, (VkFilter, VkSamplerMipmapMode, float)>
        {
          {(int)MinFilterEnum.Nearest, (VkFilter.Nearest, VkSamplerMipmapMode.Nearest, 0.25f)},
          {(int)MinFilterEnum.Linear, (VkFilter.Linear, VkSamplerMipmapMode.Nearest, 0.25f)},//should it be VkSamplerMipmapMode.liner
          {(int)MinFilterEnum.LinearMipmapLinear, (VkFilter.Linear, VkSamplerMipmapMode.Linear, VK.LOD_CLAMP_NONE )},
          {(int)MinFilterEnum.NearestMipmapNearest, (VkFilter.Nearest, VkSamplerMipmapMode.Nearest, VK.LOD_CLAMP_NONE)},
          {(int)MinFilterEnum.NearestMipmapLinear, (VkFilter.Nearest, VkSamplerMipmapMode.Linear, VK.LOD_CLAMP_NONE)},
          {(int)MinFilterEnum.LinearMipmapNearest, (VkFilter.Linear, VkSamplerMipmapMode.Nearest, VK.LOD_CLAMP_NONE)},
        };

        var wrapMap = new Dictionary<int, VkSamplerAddressMode>
        {
          {(int)WrapTEnum.Repeat, VkSamplerAddressMode.Repeat},
          {(int)WrapTEnum.ClampToEdge, VkSamplerAddressMode.ClampToEdge},
          {(int)WrapTEnum.MirroredRepeat, VkSamplerAddressMode.MirroredRepeat},
        };



        for (int i = 0; i < model.Samplers.Length; i++)
        {
            var sampler = model.Samplers[i];
            if (sampler is null)
            {
                Log.Warning($"sampler {i} is null");
                continue;
            }

            var samplerInfo = new VkSamplerCreateInfo
            {
                MagFilter = sampler.MagFilter is null ? VkFilter.Linear : filterMap[(int)sampler.MagFilter].Item1,
                MinFilter = sampler.MinFilter is null ? VkFilter.Linear : filterMap[(int)sampler.MinFilter].Item1,
                MipmapMode = sampler.MinFilter is null ? VkSamplerMipmapMode.Linear : filterMap[(int)sampler.MinFilter].Item2,
                AddressModeU = wrapMap[(int)sampler.WrapS],
                AddressModeV = wrapMap[(int)sampler.WrapT],
                AddressModeW = VkSamplerAddressMode.Repeat,
                CompareEnable = false,
                MinLod = 0.01f,
                MaxLod = sampler.MinFilter is null ? VK.LOD_CLAMP_NONE : filterMap[(int)sampler.MinFilter].Item3
            };

            try
            {
                var newSampler = _application.Device?.CreateSampler(samplerInfo, null);
                _application.Samplers.Add(newSampler.Value);
                samplerIds[i] = (uint)_application.Samplers.Count;
            }
            catch (Exception ex)
            {
                samplerIds[i] = _application.Textures[0].SamplerId;  // fallback texture's sampler
                Log.Error(ex);
            }
        }

        return samplerIds;
    }

    public static uint ImportNode(
        NodeWorld nodeWorld,
        Gltf model,
        int nodeIndex,
        uint parentId,
        uint? prevSiblingId,
        uint[] meshIds)
    {
        var currentNode = model.Nodes[nodeIndex];
        //Log.Info($"Node Name: {parentId} -> {currentNode.Name} Matrix: {currentNode.Matrix}");

        var (node, nodeId) = nodeWorld.CreateNode();
        node.ParentId = parentId;


        if (currentNode.Matrix != float4x4.Identity)
        {
            node.Transform = currentNode.Matrix;
        }
        else
        {
            node.Translation = currentNode.Translation;
            node.Rotation = currentNode.Rotation;
            node.Scale = currentNode.Scale;
        }

        if (currentNode.Mesh is int meshIndex)
        {
            node.MeshId = meshIds[meshIndex];
        }

        if (prevSiblingId is not null && prevSiblingId > 0)
        {
            nodeWorld.GetNode((uint)prevSiblingId).NextSiblingId = nodeId;
        }

        uint lastChildId = 0;
        if (currentNode.Children is not null)
        {
            foreach (var childIndex in currentNode.Children ?? [])
            {
                lastChildId = ImportNode(
                    nodeWorld,
                    model,
                    childIndex,
                    nodeId,
                    lastChildId,
                    meshIds);
            }

            if (node.FirstChildId == 0)
            {
                node.FirstChildId = lastChildId;
            }
        }

        return nodeId;
    }

    public static uint[] LoadMeshes(
        GltfLoader loader,
        uint[] materialIds
    )
    {
        var meshIds = new uint[loader.GltfJson.Meshes.Length];//new List<uint>(loader.GltfJson.Meshes.Length + 1);
        for (int i = 0; i < loader.GltfJson.Meshes.Length; i++)
        {
            var mesh = loader.GltfJson.Meshes[i];
            var newMesh = new Mesh
            {
                Name = mesh.Name,
                SubMeshes = new SubMesh[mesh.Primitives.Length]
            };

            //copy the vertex data
            for (var s = 0; s < mesh.Primitives.Length; s++)
            {
                var primitive = mesh.Primitives[s];
                newMesh.SubMeshes[s].MaterialId = materialIds[primitive.Material ?? 0];
                newMesh.SubMeshes[s].VertexStart = _application.VertOffset;
                var hasNormals = false;
                var hasColours = false;

                foreach (var attr in primitive.Attributes)
                {
                    Log.Info("Key: " + attr.Key + ", Value: " + attr.Value);
                    if (attr.Key == "POSITION")
                    {
                        var accessorCount = loader.GltfJson.Accessors[attr.Value].Count;
                        //Log.Info("accessorCount: " + accessorCount);
                        Log.Info("total: " + (_application.VertOffset + accessorCount) + "/" + _application.Vertices.Length);

                        if (!(_application.VertOffset + accessorCount <= _application.Vertices.Length))
                        {
                            Log.Error("Not enough space to load vertices");
                            break;
                        }
                        newMesh.SubMeshes[s].VertexCount = accessorCount;
                        WriteAttribute(loader, attr.Value, PrimitiveAttributes.Position);
                    }
                    else if (attr.Key == "NORMAL")
                    {
                        var accessor = loader.GltfJson.Accessors[attr.Value];
                        if (!(accessor.Type == Accessor.TypeEnum.Vec3 && accessor.ComponentType == Accessor.ComponentTypeEnum.Float))
                        {
                            Log.Error("NORMALs are not the correct type");
                            break;
                        }
                        WriteAttribute(loader, attr.Value, PrimitiveAttributes.Normal);
                        hasNormals = true;
                    }
                    else if (attr.Key == "COLOR_0")
                    {
                        var accessor = loader.GltfJson.Accessors[attr.Value];
                        if (!((accessor.Type == Accessor.TypeEnum.Vec3 || accessor.Type == Accessor.TypeEnum.Vec4)
                            && accessor.ComponentType == Accessor.ComponentTypeEnum.Float))
                        {
                            Log.Error("COLOR_0 are not the correct type");
                            break;
                        }
                        WriteAttribute(loader, attr.Value, PrimitiveAttributes.Color);
                        hasColours = true;
                    }
                    else if (attr.Key == "TEXCOORD_0")
                    {
                        var accessor = loader.GltfJson.Accessors[attr.Value];
                        if (!(accessor.Type == Accessor.TypeEnum.Vec2
                            && accessor.ComponentType == Accessor.ComponentTypeEnum.Float))
                        {
                            Log.Error("TEXCOORD_0 are not the correct type");
                            break;
                        }
                        WriteAttribute(loader, attr.Value, PrimitiveAttributes.Texture);
                    }
                    else
                    {
                        continue;
                    }
                }



                if (primitive.Indices is not null && primitive.Indices != -1)
                {
                    var primitiveIndex = (int)primitive.Indices;
                    var accessor = loader.GltfJson.Accessors[primitiveIndex];
                    var bufferView = loader.GltfJson.BufferViews[(int)accessor.BufferView];
                    //var buffer = loader.GltfJson.Buffers[bufferView.Buffer];

                    newMesh.SubMeshes[s].IndexStart = _application.IndexOffset;
                    newMesh.SubMeshes[s].IndexCount = accessor.Count;

                    var bytes = loader.GetOrLoadBuffer(bufferView.Buffer);
                    if (_application.IndexOffset + accessor.Count <= _application.Indices.Length)
                    {
                        var start = bufferView.ByteOffset + accessor.ByteOffset;
                        for (var idx = 0; idx < accessor.Count; idx++)
                        {
                            var value = accessor.ComponentType switch
                            {
                                Accessor.ComponentTypeEnum.UnsignedByte => bytes[start + idx],
                                Accessor.ComponentTypeEnum.UnsignedShort => MemoryMarshal.Read<ushort>(bytes.Slice(start + idx * 2, 2)),
                                Accessor.ComponentTypeEnum.UnsignedInt => MemoryMarshal.Read<uint>(bytes.Slice(start + idx * 4, 4)),
                                _ => throw new NotSupportedException("Unsupported index type")
                            };
                            _application.Indices[_application.IndexOffset + idx] = value;
                        }
                    }
                    else
                    {
                        Log.Error("Not enough space for indices");
                    }

                    _application.IndexOffset += newMesh.SubMeshes[s].IndexCount;
                }
                else
                {
                    var vertexCount = newMesh.SubMeshes[s].VertexCount;
                    newMesh.SubMeshes[s].IndexStart = _application.IndexOffset;
                    newMesh.SubMeshes[s].IndexCount = vertexCount;
                    Log.Warning("Model does not provide indices, generating them");
                    if (_application.IndexOffset + vertexCount <= _application.Indices.Length)
                    {
                        for (uint idx = 0; idx < vertexCount; idx++)
                        {
                            _application.Indices[_application.IndexOffset + idx] = idx;
                        }
                    }
                    else
                    {
                        Log.Error("Not enough space for indices");
                    }
                    _application.IndexOffset += newMesh.SubMeshes[s].IndexCount;

                }

                if (!hasNormals)
                {
                    Log.Warning("Model does not provide normals, generating them");
                    // primitive.Attributes.TryGetValue("POSITION", out var position);
                    // var accessor = loader.GltfJson.Accessors[position];
                    var vertexCount = newMesh.SubMeshes[s].VertexCount;
                    var normals = new float3[vertexCount];
                    for (int n = 0; n + 2 < vertexCount; n += 3)
                    {

                        //_application.VertOffset                  
                        var normal = float3.NormalizeOrZero(float3.Cross(
                            _application.Vertices[_application.VertOffset + n + 1].Position - _application.Vertices[_application.VertOffset + n].Position,
                            _application.Vertices[_application.VertOffset + n + 2].Position - _application.Vertices[_application.VertOffset + n].Position));

                        normals[n] = normals[n + 1] = normals[n + 2] = normal;

                        _application.Vertices[_application.VertOffset + n].Normal = normal;
                        _application.Vertices[_application.VertOffset + n + 1].Normal = normal;
                        _application.Vertices[_application.VertOffset + n + 2].Normal = normal;
                    }
                }

                if (!hasColours)
                {
                    Log.Warning("Model does not provide colours, generating them");
                    var vertexCount = newMesh.SubMeshes[s].VertexCount;
                    for (uint c = 0; c < vertexCount; c++)
                    {
                        _application.Vertices[_application.VertOffset + c].Color = new float3(1, 1, 1);
                    }
                }
                _application.VertOffset += newMesh.SubMeshes[s].VertexCount;
            }

            _application.Meshes.Add(newMesh);
            meshIds[i] = (uint)_application.Meshes.Count;
        }

        return meshIds;
    }

    public unsafe static bool CreateDescriptorSets()
    {
        if (_application.Device is null)
        {
            return false;
        }

        ReadOnlySpan<VkDescriptorPoolSize> poolSizes = [
            new VkDescriptorPoolSize{
                Type = VkDescriptorType.CombinedImageSampler,
                DescriptorCount = _application.MaxTextures
            }
        ];

        var poolInfo = new VkDescriptorPoolCreateInfo
        {
            Flags = VkDescriptorPoolCreateFlags.UpdateAfterBindBit,
            MaxSets = 1,
            PoolSizeCount = poolSizes.Length,
            PoolSizes = poolSizes.AsPointer()
        };

        _application.DescPool = _application.Device.CreateDescriptorPool(
                poolInfo, null
            );

        // global descriptor set
        ReadOnlySpan<VkDescriptorSetLayoutBinding> bindings = [
            new VkDescriptorSetLayoutBinding{
                Binding = 0,
                DescriptorType = VkDescriptorType.CombinedImageSampler,
                DescriptorCount = _application.MaxTextures,
                StageFlags = VkShaderStageFlags.FragmentBit
            }
        ];

        ReadOnlySpan<VkDescriptorBindingFlags> flags = [
          VkDescriptorBindingFlags.PartiallyBoundBit | VkDescriptorBindingFlags.UpdateAfterBindBit
        ];

        var flagsInfo = new VkDescriptorSetLayoutBindingFlagsCreateInfo
        {
            BindingCount = flags.Length,
            BindingFlags = flags.AsPointer()
        };

        var layoutInfo = new VkDescriptorSetLayoutCreateInfo
        {
            Next = &flagsInfo,
            Flags = VkDescriptorSetLayoutCreateFlags.UpdateAfterBindPoolBit,
            BindingCount = bindings.Length,
            Bindings = bindings.AsPointer()
        };

        _application.GlobalDSLayout = _application.Device.CreateDescriptorSetLayout(
            layoutInfo,
             null);

        var globalDSLayout = _application.GlobalDSLayout;

        var descSetAllocInfo = new VkDescriptorSetAllocateInfo
        {
            DescriptorPool = _application.DescPool,
            DescriptorSetCount = 1,
            SetLayouts = &globalDSLayout
        };

        Span<VkDescriptorSet> descriptionSets = [new VkDescriptorSet()];

        _application.Device.AllocateDescriptorSets(
            descSetAllocInfo,
            descriptionSets
             );

        _application.GlobalDescSet = descriptionSets[0];

        return true;
    }


    //todo:refactor to use generics (float3, float2) etc
    public static unsafe void WriteAttribute(GltfLoader loader, int accessorIndex, PrimitiveAttributes primitiveAttributes)
    {
        var accessor = loader.GltfJson.Accessors[accessorIndex];
        var bufferView = loader.GltfJson.BufferViews[(int)accessor.BufferView];
        //var buffer = loader.GltfJson.Buffers[bufferView.Buffer];
        var bufferOffset = bufferView.ByteOffset + accessor.ByteOffset;
        var stride = bufferView.ByteStride ?? sizeof(float3); //!= 0 ? bufferView.ByteStride : sizeof(int);

        var bytes = loader.GetOrLoadBuffer(bufferView.Buffer);

        for (var i = 0; i < accessor.Count; i++)
        {
            var elementOffset = bufferOffset + i * stride;

            //Log.Info($"Vertex {i}: {component.X}, {component.Y}, {component.Z}");

            switch (primitiveAttributes)
            {
                case PrimitiveAttributes.Position:
                    var positionComponent = MemoryMarshal.Read<float3>(bytes.Slice(elementOffset, sizeof(float3)));
                    _application.Vertices[_application.VertOffset + i].Position = positionComponent;
                    break;
                case PrimitiveAttributes.Normal:
                    var normalComponent = MemoryMarshal.Read<float3>(bytes.Slice(elementOffset, sizeof(float3)));
                    _application.Vertices[_application.VertOffset + i].Normal = normalComponent;
                    //Log.Info($"Normal {i}: {normalComponent}");
                    break;
                case PrimitiveAttributes.Color:
                    var colorComponent = MemoryMarshal.Read<float3>(bytes.Slice(elementOffset, sizeof(float3)));
                    _application.Vertices[_application.VertOffset + i].Color = colorComponent;
                    //Log.Info($"Color {i}: {colorComponent}");
                    break;
                case PrimitiveAttributes.Texture:
                    var float2Stride = bufferView.ByteStride ?? sizeof(float2);
                    var float2ElementOffset = bufferOffset + i * float2Stride;
                    var textureComponent = MemoryMarshal.Read<float2>(bytes.Slice(float2ElementOffset, sizeof(float2)));
                    _application.Vertices[_application.VertOffset + i].uv = textureComponent;
                    //Log.Info($"Texture {i}: {textureComponent}");
                    break;
                default:
                    break;
            }

            //if(_application.Vertices[_application.VertOffset + i].Color == null)
            // _application.Vertices[_application.VertOffset + i].Color = new float3(1, 1, 1); 
        }
    }

    public unsafe static (uint, GPUBuffer) CreateImage(
        CommandBuffer commandBuffer,
        byte[] imageData,
        uint width,
        uint height,
        int channels)
    {

        if (_application.VmaAllocator is null || _application.Device is null)
        {
            Log.Error("Device or Vma Allocator is null");
            return (0, new GPUBuffer());
        }

        var imageFormat = VkFormat.R8G8B8A8SRGB;
        var imageInfo = new VkImageCreateInfo()
        {

            ImageType = VkImageType._2D,
            Format = imageFormat,
            Extent = new VkExtent3D { Width = (int)width, Height = (int)height, Depth = 1 },
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.TransferDstBit | VkImageUsageFlags.SampledBit,
            InitialLayout = VkImageLayout.Undefined
        };

        var allocationCreateInfo = new VmaAllocationCreateInfo()
        {
            Usage = VmaMemoryUsage.Auto
        };

        GPUImage gpuImage = new();

        var result = _application.VmaAllocator?.CreateImage(
            imageInfo,
            allocationCreateInfo,
            out gpuImage.Image,
            out gpuImage.Allocation,
            out _
        );

        if (result != VkResult.Success)
        {
            Log.Error("Error creating image");
            return (0, new GPUBuffer());
        }

        var colorRange = new VkImageSubresourceRange
        {
            AspectMask = VkImageAspectFlags.ColorBit,
            LevelCount = 1,
            LayerCount = 1,
        };


        gpuImage.ImageView = _application.Device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = gpuImage.Image,
                ViewType = VkImageViewType._2D,
                Format = imageFormat,
                SubresourceRange = colorRange,
            },
            null
        );

        var transferBarrier = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.None,
            SrcAccessMask = VkAccessFlags2.None,
            DstStageMask = VkPipelineStageFlags2.CopyBit,
            DstAccessMask = VkAccessFlags2.TransferWriteBit,
            OldLayout = VkImageLayout.Undefined,
            NewLayout = VkImageLayout.TransferDstOptimal,
            Image = gpuImage.Image,
            SubresourceRange = new VkImageSubresourceRange
            {
                AspectMask = VkImageAspectFlags.ColorBit,
                BaseMipLevel = 0,
                LevelCount = 1,
                BaseArrayLayer = 0,
                LayerCount = 1
            }
        };

        var transferDepInfo = new VkDependencyInfo
        {
            ImageMemoryBarrierCount = 1,
            ImageMemoryBarriers = &transferBarrier
        };

        commandBuffer.PipelineBarrier2(transferDepInfo);

        var byteSize = (ulong)(width * height * channels);
        var stageBuffer = CreateBuffer(
            VkBufferUsageFlags.TransferSrcBit,
            byteSize,
            true,
            VmaMemoryUsage.AutoPreferHost);

        MapCopyBufferData(stageBuffer, 0, imageData.AsSpan());

        Span<VkBufferImageCopy> buffImageCopy = [ new VkBufferImageCopy
        {
            ImageSubresource =  {
                AspectMask = VkImageAspectFlags.ColorBit,
                MipLevel = 0,
                BaseArrayLayer = 0,
                LayerCount = 1
            },
            ImageExtent =
            {
                Width = (int)width,
                Height = (int)height,
                Depth = 1
            }
        }];

        commandBuffer.CopyBufferToImage(
            stageBuffer.Buffer,
            gpuImage.Image,
            VkImageLayout.TransferDstOptimal,
            buffImageCopy);


        var shaderReadBarrier = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.CopyBit,
            SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.FragmentShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderReadBit,
            OldLayout = VkImageLayout.TransferDstOptimal,
            NewLayout = VkImageLayout.ShaderReadOnlyOptimal,
            Image = gpuImage.Image,
            SubresourceRange = new VkImageSubresourceRange
            {
                AspectMask = VkImageAspectFlags.ColorBit,
                BaseMipLevel = 0,
                LevelCount = 1,
                BaseArrayLayer = 0,
                LayerCount = 1
            }
        };

        var shaderReadDepInfo = new VkDependencyInfo
        {
            ImageMemoryBarrierCount = 1,
            ImageMemoryBarriers = &shaderReadBarrier
        };

        commandBuffer.PipelineBarrier2(shaderReadDepInfo);
        _application.Images.Add(gpuImage);
        var imageId = (uint)_application.Images.Count;
        return (imageId, stageBuffer);

    }

    // public unsafe void MapCopyBufferData(GPUBuffer buffer, ByteSize64 bufferOffset, byte[] data, ByteSize64 byteSize)
    // {
    //     _application.VmaAllocator.MapMemory(buffer.Allocation);
    // }

    // public unsafe static void MapCopyBufferData<T>(GPUBuffer buffer, ByteSize64 bufferOffset, in T data) where T : unmanaged
    // {
    //     if (_application.VmaAllocator is null) return;

    //     void* buffPtr = null;
    //     if (_application.VmaAllocator.MapMemory(buffer.Allocation, &buffPtr) != VkResult.Success)
    //     {
    //         Log.Error("Unable to map buffer memory");
    //         return;
    //     }

    //     try
    //     {
    //         byte* dstPtr = (byte*)buffPtr + bufferOffset.Value;
    //         fixed (T* srcPtr = &data)
    //         {
    //             Buffer.MemoryCopy(srcPtr, dstPtr, sizeof(T), sizeof(T));
    //         }
    //     }
    //     finally
    //     {
    //         _application.VmaAllocator.UnmapMemory(buffer.Allocation);
    //     }
    // }

    public static unsafe void MapCopyBufferData<T>(GPUBuffer buffer, ulong bufferOffset, ReadOnlySpan<T> data) where T : unmanaged
    {

        if (_application.VmaAllocator is null) return;

        if (data.IsEmpty)
            return;

        void* buffPtr = null;
        if (_application.VmaAllocator.MapMemory(buffer.Allocation, &buffPtr) != VkResult.Success)
        {
            Log.Error("Unable to map buffer memory");

            return;
        }

        try
        {
            byte* dstPtr = (byte*)buffPtr + bufferOffset;
            long totalBytes = (long)data.Length * sizeof(T);

            fixed (T* srcPtr = data)
            {
                System.Buffer.MemoryCopy(srcPtr, dstPtr, totalBytes, totalBytes);
            }
        }
        finally
        {
            _application.VmaAllocator.UnmapMemory(buffer.Allocation);
        }
    }

    public static uint AddBuffer(GPUBuffer buffer)
    {
        _application.Buffers.Add(buffer);
        return (uint)_application.Buffers.Count;
    }

    public unsafe static bool CreateIndirectDrawBuffers()
    {
        for (int i = 0; i < _application.FrameResources.Length; i++)
        {
            ref var res = ref _application.FrameResources[i];
            var indirectBuffByteSize = (ulong)_application.NodeWorld.maxNodes * 20;//sizeof(VkDrawIndexedIndirectCommand)
            res.IndirectDrawBuffer = CreateBuffer(
                VkBufferUsageFlags.IndirectBufferBit,
                indirectBuffByteSize,
                true,
                VmaMemoryUsage.Auto
            );

            void* indBuffPtr = null;
            if (_application.VmaAllocator?.MapMemory(res.IndirectDrawBuffer.Allocation, &indBuffPtr) != VkResult.Success)
            {
                Log.Error("Unable to map buffer memory");

                return false;
            }

            res.IndirectDrawPtr = new Ptr<VkDrawIndexedIndirectCommand>((VkDrawIndexedIndirectCommand*)indBuffPtr);

            var renderItemByteSize = _application.NodeWorld.maxNodes * sizeof(RenderItem);
            res.RenderItemBuffer = CreateBuffer(
                VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
                (ulong)renderItemByteSize,
                true,
                VmaMemoryUsage.Auto
            );

            void* riBuffPtr = null;
            if (_application.VmaAllocator?.MapMemory(res.RenderItemBuffer.Allocation, &riBuffPtr) != VkResult.Success)
            {
                Log.Error("Unable to map buffer memory");

                return false;
            }

            res.RenderItemPtr = new Ptr<RenderItem>((RenderItem*)riBuffPtr);
        }

        return true;
    }

    public static GPUBuffer CreateBuffer(VkBufferUsageFlags usage, ulong byteSize, bool mappable, VmaMemoryUsage memoryUsage)
    {
        if (_application.VmaAllocator is null || _application.Device is null)
        {
            Log.Error("CreateBuffer VmaAllocator or Device is null");
            return new GPUBuffer();
        }
        var buffInfo = new VkBufferCreateInfo
        {
            Size = new ByteSize64(byteSize),
            Usage = usage,
            SharingMode = VkSharingMode.Exclusive
        };

        var allocInfo = new VmaAllocationCreateInfo
        {
            Flags = mappable ? VmaAllocationCreateFlags.HostAccessSequentialWriteBit : 0,
            Usage = memoryUsage
        };

        GPUBuffer gpuBuffer = new();

        var createBuffer = _application.VmaAllocator.CreateBuffer(
            buffInfo,
            allocInfo,
            out gpuBuffer.Buffer,
            out gpuBuffer.Allocation,
            out _);

        if (createBuffer != VkResult.Success)
        {
            return new GPUBuffer();
        }

        if ((usage & VkBufferUsageFlags.ShaderDeviceAddressBit) != 0)
        {
            var vertBdaInfo = new VkBufferDeviceAddressInfo
            {
                Buffer = gpuBuffer.Buffer
            };

            gpuBuffer.DeviceAddress = _application.Device.GetBufferDeviceAddress(vertBdaInfo);
        }

        return gpuBuffer;
    }

    public static CommandBuffer StartTransientCommandBuffer()
    {
        //if(_application.Device is null) return ;

        var bufferAllocateInfo = new VkCommandBufferAllocateInfo
        {
            CommandPool = _application.CommandPool,
            Level = VkCommandBufferLevel.Primary,
        };

        var commandBuffer = _application.Device
            .AllocateCommandBuffer(bufferAllocateInfo);

        try
        {
            commandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);
        }
        catch (Exception ex)
        {

            Log.Error(ex);
            _application.Device.FreeCommandBuffers(_application.CommandPool, [commandBuffer]);
        }

        return commandBuffer;
    }

    public unsafe static void SubmitTransientCommandBuffer(CommandBuffer commandBuffer)
    {
        if (_application.Queue is null || _application.Device is null) return;
        commandBuffer.End();
        var handle = commandBuffer.Handle;
        var submitInfo = new VkSubmitInfo
        {
            CommandBufferCount = 1,
            CommandBuffers = &handle
        };

        _application.Queue.Submit([submitInfo], VkFence.NullHandle);
        _application.Queue.WaitIdle();
        _application.Device.FreeCommandBuffers(_application.CommandPool, [commandBuffer]);
    }


    public static void Shutdown()
    {
        _application.Device?.WaitIdle();

        _application.Device?.DestroyDescriptorSetLayout(_application.GlobalDSLayout, null);
        _application.Device?.DestroyDescriptorPool(_application.DescPool, null);


        for (int i = 0; i < _application.Images.Count; i++)
        {
            _application.Device?.DestroyImageView(_application.Images[i].ImageView, null);
            _application.Device?.DestroyImage(_application.Images[i].Image, null);
            _application.VmaAllocator?.FreeMemory(_application.Images[i].Allocation);
        }

        for (int i = 0; i < _application.Samplers.Count; i++)
        {
            _application.Device?.DestroySampler(_application.Samplers[i], null);
        }

        for (int i = 0; i < _application.Buffers.Count; i++)
        {
            _application.Device?.DestroyBuffer(_application.Buffers[i].Buffer, null);
            _application.VmaAllocator?.FreeMemory(_application.Buffers[i].Allocation);
        }

        if (_application.TimelineSemaphore.IsNotNull())
        {
            _application.Device?.DestroySemaphore(_application.TimelineSemaphore, null);
        }

        for (int i = 0; i < _application.FrameResources.Length; i++)
        {
            _application.Device?.DestroySemaphore(_application.FrameResources[i].ImageAcquiredSemaphore, null);
            _application.Device?.DestroyCommandPool(_application.FrameResources[i].CommandPool, null);

            _application.VmaAllocator?.UnmapMemory(_application.FrameResources[i].IndirectDrawBuffer.Allocation);
            _application.Device?.DestroyBuffer(_application.FrameResources[i].IndirectDrawBuffer.Buffer, null);
            _application.VmaAllocator?.FreeMemory(_application.FrameResources[i].IndirectDrawBuffer.Allocation);

            _application.VmaAllocator?.UnmapMemory(_application.FrameResources[i].RenderItemBuffer.Allocation);
            _application.Device?.DestroyBuffer(_application.FrameResources[i].RenderItemBuffer.Buffer, null);
            _application.VmaAllocator?.FreeMemory(_application.FrameResources[i].RenderItemBuffer.Allocation);

        }
        //one-time use command buffer pool
        _application.Device?.DestroyCommandPool(_application.CommandPool, null);

        _application.Device?.DestroyPipelineLayout(_application.PipelineLayout, null);
        _application.Device?.DestroyPipeline(_application.Pipeline, null);

        _application.Device?.DestroyShaderModule(_application.VertShader, null);
        _application.Device?.DestroyShaderModule(_application.FragmentShader, null);
        DestroySwapchain();

        if (_application.VmaAllocator is not null)
        {
            _application.Device?.DestroyVmaAllocator(_application.VmaAllocator);
        }

        _application.Instance?.DestroySurfaceKHR(_application.Surface, null);

        _application.Device?.Dispose();
        _application.Instance?.Dispose();
        _application.Window.Destroy();
    }

    public unsafe static void Run()
    {

        var prevTime = Sdl.PInvoke.GetTicks();
        while (_application.Running)
        {
            var nowTime = Sdl.PInvoke.GetTicks();
            var deltaTime = (nowTime - prevTime) / 1000.0f;
            prevTime = nowTime;
            //Log.Info($"DeltaTime: {deltaTime}");

            while (Sdl.Events.PollEvent(out var ev))
            {
                //_application.Minimized =  ev.type == SdlEventType.WindowMinimized;
                if (ev.type is SdlEventType.Quit or SdlEventType.WindowCloseRequested)
                {
                    _application.Running = false;
                    break;
                }
                else if (ev.type == SdlEventType.KeyDown && ev.key.scancode == SdlScancode.Escape)
                {
                    _application.Running = false;
                    break;
                }
                else if (ev.type == SdlEventType.WindowResized || ev.type == SdlEventType.WindowMinimized)
                {
                    //Log.Info("Run: SdlEventType.WindowResized");
                    _application.SwapchainWidth = ev.window.data1 < 0 ? 0 : (uint)ev.window.data1;
                    _application.SwapchainHeight = ev.window.data2 < 0 ? 0 : (uint)ev.window.data2;
                    _application.RequireSwapchainRecreate = true;
                    break;
                }
                //Log.Info($"Run: SdlEventType = {ev.type}");
            }

            var keys = Sdl.Keyboard.GetKeyboardState();

            var speed = 2.0f;
            var epsilon = 1.0f;
            var pitchLimit = (MathF.PI / 2) - epsilon;

            if (keys[(int)SdlScancode.A])
            {
                _application.CameraYaw += speed * deltaTime;
            }
            if (keys[(int)SdlScancode.D])
            {
                _application.CameraYaw -= speed * deltaTime;
            }
            if (keys[(int)SdlScancode.W])
            {
                _application.CameraDistance -= (speed + 5) * deltaTime;
                _application.CameraDistance = MathF.Max(_application.CameraDistance, epsilon);
            }
            if (keys[(int)SdlScancode.S])
            {
                _application.CameraDistance += (speed + 5) * deltaTime;
            }
            if (keys[(int)SdlScancode.Up])
            {
                _application.CameraPitch += speed * deltaTime;
                _application.CameraPitch = Math.Clamp(_application.CameraPitch, -pitchLimit, pitchLimit);
            }
            if (keys[(int)SdlScancode.Down])
            {
                _application.CameraPitch -= speed * deltaTime;
                _application.CameraPitch = Math.Clamp(_application.CameraPitch, -pitchLimit, pitchLimit);
            }

            Render();
        }
        Sdl.Init.Quit();
    }

    public static void InitVulkan()
    {
        CreateInstance();
        CreateSurface();
        FindPhysicalDevice();
        FindGraphicsQueue();
        CreateDevice();
        CreateVmaAllocator();
        CreateSwapchain(_application.Width, _application.Height);
        if (!CreateDescriptorSets())
        {
            Log.Error("Error creating descriptor sets");
            return;
        }

        CreateGraphicsPipeline();
        CreateSyncResources();
        CreateCommandBuffers();
        if (!CreateIndirectDrawBuffers())
        {
            Log.Error("Couldn't create buffers for indirect-drawing");
            return;
        }
    }

    public static void CreateInstance()
    {
        var instanceExtensions = new HashSet<string>();
        VulkanHelpers.AddPlatformRequiredExtensions(instanceExtensions);
        var extensions = Sdl.Vulkan.GetInstanceExtensions();

        foreach (var extension in extensions)
        {
            instanceExtensions.Add(extension);
            Log.Info($"Extension {extension}");
        }

        _application.Instance = Vulkan.CreateInstance(
           new Instance.CreateInfo
           {
               AppInfo = new VkApplicationInfo { ApiVersion = (int)_application.VulkanApiVersion },
               Flags = VulkanHelpers.GetPlatformRequiredInstanceCreateFlags(),
               EnabledExtensions = instanceExtensions,
               EnabledLayers = []//["VK_LAYER_KHRONOS_validation"]
           }
       );
    }
    public static void CreateSurface()
    {
        if (_application.Instance is null) return;

        _application.Surface = new VkSurfaceKHR(
            Sdl.Vulkan.CreateSurface(
                _application.Window,
                 _application.Instance.VkHandle
            )
        );
    }

    public static void FindPhysicalDevice()
    {
        if (_application.Instance is null) return;

        foreach (var candidate in _application.Instance.PhysicalDevices)
        {
            var props = candidate.GetProperties2();

            if (props.Properties.DeviceType != VkPhysicalDeviceType.DiscreteGpu)
            {
                continue;
            }



            var surfaceFormats = new VkSurfaceFormatKHR[candidate.GetSurfaceFormatsKHR_Count(_application.Surface)];
            candidate.GetSurfaceFormatsKHR_Write(_application.Surface, surfaceFormats);

            var formatSupported = false;
            for (int i = 0; i < surfaceFormats.Length; i++)
            {
                if (surfaceFormats[i].Format == _application.SwapchainFormat)
                {
                    formatSupported = true;
                    break;
                }
            }

            // if (!formatSupported)
            // {
            //     throw new InvalidOperationException($"Requested swapchain format is not supported by the surface: {_application.SwapchainFormat}");
            // }
            if (formatSupported)
            {
                _application.PhysicalDevice = candidate;
                //Log.Info($"Physical Device: {candidate.GetDeviceName()}");
                return;
            }

        }
        throw new InvalidOperationException("Unable to find an appropriate physical device");
    }

    public static void FindGraphicsQueue()
    {
        if (_application.PhysicalDevice is null) return;

        var families = new VkQueueFamilyProperties2[_application.PhysicalDevice.GetQueueFamilyProperties2_Count()];

        Array.Fill(families, new VkQueueFamilyProperties2 { });

        _application.PhysicalDevice.GetQueueFamilyProperties2_Write(families);

        for (int i = 0; i < families.Length; i++)
        {
            if ((families[i].QueueFamilyProperties.QueueFlags & VkQueueFlags.GraphicsBit) != 0
                && _application.PhysicalDevice.GetSurfaceSupportKHR(i, _application.Surface))
            {
                _application.QueueFamilyIndex = (uint)i;
                return;
            }
        }

        throw new InvalidOperationException("Unable to find a compatible graphics queue");
    }

    public static unsafe void CreateDevice()
    {
        if (_application.PhysicalDevice is null) return;
        var priority = 1.0f;
        
        var supportedFeatures14 = new VkPhysicalDeviceVulkan14Features { };
        var supportedFeatures13 = new VkPhysicalDeviceVulkan13Features { Next = &supportedFeatures14 };
        var supportedFeatures12 = new VkPhysicalDeviceVulkan12Features { Next = &supportedFeatures13 };
        var supportedFeatures = new VkPhysicalDeviceFeatures2 { Next = &supportedFeatures12 };
        _application.PhysicalDevice.GetFeatures2(ref supportedFeatures);

        if (!supportedFeatures13.DynamicRendering || !supportedFeatures13.Synchronization2 ||
            !supportedFeatures12.TimelineSemaphore || !supportedFeatures12.BufferDeviceAddress ||
            !supportedFeatures12.ScalarBlockLayout || !supportedFeatures12.DescriptorIndexing ||
            !supportedFeatures12.DescriptorBindingSampledImageUpdateAfterBind ||
            !supportedFeatures12.DescriptorBindingPartiallyBound ||
            !supportedFeatures12.RuntimeDescriptorArray ||
            !supportedFeatures.Features.ShaderInt64 ||
            !supportedFeatures.Features.MultiDrawIndirect)
        {
            Log.Error("Physical device doesn't meet the feature requirements");
            throw new Exception("Physical device doesn't meet the feature requirements");
        }

        var vulkan14Features = new VkPhysicalDeviceVulkan14Features { };
        var vulkan13Features = new VkPhysicalDeviceVulkan13Features
        {
            Next = &vulkan14Features,
            Synchronization2 = true,
            DynamicRendering = true,
        };
        var vulkan12Features = new VkPhysicalDeviceVulkan12Features
        {
            Next = &vulkan13Features,
            DescriptorIndexing = true,
            ShaderSampledImageArrayNonUniformIndexing = true,
            DescriptorBindingSampledImageUpdateAfterBind = true,
            DescriptorBindingPartiallyBound = true,
            RuntimeDescriptorArray = true,
            ScalarBlockLayout = true,
            TimelineSemaphore = true,
            BufferDeviceAddress = true
        };

        var features = new VkPhysicalDeviceFeatures2
        {
            Next = &vulkan12Features,
            Features = {
                MultiDrawIndirect = true,
                DrawIndirectFirstInstance = true,
                ShaderInt64 = true
            }
        };

        var deviceExtensions = new HashSet<string>();
        VulkanHelpers.AddSwapchainExtensions(deviceExtensions);
        VulkanHelpers.AddMandatoryIfSupportedDeviceExtensions(
            deviceExtensions,
         _application.PhysicalDevice);

        var device = _application.PhysicalDevice.CreateDevice(
            new Device.CreateInfo
            {
                Extensions = deviceExtensions,
                QueueCreateInfos =
                [
                    new VkDeviceQueueCreateInfo{
                        QueueFamilyIndex = (int)_application.QueueFamilyIndex,
                        QueueCount = 1,
                        QueuePriorities = &priority
                    }
                ],
                Next = &features,
            }
        );

        _application.Device = device;

        _application.Queue = _application.Device.GetQueue(
            (int)_application.QueueFamilyIndex,
            0);
    }

    public unsafe static VkShaderModule CreateShaderModule(Device device, string filename, ShaderKind shaderKind)
    {
        var shaderPath = Path.Combine(_application.ShadersFolder, filename);
        var shader = File.ReadAllBytes(shaderPath);
        Log.Info($"Compiling shader: {shaderPath}");


        using var compiler = ShaderC.CreateCompiler();
        using var compilerOptions = ShaderC.CreateCompilerOptions();

        compilerOptions.SetTargetEnv(TargetEnv.Vulkan, _application.VulkanApiVersion);
        compilerOptions.SetTargetSpirv(SpirvVersion._1_6);
        compilerOptions.SetOptimizationLevel(OptimizationLevel.Performance);
        using var result = compiler.Compile(
            shader,
            shaderKind,
            Utf8.GetBytes(shaderPath),
            "main"u8,
            compilerOptions);

        if (result.GetCompilationStatus() != CompilationStatus.Success)
        {
            throw new InvalidOperationException($"Shader Compilation Error: {result.GetErrorMessage()}");
        }

        //todo save bytes first time and load precompiled shader next time
        return ShaderModuleExtensions.FromSpirv(
            device,
            new ReadOnlySpan<byte>(result.GetBytes(), (int)(ByteSize)result.GetLength()),
            null
        );
    }
    public static void CreateVmaAllocator()
    {
        if (_application.PhysicalDevice is null || _application.Instance is null || _application.Device is null) return;

        var allocator = _application.Device.CreateVmaAllocator(
            new VmaAllocatorCreateInfo
            {
                Flags = VmaAllocatorCreateFlags.BufferDeviceAddressBit,
                Instance = _application.Instance,
                PhysicalDevice = _application.PhysicalDevice,
                Device = _application.Device,
                VulkanApiVersion = _application.VulkanApiVersion
            }
        );

        _application.VmaAllocator = allocator;
    }
    public static void CreateSwapchain(uint width, uint height)
    {
        if (_application.PhysicalDevice is null || _application.Device is null || _application.VmaAllocator is null) return;

        _application.SwapchainWidth = width;
        _application.SwapchainHeight = height;

        var extent = new VkExtent2D(
            (int)_application.SwapchainWidth,
            (int)_application.SwapchainHeight);

        var capabilities = _application
            .PhysicalDevice.
            GetSurfaceCapabilitiesKHR(_application.Surface);

        _application.Swapchain = _application.Device.CreateSwapchainKHR(
            new VkSwapchainCreateInfoKHR
            {
                Surface = _application.Surface,
                MinImageCount = capabilities.MinImageCount,
                ImageFormat = _application.SwapchainFormat,
                ImageColorSpace = VkColorSpaceKHR.SRGBNonlinearKHR,
                ImageExtent = extent,
                ImageArrayLayers = 1,
                ImageUsage = VkImageUsageFlags.ColorAttachmentBit,
                PreTransform = VkSurfaceTransformFlagsKHR.IdentityBitKHR,
                CompositeAlpha = VkCompositeAlphaFlagsKHR.OpaqueBitKHR,
                PresentMode = VkPresentModeKHR.FifoKHR,
                //ImageSharingMode = VkSharingMode.Exclusive,
                //Clipped = true,

            },
            null
        );

        //create swapchain images
        var imageCount = _application.Device.GetSwapchainImagesKHR_Count(
            _application.Swapchain
        );

        _application.SwapchainImages = new VkImage[imageCount];
        _application.Device.GetSwapchainImagesKHR_Write(_application.Swapchain, _application.SwapchainImages);
        _application.SwapchainImageViews = new VkImageView[imageCount];

        var colorRange = new VkImageSubresourceRange
        {
            AspectMask = VkImageAspectFlags.ColorBit,
            LevelCount = 1,
            LayerCount = 1,
        };

        for (var i = 0; i < _application.SwapchainImages.Length; i++)
        {
            _application.SwapchainImageViews[i] = _application.Device.CreateImageView(
                new VkImageViewCreateInfo
                {
                    Image = _application.SwapchainImages[i],
                    ViewType = VkImageViewType._2D,
                    Format = _application.SwapchainFormat,
                    SubresourceRange = colorRange,
                },
                null
            );
        }

        //create swapchain semaphores
        _application.RenderCompleteSemaphores = new VkSemaphore[_application.SwapchainImages.Length];
        for (int i = 0; i < _application.SwapchainImages.Length; i++)
        {
            _application.RenderCompleteSemaphores[i] = _application.Device.CreateSemaphore(
                 new VkSemaphoreCreateInfo(),
                 null);
        }

        //create depth image
        var depthCreateInfo = new VkImageCreateInfo()
        {

            ImageType = VkImageType._2D,
            Format = _application.DepthFormat,
            Extent = new VkExtent3D((int)_application.SwapchainWidth, (int)_application.SwapchainHeight, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.DepthStencilAttachmentBit,
            InitialLayout = VkImageLayout.Undefined
        };

        var allocationCreateInfo = new VmaAllocationCreateInfo()
        {
            Usage = VmaMemoryUsage.Auto
        };

        var result = _application.VmaAllocator.CreateImage(
            depthCreateInfo,
            allocationCreateInfo,
            out var depthImage,
            out var depthImageAllocation,
            out _
        );
        _application.DepthImage = depthImage;
        _application.DepthImageAllocation = depthImageAllocation;

        if (result != VkResult.Success)
        {
            throw new InvalidOperationException("Could not create depth image view");
        }

        var subresourceRange = new VkImageSubresourceRange
        {
            AspectMask = VkImageAspectFlags.DepthBit,
            LevelCount = 1,
            LayerCount = 1
        };

        var depthImageCreateInfo = new VkImageViewCreateInfo
        {
            Image = _application.DepthImage,
            ViewType = VkImageViewType._2D,
            Format = _application.DepthFormat,
            SubresourceRange = subresourceRange
        };

        _application.DepthImageView = _application.Device.CreateImageView(
            depthImageCreateInfo,
            null
        );
    }

    public unsafe static void CreateGraphicsPipeline()
    {
        if (_application.Device is null) return;

        var pushConstRange = new VkPushConstantRange
        {
            StageFlags = VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit,
            Offset = ByteSize.Zero,
            Size = new ByteSize32((uint)sizeof(FrameConstants))
        };

        _application.PipelineLayout = _application.Device.CreatePipelineLayout(
            [_application.GlobalDSLayout],
            [pushConstRange],
            null
        );

        _application.VertShader = CreateShaderModule(_application.Device, "shader.vert", ShaderKind.VertexShader);
        _application.FragmentShader = CreateShaderModule(_application.Device, "shader.frag", ShaderKind.FragmentShader);

        var shaderStages = new ShaderStages(
            _application.Device,
            [
                Presets.ShaderStage.Vertex(_application.VertShader),
                Presets.ShaderStage.Fragment( _application.FragmentShader)
            ],
       null);

        var format = _application.SwapchainFormat;
        var renderInfo = new VkPipelineRenderingCreateInfo
        {
            ColorAttachmentCount = 1,
            ColorAttachmentFormats = &format,
            DepthAttachmentFormat = _application.DepthFormat
        };

        var vertInputInfo = new VkPipelineVertexInputStateCreateInfo
        {

        };

        //new VertexInput(1, 2)
        //.AddBindingWithAttributes<Vertex>(0, 0, VkVertexInputRate.Vertex);

        var depthStencilInfo = new VkPipelineDepthStencilStateCreateInfo
        {
            DepthTestEnable = true,
            DepthWriteEnable = true,
            DepthCompareOp = VkCompareOp.Less,
            StencilTestEnable = false
        };

        var viewportInfo = new VkPipelineViewportStateCreateInfo
        {
            ViewportCount = 1,
            ScissorCount = 1,
        };

        var rasterInfo = new VkPipelineRasterizationStateCreateInfo
        {
            PolygonMode = VkPolygonMode.Fill,
            CullMode = VkCullModeFlags.BackBit,
            FrontFace = VkFrontFace.CounterClockwise,
            LineWidth = 1.0f
        };

        // No multisampling
        var multisampleInfo = new VkPipelineMultisampleStateCreateInfo
        {
            RasterizationSamples = VkSampleCountFlags._1Bit
        };

        var attachState = new VkPipelineColorBlendAttachmentState
        {
            BlendEnable = false,//disable for now
            ColorWriteMask = VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit
        };

        var blendInfo = new VkPipelineColorBlendStateCreateInfo
        {
            AttachmentCount = 1,
            Attachments = &attachState
        };

        Span<VkDynamicState> dynamicStates = [VkDynamicState.Viewport, VkDynamicState.Scissor];

        var dynamicStateInfo = new VkPipelineDynamicStateCreateInfo
        {
            DynamicStateCount = dynamicStates.Length,
            DynamicStates = dynamicStates.AsPointer()
        };

        var pipeline = _application.Device.CreateGraphicsPipeline(
            VkPipelineCache.NullHandle,
            new VkGraphicsPipelineCreateInfo
            {
                Next = &renderInfo,
                StageCount = shaderStages.Count,
                Stages = shaderStages,
                VertexInputState = &vertInputInfo,
                InputAssemblyState = Presets.InputAssembly.TriangleList,
                ViewportState = &viewportInfo,
                RasterizationState = &rasterInfo,
                MultisampleState = &multisampleInfo,
                DepthStencilState = &depthStencilInfo,
                ColorBlendState = &blendInfo,
                DynamicState = &dynamicStateInfo,
                Layout = _application.PipelineLayout,
                RenderPass = VkRenderPass.NullHandle
            },
            null
        );

        _application.Pipeline = pipeline;
    }

    public unsafe static void CreateSyncResources()
    {
        if (_application.Device is null) return;

        var semaphoreTypeInfo = new VkSemaphoreTypeCreateInfo
        {
            SemaphoreType = VkSemaphoreType.Timeline,
            InitialValue = _application.MaxFramesInFlight
        };

        var semaphoreCreateInfo = new VkSemaphoreCreateInfo
        {
            Next = &semaphoreTypeInfo
        };

        _application.TimelineSemaphore = _application.Device.CreateSemaphore(
            semaphoreCreateInfo,
            null
        );

        // per-frame image-acquire semaphores
        for (int i = 0; i < _application.FrameResources.Length; i++)
        {
            // create the binary semaphores
            var semaphore = new VkSemaphoreCreateInfo();
            _application.FrameResources[i].ImageAcquiredSemaphore = _application.Device.CreateSemaphore(
                semaphore,
                null
            );
        }
    }

    public static void CreateCommandBuffers()
    {

        if (_application.Device is null) return;

        var poolInfo = new VkCommandPoolCreateInfo
        {
            Flags = VkCommandPoolCreateFlags.TransientBit,
            QueueFamilyIndex = (int)_application.QueueFamilyIndex
        };

        _application.CommandPool = _application.Device.CreateCommandPool(
            poolInfo,
            null
        );

        for (int i = 0; i < _application.FrameResources.Length; i++)
        {
            var poolCreateInfo = new VkCommandPoolCreateInfo
            {
                QueueFamilyIndex = (int)_application.QueueFamilyIndex
            };

            _application.FrameResources[i].CommandPool = _application.Device.CreateCommandPool(
              poolCreateInfo,
              null
            );

            var BufferAllocateInfo = new VkCommandBufferAllocateInfo
            {
                CommandPool = _application.FrameResources[i].CommandPool,
                Level = VkCommandBufferLevel.Primary,
            };

            _application.FrameResources[i].CommandBuffer = _application.Device.AllocateCommandBuffer(
                BufferAllocateInfo
            );
        }
    }

    public unsafe static void Render()
    {
        //Log.Info($"SwapchainWidth: {_application.SwapchainWidth}, SwapchainHeight: {_application.SwapchainHeight}");

        if (_application.SwapchainWidth == 0 || _application.SwapchainHeight == 0)
            return;

        var device = _application.Device;
        if (device is null) return;

        if (_application.RequireSwapchainRecreate)
        {
            device.WaitIdle();
            DestroySwapchain();
            CreateSwapchain(_application.SwapchainWidth, _application.SwapchainHeight);
            _application.RequireSwapchainRecreate = false;
        }

        var frameResIndex = _application.FrameIndex++ % (ulong)_application.MaxFramesInFlight;
        var signalValue = _application.NextSignalValue++;
        var waitValue = signalValue - _application.MaxFramesInFlight;

        var timelineSemaphore = _application.TimelineSemaphore;
        var waitInfo = new VkSemaphoreWaitInfo
        {
            SemaphoreCount = 1,
            Semaphores = &timelineSemaphore,
            Values = &waitValue

        };
        device.WaitSemaphores(waitInfo, nint.MaxValue);

        var res = _application.FrameResources[frameResIndex];
        device.ResetCommandPool(res.CommandPool, VkCommandPoolResetFlags.None);

        var swapchain = _application.Swapchain;
        var ImageAcquireSemaphore = _application.FrameResources[frameResIndex].ImageAcquiredSemaphore;

        var acquireResult = device.AcquireNextImageKHR(
            swapchain,
            nint.MaxValue,
            ImageAcquireSemaphore,
            VkFence.NullHandle,
            out var imageIndex);

        if (acquireResult == VkResult.ErrorOutOfDateKHR)
        {
            _application.RequireSwapchainRecreate = true;
            return;
        }
        else if (acquireResult == VkResult.SuboptimalKHR)
        {
            _application.RequireSwapchainRecreate = true;
        }

        // traverse entire scene and record MDI draw commands

        var camPosition = new float3(
            MathF.Cos(_application.CameraYaw) * MathF.Cos(_application.CameraPitch),
            MathF.Sin(_application.CameraPitch),
            MathF.Sin(_application.CameraYaw) * MathF.Cos(_application.CameraPitch)
            ) * _application.CameraDistance;

        var aspectRatio = _application.SwapchainWidth / (float)_application.SwapchainHeight;
        var matView = float4x4.CreateLookAt(
            camPosition,
            float3.Zero,
            new float3(0f, 1f, 0f));
        var matProj = float4x4.CreatePerspectiveFieldOfView(
            MathF.PI / 4f,
            aspectRatio,
            0.01f,
            1000.0f);

        var matViewProj = matView * matProj;

        // var cmdBeginInfo = new VkCommandBufferBeginInfo
        // {
        //   Flags = VkCommandBufferUsageFlags.OneTimeSubmitBit  
        // };

        _application.NodeRenderStack.Clear();
        var nodeId = _application.RootNodeId;
        while (nodeId > 0)
        {
            var node = _application.NodeWorld.GetNode(nodeId);
            _application.NodeRenderStack.Add((node, float4x4.Identity));
            nodeId = node.NextSiblingId;
        }

        var drawIndex = 0;
        while (_application.NodeRenderStack.Count > 0)
        {
            var (node, parentTransform) = _application.NodeRenderStack.Last();
            _application.NodeRenderStack.RemoveAt(_application.NodeRenderStack.Count - 1);

            var matWorld = parentTransform * node.Transform;

            if (node.MeshId > 0)
            {
                var mesh = _application.Meshes[(int)node.MeshId - 1];
                foreach (var subMesh in mesh.SubMeshes)
                {
                    res.IndirectDrawPtr[drawIndex] = new VkDrawIndexedIndirectCommand()
                    {
                        IndexCount = subMesh.IndexCount,
                        InstanceCount = 1,
                        FirstIndex = subMesh.IndexStart,
                        VertexOffset = subMesh.VertexStart,
                        FirstInstance = drawIndex
                    };

                    res.RenderItemPtr[drawIndex] = new RenderItem()
                    {
                        WVP = matWorld * matViewProj,
                        WorldMatrix = matWorld,
                        materialIndex = subMesh.MaterialId - 1
                    };
                    drawIndex++;
                }
            }
            var childNodeId = node.FirstChildId;
            while (childNodeId > 0)
            {
                var child = _application.NodeWorld.GetNode(childNodeId);
                _application.NodeRenderStack.Add((child, matWorld));
                childNodeId = child.NextSiblingId;
            }
        }

        res.CommandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);
        //new VkBeginCommandBuffer().Invoke(res.CommandBuffer,&cmdBeginInfo);

        // transition the color and depth images
        Span<VkImageMemoryBarrier2> layoutBarriers = [
            new VkImageMemoryBarrier2
            {

                SrcStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
                SrcAccessMask = VkAccessFlags2.None,
                DstStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
                DstAccessMask = VkAccessFlags2.ColorAttachmentWriteBit,
                OldLayout = VkImageLayout.Undefined,
                NewLayout = VkImageLayout.ColorAttachmentOptimal,
                Image = _application.SwapchainImages![imageIndex],
                SubresourceRange = new VkImageSubresourceRange{
                    AspectMask = VkImageAspectFlags.ColorBit,
                    BaseMipLevel = 0,
                    LevelCount = 1,
                    BaseArrayLayer = 0,
                    LayerCount = 1
                }
            },
            new VkImageMemoryBarrier2
            {

                SrcStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit,
                SrcAccessMask = VkAccessFlags2.None,
                DstStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
                DstAccessMask = VkAccessFlags2.DepthStencilAttachmentWriteBit,
                OldLayout = VkImageLayout.Undefined,
                NewLayout = VkImageLayout.DepthAttachmentOptimal,
                Image = _application.DepthImage,
                SubresourceRange = new VkImageSubresourceRange{
                    AspectMask = VkImageAspectFlags.DepthBit,
                    BaseMipLevel = 0,
                    LevelCount = 1,
                    BaseArrayLayer = 0,
                    LayerCount = 1
                }
            }
        ];


        var depthInfo = new VkDependencyInfo
        {
            ImageMemoryBarrierCount = layoutBarriers.Length,
            ImageMemoryBarriers = layoutBarriers.AsPointer()
        };

        res.CommandBuffer.PipelineBarrier2(depthInfo);

        // setup the attachments (color and depth) and begin rendering (dynamic)
        var colorAttachInfo = new VkRenderingAttachmentInfo
        {
            ImageView = _application.SwapchainImageViews![imageIndex],
            ImageLayout = VkImageLayout.AttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.Store,
            ClearValue = new VkClearValue
            {
                Color = new VkClearColorValue { Float32 = new float4(0.3f, 0.3f, 1f, 1f) },
            }
        };

        var depthAttachInfo = new VkRenderingAttachmentInfo
        {
            ImageView = _application.DepthImageView,
            ImageLayout = VkImageLayout.DepthAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.DontCare,
            ClearValue = new VkClearValue
            {
                DepthStencil = new VkClearDepthStencilValue
                {
                    Depth = 1.0f,
                    Stencil = 0
                }
            }
        };

        var renderingInfo = new VkRenderingInfo
        {
            RenderArea = new VkRect2D
            {
                Offset = new VkOffset2D
                {
                    X = 0,
                    Y = 0
                },
                Extent = new VkExtent2D
                {
                    Width = (int)_application.SwapchainWidth,
                    Height = (int)_application.SwapchainHeight
                },
            },
            LayerCount = 1,
            ColorAttachmentCount = 1,
            ColorAttachments = &colorAttachInfo,
            DepthAttachment = &depthAttachInfo
        };

        //setup frame data
        res.CommandBuffer.BindDescriptorSets(VkPipelineBindPoint.Graphics,
        _application.PipelineLayout,
        0,
        [_application.GlobalDescSet],
        new Span<ByteSize32>());

        FrameConstants frameConstants;
        var vertBuffer = _application.Buffers[(int)_application.VertexBufferId - 1];
        var materialBuffer = _application.Buffers[(int)_application.MaterialBufferId - 1];
        frameConstants.vertexBufferAddress = vertBuffer.DeviceAddress.Value;
        frameConstants.materialBufferAddress = materialBuffer.DeviceAddress.Value;
        frameConstants.renderItemsAddress = res.RenderItemBuffer.DeviceAddress.Value;
        res.CommandBuffer.PushConstants(
            _application.PipelineLayout,
            VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit,
            ByteSize.Zero,
            frameConstants
        );

        var idxBuffer = _application.Buffers[(int)_application.IndexBufferId - 1];
        res.CommandBuffer.BindIndexBuffer(idxBuffer.Buffer, ByteSize.Zero, VkIndexType.UInt32);

        res.CommandBuffer.BeginRendering(renderingInfo);
        {
            VkViewport[] viewport = [ new VkViewport
                {
                    X = 0,
                    Y = _application.SwapchainHeight,
                    Width = _application.SwapchainWidth,
                    Height = -_application.SwapchainHeight,
                    MinDepth = 0,
                    MaxDepth = 1
                }
            ];

            res.CommandBuffer.SetViewport(0, viewport);

            VkRect2D[] scissor = [new VkRect2D
                {
                    Offset = new VkOffset2D
                    {
                        X = 0,
                        Y = 0
                    },
                    Extent = new VkExtent2D
                    {
                        Width = (int)_application.SwapchainWidth,
                        Height = (int)_application.SwapchainHeight
                    },
                }
            ];

            res.CommandBuffer.SetScissor(0, scissor);
            res.CommandBuffer.BindPipeline(VkPipelineBindPoint.Graphics, _application.Pipeline);
            //res.CommandBuffer.Draw(3, 1, 0, 0);
            res.CommandBuffer.DrawIndexedIndirect(
                res.IndirectDrawBuffer.Buffer,
               ByteSize.Zero,
               drawIndex,
              new ByteSize(20)
            );
        }
        res.CommandBuffer.EndRendering();

        // transition the image from color attachment to presentation so we can show it

        var presentLayoutBarrier =
            new VkImageMemoryBarrier2
            {

                SrcStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
                SrcAccessMask = VkAccessFlags2.ColorAttachmentWriteBit,
                DstStageMask = VkPipelineStageFlags2.None,//VkPipelineStageFlags2.ColorAttachmentOutputBit,
                DstAccessMask = 0,//VkAccessFlags2.ColorAttachmentWriteBit,
                OldLayout = VkImageLayout.ColorAttachmentOptimal,
                NewLayout = VkImageLayout.PresentSrcKHR,
                Image = _application.SwapchainImages![imageIndex],
                SubresourceRange = new VkImageSubresourceRange
                {
                    AspectMask = VkImageAspectFlags.ColorBit,
                    BaseMipLevel = 0,
                    LevelCount = 1,
                    BaseArrayLayer = 0,
                    LayerCount = 1
                }
            };


        var presentDepthInfo = new VkDependencyInfo
        {
            ImageMemoryBarrierCount = 1,
            ImageMemoryBarriers = &presentLayoutBarrier
        };

        res.CommandBuffer.PipelineBarrier2(presentDepthInfo);
        res.CommandBuffer.End();

        // ensure swapchain image is actually vailable to start color output
        var imageAcquireWaitInfo = new VkSemaphoreSubmitInfo
        {
            Semaphore = ImageAcquireSemaphore,
            StageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit
        };

        Span<VkSemaphoreSubmitInfo> semaphoreSignals = [
            new VkSemaphoreSubmitInfo{
                Semaphore = _application.RenderCompleteSemaphores![imageIndex],
                StageMask = VkPipelineStageFlags2.AllGraphicsBit
            },
            new VkSemaphoreSubmitInfo{
                Semaphore = _application.TimelineSemaphore,
                Value = signalValue,
                StageMask = VkPipelineStageFlags2.AllCommandsBit
            }
        ];

        var cmdSubmitinfo = new VkCommandBufferSubmitInfo
        {
            CommandBuffer = res.CommandBuffer
        };

        VkSubmitInfo2[] submitInfo = [new VkSubmitInfo2
            {
                WaitSemaphoreInfoCount = 1,
                WaitSemaphoreInfos = &imageAcquireWaitInfo,
                CommandBufferInfoCount = 1,
                CommandBufferInfos = &cmdSubmitinfo,
                SignalSemaphoreInfoCount = semaphoreSignals.Length,
                SignalSemaphoreInfos = semaphoreSignals.AsPointer()
            }
        ];

        _application.Queue!.Submit2(
            submitInfo,
            VkFence.NullHandle
        );

        var waitSemaphores = _application.RenderCompleteSemaphores[imageIndex];

        //_application.Queue.PresentKHR

        var presentInfo = new VkPresentInfoKHR
        {
            WaitSemaphoreCount = 1,
            WaitSemaphores = &waitSemaphores,
            SwapchainCount = 1,
            Swapchains = &swapchain,
            ImageIndices = &imageIndex,
        };


        // try
        // {
        var present = _application.Queue.PresentKHR(presentInfo);

        if (present is VkResult.ErrorOutOfDateKHR or VkResult.SuboptimalKHR)
        {
            _application.RequireSwapchainRecreate = true;
            return;
        }
        // }
        // catch (System.Exception ex)
        // {
        //     Log.Error(ex);
        //     _application.RequireSwapchainRecreate = true;
        //     //throw;
        // }
    }
    public static void DestroySwapchain()
    {
        Log.Info("DestroySwapchain Called");
        if (_application is null || _application.Device is null) return;

        if (_application.SwapchainImageViews is not null)
        {
            foreach (VkImageView v in _application.SwapchainImageViews)
            {
                _application.Device.DestroyImageView(v, null);
            }
            _application.SwapchainImageViews = [];
        }

        if (_application.RenderCompleteSemaphores is not null)
        {
            foreach (var semaphore in _application.RenderCompleteSemaphores)
            {
                _application.Device.DestroySemaphore(semaphore, null);
            }
            _application.RenderCompleteSemaphores = [];
        }

        if (_application.Swapchain.IsNotNull())
        {
            _application.Device.DestroySwapchainKHR(_application.Swapchain, null);
        }

        if (_application.DepthImageView.IsNotNull())
        {
            _application.Device.DestroyImageView(_application.DepthImageView, null);
            _application.VmaAllocator?.DestroyImage(_application.DepthImage, _application.DepthImageAllocation);
        }
    }
}
