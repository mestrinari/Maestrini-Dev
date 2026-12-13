using System.IO;
using NAudio.Wave;

namespace MaestriniDev.Services.PetAi;

// Owned by one voice window; transitions are made on its dispatcher.
internal sealed class PetVoiceTurn
{
    private Guid _id = Guid.NewGuid();
    private bool _awaitingReply;
    private PetSpeechArtifact? _pendingFishOutput;
    internal long TextRevision { get; private set; }
    internal long RequestRevision { get; private set; }
    internal CancellationTokenSource? Operation { get; private set; }
    internal CancellationTokenSource? Speech { get; private set; }
    internal PiperPlaybackSession? Playback { get; private set; }
    internal PetSpeechArtifact? LastFishOutput { get; private set; }
    internal PetSpeechIdentity Identify(VoiceSynthesisRequest request) =>
        new(request.Engine, request.VoiceId, request.Text, _id, RequestRevision);
    internal string? RawTranscript { get; set; }

    internal IDisposable EnterPipeline() => InferenceRun.BeginPipeline(_id);
    internal void SelectAudio()
    {
        _id = Guid.NewGuid();
        RawTranscript = null;
        TextChanged();
        CancelPendingReply();
    }

    internal void TextChanged() { TextRevision++; RequestRevision++; }
    internal void SelectionChanged() => RequestRevision++;

    internal CancellationTokenSource BeginOperation(bool awaitReply = false)
    {
        if (Operation is not null) throw new InvalidOperationException("Há uma operação de voz em andamento.");
        _awaitingReply = awaitReply;
        return Operation = new();
    }

    internal async Task<string?> ReadTranscriptAsync(Task<string> pending, CancellationTokenSource owner, long revision)
    {
        var text = await pending;
        owner.Token.ThrowIfCancellationRequested();
        if (Operation != owner || revision != TextRevision) return null;
        if (!string.IsNullOrWhiteSpace(text)) RawTranscript = text;
        return text;
    }

    internal async Task<T?> ReadReplyAsync<T>(Task<T> pending, CancellationTokenSource owner) where T : class
    {
        var revision = RequestRevision;
        var result = await pending;
        if (Operation != owner || owner.IsCancellationRequested || revision != RequestRevision) return null;
        _awaitingReply = false;
        return result;
    }

    internal Task SpeakReplyAsync(string text, bool enabled, CancellationTokenSource owner,
        Func<string, CancellationToken, Task> speak)
    {
        return enabled && Operation == owner && !owner.IsCancellationRequested
            ? speak(text, owner.Token) : Task.CompletedTask;
    }

    internal bool CancelPendingReply()
    {
        if (!_awaitingReply || Operation is not { } owner) return false;
        EndOperation(owner);
        owner.Cancel();
        return true;
    }

    internal void EndOperation(CancellationTokenSource owner)
    {
        if (Operation != owner) return;
        _awaitingReply = false;
        Operation = null;
    }

    internal CancellationTokenSource BeginSpeech(CancellationToken parent)
    {
        if (Speech is not null) throw new InvalidOperationException("Há uma síntese em andamento.");
        return Speech = CancellationTokenSource.CreateLinkedTokenSource(parent);
    }

    internal void EndSpeech(CancellationTokenSource owner)
    {
        if (Speech == owner) Speech = null;
    }

    internal Task<PiperPlaybackSession> SynthesizeAndPlayAsync(Func<CancellationToken, Task<Stream>> synthesize,
        CancellationTokenSource owner, Func<IWavePlayer> openDevice) =>
        SynthesizeAndPlayAsync(async token => (await synthesize(token), null), owner, openDevice);

    internal async Task<PiperPlaybackSession> SynthesizeAndPlayAsync(
        Func<CancellationToken, Task<(Stream Audio, PetSpeechIdentity? Identity)>> synthesize,
        CancellationTokenSource owner, Func<IWavePlayer> openDevice)
    {
        var token = owner.Token;
        var (prepared, artifact) = await Task.Run(async () =>
        {
            var (stream, identity) = await synthesize(token);
            if (identity is null) return (PiperPlaybackAudio.Prepare(stream, token), (PetSpeechArtifact?)null);
            var candidate = new PetSpeechArtifact(stream, identity);
            try
            {
                return (PiperPlaybackAudio.Prepare(candidate.OpenWave(), token), candidate);
            }
            catch { candidate.Dispose(); throw; }
        }, token);
        IWavePlayer device;
        try
        {
            token.ThrowIfCancellationRequested();
            if (Speech != owner) throw new OperationCanceledException(token);
            device = openDevice();
        }
        catch { prepared.Dispose(); artifact?.Dispose(); throw; }
        try { Playback = PiperPlaybackSession.Start(device, prepared); }
        catch { artifact?.Dispose(); throw; }
        _pendingFishOutput = artifact;
        return Playback;
    }

    internal PiperPlaybackSession PlaySavedFile(CancellationTokenSource owner, string path, Func<IWavePlayer> openDevice)
    {
        owner.Token.ThrowIfCancellationRequested();
        var reader = new MediaFoundationReader(path);
        IWavePlayer device;
        try { device = openDevice(); }
        catch { reader.Dispose(); throw; }
        return Playback = PiperPlaybackSession.Start(device, reader);
    }

    internal void ReleaseLastWave()
    {
        LastFishOutput?.Dispose();
        LastFishOutput = null;
    }

    internal bool EndPlayback(PiperPlaybackSession owner, Exception? error)
    {
        if (Playback != owner) return false;
        Playback = null;
        if (_pendingFishOutput is { } artifact)
        {
            _pendingFishOutput = null;
            if (error is null && !owner.StopRequested)
            {
                LastFishOutput?.Dispose();
                LastFishOutput = artifact;
            }
            else artifact.Dispose();
        }
        return true;
    }

    internal void StopSpeech()
    {
        Speech?.Cancel();
        Playback?.RequestStop();
    }
}
