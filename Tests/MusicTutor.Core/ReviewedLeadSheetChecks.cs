using MaestriniDev.Services.MusicTutor;

internal static class ReviewedLeadSheetChecks
{
    internal static void Run(Action<bool, string> assert)
    {
        MusicReviewEvent Note(string id, string label, double start, double end, bool reviewed = true) => new() { Id = id, Kind = "note", Label = label, Start = start, End = end, Reviewed = reviewed };
        MusicReviewEvent Word(string id, string text, double start, double end, bool join = false) => new() { Id = id, Kind = "word", SourceWordId = id, Label = text, Start = start, End = end, Reviewed = true, JoinWithPrevious = join };
        var events = new List<MusicReviewEvent> { Note("n1", "C4", 0, 1), Note("n2", "E4", 1, 3), Note("n3", "G4", 3, 4.5), Note("pending", "Bb4", 4.5, 5, false),
            Word("w1", "can", 0, 0.5), Word("w2", "tar", 0.5, 1, true), Word("w3", "jun", 1, 2), Word("w4", "tos", 2, 3, true), Word("w5", "hoje", 3, 4.5),
            new() { Id = "c1", Kind = "chord", Label = "Am7", Start = 0, End = 2, Reviewed = true }, new() { Id = "c2", Kind = "chord", Label = "Dm7", Start = 2, End = 4, Reviewed = true },
            new() { Id = "c3", Kind = "chord", Label = "G7", Start = 4, End = 5, Reviewed = true } };
        var source = new ReviewedLeadSheetSource(events, []);
        var sheet = ReviewedLeadSheetBuilder.Build(source, new("Voz em estudo", "Exercício de revisão", 120));
        assert(sheet.ApprovedNotes == 3 && sheet.Bars.SelectMany(b => b.Symbols).All(n => n.SourceId != "pending"), "Lead sheet excludes unapproved notes and preserves the approved vocal pitches");
        assert(sheet.Bars.SelectMany(b => b.Symbols).Any(n => n.TieOut) && sheet.Bars.SelectMany(b => b.Symbols).Any(n => n.TieIn), "Lead-sheet durations crossing measures receive outgoing and incoming ties");
        assert(sheet.Lyrics.Count == 5 && sheet.Lyrics[1].JoinPrevious && sheet.Bars.SelectMany(b => b.Symbols).Count(n => n.SourceId == "n1") == 2,
            "Reviewed syllables split a held vocal pitch into separately articulated lyric notes");
        assert(sheet.Bars.All(b => b.Symbols.Sum(n => n.Duration) == b.Ticks), "Notes and rests fill every lead-sheet measure exactly");
        assert(sheet.Chords.Select(c => c.Tick).SequenceEqual(new[] { 0, 96, 192 }), "Reviewed chords retain independent musical positions above the melody");
        var previewPages=new List<string>(); var previewHits=new List<LeadPreviewHit>();
        var interactivePdf=SheetMusicPdfExporter.ExportReviewedLeadSheet(sheet,previewPages,previewHits);
        assert(interactivePdf.SequenceEqual(SheetMusicPdfExporter.ExportReviewedLeadSheet(sheet)), "Interactive regions do not change exported PDF bytes");
        foreach(var page in previewPages) System.Xml.Linq.XElement.Parse("<svg>"+LeadSheetInteractivePreview.Svg(page)+"</svg>");
        assert(previewHits.Count(h=>h.EventId=="n1"&&h.Kind=="note")==2 && previewHits.All(h=>h.Page<previewPages.Count&&h.End>h.Start), "Each tied/syllabic note has its own valid hit region with original event identity");
        assert(previewHits.Any(h=>h.Kind=="lyric")&&previewHits.Any(h=>h.Kind=="chord"),"Preview exposes separate syllable and chord regions");
        var layout = SheetMusicPdfExporter.LayoutTimedLabels(0, 120, new[] { (0, "a", 10), (24, "b", 10), (96, "c", 10) }, 42, 500);
        assert(layout.Positions[96] - layout.Positions[24] > layout.Positions[24] - layout.Positions[0], "Time-spaced lyrics leave larger gaps for longer elapsed intervals");
        var triplet = ReviewedLeadSheetBuilder.Build(new(new[] { Note("t1", "C4", 0, 1.0 / 6), Note("t2", "D4", 1.0 / 6, 1.0 / 3), Note("t3", "E4", 1.0 / 3, 0.5) }, []), new(Subdivision: 12));
        assert(triplet.Bars.SelectMany(b => b.Symbols).Count(n => n.Midi is not null && n.Triplet) == 3, "Triplet quantization retains three eighth-note triplets in one quarter beat");
        var beaming=ReviewedLeadSheetBuilder.Build(new(new[]{Note("beam-a","C4",0,0.25),Note("beam-b","D4",0.25,0.5),Note("beam-c","E4",0.5,0.75),Note("beam-d","F4",0.75,1)},[]),new(Subdivision:8));
        assert(SheetMusicPdfExporter.LeadBeamGroups(beaming.Bars[0],4,4).Count==2,"Consecutive eighth notes share beams within each beat without changing their events");
        var invalid = false;
        try { ReviewedLeadSheetBuilder.Build(new(new[] { Note("o1", "C4", 0, 1), Note("o2", "E4", 0.5, 2) }, []), new()); } catch (FormatException) { invalid = true; }
        assert(invalid, "Overlapping vocal events are rejected instead of silently dropping pitches");
        var sequenceOrder=new List<string>();var sequenceSteps=new MusicAnalysisStep[]
        {
            new("letra",async token=>{sequenceOrder.Add("letra-início");await Task.Delay(1,token);sequenceOrder.Add("letra-fim");return "ok";}),
            new("falha",_=>throw new InvalidOperationException("teste")),
            new("maestro",_=>{sequenceOrder.Add("maestro");return Task.FromResult("ok");})
        };
        var sequenceResults=MusicAnalysisSequence.RunAsync(sequenceSteps,null,CancellationToken.None).GetAwaiter().GetResult();
        assert(sequenceOrder.SequenceEqual(new[]{"letra-início","letra-fim","maestro"}) && sequenceResults.Count(r=>r.Completed)==2 && sequenceResults[1].Message=="teste", "Full analysis awaits each stage, records failures and continues to independent stages");
        using(var sequenceCancel=new CancellationTokenSource())
        {
            var ranAfterCancel=false;var canceled=false;
            try{MusicAnalysisSequence.RunAsync(new MusicAnalysisStep[]{new("primeira",_=>{sequenceCancel.Cancel();return Task.FromResult("ok");}),new("seguinte",_=>{ranAfterCancel=true;return Task.FromResult("ok");})},null,sequenceCancel.Token).GetAwaiter().GetResult();}catch(OperationCanceledException){canceled=true;}
            assert(canceled&&!ranAfterCancel,"Full analysis stops at cancellation without running later engines");
        }
        var lyricsDespiteOverlap=ReviewedLeadSheetBuilder.BuildLyrics(new(new[]{Note("overlap-a","C4",0,1),Note("overlap-b","E4",0.5,2),Word("word-only","Exercício",0,1)},[]),new());
        assert(lyricsDespiteOverlap.Lyrics.Count==1&&SheetMusicPdfExporter.ExportReviewedLyrics(lyricsDespiteOverlap).Length>500,"Lyric/chord PDF remains available when the vocal notation contains overlapping notes");
        var rapidLyrics=ReviewedLeadSheetBuilder.BuildLyrics(new(new[]{Word("rapid-a","la",0,0.04),Word("rapid-b","la",0.04,0.08),Word("rapid-c","la",0.08,0.12)},[]),new());
        assert(rapidLyrics.Lyrics.Count==3&&rapidLyrics.Lyrics.Select(l=>l.Tick).Distinct().Count()==3,"Rapid reviewed words remain separate in the lyric PDF independently of the notation subdivision");
        var linkedPickup = Note("linked-pickup", "C4", 0.5, 1.5);
        linkedPickup.LyricText = "la";
        linkedPickup.LyricStart = 0.75;
        linkedPickup.LyricEnd = 1.25;
        var pickupLyrics = ReviewedLeadSheetBuilder.BuildLyrics(new([linkedPickup], []), new(OriginSeconds: 1));
        assert(pickupLyrics.Lyrics.Single().Tick == 0 && linkedPickup.LyricStart == 0.75,
            "A linked syllable crossing the score origin is clipped in the lyric PDF and retains its original timing");
        var sustainedChord = new MusicReviewEvent { Id = "chord-a", Kind = "chord", Label = "C", Start = 0, End = 2, Reviewed = true };
        var chordOverlap = new ReviewedLeadSheetSource([sustainedChord,
            new() { Id = "chord-b", Kind = "chord", Label = "G", Start = 1, End = 3, Reviewed = true }], []);
        var chordOverlapSheet = ReviewedLeadSheetBuilder.BuildPreview(chordOverlap, new());
        var chordOverlapLyrics = ReviewedLeadSheetBuilder.BuildLyrics(chordOverlap, new());
        assert(chordOverlapSheet.Chords[0].EndTick == chordOverlapSheet.Chords[1].Tick &&
            chordOverlapLyrics.Chords[0].EndTick == chordOverlapLyrics.Chords[1].Tick && sustainedChord.End == 2,
            "An overlapping chord releases at the next attack in the staff and lyric previews without changing the reviewed interval");
        var overlapSource=new ReviewedLeadSheetSource(new[]{Note("simultaneous-a","C4",0,1),Note("simultaneous-b","E4",0.5,2)},[]);
        var detailed=ReviewedLeadSheetBuilder.BuildPreview(overlapSource,new(DetailedTiming:true));
        assert(detailed.Bars.SelectMany(b=>b.Symbols).Where(n=>n.Midi is not null).Select(n=>n.SourceId).Distinct().Count()==2&&overlapSource.Events[0].End==1,"Detailed preview retains overlapping source notes without rewriting the original events");
        var denseSource=new ReviewedLeadSheetSource(Enumerable.Range(0,70).Select(i=>Note("dense"+i,"C4",i*0.025,i*0.025+0.025)).ToArray(),[]);
        var denseSheet=ReviewedLeadSheetBuilder.BuildPreview(denseSource,new(DetailedTiming:true));
        var densePdf=SheetMusicPdfExporter.ExportReviewedLeadSheet(denseSheet);
        assert(denseSheet.ApprovedNotes==70&&denseSheet.Bars.SelectMany(b=>b.Symbols).Where(n=>n.Midi is not null).Select(n=>n.SourceId).Distinct().Count()==70&&!denseSheet.Bars.SelectMany(b=>b.Symbols).Any(n=>n.Triplet),"Dense reviewed bars preserve all events on a straight grid without artificial triplets");
        var simplifySource=new ReviewedLeadSheetSource(new[]{Note("repeat-a","C4",0,0.08),Note("repeat-b","C4",0.09,0.16),Note("glitch","D4",0.16,0.20),Note("repeat-c","C4",0.20,0.65),Note("anchor-note","E4",0.75,1.25),Word("syllable-a","la",0,0.65),Word("syllable-b","ma",0.75,1.25)},[]);
        var originalJson=System.Text.Json.JsonSerializer.Serialize(simplifySource.Events);
        var simplified=LeadSheetSimplifier.Simplify(simplifySource,new(),new(AnchorNoteId:"anchor-note"));
        assert(simplified.Stats.SimplifiedNotes==simplified.Stats.OriginalNotes&&simplified.Stats.IsolatedNotesRemoved==0&&simplified.SimplifiedEvents.Where(e=>e.Kind=="note").Select(e=>e.Id).Order().SequenceEqual(simplifySource.Events.Where(e=>e.Kind=="note").Select(e=>e.Id).Order()),"Notation quantization preserves every note, including repeated pitches, short transitions and grid collisions");
        assert(originalJson==System.Text.Json.JsonSerializer.Serialize(simplifySource.Events)&&originalJson==System.Text.Json.JsonSerializer.Serialize(simplified.OriginalEvents),"Simplification preserves an exact original snapshot and never mutates source events");
        assert(simplified.SimplifiedEvents.Where(e=>e.Kind=="word").Select(e=>e.Label).SequenceEqual(new[]{"la","ma"}),"Simplification retains reviewed syllables independently of merged pitch events");
        var pinned=simplified.SimplifiedEvents.Single(e=>e.Id=="anchor-note");var simplifiedSheet=ReviewedLeadSheetBuilder.BuildPreview(new(simplified.SimplifiedEvents,[]),simplified.Options);
        var anchorSymbol=simplifiedSheet.Bars.SelectMany(b=>b.Symbols).First(n=>n.SourceId=="anchor-note");
        assert(pinned.Start==0.75&&Math.Abs(simplifiedSheet.SecondsAt(anchorSymbol.Tick)-0.75)<0.000001&&anchorSymbol.Tick%96==0&&simplifiedSheet.Bars.Any(b=>b.Number<=0),"Selected note lands exactly on beat one while earlier notes remain as a pickup");
        assert(!simplifiedSheet.Bars.SelectMany(b=>b.Symbols).Any(n=>n.Triplet)&&simplifiedSheet.Lyrics.All(l=>l.Tick%12==0),"Straight quantization rounds both notes and words without introducing triplets");
        assert(SheetMusicPdfExporter.ExportReviewedLeadSheet(simplifiedSheet).Length>500,"Simplified Real Book version renders an actual staff PDF");
        var noLyrics=LeadSheetSimplifier.Simplify(new(new[]{Note("keep-short","C4",0,0.01),Note("keep-repeat","C4",0.02,0.03)},[]),new(OriginSeconds:5),new());
        var noLyricsSheet=ReviewedLeadSheetBuilder.BuildPreview(new(noLyrics.SimplifiedEvents,[]),noLyrics.Options);
        assert(noLyricsSheet.ApprovedNotes==2&&noLyricsSheet.Bars.SelectMany(b=>b.Symbols).Where(n=>n.Midi is not null).Select(n=>n.SourceId).Distinct().Count()==2,"Quantization also retains short notes without lyrics and moves the display origin to include them");
        var clonedLayout=new KaraokeViewLayout{ScoreArrangement=simplified,LeadSheet=simplified.Options}.Clone();
        assert(clonedLayout.ScoreArrangement?.OriginalEvents.Length==simplified.OriginalEvents.Length&&clonedLayout.ScoreArrangement.Settings.AnchorNoteId=="anchor-note","Notation versions preserve source snapshots, simplification settings and downbeat identity through serialization");
        var dir = Environment.GetEnvironmentVariable("PANDA_SCORE_VALIDATION_OUTPUT") ?? Path.Combine(Path.GetTempPath(), "panda-score-validation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "real-book.pdf"), SheetMusicPdfExporter.ExportReviewedLeadSheet(sheet));
            File.WriteAllBytes(Path.Combine(dir, "letra-acordes.pdf"), SheetMusicPdfExporter.ExportReviewedLyrics(sheet));
            File.WriteAllBytes(Path.Combine(dir, "tercinas.pdf"), SheetMusicPdfExporter.ExportReviewedLeadSheet(triplet));
            var longNotes = Enumerable.Range(0, 100).Select(i => Note("long" + i, i % 2 == 0 ? "C4" : "E4", i * 0.5, i * 0.5 + 0.5)).ToArray();
            var longSheet = ReviewedLeadSheetBuilder.Build(new(longNotes, []), new("Estudo de paginação", "Validação", 120, BarsPerSystem: 2));
            var longPdf = SheetMusicPdfExporter.ExportReviewedLeadSheet(longSheet); File.WriteAllBytes(Path.Combine(dir, "real-book-longo.pdf"), longPdf);
            assert(System.Text.Encoding.ASCII.GetString(longPdf).Contains("/Count 3"), "A long lead sheet is paginated into complete systems without losing the final measures");
            assert(File.ReadAllText(Path.Combine(dir, "real-book.pdf")).StartsWith("%PDF-1.4"), "Reviewed melody and time-spaced lyrics export as actual PDF documents");
        }
        finally { if (Environment.GetEnvironmentVariable("PANDA_SCORE_VALIDATION_OUTPUT") is null) Directory.Delete(dir, true); }
    }
}
