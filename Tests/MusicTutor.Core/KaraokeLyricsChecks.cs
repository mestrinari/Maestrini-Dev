using System.IO;
using MaestriniDev.Services.MusicTutor;

internal static class KaraokeLyricsChecks
{
    public static async Task RunAsync(Action<bool, string> assert)
    {
        var doc = new KaraokeLyricsDocument(
            "1.0",
            "pt",
            "large-v3",
            "wav2vec2-ctc",
            12.0,
            [
                new KaraokeLine(2.0, 4.0, "Quando a noite", [
                    new KaraokeWord("Quando", 2.0, 2.6, 0.92),
                    new KaraokeWord("a", 2.6, 2.8, 0.88),
                    new KaraokeWord("noite", 2.8, 4.0, 0.95)
                ]),
                new KaraokeLine(6.0, 8.0, "chega devagar", [
                    new KaraokeWord("chega", 6.0, 6.8, 0.91),
                    new KaraokeWord("devagar", 6.8, 8.0, 0.94)
                ])
            ],
            []);

        var before = KaraokeSynchronizer.FindState(doc, 1.0);
        assert(before.LineIndex == -1 && before.WordIndex == -1, "Karaoke before first line is empty");

        var startWord = KaraokeSynchronizer.FindState(doc, 2.0);
        assert(startWord.LineIndex == 0 && startWord.WordIndex == 0 && Math.Abs(startWord.WordProgress) < 1e-6,
            "Karaoke at start of first word has progress 0");

        var midWord = KaraokeSynchronizer.FindState(doc, 2.3);
        assert(midWord.LineIndex == 0 && midWord.WordIndex == 0 && Math.Abs(midWord.WordProgress - 0.5) < 1e-6,
            "Karaoke at midpoint of first word has progress 0.5");

        var lastWord = KaraokeSynchronizer.FindState(doc, 3.4);
        assert(lastWord.LineIndex == 0 && lastWord.WordIndex == 2 && Math.Abs(lastWord.WordProgress - 0.5) < 1e-6,
            "Karaoke highlights third word at 3.4s");

        var gapShort = KaraokeSynchronizer.FindState(doc, 5.0);
        assert(gapShort.LineIndex == 0, "Karaoke keeps previous line in short inter-line gap");

        var after = KaraokeSynchronizer.FindState(doc, 10.5);
        assert(after.LineIndex == -1, "Karaoke after last line is empty");

        var lrc = KaraokeSynchronizer.ExportEnhancedLrc(doc);
        assert(lrc.Contains("[00:02.00] <00:02.00> Quando <00:02.60> a <00:02.80> noite", StringComparison.Ordinal),
            "Enhanced LRC exports line and word timestamps");

        var tempDir = Path.Combine(Path.GetTempPath(), $"panda-karaoke-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var vocalsPath = Path.Combine(tempDir, "vocals.wav");
            var sidecar = KaraokeSynchronizer.DefaultSidecarPath(vocalsPath);
            await KaraokeSynchronizer.SaveAsync(sidecar, doc);
            var loaded = await KaraokeSynchronizer.TryLoadAsync(sidecar);
            assert(loaded is not null && loaded.Lines.Count == 2 && loaded.Lines[1].Words[1].Text == "devagar",
                "Karaoke JSON round-trip preserves lines and words");

            var secondSource = Path.Combine(tempDir, "other.wav");
            var secondSidecar = KaraokeSynchronizer.DefaultSidecarPath(secondSource);
            await KaraokeSynchronizer.SaveAsync(secondSidecar, doc with { Lines = [] });
            assert(sidecar != secondSidecar && (await KaraokeSynchronizer.TryLoadAsync(sidecar))?.Lines.Count == 2 &&
                VocalPitchAnalyzer.DefaultSidecarPath(vocalsPath) != VocalPitchAnalyzer.DefaultSidecarPath(secondSource),
                "WAVs in the same folder retain independent lyrics and pitch paths");
            await File.WriteAllTextAsync(secondSidecar, """{"schema_version":"1.0","lines":[{"words":null}],"warnings":null}""");
            assert(await KaraokeSynchronizer.TryLoadAsync(secondSidecar) is null, "Malformed lyrics are rejected at the file boundary");
            var line = doc.Lines[0];
            var withSyllables = line.Words[0] with { Syllables = [new("Quando", 2, 2.6, 0, 6)] };
            var original = doc with { Lines = [line with { Words = [withSyllables, .. line.Words.Skip(1)] }, doc.Lines[1]] };
            assert(KaraokeSyllableAlignment.PrepareAugmentation(original, doc).Lines[0].Words[0].Syllables?.Count == 1,
                "A missing proposal retains existing syllables");

            var scriptPath = Path.Combine(tempDir, "transcribe_lyrics.py");
            await File.WriteAllTextAsync(scriptPath, "# dummy");
            var wslConfig = new MusicWslConfiguration(name => name switch
            {
                "MAESTRINI_LYRICS_SCRIPT_WSL" => "/tmp/transcribe_lyrics.py",
                _ => null
            });

            var health = wslConfig.BuildLyricsHealthStartInfo();
            assert(health.ArgumentList.Contains("--mode") && health.ArgumentList.Contains("health"),
                "BuildLyricsHealthStartInfo configures health mode");

            var transcribe = wslConfig.BuildLyricsTranscribeStartInfo(vocalsPath, "large-v3", "pt", useCtcAlignment: true, allowDownload: false);
            assert(transcribe.ArgumentList.Contains("transcribe") && transcribe.ArgumentList.Contains("large-v3")
                && transcribe.ArgumentList.Contains("pt") && !transcribe.ArgumentList.Contains("--no-ctc-align"),
                "BuildLyricsTranscribeStartInfo passes model, language, and CTC alignment");

            var lyricsTxt = Path.Combine(tempDir, "lyrics.txt");
            var align = wslConfig.BuildLyricsAlignStartInfo(vocalsPath, lyricsTxt, "pt", allowDownload: false);
            assert(align.ArgumentList.Contains("align") && align.ArgumentList.Contains("--lyrics-file"),
                "BuildLyricsAlignStartInfo passes align mode and lyrics file");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}

