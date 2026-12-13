using System.Diagnostics;
using System.Globalization;

namespace MaestriniDev.Services.PetAi;

public enum FishVulkanProfile { FullGpu, Hybrid, LimitedCpu, MaximumVulkan }

internal sealed record FishVulkanHardware(FishVulkanProfile Id, string Label, int GpuLayers, bool GpuCodec, int? ThreadLimit = null)
{
    internal const FishVulkanProfile Default = FishVulkanProfile.MaximumVulkan;
    internal static IReadOnlyList<FishVulkanHardware> Profiles { get; } =
    [
        new(Default, "Máximo Vulkan · 36 camadas e codec na GPU · todos os threads", 36, true),
        new(FishVulkanProfile.FullGpu, "36 camadas na GPU · CPU completa no codec", 36, false),
        new(FishVulkanProfile.Hybrid, "Híbrido · 24 camadas na GPU, 12 na CPU · todos os threads", 24, false),
        new(FishVulkanProfile.LimitedCpu, "36 camadas na GPU · até 12 threads de CPU", 36, false, 12)
    ];

    internal static FishVulkanHardware Resolve(FishVulkanProfile id) => Profiles.Single(profile => profile.Id == id);
    internal int Threads => Math.Min(ThreadLimit ?? int.MaxValue, Environment.ProcessorCount);

    internal void Apply(ProcessStartInfo start)
    {
        start.ArgumentList.Add("--vulkan");
        start.ArgumentList.Add("0");
        start.ArgumentList.Add("--gpu-layers");
        start.ArgumentList.Add(GpuLayers.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add(GpuCodec ? "--codec-follow-backend" : "--codec-cpu");
        start.ArgumentList.Add("--threads");
        start.ArgumentList.Add(Threads.ToString(CultureInfo.InvariantCulture));
    }
}
