using Brutal.Numerics;
using HelloTriangle;
using Brutal.Logging;
using Microsoft.Extensions.Logging;

internal static class Program
{
    private static void Main(string[] args)
    {
        LogSystem.Initialize(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddConsole();
        });

        VulkanSetup.Init();
        VulkanSetup.LoadData();
        VulkanSetup.Run();
        VulkanSetup.Shutdown();
    }
}
