using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal;
using Brutal.SdlApi;
using Brutal.ShaderCApi;
using Brutal.Strings;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;
using static Brutal.Logging.DefaultCategory;

namespace HelloTriangle;

public struct FrameResources
{
    public VkCommandPool CommandPool { get; set; }
    public CommandBuffer CommandBuffer { get; set; }
    public VkSemaphore ImageAcquiredSemaphore { get; set; }
}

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
    public uint QueueFamilyIndex { get; set; } //= uint.MaxValue;
    public Queue? Queue { get; set; }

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
    //public bool Minimized = false;
}
public static class VulkanSetup
{
    private static readonly VulkanRenderProperties _application = new();
    public static void Init(uint width = 640, uint height = 480)
    {
        _application.Width = width;
        _application.Height = height;

        Sdl.Init.Initialize(SdlInitFlags.Video);
        //try
        //{
            _application.Window = Sdl.Video.CreateWindow(
                "Hello Triangle",
                (int)_application.Width,
                (int)_application.Height,
                SdlWindowFlags.Vulkan | SdlWindowFlags.Resizable);

            InitVulkan();
        //}
        // finally
        // {
        //     Sdl.Init.Quit();
        // }
    }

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
                else if (ev.type == SdlEventType.WindowResized)
                {
                    _application.Width = (uint)ev.window.data1;
                    _application.Height = (uint)ev.window.data2;
                    _application.RequireSwapchainRecreate = true;
                    break;
                }
            }
            //if(_application.Minimized) continue;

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
        //CreateSwapchainImages();
        //CreateSemaphores();
        //CreateDepthImage();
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
            if(formatSupported)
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
        if (_application.PhysicalDevice is null) return;
        var priority = 1.0f;

        var vulkan14Features = new VkPhysicalDeviceVulkan14Features { };
        var vulkan13Features = new VkPhysicalDeviceVulkan13Features { DynamicRendering = true, Synchronization2 = true, Next = &vulkan14Features };
        var vulkan12Features = new VkPhysicalDeviceVulkan12Features { TimelineSemaphore = true, Next = &vulkan13Features };
        //VkPhysicalDeviceFeatures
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
        if (_application.PhysicalDevice is null || _application.Device is null) return;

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

        //var imageViews = new VkImageView[imageCount];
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
            Extent = new VkExtent3D((int)_application.Width, (int)_application.Height, 1),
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
    // public static void CreateSwapchainImages()
    // {
    //     if (_application.Device is null) return;

    //     var imageCount = _application.Device.GetSwapchainImagesKHR_Count(
    //         _application.Swapchain
    //     );

    //     _application.SwapchainImages = new VkImage[imageCount];
    //     _application.Device.GetSwapchainImagesKHR_Write(_application.Swapchain, _application.SwapchainImages);
    //     _application.SwapchainImageViews = new VkImageView[imageCount];

    //     //var imageViews = new VkImageView[imageCount];
    //     var colorRange = new VkImageSubresourceRange
    //     {
    //         AspectMask = VkImageAspectFlags.ColorBit,
    //         LevelCount = 1,
    //         LayerCount = 1,
    //     };

    //     for (var i = 0; i < _application.SwapchainImages.Length; i++)
    //     {
    //         _application.SwapchainImageViews[i] = _application.Device.CreateImageView(
    //             new VkImageViewCreateInfo
    //             {
    //                 Image = _application.SwapchainImages[i],
    //                 ViewType = VkImageViewType._2D,
    //                 Format = _application.SwapchainFormat,
    //                 SubresourceRange = colorRange,
    //             },
    //             null
    //         );
    //     }
    // }

    // public static void CreateSemaphores()
    // {
    //     if (_application.Device is null || _application.SwapchainImages is null) return;

    //     _application.RenderCompleteSemaphores = new VkSemaphore[_application.SwapchainImages.Length];
    //     for (int i = 0; i < _application.SwapchainImages.Length; i++)
    //     {
    //         _application.RenderCompleteSemaphores[i] = _application.Device.CreateSemaphore(
    //              new VkSemaphoreCreateInfo(),
    //              null);
    //     }
    // }

    // public static void CreateDepthImage()
    // {
    //     if (_application.VmaAllocator is null || _application.Device is null) return;

    //     var depthCreateInfo = new VkImageCreateInfo()
    //     {

    //         ImageType = VkImageType._2D,
    //         Format = _application.DepthFormat,
    //         Extent = new VkExtent3D((int)_application.Width, (int)_application.Height, 1),
    //         MipLevels = 1,
    //         ArrayLayers = 1,
    //         Samples = VkSampleCountFlags._1Bit,
    //         Tiling = VkImageTiling.Optimal,
    //         Usage = VkImageUsageFlags.DepthStencilAttachmentBit,
    //         InitialLayout = VkImageLayout.Undefined
    //     };

    //     var allocationCreateInfo = new VmaAllocationCreateInfo()
    //     {
    //         Usage = VmaMemoryUsage.Auto
    //     };

    //     var result = _application.VmaAllocator.CreateImage(
    //         depthCreateInfo,
    //         allocationCreateInfo,
    //         out var depthImage,
    //         out var depthImageAllocation,
    //         out _
    //     );
    //     _application.DepthImage = depthImage;
    //     _application.DepthImageAllocation = depthImageAllocation;

    //     if (result != VkResult.Success)
    //     {
    //         throw new InvalidOperationException("Could not create depth image view");
    //     }

    //     var subresourceRange = new VkImageSubresourceRange
    //     {
    //         AspectMask = VkImageAspectFlags.DepthBit,
    //         LevelCount = 1,
    //         LayerCount = 1
    //     };

    //     var depthImageCreateInfo = new VkImageViewCreateInfo
    //     {
    //         Image = _application.DepthImage,
    //         ViewType = VkImageViewType._2D,
    //         Format = _application.DepthFormat,
    //         SubresourceRange = subresourceRange
    //     };

    //     _application.DepthImageView = _application.Device.CreateImageView(
    //         depthImageCreateInfo,
    //         null
    //     );
    // }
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

        VkDynamicState[] dynamicStates = [VkDynamicState.Viewport, VkDynamicState.Scissor];

        var dynamicStateInfo = new VkPipelineDynamicStateCreateInfo
        {
            DynamicStateCount = dynamicStates.Length,
            DynamicStates = (VkDynamicState*)Unsafe.AsPointer(
        ref MemoryMarshal.GetArrayDataReference(dynamicStates))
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
        if (_application.RequireSwapchainRecreate)
        {
            _application.Device?.WaitIdle();
            DestroySwapchain();
            CreateSwapchain(_application.Width, _application.Height);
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
        _application.Device!.WaitSemaphores(waitInfo, nint.MaxValue);

        var res = _application.FrameResources[frameResIndex];
        _application.Device!.ResetCommandPool(res.CommandPool, VkCommandPoolResetFlags.None);

        var ImageAcquireSemaphore = _application.FrameResources[frameResIndex].ImageAcquiredSemaphore;

        var acquireResult = _application.Device!.AcquireNextImageKHR(
            _application.Swapchain,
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
        // var cmdBeginInfo = new VkCommandBufferBeginInfo
        // {
        //   Flags = VkCommandBufferUsageFlags.OneTimeSubmitBit  
        // };

        res.CommandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);
        //new VkBeginCommandBuffer().Invoke(res.CommandBuffer,&cmdBeginInfo);

        // transition the color and depth images
        VkImageMemoryBarrier2[] layoutBarriers = [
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
            ImageMemoryBarriers = (VkImageMemoryBarrier2*)Unsafe.AsPointer(
            ref MemoryMarshal.GetArrayDataReference(layoutBarriers))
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
        //new VkQueueSubmit2().Invoke()
        var imageAcquireWaitInfo = new VkSemaphoreSubmitInfo
        {
            Semaphore = ImageAcquireSemaphore,
            StageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit
        };

        VkSemaphoreSubmitInfo[] semaphoreSignals = [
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
                SignalSemaphoreInfos = (VkSemaphoreSubmitInfo*)Unsafe.AsPointer(
                    ref MemoryMarshal.GetArrayDataReference(semaphoreSignals))
            }
        ];

        _application.Queue!.Submit2(
            submitInfo,
            VkFence.NullHandle
        );

        var waitSemaphores = _application.RenderCompleteSemaphores[imageIndex];
        var swapchain = _application.Swapchain;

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
        _application.Queue.PresentKHR(presentInfo);
            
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
        if (_application is null || _application.Device is null) return;

        if (_application.SwapchainImageViews is not null)
        {
            foreach (VkImageView v in _application.SwapchainImageViews)
            {
                _application.Device.DestroyImageView(v, null);
            }
            _application.SwapchainImageViews = [];
            //Array.Clear(_application.SwapchainImageViews);
        }

        if (_application.RenderCompleteSemaphores is not null)
        {
            foreach (var semaphore in _application.RenderCompleteSemaphores)
            {
                _application.Device.DestroySemaphore(semaphore, null);
            }
            _application.RenderCompleteSemaphores = [];
            //Array.Clear(_application.RenderCompleteSemaphores);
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
