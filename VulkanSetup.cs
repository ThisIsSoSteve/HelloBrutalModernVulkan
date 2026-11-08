using Brutal.GlfwApi;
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
    public VkCommandBuffer CommandBuffer { get; set; }
    public VkSemaphore ImageAcquiredSemaphore { get; set; }
}
public static class VulkanSetup
{
    private const string ShadersFolder = "shaders";
    public const VkFormat SwapchainFormat = VkFormat.B8G8R8A8SRGB;
    public const VkFormat DepthFormat = VkFormat.D32SFloat;
    public const uint VulkanApiVersion = (uint)VulkanHelpers.Api.VERSION_1_4;
    public const nint MaxFramesInFlight = 2;
    public static FrameResources[] FrameResources = new FrameResources[MaxFramesInFlight];

    public static GlfwWindow GlfwWindow(string title, uint width = 640, uint height = 480)
    {
        // if(width < 0)
        //     throw new ArgumentOutOfRangeException($"GlfwWindow width can not be negitive, you supplied {width}");
        // if(height < 0)
        //     throw new ArgumentOutOfRangeException($"GlfwWindow height can not be negitive, you supplied {height}");

        Glfw.WindowHint(GlfwWindowHint.ClientApi, Glfw.Constants.GLFW_NO_API);
        Glfw.WindowHint(GlfwWindowHint.Resizable, Glfw.Constants.GLFW_FALSE);

        var window = Glfw.CreateWindow(
            new GlfwWindow.CreateInfo
            {
                Title = title,
                Size = Extensions.ToInt2(width, height)
            }
        );

        window.OnKey += (handle, key, _, _, _) =>
        {
            if (key == GlfwKey.Escape)
                handle.ShouldClose = true;
        };


        return window;
    }

    public static Instance CreateInstance()
    {
        var instanceExtensions = new HashSet<string>();
        VulkanHelpers.AddPlatformRequiredExtensions(instanceExtensions);
        //var glfwExtensions = Glfw.GetRequiredInstanceExtensions(out var glfwExtensionCount);
        var extensions = Sdl.Vulkan.GetInstanceExtensions();

        foreach (var extension in extensions)
        {
            instanceExtensions.Add(extension);
            Log.Info($"Extension {extension}");
        }
        // for (int i = 0; i < glfwExtensionCount; i++)
        // {
        //     var extension = Utf8.GetString(glfwExtensions[i]);
        //     instanceExtensions.Add(extension);
        //     Log.Info($"Extension {extension}");
        // }

        return Vulkan.CreateInstance(
            new Instance.CreateInfo
            {
                AppInfo = new VkApplicationInfo { ApiVersion = (int)VulkanApiVersion },
                Flags = VulkanHelpers.GetPlatformRequiredInstanceCreateFlags(),
                EnabledExtensions = instanceExtensions,
                EnabledLayers = []
            }
        );
    }

    public static VkSurfaceKHR CreateSurfaceForGlfwWindow(Instance instance, GlfwWindow window)
    {
        if (Glfw.CreateWindowSurface(instance.VkHandle, window, out var surfaceHandle) != (int)VkResult.Success)
            throw new InvalidOperationException("Failed to create a Vulkan surface for the Glfw window");

        return new VkSurfaceKHR((nint)surfaceHandle);
    }

    public static VkSurfaceKHR CreateSurfaceForSdlWindow(Instance instance, SdlWindow window)
    {
        return new VkSurfaceKHR(Sdl.Vulkan.CreateSurface(window, instance.VkHandle));
    }

    public static PhysicalDevice FindPhysicalDevice(Instance instance, VkSurfaceKHR surface)
    {
        foreach (var candidate in instance.PhysicalDevices)
        {
            var props = candidate.GetProperties2();

            if (props.Properties.DeviceType != VkPhysicalDeviceType.DiscreteGpu)
            {
                continue;
            }

            var surfaceFormats = new VkSurfaceFormatKHR[candidate.GetSurfaceFormatsKHR_Count(surface)];
            candidate.GetSurfaceFormatsKHR_Write(surface, surfaceFormats);

            var formatSupported = false;
            for (int i = 0; i < surfaceFormats.Length; i++)
            {
                if (surfaceFormats[i].Format == SwapchainFormat)
                {
                    formatSupported = true;
                    break;
                }
            }

            if (!formatSupported)
            {
                throw new InvalidOperationException($"Requested swapchain format is not supported by the surface: {SwapchainFormat}");
            }

            return candidate;

        }
        throw new InvalidOperationException("Unable to find an appropriate physical device");
    }

    public static int FindGraphicsQueue(PhysicalDevice physicalDevice, VkSurfaceKHR surface)
    {
        var families = new VkQueueFamilyProperties2[physicalDevice.GetQueueFamilyProperties2_Count()];
        physicalDevice.GetQueueFamilyProperties2_Write(families);
        for (int i = 0; i < families.Length; i++)
        {
            if ((families[i].QueueFamilyProperties.QueueFlags & VkQueueFlags.GraphicsBit) != 0
                && physicalDevice.GetSurfaceSupportKHR(i, surface))
            {
                return i;
            }
        }

        throw new InvalidOperationException("Unable to find a compatible graphics queue");
    }



    public static unsafe Device CreateDevice(PhysicalDevice physicalDevice, int queueFamily)
    {
        var priority = 1.0f;

        var vulkan14Features = new VkPhysicalDeviceVulkan14Features { };
        var vulkan13Features = new VkPhysicalDeviceVulkan13Features { DynamicRendering = true, Synchronization2 = true, Next = &vulkan14Features };
        var vulkan12Features = new VkPhysicalDeviceVulkan12Features { TimelineSemaphore = true, Next = &vulkan13Features };
        //VkPhysicalDeviceFeatures
        var deviceExtensions = new HashSet<string>();
        VulkanHelpers.AddSwapchainExtensions(deviceExtensions);
        VulkanHelpers.AddMandatoryIfSupportedDeviceExtensions(deviceExtensions, physicalDevice);

        //var vulkan13Features = new VkPhysicalDeviceVulkan13Features { DynamicRendering = true };

        var device = physicalDevice.CreateDevice(
            new Device.CreateInfo
            {
                Extensions = deviceExtensions,
                QueueCreateInfos =
                [
                    new VkDeviceQueueCreateInfo{
                        QueueFamilyIndex = queueFamily,
                        QueueCount = 1,
                        QueuePriorities = &priority
                    }
                ],
                Next = &vulkan12Features,
            }
        );

        return device;
    }


    public unsafe static VkShaderModule CreateShaderModule(Device device, string filename, ShaderKind shaderKind)
    {
        var shaderPath = Path.Combine(ShadersFolder, filename);
        var shader = File.ReadAllBytes(shaderPath);
        Log.Info($"Compiling shader: {shaderPath}");


        using var compiler = ShaderC.CreateCompiler();
        using var compilerOptions = ShaderC.CreateCompilerOptions();

        compilerOptions.SetTargetEnv(TargetEnv.Vulkan, VulkanApiVersion);
        compilerOptions.SetTargetSpirv(SpirvVersion._1_6);
        compilerOptions.SetOptimizationLevel(OptimizationLevel.Performance);
        var result = compiler.Compile(shader, shaderKind, Utf8.GetBytes(shaderPath), "main"u8, compilerOptions);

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
    public static VmaAllocator CreateVmaAllocator(PhysicalDevice physicalDevice, Device device, Instance instance)
    {
        var allocator = device.CreateVmaAllocator(
            new VmaAllocatorCreateInfo
            {
                Flags = VmaAllocatorCreateFlags.BufferDeviceAddressBit,
                Instance = instance,
                PhysicalDevice = physicalDevice,
                Device = device,
                VulkanApiVersion = VulkanApiVersion
            }
        );

        return allocator;
    }

    public static VkSwapchainKHR CreateSwapchain(uint width, uint height, PhysicalDevice physicalDevice, Device device, VkSurfaceKHR surface)
    {
        var extent = new VkExtent2D((int)width, (int)height);

        var capabilities = physicalDevice.GetSurfaceCapabilitiesKHR(surface);

        var swapchain = device.CreateSwapchainKHR(
            new VkSwapchainCreateInfoKHR
            {
                Surface = surface,
                MinImageCount = capabilities.MinImageCount,
                ImageFormat = SwapchainFormat,
                ImageColorSpace = VkColorSpaceKHR.SRGBNonlinearKHR,
                ImageExtent = extent,
                ImageArrayLayers = 1,
                ImageUsage = VkImageUsageFlags.ColorAttachmentBit,
                PreTransform = VkSurfaceTransformFlagsKHR.IdentityBitKHR,
                CompositeAlpha = VkCompositeAlphaFlagsKHR.OpaqueBitKHR,
                PresentMode = VkPresentModeKHR.FifoKHR,
                ImageSharingMode = VkSharingMode.Exclusive,
                //Clipped = true,

            },
            null
        );
        return swapchain;
    }

    public static VkImageView[] CreateSwapchainImages(Device device,
        VkSwapchainKHR swapchain,
        out VkImage[] images,
        out VkImageSubresourceRange colorRange)
    {
        images = new VkImage[device.GetSwapchainImagesKHR_Count(swapchain)];
        device.GetSwapchainImagesKHR_Write(swapchain, images);

        var imageViews = new VkImageView[images.Length];
        colorRange = new VkImageSubresourceRange
        {
            AspectMask = VkImageAspectFlags.ColorBit,
            LevelCount = 1,
            LayerCount = 1,
        };

        for (var i = 0; i < images.Length; i++)
        {

            imageViews[i] = device.CreateImageView(
                new VkImageViewCreateInfo
                {
                    Image = images[i],
                    ViewType = VkImageViewType._2D,
                    Format = SwapchainFormat,
                    SubresourceRange = colorRange,
                },
                null
            );
        }

        return imageViews;
    }

    public static VkSemaphore[] CreateSemaphores(int imageSize, Device device)
    {
        var semaphores = new VkSemaphore[imageSize];
        for (int i = 0; i < imageSize; i++)
        {
            semaphores[i] = device.CreateSemaphore(
                 new VkSemaphoreCreateInfo(),
                 null);
        }
        return semaphores;
    }

    public static (VkImage depthImage, VmaAllocation depthImageAllocation) CreateDepthImage(VmaAllocator vmaAllocator, uint width, uint height)
    {
        var depthCreateInfo = new VkImageCreateInfo()
        {

            ImageType = VkImageType._2D,
            Format = DepthFormat,
            Extent = new VkExtent3D((int)width, (int)height, 1),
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

        var result = vmaAllocator.CreateImage(
            depthCreateInfo,
            allocationCreateInfo,
            out var depthImage,
            out var depthImageAllocation,
            out _
        );

        if (result != VkResult.Success)
        {
            throw new InvalidOperationException("Could not create depth image view");
        }

        return (depthImage, depthImageAllocation);
    }

    public unsafe static VkPipeline CreateGraphicsPipeline(
        Device device,
        ShaderStages shaderStages,
        VkPipelineLayout pipelineLayout,
        int width,
        int height)
    {
        var format = SwapchainFormat;
        var renderInfo = new VkPipelineRenderingCreateInfo { ColorAttachmentCount = 1, ColorAttachmentFormats = &format };

        var vertInputInfo = new VertexInput(1, 2)
        .AddBindingWithAttributes<Vertex>(0, 0, VkVertexInputRate.Vertex);

        var viewport = new VkViewport
        {
            Width = width,
            Height = height,
            MaxDepth = 1,
        };
        var scissor = new VkRect2D(new VkExtent2D(width, height));
        var viewportInfo = new VkPipelineViewportStateCreateInfo
        {
            ViewportCount = 1,
            Viewports = &viewport,
            ScissorCount = 1,
            Scissors = &scissor,
        };

        var rasterInfo = new VkPipelineRasterizationStateCreateInfo
        {
            PolygonMode = VkPolygonMode.Fill,
            CullMode = VkCullModeFlags.BackBit,
            FrontFace = VkFrontFace.CounterClockwise,
            LineWidth = 1.0f
        };

        var multisampleInfo = new VkPipelineMultisampleStateCreateInfo
        {
            RasterizationSamples = VkSampleCountFlags._1Bit
        };

        var depthStencilInfo = new VkPipelineDepthStencilStateCreateInfo
        {
            DepthTestEnable = true,
            DepthWriteEnable = true,
            DepthCompareOp = VkCompareOp.Less,
            StencilTestEnable = false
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

        //Span<VkDynamicState>  dynamicStates = [VkDynamicState.Viewport, VkDynamicState.Scissor];

        var dynamicStates = VkDynamicState.Viewport | VkDynamicState.Scissor;

        var dynamicStateInfo = new VkPipelineDynamicStateCreateInfo
        {
            DynamicStateCount = 1,//dynamicStates.Length,
            DynamicStates = &dynamicStates,
        };

        var pipeline = device.CreateGraphicsPipeline(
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
                Layout = pipelineLayout,
            },
            null
        );

        return pipeline;
    }

    public unsafe static VkSemaphore CreateSyncResources(Device device)
    {
        var semaphoreTypeInfo = new VkSemaphoreTypeCreateInfo
        {
            SemaphoreType = VkSemaphoreType.Timeline,
            InitialValue = MaxFramesInFlight
        };

        var semaphoreCreateInfo = new VkSemaphoreCreateInfo
        {
            Next = &semaphoreTypeInfo
        };

        var timelineSemaphore = device.CreateSemaphore(
            semaphoreCreateInfo,
            null
        );

        // per-frame image-acquire semaphores
        for (int i = 0; i < FrameResources.Length; i++)
        {
            // create the binary semaphores
            var semaphore = new VkSemaphoreCreateInfo();
            FrameResources[i].ImageAcquiredSemaphore = device.CreateSemaphore(
                semaphore,
                null
            );
        }

        return timelineSemaphore;
    }


}

//public record FindPhysicalDeviceResult(PhysicalDevice PhysicalDevice, int QueueFamilyIndex);