using System.Diagnostics;
using MaestriniDev.Services.PetAi;
using NAudio.Wave;

internal static class FishPlaybackBenchmark
{
    internal static async Task RunAsync(string voice, FishVulkanProfile profile, bool progressive)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(7));
        using var fish = new FishVulkanSession();
        const string shortText = "[happy] Olá, aqui é o Panda.";
        const string paragraph = "O Panda chegou cedo ao estúdio e abriu a janela para ouvir a chuva. Depois, preparou um café e voltou a gravar.";
        if (progressive)
        {
            using var warmup = await fish.SynthesizeAsync(shortText, voice, timeout.Token, profile);
            foreach (var (label, text, buffer) in new[] { ("curto", shortText, 250), ("parágrafo", paragraph, 250), ("parágrafo", paragraph, 1500) })
            {
                var start = Stopwatch.GetTimestamp();
                await fish.ProbeProgressiveAsync(text, voice, profile,
                    (body, rate, token) => PlayStreamAsync(body, rate, start, label, buffer, token), timeout.Token);
            }
            return;
        }
        var cases = new List<(string Label, string Text)> { ("frio", shortText), ("residente", shortText) };
        if (profile == FishVulkanProfile.MaximumVulkan) cases.Add(("parágrafo", paragraph));
        foreach (var (label, text) in cases)
        {
            var start = Stopwatch.GetTimestamp();
            var stream = await fish.SynthesizeAsync(text, voice, timeout.Token, profile);
            var received = Stopwatch.GetElapsedTime(start);
            var player = PiperPlaybackSession.Start(new WaveOutEvent(), PiperPlaybackAudio.Prepare(stream, timeout.Token));
            var first = await player.FirstAudioAsync(start).WaitAsync(timeout.Token);
            if (await player.Completion.WaitAsync(timeout.Token) is { } error) throw error;
            if (first is null) throw new InvalidOperationException("O dispositivo não informou avanço.");
            Console.WriteLine($"{profile} WAV {label}: PCM completo={received.TotalSeconds:F2}s, início={first.Value.TotalSeconds:F2}s, fim={Stopwatch.GetElapsedTime(start).TotalSeconds:F2}s");
        }
    }

    private static async Task PlayStreamAsync(Stream stream, int rate, long start, string label, int bufferMs, CancellationToken token)
    {
        using var output = new WaveOutEvent { DesiredLatency = 100, NumberOfBuffers = 2 };
        var source = new MeasuredBuffer(rate);
        var completed = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped += (_, e) => completed.TrySetResult(e.Exception);
        var buffer = new byte[8192];
        var firstPcm = TimeSpan.Zero;
        long total = 0;
        var playing = false;
        var extra = 0;
        Task<TimeSpan?>? firstPlay = null;
        output.Init(source);
        while (true)
        {
            var count = await stream.ReadAsync(buffer.AsMemory(extra), token);
            if (count == 0) break;
            if (firstPcm == TimeSpan.Zero) firstPcm = Stopwatch.GetElapsedTime(start);
            total += count;
            if (total > PetSpeechArtifact.MaximumWaveBytes) throw new InvalidDataException("PCM de teste acima do limite.");
            var aligned = (count + extra) & ~1;
            while (source.Buffer.BufferLength - source.Buffer.BufferedBytes < aligned)
                await Task.Delay(10, token);
            source.Buffer.AddSamples(buffer, 0, aligned);
            extra = (count + extra) - aligned;
            if (extra != 0) buffer[0] = buffer[aligned];
            if (!playing && source.Buffer.BufferedDuration.TotalMilliseconds >= bufferMs)
                Start();
        }

        if (total == 0 || extra != 0) throw new InvalidDataException("O Vulkan retornou PCM incompleto.");
        source.Complete();
        if (!playing) Start();
        var first = await firstPlay!.WaitAsync(token);
        if (await completed.Task.WaitAsync(token) is { } error) throw error;
        Console.WriteLine($"Progressivo {label}/{bufferMs}ms: primeiro PCM={firstPcm.TotalSeconds:F2}s, início={first?.TotalSeconds:F2}s, fim={Stopwatch.GetElapsedTime(start).TotalSeconds:F2}s, faltas={source.Underruns}, silêncio={source.MissingSeconds:F2}s");

        void Start()
        {
            playing = true;
            output.Play();
            firstPlay = WaitForFirstPositionAsync(output, completed.Task, start, token);
        }
    }

    private static async Task<TimeSpan?> WaitForFirstPositionAsync(WaveOutEvent output, Task completed, long start, CancellationToken token)
    {
        while (!completed.IsCompleted)
        {
            if (output.GetPosition() > 0) return Stopwatch.GetElapsedTime(start);
            await Task.Delay(10, token);
        }
        return null;
    }

    private sealed class MeasuredBuffer(int rate) : IWaveProvider
    {
        internal BufferedWaveProvider Buffer { get; } = new(new WaveFormat(rate, 16, 1)) { ReadFully = false };
        private volatile bool _complete;
        private long _missing;
        private bool _underflow;
        internal int Underruns { get; private set; }
        internal double MissingSeconds => _missing / (double)WaveFormat.AverageBytesPerSecond;
        public WaveFormat WaveFormat => Buffer.WaveFormat;
        internal void Complete() => _complete = true;
        public int Read(byte[] buffer, int offset, int count)
        {
            var available = Buffer.Read(buffer, offset, count);
            if (_complete) return available;
            if (available < count)
            {
                if (!_underflow) Underruns++;
                _missing += count - available;
                Array.Clear(buffer, offset + available, count - available);
            }
            _underflow = available < count;
            return count;
        }
    }
}
