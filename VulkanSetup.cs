using System.Numerics;
using System.Runtime.CompilerServices;
using Brutal;
using Brutal.Pointers.Extensions;
using Brutal.SdlApi;
using Brutal.ShaderCApi;
using Brutal.Strings;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;
using static Brutal.Logging.DefaultCategory;

namespace HelloTriangle;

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

public struct FrameResources
{
    public VkCommandPool CommandPool { get; set; }
    public CommandBuffer CommandBuffer { get; set; }
    public VkSemaphore ImageAcquiredSemaphore { get; set; }
}

public struct Material
{
    public Material()
    {
    }

    public Vector4 BaseColour { get; set; } = new Vector4(1, 1, 1, 1);
    public uint TextureIndex { get; set; }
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
    public nint MaxFramesInFlight { get; } = _maxFramesInFlight;
    public VkFormat SwapchainFormat { get; } = VkFormat.B8G8R8A8SRGB;
    public VkFormat DepthFormat { get; } = VkFormat.D32SFloat;
    public string ShadersFolder { get; } = "shaders";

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
    public Mesh[] Meshes { get; set; } = [];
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
    public VkSampler[] Samplers { get; set; } = [];
    public Texture[] Textures { get; set; } = [];
    public GPUBuffer[] Buffers { get; set; } = [];
    public Material[] Materials { get; set; } = [];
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
            "Hello Triangle",
            (int)_application.Width,
            (int)_application.Height,
            SdlWindowFlags.Vulkan | SdlWindowFlags.Resizable);

        InitVulkan();
    }

    public static void LoadData()
    {
        const int vertexBufferBytes = 64 * 1024 * 1024; //64MB vertex budget        
        const int indexBufferBytes = 32 * 1024 * 1024; //32MB vertex budget
        var totalVerts = vertexBufferBytes / Unsafe.SizeOf<Vertex>();
        var totalIndices = indexBufferBytes / sizeof(uint);
        _application.Vertices = new Vertex[totalVerts];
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
                Buffer.MemoryCopy(srcPtr, dstPtr, totalBytes, totalBytes);
            }
        }
        finally
        {
            _application.VmaAllocator.UnmapMemory(buffer.Allocation);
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

    // public unsafe static void SubmitTransientCommandBuffer(CommandBuffer commandBuffer)
    // {
    //     commandBuffer.End();
    //     var submitInfo = new VkSubmitInfo
    //     {
    //         CommandBufferCount = 1,
    //         CommandBuffers = &commandBuffer
    //     };

    //     _application.Queue.S
    // }


    public static void Shutdown()
    {
        _application.Device?.WaitIdle();

        if (_application.TimelineSemaphore.IsNotNull())
        {
            _application.Device?.DestroySemaphore(_application.TimelineSemaphore, null);
        }

        for (int i = 0; i < _application.FrameResources.Length; i++)
        {
            _application.Device?.DestroySemaphore(_application.FrameResources[i].ImageAcquiredSemaphore, null);
            _application.Device?.DestroyCommandPool(_application.FrameResources[i].CommandPool, null);
        }

        _application.Device?.DestroyPipelineLayout(_application.PipelineLayout, null);
        _application.Device?.DestroyPipeline(_application.Pipeline, null);

        _application.Device?.DestroyShaderModule(_application.VertShader, null);
        _application.Device?.DestroyShaderModule(_application.FragmentShader, null);

        //one-time use command buffer pool
        _application.Device?.DestroyCommandPool(_application.CommandPool, null);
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

    public static void Run()
    {
        while (_application.Running)
        {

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
        CreateGraphicsPipeline();
        CreateSyncResources();
        CreateCommandBuffers();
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
               EnabledLayers = []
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
                Log.Info($"Physical Device: {candidate.GetDeviceName()}");
                return;
            }

        }
        throw new InvalidOperationException("Unable to find an appropriate physical device");
    }

    public static void FindGraphicsQueue()
    {
        if (_application.PhysicalDevice is null) return;

        var families = new VkQueueFamilyProperties2[_application.PhysicalDevice.GetQueueFamilyProperties2_Count()];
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
        //TODO: look at modern-vulkan project and redo
        if (_application.PhysicalDevice is null) return;
        var priority = 1.0f;

        var vulkan14Features = new VkPhysicalDeviceVulkan14Features { };
        var vulkan13Features = new VkPhysicalDeviceVulkan13Features { DynamicRendering = true, Synchronization2 = true, Next = &vulkan14Features };
        var vulkan12Features = new VkPhysicalDeviceVulkan12Features { TimelineSemaphore = true, Next = &vulkan13Features };

        var deviceExtensions = new HashSet<string>();
        VulkanHelpers.AddSwapchainExtensions(deviceExtensions);
        VulkanHelpers.AddMandatoryIfSupportedDeviceExtensions(deviceExtensions, _application.PhysicalDevice);

        //var vulkan13Features = new VkPhysicalDeviceVulkan13Features { DynamicRendering = true };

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
                Next = &vulkan12Features,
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
        var result = compiler.Compile(
            shader,
            shaderKind,
            Utf8.GetBytes(shaderPath),
            "main"u8,
            compilerOptions);

        if (result.GetCompilationStatus() != CompilationStatus.Success)
        {
            throw new InvalidOperationException($"Shader Compilation Error: {result.GetErrorMessage}");
        }

        //todo save bytes first time and load precompiled shader next time
        return ShaderModuleExtensions.FromSpirv(
            device,
            new ReadOnlySpan<byte>(result.GetBytes(), (int)result.GetLength()),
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

        _application.PipelineLayout = _application.Device.CreatePipelineLayout(
            [],
            [],
            null
        );

        _application.VertShader = CreateShaderModule(_application.Device, "shader1.vert", ShaderKind.VertexShader);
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
            ColorAttachmentFormats = &format
        };

        var vertInputInfo = new VertexInput(1, 2)
        .AddBindingWithAttributes<Vertex>(0, 0, VkVertexInputRate.Vertex);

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
                VertexInputState = vertInputInfo,
                InputAssemblyState = Presets.InputAssembly.TriangleList,
                ViewportState = &viewportInfo,
                RasterizationState = &rasterInfo,
                MultisampleState = &multisampleInfo,
                DepthStencilState = &depthStencilInfo,
                ColorBlendState = &blendInfo,
                DynamicState = &dynamicStateInfo,
                Layout = _application.PipelineLayout,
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
            -1,
            ImageAcquireSemaphore,
            default,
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
        // var cmdBeginInfo = new VkCommandBufferBeginInfo
        // {
        //   Flags = VkCommandBufferUsageFlags.OneTimeSubmitBit  
        // };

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
                    LayerCount = 0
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
                    LayerCount = 0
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
                DepthStencil = new VkClearDepthStencilValue
                {
                    Depth = 1.0f,
                    Stencil = 0
                }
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


        res.CommandBuffer.BeginRendering(renderingInfo);
        {
            VkViewport[] viewport = [ new VkViewport
                {
                    X = 0,
                    Y = 0,
                    Width = _application.SwapchainWidth,
                    Height = _application.SwapchainHeight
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
            res.CommandBuffer.Draw(3, 1, 0, 0);

        }
        res.CommandBuffer.EndRendering();

        // transition the image from color attachment to presentation so we can show it

        var presentLayoutBarrier =
            new VkImageMemoryBarrier2
            {

                SrcStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
                SrcAccessMask = VkAccessFlags2.None,
                DstStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
                DstAccessMask = VkAccessFlags2.ColorAttachmentWriteBit,
                OldLayout = VkImageLayout.Undefined,
                NewLayout = VkImageLayout.ColorAttachmentOptimal,
                Image = _application.SwapchainImages![imageIndex],
                SubresourceRange = new VkImageSubresourceRange
                {
                    AspectMask = VkImageAspectFlags.ColorBit,
                    BaseMipLevel = 0,
                    LevelCount = 1,
                    BaseArrayLayer = 0,
                    LayerCount = 0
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
