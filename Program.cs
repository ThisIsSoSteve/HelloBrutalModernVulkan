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

    // private static uint Width { get; set; } = 640;
    // private static uint Height { get; set; } = 480;

    private static void Main(string[] args)
    {
        LogSystem.Initialize(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddConsole();
        });

        VulkanSetup.Init();
        VulkanSetup.Run();
        VulkanSetup.Shutdown();




        // Sdl.Init.Initialize(SdlInitFlags.Video);
        // try
        // {
        //     Run();
        // }
        // finally
        // {
        //     Sdl.Init.Quit();
        // }

        // static unsafe void Run()
        // {
        //     using var window = Sdl.Video.CreateWindow("Hello Triangle", (int)Width, (int)Height, SdlWindowFlags.Resizable);
        //     using var instance = VulkanSetup.CreateInstance();

        //     var surface = VulkanSetup.CreateSurface(instance, window);

        //     var physicalDevice = VulkanSetup.FindPhysicalDevice(instance, surface);
        //     Log.Info($"Physical Device: {physicalDevice.GetDeviceName()}");

        //     var queueFamilyIndex = VulkanSetup.FindGraphicsQueue(physicalDevice, surface);

        //     using var device = VulkanSetup.CreateDevice(physicalDevice, queueFamilyIndex);

        //     var queue = device.GetQueue(queueFamilyIndex, 0);

        //     var allocator = VulkanSetup.CreateVmaAllocator(physicalDevice, device, instance);

        //     ReadOnlySpan<Vertex> vertices = [
        //         new(new float2(0.0f, -0.5f), new float3(1.0f, 0.0f, 0.0f)),
        //         new(new float2(-0.5f, 0.5f), new float3(0.0f, 1.0f, 0.0f)),
        //         new(new float2(0.5f, 0.5f), new float3(0.0f, 0.0f, 1.0f)),
        //     ];

        //     var verticesSize = ByteSize.Of(vertices);

        //     allocator.CreateBuffer(
        //         new VkBufferCreateInfo { Size = verticesSize, Usage = VkBufferUsageFlags.VertexBufferBit },
        //         new VmaAllocationCreateInfo
        //         {
        //             Usage = VmaMemoryUsage.Auto,
        //             Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        //         },
        //         out var vertexBuffer,
        //         out var vertexAllocation,
        //         out var vertexAllocationInfo
        //     );

        //     vertices.CopyTo(new Span<Vertex>((void*)vertexAllocationInfo.PMappedData, vertices.Length));
        //     allocator.FlushAllocation(vertexAllocation, ByteSize.Zero, verticesSize);

        //     var swapchain = VulkanSetup.CreateSwapchain(
        //         physicalDevice,
        //         device,
        //         surface,
        //         Width,
        //         Height);

        //     var swapchainImageViews = VulkanSetup.CreateSwapchainImages(
        //         device,
        //         swapchain,
        //         out var images,
        //         out var colorRange);

        //     var semaphores = VulkanSetup.CreateSemaphores(swapchainImageViews.Length, device);
        //     var (depthImage, depthImageAllocation, depthImageView) = VulkanSetup.CreateDepthImage(allocator, Width, Height);

        //     var vertShader = VulkanSetup.CreateShaderModule(device, "shader.vert", ShaderKind.VertexShader);
        //     var fragShader = VulkanSetup.CreateShaderModule(device, "shader.frag", ShaderKind.FragmentShader);

        //     var shaderStages = new ShaderStages(device,
        //    [
        //        Presets.ShaderStage.Vertex(vertShader),
        //         Presets.ShaderStage.Fragment(fragShader)
        //    ],
        //    null);

        //     var pipelineLayout = device.CreatePipelineLayout([], [], null);

        //     var pipeline = VulkanSetup.CreateGraphicsPipeline(
        //         device,
        //         shaderStages,
        //         pipelineLayout,
        //         (int)Width, (int)Height);

        //     var timelineSemaphore = VulkanSetup.CreateSyncResources(
        //         device
        //     );

        //     VulkanSetup.CreateCommandBuffers(device, queueFamilyIndex);

            // Commands and synchronisation: one frame in flight.
            // var commandPool = device.CreateCommandPool(
            //     new VkCommandPoolCreateInfo
            //     {
            //         QueueFamilyIndex = queueFamily,
            //         Flags = VkCommandPoolCreateFlags.ResetCommandBufferBit,
            //     },
            //     null
            // );
            // var commandBuffer = device.AllocateCommandBuffer(
            //     new VkCommandBufferAllocateInfo { CommandPool = commandPool, Level = VkCommandBufferLevel.Primary }
            // );

           

            // var imageAvailable = device.CreateSemaphore(new VkSemaphoreCreateInfo(), null);
            // var renderFinished = images.Select(_ => device.CreateSemaphore(new VkSemaphoreCreateInfo(), null)).ToArray();
            // var frameFence = device.CreateFence(VkFenceCreateFlags.SignaledBit, null);

            // void TransitionImage(
            //     VkImage image,
            //     VkImageLayout from,
            //     VkImageLayout to,
            //     VkPipelineStageFlags srcStage,
            //     VkPipelineStageFlags dstStage,
            //     VkAccessFlags srcAccess,
            //     VkAccessFlags dstAccess
            // )
            // {
            //     commandBuffer.PipelineBarrier(
            //         srcStage,
            //         dstStage,
            //         VkDependencyFlags.None,
            //         [],
            //         [],
            //         [
            //             new VkImageMemoryBarrier
            //     {
            //         SrcAccessMask = srcAccess,
            //         DstAccessMask = dstAccess,
            //         OldLayout = from,
            //         NewLayout = to,
            //         SrcQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
            //         DstQueueFamilyIndex = VK.QUEUE_FAMILY_IGNORED,
            //         Image = image,
            //         SubresourceRange = colorRange,
            //     },
            //         ]
            //     );
            // }
     

            // //while (!window.ShouldClose)
            // var running = true;
            // while (running)
            // {
            //     while (Sdl.Events.PollEvent(out var ev))
            //     {
            //         //Glfw.PollEvents();
            //         if (ev.type is SdlEventType.Quit or SdlEventType.WindowCloseRequested)
            //             running = false;
            //         else if (ev.type == SdlEventType.KeyDown && ev.key.scancode == SdlScancode.Escape)
            //             running = false;
            //     }
            //     device.WaitForFence(frameFence, -1);
            //     device.ResetFences([frameFence]);

            //     // The window can't be resized, so the swapchain is never rebuilt: ErrorOutOfDateKHR throws here and a
            //     // SuboptimalKHR result is ignored. A resizable window would recreate the swapchain in both cases.
            //     device.AcquireNextImageKHR(swapchain, -1, imageAvailable, VkFence.NullHandle, out var imageIndex);
            //     var image = images[imageIndex];

            //     commandBuffer.Reset();
            //     commandBuffer.Begin(VkCommandBufferUsageFlags.OneTimeSubmitBit);

            //     TransitionImage(
            //         image,
            //         VkImageLayout.Undefined,
            //         VkImageLayout.ColorAttachmentOptimal,
            //         VkPipelineStageFlags.ColorAttachmentOutputBit,
            //         VkPipelineStageFlags.ColorAttachmentOutputBit,
            //         VkAccessFlags.None,
            //         VkAccessFlags.ColorAttachmentWriteBit
            //     );

            //     var colorAttachment = new VkRenderingAttachmentInfo
            //     {
            //         ImageView = imageViews[imageIndex],
            //         ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            //         LoadOp = VkAttachmentLoadOp.Clear,
            //         StoreOp = VkAttachmentStoreOp.Store,
            //         ClearValue = new VkClearColorValue { Float32 = new float4(0.1f, 0.1f, 0.1f, 1.0f) },
            //     };

            //     commandBuffer.BeginRendering(
            //         new VkRenderingInfo
            //         {
            //             RenderArea = new VkRect2D(new VkExtent2D((int)Width, (int)Height)),
            //             LayerCount = 1,
            //             ColorAttachmentCount = 1,
            //             ColorAttachments = &colorAttachment,
            //         }
            //     );
            //     commandBuffer.BindPipeline(VkPipelineBindPoint.Graphics, pipeline);
            //     commandBuffer.BindVertexBuffers(0, [vertexBuffer], [new ByteSize64(0)]);
            //     commandBuffer.Draw(3, 1, 0, 0);
            //     commandBuffer.EndRendering();

            //     TransitionImage(
            //         image,
            //         VkImageLayout.ColorAttachmentOptimal,
            //         VkImageLayout.PresentSrcKHR,
            //         VkPipelineStageFlags.ColorAttachmentOutputBit,
            //         VkPipelineStageFlags.BottomOfPipeBit,
            //         VkAccessFlags.ColorAttachmentWriteBit,
            //         VkAccessFlags.None
            //     );

            //     commandBuffer.End();

            //     var signalSemaphore = renderFinished[imageIndex];
            //     queue.Submit(
            //         [imageAvailable],
            //         [VkPipelineStageFlags.ColorAttachmentOutputBit],
            //         [commandBuffer],
            //         [signalSemaphore],
            //         frameFence
            //     );

            //     queue.PresentKHR(
            //         new VkPresentInfoKHR
            //         {
            //             WaitSemaphoreCount = 1,
            //             WaitSemaphores = &signalSemaphore,
            //             SwapchainCount = 1,
            //             Swapchains = &swapchain,
            //             ImageIndices = &imageIndex,
            //         }
            //     );
            // }

        //     device.WaitIdle();

        //     allocator.DestroyBuffer(vertexBuffer, vertexAllocation);
        //     allocator.DestroyImage(depthImage, depthImageAllocation);
        //     device.DestroyVmaAllocator(allocator);
        //     device.DestroyFence(frameFence, null);
        //     device.DestroySemaphore(imageAvailable, null);
        //     foreach (var semaphore in renderFinished)
        //         device.DestroySemaphore(semaphore, null);
        //     device.DestroyCommandPool(commandPool, null);
        //     device.DestroyPipeline(pipeline, null);
        //     device.DestroyPipelineLayout(pipelineLayout, null);
        //     foreach (var imageView in swapchainImageViews)
        //         device.DestroyImageView(imageView, null);
        //     device.DestroySwapchainKHR(swapchain, null);
        //     instance.DestroySurfaceKHR(surface, null);
        //     //device.DestroyImageView(imageViews);
        // }
    }
}

struct Vertex(float2 position, float3 colour)
{
    public float2 Position = position;
    public float3 Color = colour;
}