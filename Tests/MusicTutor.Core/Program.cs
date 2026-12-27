using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.PetAi;

static void Assert(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException($"Assertion failed: {message}");
    Console.WriteLine($"PASS: {message}");
}

static void AssertEqual<T>(T expected, T actual, string message)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"{message}. Expected '{expected}', got '{actual}'.");
    Console.WriteLine($"PASS: {message}");
}

static async Task RunTestsAsync()
{
    TestGuitarTuningCalculator();
    TestRealtimePitchDetector();
    TestMusicSessionSummarizer();
    TestMusicXmlExporter();
    TestSheetMusicPdfExporter();
    TestMusicWslConfiguration();
    PianoTranscriptionChecks.Run(Assert);
    await StemPublicationChecks.RunAsync(Assert);
    ReviewedLeadSheetChecks.Run(Assert);
    await KaraokeAudioExportChecks.RunAsync(Assert);
    await KaraokeChordChecks.RunAsync(Assert, false);
    await KaraokeLyricsChecks.RunAsync(Assert);
    await KaraokePackageChecks.RunAsync(Assert);
    await KaraokeVocalPitchChecks.RunAsync(Assert);
    AudioUrlDownloadChecks.Run(Assert);
    StereoGuitarChecks.Run(Assert);
    await GuidedGuitarChecks.RunAsync(Assert);
    StemMixerChecks.Run(Assert);
    await StemMixerSessionChecks.RunAsync(Assert);
    StemWaveformChecks.Run(Assert);
    await StemMixdownChecks.RunAsync(Assert);
    await BufferedStemPlaybackChecks.RunAsync(Assert);
    TranscriptionEditingChecks.Run(Assert);
    ScoreEditingChecks.Run(Assert);
    ScorePreparationChecks.Run(Assert);
    await MusicKnowledgeAndLabChecks.RunAsync(Assert);
    await MediaConverterChecks.RunAsync(Assert);
    await TestMusicTutorChatServiceAsync();
    Console.WriteLine("MusicTutor.Core.Tests completed.");
}

static void TestMusicXmlExporter()
{
    var transcription = new TranscriptionResult("basic_pitch", 250.0,
    [
        new(0.0, 0.5, 60, "C4", 0.8),
        new(0.0, 0.5, 64, "E4", 0.75),
        new(0.5, 1.0, 67, "G4", 0.7)
    ]);
    var harmony = new HarmonicSummary("C major", 1.0, "chordino", [new SummarizedChordSegment("C", "I", 0.0, 1.0)]);

    var xml = MusicXmlExporter.ExportToString(transcription, "guitar", harmony);
    var doc = XDocument.Parse(xml);
    AssertEqual("score-partwise", doc.Root?.Name.LocalName, "Root must be score-partwise");
    AssertEqual("guitar", doc.Descendants("part-name").FirstOrDefault()?.Value, "Part name must match instrument");
    Assert(doc.Descendants("note").Count() >= 3, "At least 3 notes expected");
    Assert(doc.Descendants("chord").Any(), "Simultaneous notes must emit <chord/>");
    Assert(doc.Descendants("harmony").Any(), "Harmonic chord symbols should be exported");
}

static void TestSheetMusicPdfExporter()
{
    var transcription = new TranscriptionResult("basic_pitch", 250.0,
    [
        new(0.0, 0.5, 60, "C4", 0.8),
        new(0.0, 0.5, 64, "E4", 0.75),
        new(0.5, 1.0, 67, "G4", 0.7),
        new(1.0, 1.5, 61, "C#4", 0.65)
    ]);
    var harmony = new HarmonicSummary("C major", 1.0, "chordino", [new SummarizedChordSegment("C", "I", 0.0, 1.0)]);

    var pdfBytes = SheetMusicPdfExporter.ExportToBytes(transcription, "guitar", harmony);
    Assert(pdfBytes.Length > 400, "PDF output should not be empty");
    var ascii = Encoding.ASCII.GetString(pdfBytes);
    Assert(ascii.StartsWith("%PDF-1.4", StringComparison.Ordinal), "PDF header must start with %PDF-1.4");
    Assert(ascii.Contains("/Type /Page", StringComparison.Ordinal), "PDF must contain at least one page");
    Assert(ascii.TrimEnd().EndsWith("%%EOF", StringComparison.Ordinal), "PDF must terminate with %%EOF");
}

static void TestRealtimePitchDetector()
{
    static float[] MakeGuitarWave(double hz, int count = 4096, int sr = 44100)
    {
        var buf = new float[count];
        for (var i = 0; i < count; i++)
        {
            var t = i / (double)sr;
            buf[i] = (float)(0.5 * Math.Sin(2 * Math.PI * hz * t)
                             + 0.25 * Math.Sin(2 * Math.PI * hz * 2 * t)
                             + 0.12 * Math.Sin(2 * Math.PI * hz * 3 * t));
        }
        return buf;
    }

    Assert(RealtimePitchDetector.Detect(new float[4096]) is null, "Silence must return null");

    foreach (var (name, hz) in new[] { ("E2", 82.41), ("A2", 110.00), ("D3", 146.83) })
    {
        var reading = RealtimePitchDetector.Detect(MakeGuitarWave(hz));
        Assert(reading is not null, $"{name} pitch should be detected");
        var centsErr = Math.Abs(GuitarTuningCalculator.ComputeCents(reading!.Hz, hz));
        Assert(centsErr < 2.0, $"{name} YIN error should be < 2 cents, got {centsErr:F2}");
    }

    var e2FlatHz = 82.41 * Math.Pow(2.0, -15.0 / 1200.0);
    var flatReading = RealtimePitchDetector.Detect(MakeGuitarWave(e2FlatHz));
    Assert(flatReading is not null, "Detuned E2 should be detected");
    var eval = GuitarTuningCalculator.Evaluate(flatReading!.Hz, flatReading.Confidence, "E2");
    Assert(Math.Abs(eval.Cents - (-15.0)) < 2.0, $"Detuned E2 expected ~ -15 cents, got {eval.Cents}");
}

static void TestGuitarTuningCalculator()
{
    var exact = GuitarTuningCalculator.Evaluate(82.41, 0.95, "E2");
    AssertEqual("E2", exact.StringName, "Exact E2 string");
    AssertEqual(0.0, exact.Cents, "Exact E2 cents");
    AssertEqual("ok", exact.Status, "Exact E2 status");
    AssertEqual("manter", exact.MechanicalAction, "Exact E2 action");
    Assert(!exact.PossibleOctaveError, "Exact E2 octave error");

    var flat = GuitarTuningCalculator.Evaluate(81.90, 0.92, "E2");
    Assert(Math.Abs(flat.Cents - (-10.7)) < 0.2, $"Expected ~ -10.7 cents, got {flat.Cents}");
    AssertEqual("ligeiramente_baixo", flat.Status, "Slightly flat E2 status");
    AssertEqual("apertar_tarraxa", flat.MechanicalAction, "Slightly flat E2 action");

    var sharp = GuitarTuningCalculator.Evaluate(112.0, 0.91, "A2");
    Assert(sharp.Cents > 15.0, $"Expected > 15 cents, got {sharp.Cents}");
    AssertEqual("alto", sharp.Status, "Sharp A2 status");
    AssertEqual("afrouxar_tarraxa", sharp.MechanicalAction, "Sharp A2 action");

    var octave = GuitarTuningCalculator.Evaluate(164.82, 0.90, "E2");
    Assert(octave.PossibleOctaveError, "2nd harmonic of E2 must flag PossibleOctaveError");

    var closest = GuitarTuningCalculator.Evaluate(247.0, 0.96);
    AssertEqual("B3", closest.StringName, "Closest string for ~247 Hz");
}

static void TestMusicSessionSummarizer()
{
    AssertEqual("Am", MusicSessionSummarizer.NormalizeChordLabel("A:min"), "Normalize A:min");
    AssertEqual("C", MusicSessionSummarizer.NormalizeChordLabel("C:maj"), "Normalize C:maj");
    AssertEqual("G7", MusicSessionSummarizer.NormalizeChordLabel("G:7"), "Normalize G:7");
    AssertEqual("Dsus4", MusicSessionSummarizer.NormalizeChordLabel("D:sus4"), "Normalize D:sus4");
    AssertEqual("N", MusicSessionSummarizer.NormalizeChordLabel("  "), "Normalize whitespace to N");

    var rawAnalysis = new MusicAnalysisResult(
        "1.0",
        44100,
        7.5,
        new TunerComparisonResult(new Dictionary<string, PitchEngineResult>
        {
            ["swiftf0"] = new("swiftf0", 81.90, 0.93, 120.0, [])
        }),
        new ChordsComparisonResult(new Dictionary<string, ChordEngineResult>
        {
            ["chordino"] = new("chordino", 92.0,
            [
                new("N", 0.0, 0.04),
                new("C", 0.04, 1.80),
                new("G", 1.80, 1.90), // flicker < 0.25s
                new("A:min", 1.90, 3.60),
                new("F", 3.60, 5.40),
                new("G", 5.40, 7.20),
                new("N", 7.20, 7.50)
            ])
        }),
        [],
        new TranscriptionResult("basic_pitch", 410.0,
        [
            new(0.05, 0.80, 60, "C4", 0.78),
            new(0.06, 0.80, 64, "E4", 0.74),
            new(0.40, 1.10, 67, "G4", 0.72),
            new(0.42, 1.10, 60, "C4", 0.70)
        ]));

    var payload = MusicSessionSummarizer.BuildPayload(rawAnalysis, expectedString: "E2");
    AssertEqual(1, payload.Tuning.Count, "Tuning entry count");
    AssertEqual("apertar_tarraxa", payload.Tuning[0].MechanicalAction, "Tuning mechanical action");
    Assert(payload.Harmony is not null, "Harmony present");
    AssertEqual("C major", payload.Harmony!.EstimatedKey, "Estimated key C major");
    AssertEqual(4, payload.Harmony.Chords.Count, "Flicker & N removed leaving C Am F G");
    AssertEqual("I", payload.Harmony.Chords[0].RomanNumeral, "C in C major is I");
    AssertEqual("vi", payload.Harmony.Chords[1].RomanNumeral, "Am in C major is vi");
    AssertEqual("IV", payload.Harmony.Chords[2].RomanNumeral, "F in C major is IV");
    AssertEqual("V", payload.Harmony.Chords[3].RomanNumeral, "G in C major is V");
    Assert(payload.Transcription is not null, "Transcription summary present");
    AssertEqual(4, payload.Transcription!.TotalNotes, "Transcription total notes");
    AssertEqual("C4", payload.Transcription.PredominantNotes[0], "Top predominant note is C4");
    Assert(payload.Transcription.AveragePolyphony > 1.5, "Average polyphony > 1.5 for overlapping notes");

    var jsonBytes = Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(payload));
    Assert(jsonBytes < 8 * 1024, $"Session JSON must stay compact (< 8 KiB), got {jsonBytes} bytes");
}

static void TestMusicWslConfiguration()
{
    var wsl = MusicWslConfiguration.ConvertWindowsPathToWsl(@"D:\Laboratorio\02-Desenvolvimento\Test\analyze_music.py");
    AssertEqual("/mnt/d/Laboratorio/02-Desenvolvimento/Test/analyze_music.py", wsl, "Windows-to-WSL path");

    var mixed = MusicWslConfiguration.ConvertWindowsPathToWsl(@"d:/Laboratorio/Meu Áudio.wav");
    AssertEqual("/mnt/d/Laboratorio/Meu Áudio.wav", mixed, "Windows drive paths preserve spaces and Unicode");

    var win = MusicWslConfiguration.ConvertWslPathToWindows("/mnt/d/Laboratorio/Audio/guitar.wav");
    AssertEqual(@"D:\Laboratorio\Audio\guitar.wav", win, "WSL-to-Windows path");

    var thrown = false;
    try
    {
        var cfg = new MusicWslConfiguration(name => name == "MAESTRINI_AUDIO_FAST_PYTHON" ? "relative/python" : null);
        _ = cfg.BuildHealthStartInfo();
    }
    catch (InvalidOperationException)
    {
        thrown = true;
    }
    Assert(thrown, "Relative WSL python path must throw InvalidOperationException");
}

static async Task TestMusicTutorChatServiceAsync()
{
    var session = new MusicTutorSessionPayload(
        "1.0",
        "violao",
        7.2,
        [new TuningSummaryEntry("swiftf0", "E2", 82.41, 81.9, -10.7, 0.93, "ligeiramente_baixo", "apertar_tarraxa", false)],
        new HarmonicSummary("C major", 1.0, "chordino", [new SummarizedChordSegment("C", "I", 0.0, 1.8)]),
        []);

    var cfg = new PetChatConfiguration("qwen3:4b", 11434, TimeSpan.FromSeconds(10));

    // 1. Resposta válida
    var okJson = JsonSerializer.Serialize(new
    {
        done = true,
        done_reason = "stop",
        message = new
        {
            role = "assistant",
            content = JsonSerializer.Serialize(new
            {
                resumo = "Corda E2 ligeiramente baixa e progressão em Dó maior.",
                dicas_afinacao = new[] { "Aperte levemente a tarraxa da corda E2 (~11 cents)." },
                analise_harmonica = "Acorde C com função de tônica (I).",
                exercicio_sugerido = "Pratique a troca C -> Am em 60 bpm.",
                fala_curta_panda = "Dê uma apertadinha na sexta corda e mande ver no Dó maior!"
            })
        }
    });

    using (var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(okJson, Encoding.UTF8, "application/json")
    })))
    {
        var feedback = await MusicTutorChatService.AskAsync(client, session, cfg, CancellationToken.None);
        AssertEqual("Acorde C com função de tônica (I).", feedback.HarmonicAnalysis, "Valid tutor harmonic analysis");
        AssertEqual(1, feedback.TuningTips.Length, "Valid tuning tips count");
    }

    // 2. Modelo ausente (404)
    using (var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
    {
        Content = new StringContent("""{"error":"model 'qwen3:4b' not found"}""", Encoding.UTF8, "application/json")
    })))
    {
        var got404 = false;
        try { await MusicTutorChatService.AskAsync(client, session, cfg, CancellationToken.None); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("qwen3:4b", StringComparison.Ordinal)) { got404 = true; }
        Assert(got404, "Missing Ollama model must throw helpful InvalidOperationException");
    }

    // 3. Rejeição de tool_calls
    var toolCallJson = """{"done":true,"message":{"role":"assistant","tool_calls":[{"function":{"name":"x"}}],"content":"{}"}}""";
    using (var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(toolCallJson, Encoding.UTF8, "application/json")
    })))
    {
        var rejected = false;
        try { await MusicTutorChatService.AskAsync(client, session, cfg, CancellationToken.None); }
        catch (InvalidOperationException) { rejected = true; }
        Assert(rejected, "Ollama tool_calls must be rejected");
    }
}

if (args.Contains("--karaoke-package-only"))
    await KaraokePackageChecks.RunAsync(Assert);
else if (args.Contains("--karaoke-audio-only"))
    await KaraokeAudioExportChecks.RunAsync(Assert);
else if (args.Contains("--karaoke-chords-only"))
    await KaraokeChordChecks.RunAsync(Assert, false);
else if (args.Contains("--karaoke-chords-live"))
    await KaraokeChordChecks.RunAsync(Assert, true);
else if (args.Contains("--maestro-only"))
    await MaestroSongSummaryChecks.RunAsync(Assert, false);
else if (args.Contains("--maestro-live"))
    await MaestroSongSummaryChecks.RunAsync(Assert, true);
else if (args.Contains("--maestro-references-only"))
    await MaestroReferenceChecks.RunAsync(Assert);
else if (args.Contains("--maestro-references-live"))
    await MaestroReferenceChecks.RunAsync(Assert, true);
else if (args.Contains("--musicbrainz-only"))
    await MusicBrainzChecks.RunAsync(Assert, false);
else if (args.Contains("--musicbrainz-live"))
    await MusicBrainzChecks.RunAsync(Assert, true);
else if (args.Length == 2 && args[0] == "--import-maestro-reference")
{
    var sheet = await new MaestroReferenceStore().ImportAsync(args[1], CancellationToken.None);
    Console.WriteLine($"Ficha importada: {sheet.Work.Title} / {sheet.Recording.Artist}; revisão {sheet.Review.Status}; {sheet.Sources.Length} fontes.");
}
else
    await RunTestsAsync();

sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(respond(request));
}

