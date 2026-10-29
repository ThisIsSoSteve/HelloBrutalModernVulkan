//using Brutal.GlfwApi;
using Brutal.Numerics;
//using Brutal.Strings;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using Brutal.VulkanApi.Vma;
using Brutal;
using Brutal.ShaderCApi;
using HelloTriangle;
using Brutal.Logging;
using Microsoft.Extensions.Logging;
using static Brutal.Logging.DefaultCategory;
using Brutal.SdlApi;




internal static class Program
{

    private static uint Width { get; set; } = 640;
    private static uint Height { get; set; } = 480;

    private static void Main(string[] args)
    {
        LogSystem.Initialize(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddConsole();
        });

        // if (!Glfw.Init())
        // {
        //     var errorCode = Glfw.GetError(out var errorMessage);
        //     throw new InvalidOperationException($"Failed to initialise GLFW: {errorCode}, {errorMessage}");
        // }

        // _ = Vulkan.GetInstanceProcAddr;

        // try
        // {
        //     Run();
        // }
        // finally
        // {
        //     Glfw.Terminate();
        // }

        Sdl.Init.Initialize(SdlInitFlags.Video);
        try
        {
            Run();
        }
        finally
        {
            Sdl.Init.Quit();
        }

        static unsafe void Run()
        {
            //using var window = VulkanSetup.GlfwWindow("Hello Triangle", Width, Height);
            var window = Sdl.Video.CreateWindow("Hello Sdl", 640, 480, SdlWindowFlags.Resizable);
            var instance = VulkanSetup.CreateInstance();

            var surface = VulkanSetup.CreateSurfaceForSdlWindow(instance, window);

            // var vulkanSetup = new VulkanSetup();

            var (physicalDevice, queueFamily) = VulkanSetup.FindPhysicalDevice(instance, surface);

            Log.Info($"Physicsal Device {physicalDevice.GetDeviceName()}");

            var device = VulkanSetup.CreateDevice(physicalDevice, queueFamily);

            var queue = device.GetQueue(queueFamily, 0);

            var allocator = device.CreateVmaAllocator(
                new VmaAllocatorCreateInfo
                {
                    Instance = instance,
                    PhysicalDevice = physicalDevice,
                    Device = device,
                    VulkanApiVersion = (uint)VulkanHelpers.Api.VERSION_1_4
                }
            );

            ReadOnlySpan<Vertex> vertices = [
              new(new float2(0.0f, -0.5f), new float3(1.0f, 0.0f, 0.0f)),
      new(new float2(0.5f, 0.5f), new float3(0.0f, 1.0f, 0.0f)),
      new(new float2(-0.5f, 0.5f), new float3(0.0f, 0.0f, 1.0f)),
    ];

            var verticesSize = ByteSize.Of(vertices);

            allocator.CreateBuffer(
                new VkBufferCreateInfo { Size = verticesSize, Usage = VkBufferUsageFlags.VertexBufferBit },
                new VmaAllocationCreateInfo
                {
                    Usage = VmaMemoryUsage.Auto,
                    Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
                },
                out var vertexBuffer,
                out var vertexAllocation,
                out var vertexAllocationInfo
            );

            vertices.CopyTo(new Span<Vertex>((void*)vertexAllocationInfo.PMappedData, vertices.Length));
            allocator.FlushAllocation(vertexAllocation, ByteSize.Zero, verticesSize);

            var capabilities = physicalDevice.GetSurfaceCapabilitiesKHR(surface);

            var extent = capabilities.CurrentExtent;
            if (extent.Width == -1 && extent.Height == -1)
            {
                window.GetSizeInPixels(out int x, out int y);
                extent = new VkExtent2D(
                    Math.Clamp(x, capabilities.MinImageExtent.Width, capabilities.MaxImageExtent.Width),
                    Math.Clamp(y, capabilities.MinImageExtent.Height, capabilities.MaxImageExtent.Height)
                );
            }

            var imageCount = Math.Max(capabilities.MinImageCount, 2);
            if (capabilities.MaxImageCount > 0)
            {
                imageCount = Math.Min(imageCount, capabilities.MaxImageCount);
            }

            VkCompositeAlphaFlagsKHR[] alphaModes =
           [
               VkCompositeAlphaFlagsKHR.OpaqueBitKHR,
               VkCompositeAlphaFlagsKHR.PreMultipliedBitKHR,
               VkCompositeAlphaFlagsKHR.PostMultipliedBitKHR,
               VkCompositeAlphaFlagsKHR.InheritBitKHR,
            ];

            var compositeAlpha = alphaModes.First(mode => (capabilities.SupportedCompositeAlpha & mode) != 0);

            Span<VkSurfaceFormatKHR> surfaceFormats =
                stackalloc VkSurfaceFormatKHR[physicalDevice.GetSurfaceFormatsKHR_Count(surface)];
            physicalDevice.GetSurfaceFormatsKHR_Write(surface, surfaceFormats);
            var format = surfaceFormats[0].Format;

            var swapchain = device.CreateSwapchainKHR(
                new VkSwapchainCreateInfoKHR
                {
                    Surface = surface,
                    MinImageCount = imageCount,
                    ImageFormat = format,
                    ImageColorSpace = surfaceFormats[0].ColorSpace,
                    ImageExtent = extent,
                    ImageArrayLayers = 1,
                    ImageUsage = VkImageUsageFlags.ColorAttachmentBit,
                    ImageSharingMode = VkSharingMode.Exclusive,
                    PreTransform = capabilities.CurrentTransform,
                    CompositeAlpha = compositeAlpha,
                    PresentMode = VkPresentModeKHR.FifoKHR,
                    Clipped = true,
                },
                null
            );

            var images = new VkImage[device.GetSwapchainImagesKHR_Count(swapchain)];
            device.GetSwapchainImagesKHR_Write(swapchain, images);

            var colorRange = new VkImageSubresourceRange
            {
                AspectMask = VkImageAspectFlags.ColorBit,
                LevelCount = 1,
                LayerCount = 1,
            };
            var imageViews = new VkImageView[images.Length];
            for (var i = 0; i < images.Length; i++)
                imageViews[i] = device.CreateImageView(
                    new VkImageViewCreateInfo
                    {
                        Image = images[i],
                        ViewType = VkImageViewType._2D,
                        Format = format,
                        SubresourceRange = colorRange,
                    },
                    null
                );

            // Shaders: positions and colours come from the vertex buffer.
            using var compiler = ShaderC.CreateCompiler();
            using var options = ShaderC.CreateCompilerOptions();

            VkShaderModule CompileShader(ReadOnlySpan<byte> glsl, ShaderKind kind)
            {
                using var spirv = compiler.Compile(glsl, kind, "shader"u8, "main"u8, options);
                return ShaderModuleExtensions.FromSpirv(
                    device,
                    new ReadOnlySpan<byte>(spirv.GetBytes(), (int)spirv.GetLength()),
                    null
                );
            }

            // ShaderStages owns the modules and destroys them on Dispose.
            using var shaderStages = new ShaderStages(
                device,
                [
                    Presets.ShaderStage.Vertex(
                CompileShader(
                    """
            #version 450

            layout(location = 0) in vec2 position;
            layout(location = 1) in vec3 inColor;
            layout(location = 0) out vec3 color;

            void main()
            {
                gl_Position = vec4(position, 0.0, 1.0);
                color = inColor;
            }
            """u8,
                    ShaderKind.VertexShader
                )
            ),
            Presets.ShaderStage.Fragment(
                CompileShader(
                    """
            #version 450

            layout(location = 0) in vec3 color;
            layout(location = 0) out vec4 outColor;

            void main()
            {
                outColor = vec4(color, 1.0);
            }
            """u8,
                    ShaderKind.FragmentShader
                )
            ),
                ],
                null
            );

            // Pipeline: Presets cover the common fixed-function state.
            // VertexInput builds the binding and attributes from the Vertex struct's fields.
            var vertexInput = new VertexInput(1, 2).AddBindingWithAttributes<Vertex>(0, 0, VkVertexInputRate.Vertex);
            var viewport = new VkViewport
            {
                Width = extent.Width,
                Height = extent.Height,
                MaxDepth = 1,
            };
            var scissor = new VkRect2D(extent);
            var viewportState = new VkPipelineViewportStateCreateInfo
            {
                ViewportCount = 1,
                Viewports = &viewport,
                ScissorCount = 1,
                Scissors = &scissor,
            };
            var rendering = new VkPipelineRenderingCreateInfo { ColorAttachmentCount = 1, ColorAttachmentFormats = &format };

            var pipelineLayout = device.CreatePipelineLayout([], [], null);
            var pipeline = device.CreateGraphicsPipeline(
                VkPipelineCache.NullHandle,
                new VkGraphicsPipelineCreateInfo
                {
                    Next = &rendering,
                    StageCount = shaderStages.Count,
                    Stages = shaderStages,
                    VertexInputState = vertexInput,
                    InputAssemblyState = Presets.InputAssembly.TriangleList,
                    ViewportState = &viewportState,
                    RasterizationState = Presets.Rasterization.Fill.CullNone,
                    MultisampleState = Presets.Multisample.None,
                    ColorBlendState = Presets.BlendState.BlendNone,
                    Layout = pipelineLayout,
                },
                null
            );

            // Commands and synchronisation: one frame in flight.
            var commandPool = device.CreateCommandPool(
                new VkCommandPoolCreateInfo
                {
                    QueueFamilyIndex = queueFamily,
                    Flags = VkCommandPoolCreateFlags.ResetCommandBufferBit,
                },
                null
            );
            var commandBuffer = device.AllocateCommandBuffer(
                new VkCommandBufferAllocateInfo { CommandPool = commandPool, Level = VkCommandBufferLevel.Primary }
            );

            var imageAvailable = device.CreateSemaphore(new VkSemaphoreCreateInfo(), null);
            var renderFinished = images.Select(_ => device.CreateSemaphore(new VkSemaphoreCreateInfo(), null)).ToArray();
            var frameFence = device.CreateFence(VkFenceCreateFlags.SignaledBit, null);

            void TransitionImage(
                VkImage image,
                VkImageLayout from,
                VkImageLayout to,
                VkPipelineStageFlags srcStage,
                VkPipelineStageFlags dstStage,
                VkAccessFlags srcAccess,
                VkAccessFlags dstAccess
            )
            {
                commandBuffer.PipelineBarrier(
                    srcStage,
                    dstStage,
                    VkDependencyFlags.None,
                    [],
                    [],
                    [
                        new VkImageMemoryBarrier
                {
                    SrcAccessMask = srcAccess,
                    DstAccessMask = dstAccess,
                    OldLayout = from,
                    NewLayout = to,
                    SrcQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
                    DstQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
                    Image = image,
                    SubresourceRange = colorRange,
                },
                    ]
                );
            }

            //while (!window.ShouldClose)
            var running = true;
            while (running)
            {
                while (Sdl.Events.PollEvent(out var ev))
                {
                    //Glfw.PollEvents();
                    if (ev.type is SdlEventType.Quit or SdlEventType.WindowCloseRequested)
                        running = false;
                    else if (ev.type == SdlEventType.KeyDown && ev.key.scancode == SdlScancode.Escape)
                        running = false;
                }
                device.WaitForFence(frameFence, -1);
                device.ResetFences([frameFence]);

                // The window can't be resized, so the swapchain is never rebuilt: ErrorOutOfDateKHR throws here and a
                // SuboptimalKHR result is ignored. A resizable window would recreate the swapchain in both cases.
                device.AcquireNextImageKHR(swapchain, -1, imageAvailable, VkFence.NullHandle, out var imageIndex);
                var image = images[imageIndex];

                commandBuffer.Reset();
                commandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);

                TransitionImage(
                    image,
                    VkImageLayout.Undefined,
                    VkImageLayout.ColorAttachmentOptimal,
                    VkPipelineStageFlags.ColorAttachmentOutputBit,
                    VkPipelineStageFlags.ColorAttachmentOutputBit,
                    VkAccessFlags.None,
                    VkAccessFlags.ColorAttachmentWriteBit
                );

                var colorAttachment = new VkRenderingAttachmentInfo
                {
                    ImageView = imageViews[imageIndex],
                    ImageLayout = VkImageLayout.ColorAttachmentOptimal,
                    LoadOp = VkAttachmentLoadOp.Clear,
                    StoreOp = VkAttachmentStoreOp.Store,
                    ClearValue = new VkClearColorValue { Float32 = new float4(0.1f, 0.1f, 0.1f, 1.0f) },
                };

                commandBuffer.BeginRendering(
                    new VkRenderingInfo
                    {
                        RenderArea = new VkRect2D(extent),
                        LayerCount = 1,
                        ColorAttachmentCount = 1,
                        ColorAttachments = &colorAttachment,
                    }
                );
                commandBuffer.BindPipeline(VkPipelineBindPoint.Graphics, pipeline);
                commandBuffer.BindVertexBuffers(0, [vertexBuffer], [new ByteSize64(0)]);
                commandBuffer.Draw(3, 1, 0, 0);
                commandBuffer.EndRendering();

                TransitionImage(
                    image,
                    VkImageLayout.ColorAttachmentOptimal,
                    VkImageLayout.PresentSrcKHR,
                    VkPipelineStageFlags.ColorAttachmentOutputBit,
                    VkPipelineStageFlags.BottomOfPipeBit,
                    VkAccessFlags.ColorAttachmentWriteBit,
                    VkAccessFlags.None
                );

                commandBuffer.End();

                var signalSemaphore = renderFinished[imageIndex];
                queue.Submit(
                    [imageAvailable],
                    [VkPipelineStageFlags.ColorAttachmentOutputBit],
                    [commandBuffer],
                    [signalSemaphore],
                    frameFence
                );

                queue.PresentKHR(
                    new VkPresentInfoKHR
                    {
                        WaitSemaphoreCount = 1,
                        WaitSemaphores = &signalSemaphore,
                        SwapchainCount = 1,
                        Swapchains = &swapchain,
                        ImageIndices = &imageIndex,
                    }
                );
            }
        
            device.WaitIdle();

            allocator.DestroyBuffer(vertexBuffer, vertexAllocation);
            device.DestroyVmaAllocator(allocator);
            device.DestroyFence(frameFence, null);
            device.DestroySemaphore(imageAvailable, null);
            foreach (var semaphore in renderFinished)
                device.DestroySemaphore(semaphore, null);
            device.DestroyCommandPool(commandPool, null);
            device.DestroyPipeline(pipeline, null);
            device.DestroyPipelineLayout(pipelineLayout, null);
            foreach (var imageView in imageViews)
                device.DestroyImageView(imageView, null);
            device.DestroySwapchainKHR(swapchain, null);
            device.Dispose();
            instance.DestroySurfaceKHR(surface, null);
            //instance.Dispose();


        }
    }
}

struct Vertex(float2 position, float3 colour)
{
    public float2 Position = position;
    public float3 Color = colour;
}