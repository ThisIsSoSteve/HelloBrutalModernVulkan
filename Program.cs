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
        VulkanSetup.Run();
        VulkanSetup.Shutdown();
    }
}

struct Vertex(float2 position, float3 colour)
{
    public float2 Position = position;
    public float3 Color = colour;
}