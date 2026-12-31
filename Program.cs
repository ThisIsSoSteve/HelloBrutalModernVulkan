using HelloBrutalModernVulkan;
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

        VulkanSetup.Init(enableVulkanValidationDebug: true);
        VulkanSetup.LoadData();
        VulkanSetup.Run();
        VulkanSetup.Shutdown();
    }
}
