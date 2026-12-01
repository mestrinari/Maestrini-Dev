using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using MaestriniDev.Services.MusicTutor;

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
    }
}
