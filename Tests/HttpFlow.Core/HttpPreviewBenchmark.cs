using System.Diagnostics;
using System.Globalization;
using System.Net;
using MaestriniDev.Models;
using MaestriniDev.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;

internal static class HttpPreviewBenchmark
{
    private const int MiB = 1024 * 1024;

    public static async Task ServeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var server = builder.Build();
        var chunk = new byte[64 * 1024];
        server.MapGet("/response/{size:int}", async (HttpContext context, int size) =>
        {
            context.Response.ContentType = "application/octet-stream";
            for (var remaining = size; remaining > 0; remaining -= chunk.Length)
                await context.Response.Body.WriteAsync(chunk.AsMemory(0, Math.Min(chunk.Length, remaining)), context.RequestAborted);
        });
        await server.StartAsync();
        Console.WriteLine(server.Urls.Single());
        await server.WaitForShutdownAsync();
    }

    public static async Task RunAsync()
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Test executable unavailable.");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(HttpPreviewBenchmark).Assembly.Location);
        start.ArgumentList.Add("--benchmark-origin");

        using var server = Process.Start(start) ?? throw new InvalidOperationException("Could not start benchmark origin.");
        try
        {
            var origin = await server.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15))
                ?? throw new InvalidOperationException("Benchmark origin did not start.");
            using var reference = new HttpClient(new HttpClientHandler { UseProxy = false })
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
            using var preview = new NativeApiService();
            await ReadFullAsync(64 * 1024);
            await ReadPreviewAsync(64 * 1024);

            Console.WriteLine("Body MiB | Full allocated MiB | Preview allocated MiB");
            foreach (var size in new[] { 1, 10, 100 })
            {
                var bodyBytes = size * MiB;
                var full = await MedianAllocatedAsync(() => ReadFullAsync(bodyBytes));
                var limited = await MedianAllocatedAsync(() => ReadPreviewAsync(bodyBytes));
                Console.WriteLine(FormattableString.Invariant(
                    $"{size,8} | {full / (double)MiB,18:F2} | {limited / (double)MiB,21:F2}"));
                if (limited >= 4 * MiB || (size > 1 && limited >= full))
                    throw new InvalidOperationException($"Preview allocation regression for {size} MiB.");
            }

            async Task ReadFullAsync(int size)
            {
                using var response = await reference.GetAsync(Url(size), HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();
                if ((await response.Content.ReadAsByteArrayAsync()).Length != size)
                    throw new InvalidOperationException("Full response has an unexpected size.");
            }

            async Task ReadPreviewAsync(int size)
            {
                var response = await preview.SendAsync(new ApiRequest { Url = Url(size) }, CancellationToken.None);
                if (response.Status != 200 || !response.IsBinary || response.Bytes != Math.Min(size, MiB)
                    || response.IsTruncated != (size > MiB))
                    throw new InvalidOperationException("Preview size or truncation is incorrect.");
            }

            string Url(int size) => $"{origin}/response/{size.ToString(CultureInfo.InvariantCulture)}";
        }
        finally
        {
            if (!server.HasExited)
            {
                server.Kill();
                await server.WaitForExitAsync();
            }
        }
    }

    private static async Task<long> MedianAllocatedAsync(Func<Task> read)
    {
        var samples = new long[3];
        for (var index = 0; index < samples.Length; index++)
        {
            GC.Collect();
            var before = GC.GetTotalAllocatedBytes(precise: true);
            await read();
            samples[index] = GC.GetTotalAllocatedBytes(precise: true) - before;
        }
        Array.Sort(samples);
        return samples[1];
    }
}
