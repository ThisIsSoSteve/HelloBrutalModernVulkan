using Brutal.GlfwApi;
using Brutal.Numerics;
using Brutal.SdlApi;
using Brutal.Strings;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using static Brutal.Logging.DefaultCategory;

namespace HelloTriangle;

public static class VulkanSetup
{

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
                AppInfo = new VkApplicationInfo { ApiVersion = (int)VulkanHelpers.Api.VERSION_1_4 },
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

    public static FindPhysicalDeviceResult FindPhysicalDevice(Instance instance, VkSurfaceKHR surface)
    {

        foreach (var candidate in instance.PhysicalDevices)
        {
            var familes = new VkQueueFamilyProperties2[candidate.GetQueueFamilyProperties2_Count()];
            candidate.GetQueueFamilyProperties2_Write(familes);

            for (int i = 0; i < familes.Length; i++)
            {
                if ((familes[i].QueueFamilyProperties.QueueFlags & VkQueueFlags.GraphicsBit) != 0 && candidate.GetSurfaceSupportKHR(i, surface))
                {
                    return new(candidate, i);
                }
            }
        }
        throw new InvalidOperationException("No Vulkan device has a queue family that can draw and present to the window");
    }



    public static unsafe Device CreateDevice(PhysicalDevice physicalDevice, int queueFamily)
    {

        var vulkan13Features = new VkPhysicalDeviceVulkan13Features { DynamicRendering = true };
        var priority = 1.0f;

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
                Next = &vulkan13Features
            }
        );

        return device;
    }


    // public static VmaAllocator CreateVmaAllocator()
    // {

    // }
}

public record FindPhysicalDeviceResult(PhysicalDevice PhysicalDevice, int QueueFamilyIndex);