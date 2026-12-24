using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal;
using Brutal.Collections;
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
using CommunityToolkit.HighPerformance;
using static Brutal.GltfApi.Sampler;
using static Brutal.Logging.DefaultCategory;

namespace HelloBrutalModernVulkan;

public struct FrameConstants
{
    public ulong vertexBufferAddress;
    public ulong materialBufferAddress;
    public ulong renderItemsAddress;
    public ulong lightsBufferAddress;
    public float3 camPosition;
    public uint numDirLights;
    public uint numPointLights;
    public uint numSpotLights;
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
    public VkCommandPool CommandPool;
    public CommandBuffer CommandBuffer;
    public VkSemaphore ImageAcquiredSemaphore;
    public VkDescriptorSet DescriptorSet;
    public GPUBuffer IndirectDrawBuffer;
    public GPUBuffer RenderItemBuffer;
    public VkDrawIndexedIndirectCommand* IndirectDrawPtr;
    public RenderItem* RenderItemPtr;
    public GPUBuffer LightBuffer;
}

public struct RenderItem
{
    public float4x4 WVP;
    public float4x4 WorldMatrix;
    public uint materialIndex;
}

public class VulkanRenderProperties
{
    public uint VulkanApiVersion { get; } = (uint)VulkanHelpers.Api.VERSION_1_4;
    private static nint _maxFramesInFlight { get; } = 2;
    public int MaxTextures { get; } = 1024;
    public nint MaxFramesInFlight { get; } = _maxFramesInFlight;
    public VkFormat SwapchainFormat { get; } = VkFormat.B8G8R8A8SRGB;
    public VkFormat DepthFormat { get; } = VkFormat.D32SFloat;
    public int MaxLights = 32;
    public string ShadersFolder { get; } = "shaders";
    public string ModelsFolder { get; } = "models";

    // vulkan core
    public SdlWindow Window { get; set; }
    public uint Width { get; set; } = 640;
    public uint Height { get; set; } = 480;
    public bool Running { get; set; } = true;
    public ulong FrameIndex { get; set; }
    public nint NextSignalValue { get; set; } = _maxFramesInFlight + 1;
    public float GlobalTime { get; set; }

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

    //GPU Resources
    public uint WhitePixelImageId { get; set; }
    public uint VertexBufferId { get; set; }
    public uint IndexBufferId { get; set; }
    public uint MaterialBufferId { get; set; }

    public NativeList<GPUImage> Images { get; set; } = [];
    public NativeList<VkSampler> Samplers { get; set; } = [];
    public NativeList<Texture> Textures { get; set; } = [];
    public NativeList<GPUBuffer> Buffers { get; set; } = [];
    public NativeList<Material> Materials { get; set; } = [];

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
    public uint CameraNodeId;
    public Camera? Camera;
    public float3 ForwardMoveDir;
    public bool FlyMode;

    public float4x4 MatrixView;
    public float4x4 MatrixProjection;
    public float4x4 ViewProjectionMatrix;

    // mouse related
    public float MouseSensitivity = 0.2f;
    public float MouseAlpha = 0.2f;
    public float2 SmoothedMouseRel = new();
    public bool MouseInWindow = true;

    //lights
    public List<Light> Lights = [];
    public List<Light> LightsSorted = [];
    public uint NumberOfDirectionalLights;
    public uint NumberOfPointLights;
    public uint NumberOfSpotLights;

    //gameplay related
    public uint FlashLightId;
    public uint RedLightId;
    public uint BlueLightId;
    public float4 BackgroundColour = new float4(0.3f, 0.3f, 1f, 1f);

    //debug
    public bool ValidationEnabled { get; set; }
}
public static class VulkanSetup
{
    private static readonly VulkanRenderProperties _application = new();
    public delegate ref TField VertexField<TField>(ref Vertex vertex) where TField : unmanaged;
    public static void Init(uint width = 640, uint height = 480, bool enableVulkanValidationDebug = false)
    {
        _application.ValidationEnabled = enableVulkanValidationDebug;
        _application.Width = width;
        _application.Height = height;

        Sdl.Init.Initialize(SdlInitFlags.Video);

        _application.Window = Sdl.Video.CreateWindow(
            "Hello Brutal Modern Vulkan",
            (int)_application.Width,
            (int)_application.Height,
            SdlWindowFlags.Vulkan | SdlWindowFlags.Resizable);

        Sdl.Mouse.SetWindowRelativeMouseMode(_application.Window, true);

        _application.NodeWorld = new NodeWorld(1024);
        _application.NodeRenderStack = new List<(Node, float4x4)>(128);

        InitVulkan();
    }

    public unsafe static void LoadData()
    {
        if (_application.Device is null)
        {
            throw new InvalidOperationException("Load Data Device was null");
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
            Usage = ImageUsage.SRGB,
            Data = BitConverter.GetBytes(0xFFFFFFFF),//RGBA
            GpuImageId = NextGPUImage(),
            SourcePath = "Fallback Image"
        };

        var whiteImgCmdBuff = StartTransientCommandBuffer();
        var whiteStagingBuffer = CreateImage(
            whiteImgCmdBuff,
            whitePixel);

        _application.WhitePixelImageId = whitePixel.GpuImageId;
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

        LoadGltf("modular-demo\\modular-demo.gltf");
        _application.BackgroundColour = new float4(.004f, 0.004f, 0.008f, 1f);
        //LoadGltf("cameraAndSubModelsTest\\cameraAndSubModel.gltf");
        //LoadGltf("box\\box.gltf");

        // //fox
        // LoadGltf("fox\\glTF\\Fox.gltf");
        // // scale fox
        // var root = _application.NodeWorld.GetNode(_application.RootNodeId);
        // //root.Rotation = floatQuat.CreateFromYawPitchRoll(90,0,10);
        // var sub = _application.NodeWorld.GetNode(root.NextSiblingId);
        // sub.Scale = new float3(0.05f, 0.05f, 0.05f);
        // sub.Translation = new float3(0, -2, 0);

        if (_application.Camera is null)
        {
            var (camNode, camNodeId) = _application.NodeWorld.CreateNode();
            _application.CameraNodeId = camNodeId;
            _application.Camera = new Camera
            {
                Type = CameraType.Orbit,
            };
        }

        if (_application.Lights.Count == 0)
        {
            _application.Lights.AddRange(
                new Light
                {
                    Type = LightType.Directional,
                    Direction = new float3(0.439f, 0.627f, -0.643f),
                    Colour = new float3(1.0f, 0.96f, 0.92f),
                    Intensity = 2.5f
                },
                new Light
                {
                    Type = LightType.Directional,
                    Direction = new float3(-0.664f, 0.664f, -0.342f),
                    Colour = new float3(0.85f, 0.9f, 1.0f),
                    Intensity = 0.8f
                },
                new Light
                {
                    Type = LightType.Directional,
                    Direction = new float3(-0.383f, -0.663f, -0.643f),
                    Colour = new float3(1.0f),
                    Intensity = 1.5f
                }
            );
            _application.NumberOfDirectionalLights += (uint)_application.Lights.Count;
            //todo:change to create nodes
            _application.NodeWorld.GetNode(_application.RootNodeId).LightId = (uint)_application.Lights.Count;
        }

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
        // create combined image & sampler descriptor writes for all textures
        var imageDescriptors = new VkDescriptorImageInfo[_application.Textures.Count];
        for (int i = 0; i < _application.Textures.Count; i++)
        {
            var texture = _application.Textures[i];
            var gpuImg = _application.Images[(int)texture.ImageId - 1];
            if (gpuImg.Image.IsNull() && gpuImg.ImageView.IsNull())
            {
                Log.Warning("Invalid GPU Image Handles");
                //continue;
            }

            imageDescriptors[i] = new VkDescriptorImageInfo
            {
                Sampler = _application.Samplers[(int)texture.SamplerId - 1],
                ImageView = gpuImg.ImageView,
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

        var samplerIds = LoadSamplers(model);
        var imageCount = model.Images is null ? 0 : model.Images.Length;
        var images = new Image[imageCount];
        //Array.Fill(images, new Image());
        var materialIds = LoadMaterials(model, samplerIds, ref images);

        var imageDir = Path.GetDirectoryName(modelPath);
        LoadImages(model, ref images, imageDir); // load images into RAM
        UploadImages(ref images); // load images into VRAM 

        var meshIds = LoadMeshes(loader, materialIds);
        var lightIds = LoadLights(loader);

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
                meshIds,
                lightIds);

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
    }

    public static uint[] LoadMaterials(Gltf model, uint[] samplerIds, ref Image[] images)
    {
        if (model.Materials is null)
        {
            return [];
        }
        var materialIds = new uint[model.Materials.Length];

        for (int i = 0; i < materialIds.Length; i++)
        {
            var mat = model.Materials[i];

            var newMaterial = new Material
            {
                BaseColour = new float4(
                     mat.PbrMetallicRoughness.BaseColorFactor[0],
                     mat.PbrMetallicRoughness.BaseColorFactor[1],
                     mat.PbrMetallicRoughness.BaseColorFactor[2],
                     mat.PbrMetallicRoughness.BaseColorFactor[3]),
                Roughness = mat.PbrMetallicRoughness.RoughnessFactor
                // BaseColourTextureIndex = mat.PbrMetallicRoughness.BaseColorTexture is not null ?
                //          textureIds[mat.PbrMetallicRoughness.BaseColorTexture.Index] - 1 : 0
            };

            if (mat.PbrMetallicRoughness.BaseColorTexture?.Index is not null)
            {
                var tex = model.Textures[mat.PbrMetallicRoughness.BaseColorTexture.Index];
                newMaterial.BaseColourTextureIndex = ProcessTexture(
                    ref images,
                    samplerIds,
                    tex,
                    ImageUsage.SRGB);
            }

            if (mat.PbrMetallicRoughness.MetallicRoughnessTexture is not null)
            {
                var tex = model.Textures[mat.PbrMetallicRoughness.MetallicRoughnessTexture.Index];
                newMaterial.MetallicRoughnessTextureIndex = ProcessTexture(
                    ref images,
                    samplerIds,
                    tex,
                    ImageUsage.NonColour);
            }

            _application.Materials.Add(newMaterial);
            materialIds[i] = (uint)_application.Materials.Count;
        }

        return materialIds;
    }

    public static uint ProcessTexture(ref Image[] images, uint[] samplerIds, Brutal.GltfApi.Texture texture, ImageUsage imageUsage)
    {
        if (_application.Textures.Count >= _application.MaxTextures)
        {
            Log.Error("Exceeding max texture count");
        }
        var index = (int)texture.Source;

        //var img = images[(int)texture.Source];
        if (images[index].GpuImageId == 0)
        {
            images[index].Usage = imageUsage;
            images[index].GpuImageId = NextGPUImage();
        }
        else if (images[index].Usage != imageUsage)
        {
            Log.Warning("*** WARN: Multi image usage is unsupported\n");
        }

        var textureIndex = (uint)_application.Textures.Count;
        Log.Info(texture.Name);
        _application.Textures.Add(
                new Texture
                {
                    //Name = texture.Name,
                    ImageId = images[index].GpuImageId,
                    SamplerId = samplerIds[texture.Sampler.Value]
                }
            );
        return textureIndex;

    }

    public static uint NextGPUImage()
    {
        _application.Images.Add(new GPUImage());
        return (uint)_application.Images.Count;
    }

    public static void UploadImages(ref Image[] images)
    {
        var commandBuffer = StartTransientCommandBuffer();
        var stagingBuffers = new GPUBuffer[images.Length];

        for (int i = 0; i < images.Length; i++)
        {
            if (images[i].Data is not null && images[i].Usage != ImageUsage.Unknown)
            {
                var stagingBuffer = CreateImage(
                   commandBuffer,
                   images[i]);
                stagingBuffers[i] = stagingBuffer;
            }
        }

        SubmitTransientCommandBuffer(commandBuffer);
        for (int i = 0; i < stagingBuffers.Length; i++)
        {
            _application.VmaAllocator?.DestroyBuffer(stagingBuffers[i].Buffer, stagingBuffers[i].Allocation);
        }
    }

    public static void LoadImages(Gltf model, ref Image[] images, string path)
    {
        var imageCount = model.Images?.Length ?? 0;

        for (int i = 0; i < imageCount; i++)
        {
            if (images[i].Usage != ImageUsage.Unknown)
            {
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
            else
            {
                Log.Info($"Skipping image {i}/{imageCount}: {model.Images[i].Uri}");
            }

        }
    }

    // public static uint[] LoadTexture(Gltf model, uint[] imageIds, uint[] samplerIds)
    // {
    //     if (model.Textures is null) return [];
    //     if (_application.Textures.Count + model.Textures.Length >= _application.MaxTextures)
    //     {
    //         throw new Exception("Exceeding max texture count");
    //     }
    //     var textureIds = new uint[model.Textures.Length];

    //     for (int i = 0; i < model.Textures.Length; i++)
    //     {
    //         var tex = model.Textures[i];
    //         if (tex is null) continue;

    //         _application.Textures.Add(
    //             new Texture
    //             {
    //                 ImageId = imageIds[tex.Source.Value],
    //                 SamplerId = samplerIds[tex.Sampler.Value]
    //             }
    //         );
    //         textureIds[i] = (uint)_application.Textures.Count;
    //     }

    //     return textureIds;
    // }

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

    //used only for a specific demo gltf file
    public static void OnNodeImported(Node node, uint nodeId)
    {
        if (node.Name == "Flashlight")
        {
            _application.FlashLightId = nodeId;
        }
        else if (node.Name == "RedLight")
        {
            _application.RedLightId = nodeId;
        }
        else if (node.Name == "BlueLight")
        {
            _application.BlueLightId = nodeId;
            var lightNode = _application.NodeWorld.GetNode(nodeId);
            var light = _application.Lights[(int)lightNode.LightId - 1];
            light.Range = 5.0f;
            _application.Lights[(int)lightNode.LightId - 1] = light;
        }
    }

    public static uint ImportNode(
        NodeWorld nodeWorld,
        Gltf model,
        int nodeIndex,
        uint parentId,
        uint? prevSiblingId,
        uint[] meshIds,
        uint[] lightIds)
    {
        var currentNode = model.Nodes[nodeIndex];
        //Log.Info($"Node Name: {parentId} -> {currentNode.Name} Matrix: {currentNode.Matrix}");

        var (node, nodeId) = nodeWorld.CreateNode();
        node.Name = currentNode.Name;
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
        else if (currentNode.Camera is int cameraIndex)
        {
            // TODO: Support multiple camera objects
            var camera = model.Cameras[cameraIndex];
            _application.Camera = new Camera
            {
                FovY = camera.Perspective.Yfov,
                NearPlane = camera.Perspective.Znear,
                FarPlane = camera.Perspective.Zfar ?? 1000.0f,
                Forward = node.Rotation * new float3(0, 0, -1),
                Right = node.Rotation * new float3(1, 0, 0),
            };
            _application.Camera.Up = float3.Cross(_application.Camera.Right, _application.Camera.Forward);
            _application.Camera.Yaw = MathF.Atan2(-_application.Camera.Forward.X, -_application.Camera.Forward.Z);
            _application.Camera.Pitch = MathF.Asin(_application.Camera.Forward.Y);
            _application.CameraNodeId = nodeId;
        }
        else if (currentNode.LightIndex is not null)
        {
            node.LightId = lightIds[(int)currentNode.LightIndex];
        }

        if (prevSiblingId is not null && prevSiblingId > 0)
        {
            nodeWorld.GetNode((uint)prevSiblingId).NextSiblingId = nodeId;
        }

        uint lastChildId = 0;
        // if (currentNode.Children is not null)
        // {
        foreach (var childIndex in currentNode.Children ?? [])
        {
            lastChildId = ImportNode(
                nodeWorld,
                model,
                childIndex,
                nodeId,
                lastChildId,
                meshIds,
                lightIds);

            if (node.FirstChildId == 0)
            {
                node.FirstChildId = lastChildId;
            }
        }
        //}
        OnNodeImported(node, nodeId);

        return nodeId;
    }

    public static uint[] LoadMeshes(
        GltfLoader loader,
        uint[] materialIds
    )
    {
        var meshIds = new uint[loader.GltfJson.Meshes.Length];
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

                if (primitive.Attributes.TryGetValue("POSITION", out var position))
                {
                    var accessorCount = loader.GltfJson.Accessors[position].Count;
                    Log.Info("total: " + (_application.VertOffset + accessorCount) + "/" + _application.Vertices.Length);

                    if (!(_application.VertOffset + accessorCount <= _application.Vertices.Length))
                    {
                        Log.Error("Not enough space to load vertices");
                        continue;
                    }
                    newMesh.SubMeshes[s].VertexCount = accessorCount;
                    WriteAttribute(loader, position, static (ref v) => ref v.Position);
                }
                else
                {
                    Log.Error($"{mesh.Name}: no positions where found, unable to continue to loading model");
                    continue;
                }

                if (primitive.Attributes.TryGetValue("NORMAL", out var normal))
                {
                    var accessor = loader.GltfJson.Accessors[normal];
                    if (!(accessor.Type == Accessor.TypeEnum.Vec3 && accessor.ComponentType == Accessor.ComponentTypeEnum.Float))
                    {
                        Log.Error($"{mesh.Name}: NORMALs are not the correct type");
                        continue;
                    }
                    WriteAttribute(loader, normal, static (ref v) => ref v.Normal);
                }
                else
                {
                    Log.Warning("Model does not provide normals, generating them");
                    var vertexCount = newMesh.SubMeshes[s].VertexCount;
                    var normals = new float3[vertexCount];
                    for (int n = 0; n + 2 < vertexCount; n += 3)
                    {
                        var generatedNormal = float3.NormalizeOrZero(float3.Cross(
                            _application.Vertices[_application.VertOffset + n + 1].Position - _application.Vertices[_application.VertOffset + n].Position,
                            _application.Vertices[_application.VertOffset + n + 2].Position - _application.Vertices[_application.VertOffset + n].Position));

                        normals[n] = normals[n + 1] = normals[n + 2] = generatedNormal;
                        _application.Vertices[_application.VertOffset + n].Normal = generatedNormal;
                        _application.Vertices[_application.VertOffset + n + 1].Normal = generatedNormal;
                        _application.Vertices[_application.VertOffset + n + 2].Normal = generatedNormal;
                    }
                }

                if (primitive.Attributes.TryGetValue("COLOR_0", out var colour))
                {
                    var accessor = loader.GltfJson.Accessors[colour];
                    if (!((accessor.Type == Accessor.TypeEnum.Vec3 || accessor.Type == Accessor.TypeEnum.Vec4)
                        && accessor.ComponentType == Accessor.ComponentTypeEnum.Float))
                    {
                        Log.Error($"{mesh.Name}: COLOR_0 are not the correct type");
                        continue;
                    }
                    WriteAttribute(loader, colour, static (ref v) => ref v.Color);
                }
                else
                {
                    Log.Warning("Model does not provide colours, generating them");
                    var vertexCount = newMesh.SubMeshes[s].VertexCount;
                    for (uint c = 0; c < vertexCount; c++)
                    {
                        _application.Vertices[_application.VertOffset + c].Color = new float3(1, 1, 1);
                    }
                }

                if (primitive.Attributes.TryGetValue("TEXCOORD_0", out var texture))
                {
                    var accessor = loader.GltfJson.Accessors[texture];
                    if (!(accessor.Type == Accessor.TypeEnum.Vec2
                        && accessor.ComponentType == Accessor.ComponentTypeEnum.Float))
                    {
                        Log.Error($"{mesh.Name}: TEXCOORD_0 are not the correct type");
                        continue;
                    }
                    WriteAttribute(loader, texture, static (ref v) => ref v.UV);
                }

                if (primitive.Indices is not null && primitive.Indices != -1)
                {
                    var primitiveIndex = (int)primitive.Indices;
                    var accessor = loader.GltfJson.Accessors[primitiveIndex];
                    if (accessor.BufferView is null) continue;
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

                _application.VertOffset += newMesh.SubMeshes[s].VertexCount;
            }
            _application.Meshes.Add(newMesh);
            meshIds[i] = (uint)_application.Meshes.Count;
        }

        return meshIds;
    }

    public static uint[] LoadLights(GltfLoader loader)
    {
        var lightCount = loader.GltfJson.LightData?.Lights.Length ?? 0;
        var lightIds = new uint[lightCount];
        _application.Lights.Capacity = _application.Lights.Count + lightCount;
        _application.LightsSorted.Capacity = _application.Lights.Count + lightCount;

        for (int i = 0; i < lightIds.Length; i++)
        {
            var light = loader.GltfJson.LightData?.Lights[i];
            if (light is null) continue;

            Light newLight = new();

            if (light.Type == "directional")
            {
                _application.NumberOfDirectionalLights++;
                newLight.Type = LightType.Directional;
            }
            else if (light.Type == "point")
            {
                _application.NumberOfPointLights++;
                newLight.Type = LightType.Point;
            }
            else if (light.Type == "spot")
            {
                _application.NumberOfSpotLights++;
                newLight.Type = LightType.Spot;
                newLight.InnerConeAngle = light.Spot.InnerConeAngle;
                newLight.OuterConeAngle = light.Spot.OuterConeAngle;
            }

            for (int ci = 0; ci < light.Color.Length; ci++)
            {
                newLight.Colour[ci] = light.Color[ci];
            }

            newLight.Intensity = light.Intensity;

            _application.Lights.Add(newLight);
            lightIds[i] = (uint)_application.Lights.Count;
        }
        return lightIds;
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

    public static void WriteAttribute<T>(GltfLoader loader, int accessorIndex, VertexField<T> field)
    where T : unmanaged
    {
        var accessor = loader.GltfJson.Accessors[accessorIndex];
        if (accessor.BufferView is null)
        {
            Log.Error("Accessor.BufferView is null");
            return;
        }

        var bufferView = loader.GltfJson.BufferViews[(int)accessor.BufferView];
        var bufferOffset = bufferView.ByteOffset + accessor.ByteOffset;

        var elementSize = Unsafe.SizeOf<T>();
        var stride = bufferView.ByteStride ?? elementSize;

        var bytes = loader.GetOrLoadBuffer(bufferView.Buffer);

        for (var i = 0; i < accessor.Count; i++)
        {
            var element = MemoryMarshal.Read<T>(bytes.Slice(bufferOffset + i * stride, elementSize));
            field(ref _application.Vertices[_application.VertOffset + i]) = element;
        }
    }

    public unsafe static GPUBuffer CreateImage(
        CommandBuffer commandBuffer,
        Image image)
    {

        if (_application.VmaAllocator is null || _application.Device is null)
        {
            Log.Error("Device or Vma Allocator is null");
            return new GPUBuffer();
        }
        if (image.Usage == ImageUsage.Unknown)
        {
            Log.Warning("*** WARN: Unknown image usage detected\n");
        }

        var imageFormat = image.Usage == ImageUsage.SRGB ? VkFormat.R8G8B8A8SRGB : VkFormat.R8G8B8A8UNorm;
        var imageInfo = new VkImageCreateInfo()
        {
            ImageType = VkImageType._2D,
            Format = imageFormat,
            Extent = new VkExtent3D { Width = image.Width, Height = image.Height, Depth = 1 },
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

        //var gpuImage =  _application.Images[(int)image.GpuImageId - 1];

        var result = _application.VmaAllocator?.CreateImage(
            imageInfo,
            allocationCreateInfo,
            out _application.Images[(int)image.GpuImageId - 1].Image,
            out _application.Images[(int)image.GpuImageId - 1].Allocation,
            out _
        );

        if (result != VkResult.Success)
        {
            Log.Error("Error creating image");
            return new GPUBuffer();
        }

        var colorRange = new VkImageSubresourceRange
        {
            AspectMask = VkImageAspectFlags.ColorBit,
            LevelCount = 1,
            LayerCount = 1,
        };


        _application.Images[(int)image.GpuImageId - 1].ImageView = _application.Device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = _application.Images[(int)image.GpuImageId - 1].Image,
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
            Image = _application.Images[(int)image.GpuImageId - 1].Image,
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

        var byteSize = (ulong)(image.Width * image.Height * image.Channels);
        var stageBuffer = CreateBuffer(
            VkBufferUsageFlags.TransferSrcBit,
            byteSize,
            true,
            VmaMemoryUsage.AutoPreferHost);

        MapCopyBufferData(stageBuffer, 0, image.Data);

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
                Width = image.Width,
                Height = image.Height,
                Depth = 1
            }
        }];

        commandBuffer.CopyBufferToImage(
            stageBuffer.Buffer,
            _application.Images[(int)image.GpuImageId - 1].Image,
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
            Image = _application.Images[(int)image.GpuImageId - 1].Image,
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

        return stageBuffer;
    }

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
            fixed (T* srcPtr = data)
            {
                System.Buffer.MemoryCopy(srcPtr, (byte*)buffPtr + bufferOffset, (long)data.Length * sizeof(T), (long)data.Length * sizeof(T));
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
            var indirectBuffByteSize = (ulong)_application.NodeWorld.maxNodes * (ulong)sizeof(VkDrawIndexedIndirectCommand);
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

    public unsafe static void CreateResourceBuffers()
    {
        for (int i = 0; i < _application.FrameResources.Length; i++)
        {
            var lightBuffSize = (ulong)_application.MaxLights * (ulong)sizeof(Light);
            _application.FrameResources[i].LightBuffer = CreateBuffer(
                VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
                lightBuffSize,
                true,
              VmaMemoryUsage.Auto);
        }
    }

    public static void UpdateProjectionMatrix()
    {
        var aspectRatio = _application.SwapchainWidth / (float)_application.SwapchainHeight;
        _application.MatrixProjection = float4x4.CreatePerspectiveFieldOfView(
            MathF.PI / 4f,
            aspectRatio,
            0.01f,
            1000.0f);
    }

    public static void UpdateViewMatrix()
    {
        var camNode = _application.NodeWorld.GetNode(_application.CameraNodeId);
        if (_application.Camera.Type == CameraType.Orbit)
        {
            var camPosition = new float3(
            MathF.Cos(_application.Camera.Yaw) * MathF.Cos(_application.Camera.Pitch),
            MathF.Sin(_application.Camera.Pitch),
            MathF.Sin(_application.Camera.Yaw) * MathF.Cos(_application.Camera.Pitch)
            ) * _application.Camera.Distance;

            camNode.Translation = camPosition;

            _application.MatrixView = float4x4.CreateLookAt(
                camPosition,
                float3.Zero,
                new float3(0f, 1f, 0f));
        }
        else if (_application.Camera.Type == CameraType.FirstPerson)
        {
            var camPosition = camNode.Translation;
            var cameraQuat = camNode.Rotation;

            _application.MatrixView = float4x4.CreateTranslation(-camPosition)
          * float4x4.CreateFromQuaternion(floatQuat.Conjugate(cameraQuat));
        }

        _application.ViewProjectionMatrix = _application.MatrixView * _application.MatrixProjection;
    }

    public static void UpdateLights()
    {
        if (_application.RedLightId != 0)
        {
            var redLight = _application.NodeWorld.GetNode(_application.RedLightId);
            var light = _application.Lights[(int)redLight.LightId - 1];

            var waveA = MathF.Sin(_application.GlobalTime * 0.95f);
            var waveC = MathF.Sin(_application.GlobalTime * 4.21f);

            var modulatedTime = (_application.GlobalTime * 15.13f) + (waveC * 15.0f);
            var waveB = MathF.Sin(modulatedTime);

            if (waveA < -0.80f)
            {
                light.IntensityFactor = 0.0f;
            }
            else if (waveA < -0.25)
            {
                light.IntensityFactor = (waveB > 0.1f) ? 0.5f : 0.1f;
            }
            else
            {
                light.IntensityFactor = 1.0f;
            }

            _application.Lights[(int)redLight.LightId - 1] = light;
        }
        if (_application.BlueLightId != 0)
        {
            var blueLight = _application.NodeWorld.GetNode(_application.BlueLightId);
            var light = _application.Lights[(int)blueLight.LightId - 1];

            var monitorSlowRoll = MathF.Sin(_application.GlobalTime * 1.75f);  // Cycles gently every ~3.5 seconds
            var phosphorMicroHum = MathF.Sin(_application.GlobalTime * 47.11f); // Tiny high-frequency voltage chatter
            var wave = (monitorSlowRoll * 0.08f) + (phosphorMicroHum * 0.04f);

            light.IntensityFactor = 0.92f + wave;
            _application.Lights[(int)blueLight.LightId - 1] = light;
        }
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

            _application.Device?.DestroyBuffer(_application.FrameResources[i].LightBuffer.Buffer, null);
            _application.VmaAllocator?.FreeMemory(_application.FrameResources[i].LightBuffer.Allocation);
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

        Sdl.Init.Quit();
    }

    public static void Run()
    {
        if (_application.Camera is null)
        {
            throw new ArgumentNullException("No Camera was created!");
        }
        UpdateProjectionMatrix();
        var prevTime = Sdl.PInvoke.GetTicks();
        while (_application.Running)
        {
            var nowTime = Sdl.PInvoke.GetTicks();
            var deltaTime = (nowTime - prevTime) / 1000.0f;
            _application.GlobalTime += deltaTime;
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
                else if (ev.type == SdlEventType.WindowResized || ev.type == SdlEventType.WindowMinimized)
                {
                    //Log.Info("Run: SdlEventType.WindowResized");
                    _application.SwapchainWidth = ev.window.data1 < 0 ? 0 : (uint)ev.window.data1;
                    _application.SwapchainHeight = ev.window.data2 < 0 ? 0 : (uint)ev.window.data2;
                    UpdateProjectionMatrix();
                    _application.RequireSwapchainRecreate = true;
                    break;
                }
                else if (ev.type == SdlEventType.KeyDown && ev.key.scancode == SdlScancode.Escape)
                {
                    //tap esc once to gain mouse control twice to exit
                    if (Sdl.Mouse.GetWindowRelativeMouseMode(_application.Window))
                    {
                        Sdl.Mouse.SetWindowRelativeMouseMode(_application.Window, false);
                        break;
                    }
                    _application.Running = false;
                    break;
                }
                else if (ev.type == SdlEventType.WindowMouseLeave)
                {
                    _application.MouseInWindow = false;
                    break;
                }
                else if (ev.type == SdlEventType.WindowMouseEnter)
                {
                    _application.MouseInWindow = true;
                    break;
                }
                else if (ev.type == SdlEventType.MouseButtonUp && _application.MouseInWindow)
                {
                    if (!Sdl.Mouse.GetWindowRelativeMouseMode(_application.Window))
                    {
                        Sdl.Mouse.SetWindowRelativeMouseMode(_application.Window, true);
                    }
                }
                else if (ev.type == SdlEventType.MouseMotion)
                {
                    if (Sdl.Mouse.GetWindowRelativeMouseMode(_application.Window))
                    {
                        _application.Camera.Yaw += float.DegreesToRadians(-ev.motion.xrel * _application.MouseSensitivity);
                        _application.Camera.Pitch += float.DegreesToRadians(-ev.motion.yrel * _application.MouseSensitivity);
                        _application.Camera.Pitch = float.Clamp(_application.Camera.Pitch, -(float.Pi / 2.0f) + 0.01f, (float.Pi / 2.0f) - 0.01f);
                    }

                }
                else if (ev.type == SdlEventType.KeyUp)
                {
                    if (ev.key.scancode == SdlScancode.Grave)
                    {
                        _application.FlyMode = !_application.FlyMode;
                    }
                    else if(ev.key.scancode == SdlScancode.F2)
                    {
                        Log.Warning("Reloading Shaders and Pipelines");
                        var oldVertShader = _application.VertShader;
                        var oldFragShader = _application.FragmentShader;

                        _application.Device.WaitIdle();
                        _application.Device.DestroyPipelineLayout(_application.PipelineLayout, null);
                        _application.Device.DestroyPipeline(_application.Pipeline, null);

                        _application.Device.DestroyShaderModule(oldVertShader, null);
                        _application.Device.DestroyShaderModule(oldFragShader, null);

                        CreateGraphicsPipeline();
                    }
                    else if (ev.key.scancode == SdlScancode.F7)
                    {
                        if (_application.Camera.Type == CameraType.Orbit)
                        {
                            _application.Camera.Type = CameraType.FirstPerson;
                        }
                        else
                        {
                            _application.Camera.Type = CameraType.Orbit;
                        }
                    }
                    else if (ev.key.scancode == SdlScancode.F11)
                    {
                        _application.Window.SetFullscreen(_application.Window.GetFlags().HasFlag(SdlWindowFlags.Fullscreen) ? false : true);
                    }
                    else if(ev.key.scancode == SdlScancode.F)
                    {
                        if(_application.FlashLightId != 0)
                        {
                            var flashlightNode = _application.NodeWorld.GetNode(_application.FlashLightId);
                            var light = _application.Lights[(int)flashlightNode.LightId -1];

                            if(light.Type == LightType.Spot)
                            {
                                if(light.Intensity == 0)
                                {
                                    light.Intensity = 24341.59713074696f;
                                }
                                else
                                {
                                    light.Intensity = 0;
                                }
                                _application.Lights[(int)flashlightNode.LightId -1] = light;
                            } 
                        }
                    }
                }
            }

            var keys = Sdl.Keyboard.GetKeyboardState();

            var speed = 3.0f;
            var epsilon = 0.01f;
            var pitchLimit = (MathF.PI / 2) - epsilon;
            var cameraQuat = floatQuat.CreateFromYawPitchRoll(
                _application.Camera.Yaw,
                _application.Camera.Pitch,
                0.0f);
            var cameraNode = _application.NodeWorld.GetNode(_application.CameraNodeId);
            cameraNode.Rotation = cameraQuat;

            if (_application.Camera.Type == CameraType.Orbit)
            {
                if (keys[(int)SdlScancode.W])
                {
                    _application.Camera.Distance -= (speed + 5) * deltaTime;
                    _application.Camera.Distance = MathF.Max(_application.Camera.Distance, epsilon);
                }
                if (keys[(int)SdlScancode.S])
                {
                    _application.Camera.Distance += (speed + 5) * deltaTime;
                }
                if (keys[(int)SdlScancode.A])
                {
                    _application.Camera.Yaw += speed * deltaTime;
                }
                if (keys[(int)SdlScancode.D])
                {
                    _application.Camera.Yaw -= speed * deltaTime;
                }
                if (keys[(int)SdlScancode.Up])
                {
                    _application.Camera.Pitch += speed * deltaTime;
                    _application.Camera.Pitch = Math.Clamp(_application.Camera.Pitch, -pitchLimit, pitchLimit);
                }
                if (keys[(int)SdlScancode.Down])
                {
                    _application.Camera.Pitch -= speed * deltaTime;
                    _application.Camera.Pitch = Math.Clamp(_application.Camera.Pitch, -pitchLimit, pitchLimit);
                }
            }
            else if (_application.Camera.Type == CameraType.FirstPerson)
            {
                var translation = cameraNode.Translation;
                _application.Camera.Right = cameraQuat * new float3(1, 0, 0); // X basis vector
                _application.Camera.Up = cameraQuat * new float3(0, 1, 0); // Y basis vector
                _application.Camera.Forward = cameraQuat * new float3(0, 0, -1); // -Z basis vector

                if (_application.FlyMode)
                {
                    _application.ForwardMoveDir = _application.Camera.Forward;
                }
                else
                {
                    _application.ForwardMoveDir = -new float3(
                        MathF.Sin(_application.Camera.Yaw),
                        0.0f,
                        MathF.Cos(_application.Camera.Yaw));
                }

                if (keys[(int)SdlScancode.A])
                {
                    translation -= _application.Camera.Right * speed * deltaTime;
                }
                if (keys[(int)SdlScancode.D])
                {
                    translation += _application.Camera.Right * speed * deltaTime;
                }
                if (keys[(int)SdlScancode.W])
                {
                    translation += _application.ForwardMoveDir * speed * deltaTime;
                }
                if (keys[(int)SdlScancode.S])
                {
                    translation -= _application.ForwardMoveDir * speed * deltaTime;
                }
                cameraNode.Translation = translation;

            }
            UpdateLights();
            UpdateViewMatrix();
            Render();
        }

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
        CreateResourceBuffers();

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

        var layers = new HashSet<string>();
        if (VulkanHelpers.Validation.IsSupported)
        {
            VulkanHelpers.AddValidationLayers(layers);
            VulkanHelpers.AddDebugExtensions(instanceExtensions);
        }

        _application.Instance = Vulkan.CreateInstance(
           new Instance.CreateInfo
           {
               AppInfo = new VkApplicationInfo { ApiVersion = (int)_application.VulkanApiVersion },
               Flags = VulkanHelpers.GetPlatformRequiredInstanceCreateFlags(),
               EnabledExtensions = instanceExtensions,
               EnabledLayers = layers //["VK_LAYER_KHRONOS_validation"]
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

            if (formatSupported)
            {
                _application.PhysicalDevice = candidate;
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
            throw new InvalidOperationException("Physical device doesn't meet the feature requirements");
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

        _application.Device = _application.PhysicalDevice.CreateDevice(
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

        _application.Queue = _application.Device.GetQueue(
            (int)_application.QueueFamilyIndex,
            0);
    }

    public static void CreateShaders()
    {
        _application.VertShader = CreateShaderModule("shader.vert", ShaderKind.VertexShader);
        _application.FragmentShader = CreateShaderModule("shader.frag", ShaderKind.FragmentShader);
    }

    public unsafe static VkShaderModule CreateShaderModule(string filename, ShaderKind shaderKind)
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
            _application.Device,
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

        var subResourceRange = new VkImageSubresourceRange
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
            SubresourceRange = subResourceRange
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

        CreateShaders();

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
        if (_application.SwapchainWidth == 0 || _application.SwapchainHeight == 0)
            return;

        var device = _application.Device;
        if (device is null) return;

        if (_application.RequireSwapchainRecreate)
        {
            var extent = _application.PhysicalDevice!
                .GetSurfaceCapabilitiesKHR(_application.Surface).CurrentExtent;

            if (extent.Width == 0 || extent.Height == 0) return; // minimised

            if (extent.Width != -1)
            {
                _application.SwapchainWidth = (uint)extent.Width;
                _application.SwapchainHeight = (uint)extent.Height;
            }

            device.WaitIdle();
            DestroySwapchain();
            CreateSwapchain(_application.SwapchainWidth, _application.SwapchainHeight);
            _application.RequireSwapchainRecreate = false;
        }

        var frameResIndex = _application.FrameIndex % (ulong)_application.MaxFramesInFlight;
        var signalValue = _application.NextSignalValue;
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

        int imageIndex;
        try
        {
            var acquireResult = device.AcquireNextImageKHR(
                swapchain,
                nint.MaxValue,
                ImageAcquireSemaphore,
                VkFence.NullHandle,
                out imageIndex);

            if (acquireResult == VkResult.SuboptimalKHR)
            {
                _application.RequireSwapchainRecreate = true;
            }
        }
        catch (VkResultError e) when (e.Result == VkResult.ErrorOutOfDateKHR)
        {
            _application.RequireSwapchainRecreate = true;
            return; // nothing submitted, so don't advance the counters
        }

        _application.FrameIndex++;
        _application.NextSignalValue++;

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

            var matWorld = node.Transform * parentTransform;

            if (node.MeshId != 0)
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
                        WVP = matWorld * _application.ViewProjectionMatrix,
                        WorldMatrix = matWorld,
                        materialIndex = subMesh.MaterialId - 1
                    };
                    drawIndex++;
                }
            }
            else if (node.LightId != 0)
            {
                float4x4.Decompose(matWorld, out _, out var rotation, out var position);

                var light = _application.Lights[(int)node.LightId - 1];
                light.Position = position;
                if(light.Type == LightType.Spot || light.Type == LightType.Directional)
                {
                    light.Direction = float3.NormalizeOrZero(rotation * new float3(0, 0, -1));    
                }
                _application.Lights[(int)node.LightId - 1] = light;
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
                Color = new VkClearColorValue { Float32 = _application.BackgroundColour },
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
        res.CommandBuffer.BindDescriptorSets(
        VkPipelineBindPoint.Graphics,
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
        frameConstants.lightsBufferAddress = res.LightBuffer.DeviceAddress.Value;
        frameConstants.numDirLights = _application.NumberOfDirectionalLights;
        frameConstants.numPointLights = _application.NumberOfPointLights;
        frameConstants.numSpotLights = _application.NumberOfSpotLights;

        var cameraNode = _application.NodeWorld.GetNode(_application.CameraNodeId);
        frameConstants.camPosition = cameraNode.Translation;

        res.CommandBuffer.PushConstants(
            _application.PipelineLayout,
            VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit,
            ByteSize.Zero,
            frameConstants
        );

        var idxBuffer = _application.Buffers[(int)_application.IndexBufferId - 1];
        res.CommandBuffer.BindIndexBuffer(idxBuffer.Buffer, ByteSize.Zero, VkIndexType.UInt32);

        // update light buffer
        _application.LightsSorted.Clear();
        _application.LightsSorted.AddRange(_application.Lights);
        _application.LightsSorted.Sort((l1, l2) => ((uint)l1.Type).CompareTo((uint)l2.Type));

        MapCopyBufferData(res.LightBuffer, 0, _application.LightsSorted.AsSpan());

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

        var presentInfo = new VkPresentInfoKHR
        {
            WaitSemaphoreCount = 1,
            WaitSemaphores = &waitSemaphores,
            SwapchainCount = 1,
            Swapchains = &swapchain,
            ImageIndices = &imageIndex,
        };

        try
        {
            if (_application.Queue.PresentKHR(presentInfo) == VkResult.SuboptimalKHR)
            {
                _application.RequireSwapchainRecreate = true;
            }
        }
        catch (VkResultError e) when (e.Result == VkResult.ErrorOutOfDateKHR)
        {
            _application.RequireSwapchainRecreate = true;
        }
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
