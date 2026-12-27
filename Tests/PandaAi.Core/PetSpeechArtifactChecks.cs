using MaestriniDev.Services.PetAi;
using NAudio.Wave;

internal static class PetSpeechArtifactChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        var identity = new PetSpeechIdentity(PetVoiceEngine.FishS2Vulkan, "fish/reference/Panda", "Olá, Panda.", Guid.NewGuid(), 3);
        using var memory = PetSpeechArtifact.CreateBuffer(1024);
        var disk = (FileStream)PetSpeechArtifact.CreateBuffer(2L * PetSpeechArtifact.MemoryThreshold);
        var backingPath = disk.Name;
        disk.Write(Enumerable.Range(0, 200).Select(i => (byte)i).ToArray());
        using (var artifact = new PetSpeechArtifact(disk, identity))
        {
            using var replay = artifact.OpenWave();
            using var export = artifact.OpenWave();
            replay.Position = 10;
            check(replay.ReadByte() == 10 && export.ReadByte() == 0 && artifact.Identity == identity,
                "replay e exportação têm posições independentes e preservam os dados da fala");
            artifact.Dispose();
            check(replay.ReadByte() == 11 && File.Exists(backingPath),
                "substituir uma fala mantém o arquivo enquanto replay ou exportação estiver lendo");
        }
        check(memory is MemoryStream && !File.Exists(backingPath),
            "WAV pequeno usa memória, WAV grande usa disco e o último leitor remove o temporário");

        var folder = Directory.CreateTempSubdirectory("panda-exports-");
        try
        {
            var wav = Path.Combine(folder.FullName, "panda.wav");
            var prompt = Path.Combine(folder.FullName, "panda.txt");
            await File.WriteAllBytesAsync(wav, [5]);
            using var stop = new CancellationTokenSource();
            using var partial = new CancelOnCopy(stop);
            try
            {
                await PetSpeechExport.WriteWaveAsync(wav, partial, stop.Token);
                check(false, "exportação cancelada deve falhar");
            }
            catch (OperationCanceledException)
            {
                check((await File.ReadAllBytesAsync(wav)).SequenceEqual(new byte[] { 5 }) &&
                      !folder.GetFiles("*.tmp").Any(), "cancelar a gravação parcial preserva o destino e remove o temporário");
            }
            await PetSpeechExport.WritePromptAsync(prompt, identity.Prompt);
            check(await File.ReadAllTextAsync(prompt) == identity.Prompt, "exportação salva o prompt efetivo em UTF-8");
        }
        finally { folder.Delete(recursive: true); }

        var turn = new PetVoiceTurn();
        using var firstSpeech = turn.BeginSpeech(default);
        var firstDevice = new Player();
        var first = await turn.SynthesizeAndPlayAsync(_ => Task.FromResult((Wave(), (PetSpeechIdentity?)identity)), firstSpeech, () => firstDevice);
        firstDevice.Finish();
        turn.EndPlayback(first, await first.Completion);
        turn.EndSpeech(firstSpeech);
        check(turn.LastFishOutput?.Identity == identity, "replay só recebe a fala depois de concluir a reprodução");
        using var secondSpeech = turn.BeginSpeech(default);
        var secondDevice = new Player();
        var second = await turn.SynthesizeAndPlayAsync(_ => Task.FromResult((Wave(), (PetSpeechIdentity?)(identity with { Prompt = "Interrompida" }))),
            secondSpeech, () => secondDevice);
        turn.StopSpeech();
        turn.StopSpeech();
        turn.EndPlayback(second, await second.Completion);
        turn.EndSpeech(secondSpeech);
        check(secondDevice.Stops == 1 && turn.LastFishOutput?.Identity == identity,
            "parar duas vezes mantém o último áudio completo e seu prompt");
        using var thirdSpeech = turn.BeginSpeech(default);
        var failedDevice = new Player();
        var third = await turn.SynthesizeAndPlayAsync(_ => Task.FromResult((Wave(), (PetSpeechIdentity?)(identity with { Prompt = "Falhou" }))),
            thirdSpeech, () => failedDevice);
        failedDevice.Finish(new IOException("dispositivo desconectado"));
        turn.EndPlayback(third, await third.Completion);
        turn.EndSpeech(thirdSpeech);
        check(turn.LastFishOutput?.Identity == identity, "perder o dispositivo preserva o replay e a exportação anteriores");
        turn.ReleaseLastWave();
    }

    private static Stream Wave()
    {
        var stream = new MemoryStream();
        using (var writer = new WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(stream), new WaveFormat(8000, 16, 1)))
            writer.Write(new byte[320], 0, 320);
        stream.Position = 0;
        return stream;
    }

    private sealed class CancelOnCopy(CancellationTokenSource cancellation) : MemoryStream
    {
        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            await destination.WriteAsync(new byte[] { 10 }, cancellationToken);
            cancellation.Cancel();
        }
    }

    private sealed class Player : IWavePlayer
    {
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;
        public float Volume { get; set; }
        public WaveFormat OutputWaveFormat { get; private set; } = null!;
        public PlaybackState PlaybackState { get; private set; }
        public int Stops { get; private set; }
        public void Init(IWaveProvider waveProvider) => OutputWaveFormat = waveProvider.WaveFormat;
        public void Pause() => PlaybackState = PlaybackState.Paused;
        public void Play() => PlaybackState = PlaybackState.Playing;
        public void Stop() { Stops++; Finish(); }
        public void Finish(Exception? error = null)
        {
            PlaybackState = PlaybackState.Stopped;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs(error));
        }
        public void Dispose() { }
    }
}
