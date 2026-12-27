using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MaestriniDev.Services.MusicTutor;

internal sealed class StemMixTrack(string name, string path, bool enabled) : INotifyPropertyChanged
{
    private volatile bool _enabled = enabled;
    private volatile bool _muted;
    private volatile bool _solo;
    private volatile float _volumeDb;
    private volatile float _pan;
    private float _peak;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; } = name;
    public string Path { get; } = path;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled)));
        }
    }

    public bool Muted
    {
        get => _muted;
        set
        {
            if (_muted == value) return;
            _muted = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Muted)));
        }
    }

    public bool Solo
    {
        get => _solo;
        set
        {
            if (_solo == value) return;
            _solo = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Solo)));
        }
    }

    public float VolumeDb
    {
        get => _volumeDb;
        set
        {
            if (Math.Abs(_volumeDb - value) < 1e-4f) return;
            _volumeDb = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VolumeDb)));
        }
    }

    public float Pan
    {
        get => _pan;
        set
        {
            if (Math.Abs(_pan - value) < 1e-4f) return;
            _pan = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Pan)));
        }
    }

    public float TakePeak() => Interlocked.Exchange(ref _peak, 0);
    internal void ReportPeak(float peak) => StemMixer.ReportPeak(ref _peak, peak);
}

internal sealed class StemMixer : ISampleProvider, IDisposable
{
    private readonly List<Input> _inputs = [];
    private readonly float[] _scratch = new float[4096];
    private long _position;
    private float _peak;
    private long _maxReadTicks;
    private volatile float _masterDb = -6;

    internal StemMixer(IEnumerable<StemMixTrack> tracks)
    {
        try
        {
            foreach (var track in tracks)
                _inputs.Add(new Input(track));

            // Demucs typically emits all its stems at the same rate. Mix at that rate directly.
            var sampleRate = _inputs.GroupBy(input => input.SampleRate)
                .OrderByDescending(group => group.Count())
                .ThenByDescending(group => group.Key)
                .Select(group => group.Key)
                .FirstOrDefault(48000);
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
            foreach (var input in _inputs)
                input.SetMixRate(sampleRate);

            TotalFrames = _inputs.Count == 0 ? 0 : _inputs.Max(input => input.Frames);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal StemMixer(StemMixerSession session) : this(RestoreTracks(session))
    {
        try
        {
            MasterDb = session.MasterDb;
            for (var i = 0; i < session.Tracks.Length; i++)
            {
                var track = session.Tracks[i];
                var duration = DurationOf(i);
                if (duration <= 0) continue;
                var trimEnd = track.TrimEnd > duration && track.TrimEnd <= duration + 1.0 / _inputs[i].SampleRate
                    ? duration
                    : track.TrimEnd;
                if (track.TrimStart != 0 || trimEnd != duration || track.Offset != 0 || track.FadeIn != 0 || track.FadeOut != 0)
                    SetTiming(i, track.TrimStart, trimEnd, track.Offset, track.FadeIn, track.FadeOut);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static IEnumerable<StemMixTrack> RestoreTracks(StemMixerSession session)
    {
        session.Validate();
        return session.Tracks.Select(track => track.CreateTrack());
    }

    internal StemMixTrack TrackAt(int index) => _inputs[index].Track;

    internal StemMixerSession CaptureSession(double playhead, bool wasapi, int bufferMs, string driverLatency)
    {
        double Seconds(long frames) => (double)frames / WaveFormat.SampleRate;
        var tracks = _inputs.Select(input => new StemTrackState(input.Track.Name, input.Track.Path,
            input.Track.Enabled, input.Track.Muted, input.Track.Solo, input.Track.VolumeDb, input.Track.Pan,
            Seconds(input.TrimStart), Seconds(input.TrimEnd), Seconds(input.Offset),
            Seconds(input.FadeIn), Seconds(input.FadeOut),
            new StemWaveIdentity(input.SampleRate, input.Channels, input.SourceFrames), input.Track.Id)).ToArray();
        return new StemMixerSession(1, tracks, MasterDb, playhead, wasapi, bufferMs, driverLatency);
    }

    public WaveFormat WaveFormat { get; }
    internal long TotalFrames { get; private set; }
    internal double DurationOf(int trackIndex) => (double)_inputs[trackIndex].Frames / WaveFormat.SampleRate;

    internal StemTrackTiming GetTiming(int trackIndex)
    {
        var input = _inputs[trackIndex];
        var rate = (double)WaveFormat.SampleRate;
        return new StemTrackTiming(input.TrimStart / rate, input.TrimEnd / rate, input.Offset / rate,
            input.FadeIn / rate, input.FadeOut / rate);
    }

    // Timing edits are committed only while the producer is stopped.
    internal void SetTiming(int trackIndex, double start, double end, double offset, double fadeIn = 0, double fadeOut = 0)
    {
        var input = _inputs[trackIndex];
        var rate = WaveFormat.SampleRate;
        if (!double.IsFinite(start) || !double.IsFinite(end) || !double.IsFinite(offset)
            || start < 0 || end > DurationOf(trackIndex) || offset < 0 || offset > 86400
            || end <= start || Math.Round(end * rate) <= Math.Round(start * rate))
            throw new ArgumentOutOfRangeException(nameof(start), "Confira os cortes e a posição da faixa.");

        var first = (long)Math.Round(start * rate);
        var last = (long)Math.Round(end * rate);
        var duration = (last - first) / (double)rate;
        if (!double.IsFinite(fadeIn) || !double.IsFinite(fadeOut)
            || fadeIn < 0 || fadeOut < 0 || fadeIn > duration || fadeOut > duration)
            throw new ArgumentOutOfRangeException(nameof(fadeIn), "Informe fades dentro da duração do trecho ativo.");
        var fadeInFrames = (long)Math.Round(fadeIn * rate);
        var fadeOutFrames = (long)Math.Round(fadeOut * rate);
        if (fadeInFrames + fadeOutFrames > last - first)
            throw new ArgumentOutOfRangeException(nameof(fadeOut), "A soma dos fades deve caber no trecho ativo.");

        input.TrimStart = first;
        input.TrimEnd = last;
        input.Offset = (long)Math.Round(offset * rate);
        input.FadeIn = fadeInFrames;
        input.FadeOut = fadeOutFrames;
        TotalFrames = _inputs.Max(item => item.End);
        _position = Math.Min(_position, TotalFrames);
    }

    internal float MasterDb { get => _masterDb; set => _masterDb = value; }
    internal float TakePeak() => Interlocked.Exchange(ref _peak, 0);

    internal double PeakReadMs => Stopwatch.GetElapsedTime(0, Interlocked.Read(ref _maxReadTicks)).TotalMilliseconds;

    // The caller stops the output before repositioning all the readers.
    internal long Seek(double seconds) => SeekFrame(FrameAt(seconds));

    internal long FrameAt(double seconds) => (long)Math.Clamp(seconds * WaveFormat.SampleRate, 0, TotalFrames);

    internal void RewindTo(long frame) => _position = frame;

    internal long SeekFrame(long frame)
    {
        RewindTo(frame);
        foreach (var input in _inputs)
            input.Track.TakePeak();

        TakePeak();
        Interlocked.Exchange(ref _maxReadTicks, 0);
        return _position;
    }

    public int Read(float[] buffer, int offset, int count) => Read(buffer, offset, count, clamp: true);

    internal int ReadUnclipped(float[] buffer, int offset, int count) => Read(buffer, offset, count, clamp: false);

    private int Read(float[] buffer, int offset, int count, bool clamp)
    {
        var frames = (int)Math.Min(count / 2, TotalFrames - _position);
        for (var mixed = 0; mixed < frames;)
        {
            var block = Math.Min(frames - mixed, _scratch.Length / 2);
            MixBlock(buffer, offset + mixed * 2, block, _position + mixed, clamp);
            mixed += block;
        }

        _position += frames;
        return frames * 2;
    }

    private void MixBlock(float[] buffer, int offset, int frames, long position, bool clamp)
    {
        var samples = frames * 2;
        Array.Clear(buffer, offset, samples);
        var solo = _inputs.Any(input => input.Track.Enabled && !input.Track.Muted && input.Track.Solo);
        foreach (var input in _inputs)
        {
            var track = input.Track;
            if (!track.Enabled || track.Muted || (solo && !track.Solo) || position >= input.End || position + frames <= input.Offset)
                continue;

            var first = Math.Max(position, input.Offset);
            var startIndex = offset + (int)(first - position) * 2;
            var framesToRead = (int)(Math.Min(position + frames, input.End) - first);
            var started = Stopwatch.GetTimestamp();
            var read = input.ReadAt(_scratch, first - input.Offset + input.TrimStart, framesToRead);
            BufferedStemPlayback.RecordMaximum(ref _maxReadTicks, Stopwatch.GetTimestamp() - started);

            var gain = Gain(track.VolumeDb);
            var pan = Math.Clamp(track.Pan, -1, 1);
            var leftGain = gain * (input.Channels == 1 ? MathF.Sqrt((1 - pan) / 2) : 1 - Math.Max(0, pan));
            var rightGain = gain * (input.Channels == 1 ? MathF.Sqrt((1 + pan) / 2) : 1 + Math.Min(0, pan));
            var peak = 0f;
            var clipFrame = first - input.Offset;
            var clipLength = input.End - input.Offset;
            var applyFade = clipFrame < input.FadeIn || clipFrame + read > clipLength - input.FadeOut;
            for (var frame = 0; frame < read; frame++)
            {
                var rawLeft = _scratch[frame * input.Channels];
                var rawRight = _scratch[frame * input.Channels + input.Channels - 1];
                var left = float.IsFinite(rawLeft) ? rawLeft * leftGain : 0f;
                var right = float.IsFinite(rawRight) ? rawRight * rightGain : 0f;
                if (applyFade)
                {
                    var relative = clipFrame + frame;
                    var envelope = 1f;
                    if (relative < input.FadeIn)
                        envelope = (float)relative / input.FadeIn;
                    else if (relative >= clipLength - input.FadeOut)
                        envelope = (float)(clipLength - 1 - relative) / input.FadeOut;
                    left *= envelope;
                    right *= envelope;
                }

                buffer[startIndex + frame * 2] += left;
                buffer[startIndex + frame * 2 + 1] += right;
                peak = Math.Max(peak, Math.Max(Math.Abs(left), Math.Abs(right)));
            }
            track.ReportPeak(peak);
        }

        var masterGain = Gain(MasterDb);
        var masterPeak = 0f;
        for (var i = offset; i < offset + samples; i++)
        {
            var value = buffer[i] * masterGain;
            if (!float.IsFinite(value)) value = 0f;
            masterPeak = Math.Max(masterPeak, Math.Abs(value));
            buffer[i] = clamp ? Math.Clamp(value, -1, 1) : value;
        }
        ReportPeak(ref _peak, masterPeak);
    }

    private static float Gain(float decibels) => MathF.Pow(10, decibels / 20);

    internal static void ReportPeak(ref float target, float peak)
    {
        if (!float.IsFinite(peak)) return;
        var previous = Volatile.Read(ref target);
        while (peak > previous)
        {
            var observed = Interlocked.CompareExchange(ref target, peak, previous);
            if (observed == previous) break;
            previous = observed;
        }
    }

    public void Dispose()
    {
        foreach (var input in _inputs) input.Dispose();
        _inputs.Clear();
    }

    private sealed class Input : IDisposable
    {
        private readonly WaveFileReader _reader;
        internal StemMixTrack Track { get; }
        internal int Channels => _reader.WaveFormat.Channels;
        internal int SampleRate => _reader.WaveFormat.SampleRate;
        internal long SourceFrames => _reader.Length / _reader.BlockAlign;
        internal long Frames { get; private set; }
        internal long TrimStart { get; set; }
        internal long TrimEnd { get; set; }
        internal long Offset { get; set; }
        internal long FadeIn { get; set; }
        internal long FadeOut { get; set; }
        internal long End => Offset + TrimEnd - TrimStart;
        private int _mixRate;
        private long _nextFrame = -1;
        private ISampleProvider? _source;

        internal Input(StemMixTrack track)
        {
            Track = track;
            _reader = new WaveFileReader(track.Path);
            try
            {
                if (Channels is not (1 or 2) || _reader.WaveFormat.SampleRate <= 0 || _reader.BlockAlign <= 0)
                    throw new InvalidDataException($"A faixa '{track.Name}' possui formato WAV inválido ou não é mono/estéreo.");
            }
            catch
            {
                _reader.Dispose();
                throw;
            }
        }

        internal void SetMixRate(int mixRate)
        {
            _mixRate = mixRate;
            Frames = (long)Math.Ceiling((double)SourceFrames * mixRate / SampleRate);
            TrimEnd = Frames;
        }

        internal int ReadAt(float[] buffer, long outputFrame, int frames)
        {
            // Excluded inputs perform no reads. When activated, they join at the shared playhead.
            if (_nextFrame != outputFrame)
            {
                var sourceFrame = (long)((double)outputFrame * SampleRate / _mixRate);
                _reader.Position = sourceFrame * _reader.BlockAlign;
                if (_source is null || SampleRate != _mixRate)
                {
                    var samples = _reader.ToSampleProvider();
                    _source = SampleRate == _mixRate ? samples : new WdlResamplingSampleProvider(samples, _mixRate);
                }
            }

            var count = (int)Math.Min(frames, Frames - outputFrame) * Channels;
            var read = _source!.Read(buffer, 0, count) / Channels;
            _nextFrame = read == 0 ? outputFrame + frames : outputFrame + read;
            return read;
        }

        public void Dispose() => _reader.Dispose();
    }
}
