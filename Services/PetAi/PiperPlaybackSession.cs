using NAudio.Wave;

namespace MaestriniDev.Services.PetAi;

internal sealed class PiperPlaybackSession
{
    private readonly IWavePlayer _output;
    private readonly IDisposable _audio;
    private readonly PiperPlaybackAudio? _meter;
    private readonly TaskCompletionSource<Exception?> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _finishing;

    private PiperPlaybackSession(IWavePlayer output, IDisposable audio, PiperPlaybackAudio? meter)
    {
        _output = output;
        _audio = audio;
        _meter = meter;
    }

    public bool StopRequested { get; private set; }
    public Task<Exception?> Completion => _completion.Task;
    internal bool HasLevelMeter => _meter is not null;

    public static PiperPlaybackSession Start(IWavePlayer output, PiperPlaybackAudio audio)
        => Start(output, audio, audio);

    internal static PiperPlaybackSession Start(IWavePlayer output, WaveStream audio)
        => Start(output, audio, audio);

    private static PiperPlaybackSession Start(IWavePlayer output, IWaveProvider source, IDisposable audio)
    {
        var session = new PiperPlaybackSession(output, audio, source as PiperPlaybackAudio);
        output.PlaybackStopped += session.OnPlaybackStopped;
        try
        {
            output.Init(source);
            output.Play();
            return session;
        }
        catch (Exception error)
        {
            session.Finish(error);
            throw;
        }
    }

    public void RequestStop()
    {
        if (StopRequested || Completion.IsCompleted || Volatile.Read(ref _finishing) != 0)
            return;

        StopRequested = true;
        try { _output.Stop(); }
        catch (Exception error) when (error is InvalidOperationException or NAudio.MmException) { }
    }

    public double GetLevel()
    {
        if (_output is not IWavePosition position || Completion.IsCompleted || Volatile.Read(ref _finishing) != 0)
            return 0;
        try { return _meter?.GetLevel(position.GetPosition()) ?? 0; }
        catch (Exception error) when (error is InvalidOperationException or NAudio.MmException) { return 0; }
    }

    internal async Task<TimeSpan?> FirstAudioAsync(long requestedAt)
    {
        if (_output is not IWavePosition position) return null;
        while (!Completion.IsCompleted)
        {
            try { if (position.GetPosition() > 0) return System.Diagnostics.Stopwatch.GetElapsedTime(requestedAt); }
            catch (Exception error) when (error is InvalidOperationException or NAudio.MmException) { return null; }
            await Task.WhenAny(Completion, Task.Delay(15)).ConfigureAwait(false);
        }
        return null;
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs args) => Finish(args.Exception);

    private void Finish(Exception? error)
    {
        if (Interlocked.Exchange(ref _finishing, 1) != 0)
            return;

        _output.PlaybackStopped -= OnPlaybackStopped;
        try { _output.Dispose(); }
        catch (Exception disposeError) { error ??= disposeError; }
        try { _audio.Dispose(); }
        catch (Exception disposeError) { error ??= disposeError; }
        _completion.TrySetResult(error);
    }
}
