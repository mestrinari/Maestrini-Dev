using NAudio.Wave;

namespace MaestriniDev.Services.PetAi;

internal sealed class PiperPlaybackSession
{
    private readonly IWavePlayer _output;
    private readonly PiperPlaybackAudio _audio;
    private readonly TaskCompletionSource<Exception?> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _finishing;

    private PiperPlaybackSession(IWavePlayer output, PiperPlaybackAudio audio)
    {
        _output = output;
        _audio = audio;
    }

    public bool StopRequested { get; private set; }
    public Task<Exception?> Completion => _completion.Task;

    public static PiperPlaybackSession Start(IWavePlayer output, PiperPlaybackAudio audio)
    {
        var session = new PiperPlaybackSession(output, audio);
        output.PlaybackStopped += session.OnPlaybackStopped;
        try
        {
            output.Init(audio);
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
        if (StopRequested || Completion.IsCompleted)
            return;

        StopRequested = true;
        _output.Stop();
    }

    public double GetLevel() => _output is IWavePosition position && !Completion.IsCompleted
        ? _audio.GetLevel(position.GetPosition())
        : 0;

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
