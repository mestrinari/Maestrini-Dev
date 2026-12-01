using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;

internal static class PianoTranscriptionChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var configuration = new MusicWslConfiguration(name => name switch
        {
            "MAESTRINI_PIANO_PYTHON" => "/home/dev/venvs/piano/bin/python",
            "MAESTRINI_AUDIO_FAST_PYTHON" => "/home/dev/venvs/audio/bin/python",
            "MAESTRINI_MUSIC_ANALYZER_SCRIPT_WSL" => "/home/dev/analyze_music.py",
            "MAESTRINI_MUSIC_ANALYZER_Piano_WSL" => "/home/dev/analyze_piano.py",
            "MAESTRINI_PIANO_CHECKPOINT_WSL" => "/mnt/d/Modelos locais/piano.pth",
            _ => null
        });
        var pianoStart = configuration.BuildAnalysisStartInfo(new(Mode: MusicAnalysisMode.PianoTranscribe));
        var args = pianoStart.ArgumentList;
        check(pianoStart.FileName == "wsl.exe" && args[5] == "/home/dev/venvs/piano/bin/python"
            && args.Skip(8).SequenceEqual(["/home/dev/analyze_piano.py", "--mode", "transcribe", "--device", "cpu",
                "--checkpoint", "/mnt/d/Modelos locais/piano.pth"])
            && pianoStart.RedirectStandardInput, "Piano uses its own local CPU worker and passes checkpoint paths as single arguments");

        var pianoHealth = configuration.BuildPianoHealthStartInfo();
        check(pianoHealth.ArgumentList[5] == "/home/dev/venvs/piano/bin/python"
            && pianoHealth.ArgumentList.Skip(8).SequenceEqual(["/home/dev/analyze_piano.py", "--mode", "health", "--device", "cpu",
                "--checkpoint", "/mnt/d/Modelos locais/piano.pth"]),
            "Piano health check reuses the piano worker configuration");

        var combinedHealth = WslMusicAnalysisService.RunHealthCheckAsync(configuration, (start, _, _) =>
        {
            var isPiano = start.ArgumentList.Any(arg => arg.Contains("analyze_piano.py"));
            return Task.FromResult(isPiano
                ? new MusicHealthReport("1.0", true, new Dictionary<string, bool> { ["piano_transcription"] = true },
                    new Dictionary<string, string> { ["piano_transcription_inference"] = "0.0.5" }, [])
                : new MusicHealthReport("1.0", true, new Dictionary<string, bool> { ["swiftf0"] = true },
                    new Dictionary<string, string> { ["python"] = "3.14" }, []));
        }).GetAwaiter().GetResult();
        check(combinedHealth.Engines["swiftf0"] && combinedHealth.Engines["piano_transcription"]
            && combinedHealth.Versions["piano.piano_transcription_inference"] == "0.0.5",
            "Combined health check merges main audio engines with piano diagnostics");

        var degradedHealth = WslMusicAnalysisService.RunHealthCheckAsync(configuration, (start, _, _) =>
        {
            if (start.ArgumentList.Any(arg => arg.Contains("analyze_piano.py")))
                throw new InvalidOperationException("checkpoint ausente");
            return Task.FromResult(new MusicHealthReport("1.0", true,
                new Dictionary<string, bool> { ["swiftf0"] = true },
                new Dictionary<string, string>(), []));
        }).GetAwaiter().GetResult();
        check(degradedHealth.Ok && !degradedHealth.Engines["piano_transcription"]
            && degradedHealth.Warnings.Any(warning => warning.Contains("piano: checkpoint ausente")),
            "Combined health check degrades gracefully when piano worker fails");

        var original = configuration.BuildAnalysisStartInfo(new(Mode: MusicAnalysisMode.Transcribe));
        check(original.ArgumentList[5] == "/home/dev/venvs/audio/bin/python"
            && original.ArgumentList[8] == "/home/dev/analyze_music.py" && !original.ArgumentList.Contains("--checkpoint"),
            "Basic Pitch still uses the original worker with its own Python");

        var piano = JsonSerializer.Deserialize<MusicAnalysisResult>("""
            {"schema_version":"1.0","sample_rate":44100,"duration_s":2,"warnings":[],
             "transcription":{"engine":"piano_transcription","latency_ms":120,"notes":[
             {"start":0.1,"end":0.5,"midi":60,"note":"C4","velocity":90,"amplitude":0.7087},
             {"start":0.1,"end":0.5,"midi":64,"note":"E4","velocity":73,"amplitude":0.5748}],
             "pedals":[{"start":0.05,"end":0.8,"control":64}],"total_notes":2,"total_pedals":1,
             "amplitude_source":"midi_velocity_normalized","timing_semantics":"model_estimated_note_onsets_offsets"}}
            """)!;
        var transcription = piano.Transcription!;
        check(transcription.Engine == TranscriptionResult.PianoEngine && transcription.Notes[0].Velocity == 90
            && transcription.Pedals is [{ Control: 64 }], "Piano payload preserves MIDI velocity and sustain pedal data");

        var directory = Directory.CreateTempSubdirectory("panda-piano-export-");
        try
        {
            var path = Path.Combine(directory.FullName, "transcricao.json");
            MusicTranscriptionJsonExporter.Export(path, piano);
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            var exported = json.RootElement.GetProperty("transcription");
            check(exported.GetProperty("notes")[0].GetProperty("velocity").GetInt32() == 90
                && exported.GetProperty("pedals")[0].GetProperty("end").GetDouble() == 0.8
                && exported.GetProperty("total_notes").GetInt32() == 2,
                "Transcription JSON exports notes, velocity and pedal events");
        }
        finally
        {
            directory.Delete(recursive: true);
        }

        var xml = XDocument.Parse(MusicXmlExporter.ExportWithRhythm(transcription, "Piano", null, null));
        check(xml.Descendants("part-name").Single().Value == "Piano"
            && xml.Descendants("pitch").Count() == 2 && xml.Descendants("chord").Any()
            && xml.Descendants("pedal").Any(p => (string?)p.Attribute("type") == "start")
            && xml.Descendants("pedal").Any(p => (string?)p.Attribute("type") == "stop"),
            "MusicXML identifies piano and retains simultaneous notes and sustain pedals");
        var pdf = Encoding.Latin1.GetString(SheetMusicPdfExporter.ExportWithRhythm(transcription, "Piano", null, null));
        check(pdf.StartsWith("%PDF-", StringComparison.Ordinal) && pdf.Contains("Partitura") && pdf.Contains("Piano")
            && pdf.Contains("(Ped.)") && pdf.Contains("(*)"),
            "PDF score renders the piano transcription with the Piano title and sustain pedals");

        var harmonyF = new HarmonicSummary("F major", 0.9, "chordino", [
            new("G7", null, 0.0, 0.5),
            new("Dm7/F", null, 0.5, 1.0),
            new("F#m7b5", null, 1.0, 1.5)
        ]);
        var flatNotes = new TranscriptionResult("piano_transcription", 10, [
            new(0.0, 0.4, 70, "A#4", 0.8),
            new(0.5, 0.9, 65, "F4", 0.8),
            new(1.0, 1.4, 66, "F#4", 0.8)
        ], Quantization: 16);
        var harmonyXml = XDocument.Parse(MusicXmlExporter.ExportWithRhythm(flatNotes, "Piano", harmonyF, null));
        check((int?)harmonyXml.Descendants("fifths").Single() == -1
            && harmonyXml.Descendants("pitch").Any(p => (string?)p.Element("step") == "B" && (int?)p.Element("alter") == -1)
            && harmonyXml.Descendants("kind").Any(k => k.Value == "dominant")
            && harmonyXml.Descendants("bass").Any(b => (string?)b.Element("bass-step") == "F")
            && harmonyXml.Descendants("kind").Any(k => k.Value == "half-diminished"),
            "MusicXML emits key signature, flat spelling, extended chord kinds and slash bass");

        var harmonyPdf = Encoding.Latin1.GetString(SheetMusicPdfExporter.ExportWithRhythm(flatNotes, "Piano", harmonyF, null));
        check(harmonyPdf.Contains("(G7)") && harmonyPdf.Contains("(Dm7/F)") && harmonyPdf.Contains("(F#m7b5)")
            && harmonyPdf.Contains("(b) Tj"),
            "PDF preserves extended chord symbols, slash bass and flat key signature");

        var cacheDir = Directory.CreateTempSubdirectory("panda-cache-checks-");
        try
        {
            var store = new StageArtifactStore(Path.Combine(cacheDir.FullName, "artifacts"));
            var wav = Path.Combine(cacheDir.FullName, "sample.wav");
            File.WriteAllBytes(wav, [1, 2, 3, 4]);
            var analysisRuns = 0;
            Task<MusicAnalysisResult> FakeAnalyze(string _, MusicWslConfiguration __, MusicAnalysisOptions ___, CancellationToken ____)
            {
                analysisRuns++;
                return Task.FromResult(piano);
            }
            var opts = new MusicAnalysisOptions(Mode: MusicAnalysisMode.PianoTranscribe);
            var first = WslMusicAnalysisService.AnalyzeWavCachedAsync(wav, store, configuration, opts, FakeAnalyze).GetAwaiter().GetResult();
            var second = WslMusicAnalysisService.AnalyzeWavCachedAsync(wav, store, configuration, opts, FakeAnalyze).GetAwaiter().GetResult();
            check(analysisRuns == 1 && first.Transcription?.TotalNotes == second.Transcription?.TotalNotes,
                "Analysis cache reuses stored MusicAnalysisResult on matching WAV and configuration");

            var stemOut = Path.Combine(cacheDir.FullName, "stems");
            Directory.CreateDirectory(stemOut);
            var stemWav = Path.Combine(stemOut, "guitar.wav");
            var stemRuns = 0;
            Task<StemSeparationResult> FakeStems(string _, string __, string ___, MusicWslConfiguration ____, CancellationToken _____)
            {
                stemRuns++;
                File.WriteAllBytes(stemWav, [5, 6, 7, 8]);
                return Task.FromResult(new StemSeparationResult("1.0", "htdemucs_6s", 10, stemOut,
                    [new StemFileInfo("guitar", "/mnt/d/guitar.wav", stemWav)], []));
            }
            _ = WslStemSeparationService.SeparateCachedAsync(wav, stemOut, store, "htdemucs_6s", configuration, FakeStems).GetAwaiter().GetResult();
            _ = WslStemSeparationService.SeparateCachedAsync(wav, stemOut, store, "htdemucs_6s", configuration, FakeStems).GetAwaiter().GetResult();
            check(stemRuns == 1, "Stem separation cache reuses generated stems while files remain intact");
            File.Delete(stemWav);
            _ = WslStemSeparationService.SeparateCachedAsync(wav, stemOut, store, "htdemucs_6s", configuration, FakeStems).GetAwaiter().GetResult();
            check(stemRuns == 2, "Stem separation cache re-runs worker when output stem file is missing");
        }
        finally
        {
            cacheDir.Delete(recursive: true);
        }
    }
}
