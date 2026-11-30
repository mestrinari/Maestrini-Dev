using System.Text.Json;
using MaestriniDev.Services.MusicTutor.Rhythm;
using NAudio.Wave;

internal static class MusicStudySmokeChecks
{
    internal static async Task RunWorkersAsync(string root, string audio, string checkpoint, Action<bool, string> check)
    {
        audio = Path.GetFullPath(audio);
        checkpoint = Path.GetFullPath(checkpoint);
        if (!File.Exists(audio)) throw new FileNotFoundException("WAV de teste não encontrado.", audio);
        if (!File.Exists(checkpoint)) throw new FileNotFoundException("Checkpoint Beat This! não encontrado.", checkpoint);

        var store = new StageArtifactStore(Path.Combine(root, "worker-cache"));
        var (rhythm, _, warning) = await new RhythmPipeline(store)
            .AnalyzeAsync(audio, checkpoint, BeatSource.Direct, CancellationToken.None);
        if (warning is not null) Console.WriteLine($"AVISO: {warning}");

        var canonical = await new CanonicalAudioNormalizer(store).NormalizeAsync(audio, CancellationToken.None);
        var (structure, _) = await new StructureService(store).AnalyzeAsync(canonical, CancellationToken.None);
        var (loudness, _) = await new LoudnessService(store).MeasureAsync(canonical, CancellationToken.None);
        await VerifyAsync(root, audio, rhythm, structure, loudness, check);
    }

    internal static Task RunFixtureAsync(string root, Action<bool, string> check)
    {
        var workspace = Directory.CreateDirectory(Path.Combine(root, "music-study")).FullName;
        var (rhythm, audio) = ClickReference.Create(workspace, 4, 4);
        var structure = new StructureEstimate(1, "msaf-foote", rhythm.DurationSeconds, []);
        var loudness = new AudioLoudness(1, rhythm.DurationSeconds, -18, -3);
        return VerifyAsync(workspace, audio, rhythm, structure, loudness, check);
    }

    private static async Task VerifyAsync(string root, string audio, RhythmAnalysis rhythm, StructureEstimate structure,
        AudioLoudness loudness, Action<bool, string> check)
    {
        var token = CancellationToken.None;
        var sections = structure.GetSections();
        var section = sections[0];
        var end = Math.Min(section.EndSeconds, rhythm.DurationSeconds);
        check(rhythm.Beats.Length > 0 && end - section.StartSeconds >= LoopSampleProvider.MinimumDurationSeconds,
            "Rhythm and structure provide a playable section");

        var preset = new PracticePreset(PracticePreset.CurrentVersion, section.StartSeconds, end, true, 75, 40)
        {
            CountIn = true
        };
        var store = new PracticePresetStore(Path.Combine(root, "study-presets"));
        const string name = "Seção de validação";
        await store.SaveAsync(audio, preset, token, name);
        var backup = Path.Combine(root, "study-backup.json");
        await store.ExportBackupAsync(audio, backup, token);
        var restored = new PracticePresetStore(Path.Combine(root, "study-restored"));
        var imported = await restored.ImportBackupAsync(audio, backup, token);
        check(imported.Added == 1 && await restored.LoadAsync(audio, token, name) == preset,
            "A section loop survives backup and restore with its speed and count-in");

        var report = Path.Combine(root, "study-report.json");
        await MusicAnalysisReport.ExportAsync(report, audio, BeatSource.Direct, rhythm, structure, loudness, token);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(report, token));
        var data = json.RootElement;
        check(data.GetProperty("audioFile").GetString() == Path.GetFileName(audio)
            && data.GetProperty("rhythm").GetProperty("beats").GetArrayLength() == rhythm.Beats.Length
            && data.GetProperty("structure").GetProperty("sections").GetArrayLength() == sections.Count
            && data.GetProperty("loudness").GetProperty("durationSeconds").GetDouble() == loudness.DurationSeconds,
            "The JSON report contains the rhythm, sections and loudness for the WAV");

        var labels = Path.Combine(root, "study-labels.txt");
        await AudacitySectionLabels.ExportAsync(labels, audio, sections, token);
        check((await File.ReadAllLinesAsync(labels, token)).Length == sections.Count,
            "The Audacity export contains one region per analyzed section");

        var guidePath = Path.Combine(root, "study-clicks.wav");
        BeatGuideWave.Export(guidePath, audio, rhythm, token);
        using var guide = new WaveFileReader(guidePath);
        check(guide.SampleCount > 0 && guide.WaveFormat.Channels == 1
            && Math.Abs(guide.TotalTime.TotalSeconds - rhythm.DurationSeconds) < 0.001,
            "The click guide is readable and follows the rhythm duration");
    }
}
