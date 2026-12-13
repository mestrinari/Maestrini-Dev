using System.Diagnostics;
using System.Globalization;

namespace MaestriniDev.Services.PetAi;

public enum FishVulkanProfile { FullGpu, Hybrid, LimitedCpu, MaximumVulkan }

internal sealed record FishVulkanHardware(FishVulkanProfile Id, string Label, int GpuLayers, bool GpuCodec, int? ThreadLimit = null,
    int? StreamDecodeStride = null, int? CodecContextFrames = null)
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

    internal static int ResolveDeviceIndex()
    {
        var raw = Environment.GetEnvironmentVariable("MAESTRINI_FISH_VULKAN_DEVICE");
        if (string.IsNullOrWhiteSpace(raw))
            return 0;
        if (!int.TryParse(raw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index < 0)
            throw new InvalidOperationException("MAESTRINI_FISH_VULKAN_DEVICE deve ser um número inteiro >= 0.");
        return index;
    }

    internal int? ResolveStreamDecodeStride()
    {
        var raw = Environment.GetEnvironmentVariable("MAESTRINI_FISH_VULKAN_STRIDE");
        if (string.IsNullOrWhiteSpace(raw))
            return StreamDecodeStride;
        if (!int.TryParse(raw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var stride) || stride is < 1 or > 64)
            throw new InvalidOperationException("MAESTRINI_FISH_VULKAN_STRIDE deve estar entre 1 e 64.");
        return stride;
    }

    internal int? ResolveCodecContextFrames()
    {
        var raw = Environment.GetEnvironmentVariable("MAESTRINI_FISH_VULKAN_CODEC_CONTEXT");
        if (string.IsNullOrWhiteSpace(raw))
            return CodecContextFrames;
        if (!int.TryParse(raw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var frames) || frames is < 16 or > 512)
            throw new InvalidOperationException("MAESTRINI_FISH_VULKAN_CODEC_CONTEXT deve estar entre 16 e 512.");
        return frames;
    }

    internal void Apply(ProcessStartInfo start) => Apply(start, streaming: false);

    internal void Apply(ProcessStartInfo start, bool streaming)
    {
        start.ArgumentList.Add("--vulkan");
        start.ArgumentList.Add(ResolveDeviceIndex().ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add("--gpu-layers");
        start.ArgumentList.Add(GpuLayers.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add(GpuCodec ? "--codec-follow-backend" : "--codec-cpu");
        start.ArgumentList.Add("--threads");
        start.ArgumentList.Add(Threads.ToString(CultureInfo.InvariantCulture));
        if (!streaming && ResolveStreamDecodeStride() is { } stride and > 0)
        {
            start.ArgumentList.Add("--stream-decode-stride");
            start.ArgumentList.Add(stride.ToString(CultureInfo.InvariantCulture));
        }
        if (ResolveCodecContextFrames() is { } codecContextFrames and > 0)
        {
            start.ArgumentList.Add("--codec-context-frames");
            start.ArgumentList.Add(codecContextFrames.ToString(CultureInfo.InvariantCulture));
        }
    }
}
