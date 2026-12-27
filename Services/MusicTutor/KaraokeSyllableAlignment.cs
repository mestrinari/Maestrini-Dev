namespace MaestriniDev.Services.MusicTutor;
internal static class KaraokeSyllableAlignment
{
    internal const string PlaybackFileName = "letra.player.karaoke.json";

    internal static void ValidateForPlayback(KaraokeLyricsDocument document)
    {
        KaraokeSynchronizer.Validate(document);
        if (!document.Lines.Any(line => line.Words.Any(word => word.Syllables is { Count: > 0 })))
            throw new System.IO.InvalidDataException("O arquivo do player precisa conter sílabas com tempos do áudio.");
    }

    internal static async Task<KaraokeLyricsDocument> LoadForPlaybackAsync(string path, string? vocalsPath, CancellationToken token)
    {
        var document = await KaraokeSynchronizer.TryLoadAsync(path, token, vocalsPath).ConfigureAwait(false)
            ?? throw new System.IO.InvalidDataException("A letra do player é inválida ou pertence a outro áudio de voz.");
        ValidateForPlayback(document);
        return document;
    }

    internal static void ValidateAugmentation(KaraokeLyricsDocument original,KaraokeLyricsDocument result)
    {
        if(result.Lines.Count!=original.Lines.Count)throw new FormatException("O alinhamento alterou as frases da letra.");
        for(var li=0;li<original.Lines.Count;li++)
        {
            var before=original.Lines[li];var after=result.Lines[li];
            if(before.Text!=after.Text||before.Start!=after.Start||before.End!=after.End||before.Words.Count!=after.Words.Count)throw new FormatException("O alinhamento deve preservar a letra e os tempos originais.");
            for(var wi=0;wi<before.Words.Count;wi++)
            {
                var a=before.Words[wi];var b=after.Words[wi];
                if(a.Text!=b.Text||a.Start!=b.Start||a.End!=b.End||a.JoinWithPrevious!=b.JoinWithPrevious)throw new FormatException("O alinhamento alterou uma palavra original.");
                if(!TryNormalize(b,out _,out var reason))throw new FormatException($"Sílaba inválida na frase {li+1}, palavra {wi+1}: {reason}");
            }
        }
    }
    private static bool TryNormalize(KaraokeWord word,out IReadOnlyList<KaraokeSyllable>? result,out string reason)
    {
        result=word.Syllables;reason="";if(result is not {Count:>0})return true;
        var normalized=new List<KaraokeSyllable>();var character=0;var previous=word.Start;
        foreach(var syllable in result)
        {
            if(syllable is null||string.IsNullOrEmpty(syllable.Text)){reason="sílaba nula ou vazia";return false;}
            if(!double.IsFinite(syllable.Start)||!double.IsFinite(syllable.End)){reason="tempo não finito";return false;}
            if(syllable.Confidence is double conf&&(!double.IsFinite(conf)||conf is <0 or >1)){reason="confiança silábica fora de [0, 1]";return false;}
            if(syllable.CharacterStart!=character||syllable.CharacterLength<1||character+syllable.CharacterLength>word.Text.Length||word.Text.Substring(character,syllable.CharacterLength)!=syllable.Text){reason="faixa de caracteres não corresponde à palavra";return false;}
            if(syllable.Start<word.Start-0.002||syllable.End>word.End+0.002||syllable.Start<previous-0.002){reason="tempo fora da palavra ou sobreposto";return false;}
            var start=Math.Max(previous,Math.Max(word.Start,syllable.Start));var end=Math.Min(word.End,syllable.End);
            if(end<=start){reason="duração nula após alinhamento";return false;}
            normalized.Add(syllable with{Start=start,End=end});previous=end;character+=syllable.CharacterLength;
        }
        if(character!=word.Text.Length){reason="divisão incompleta da palavra";return false;}
        result=normalized;return true;
    }
    internal static bool IsStrictlyValid(KaraokeWord word,out string reason)
    {
        reason="";if(word.Syllables is not {Count:>0})return true;
        var character=0;var previous=word.Start;
        foreach(var syllable in word.Syllables)
        {
            if(syllable is null||string.IsNullOrEmpty(syllable.Text)){reason="sílaba nula ou vazia";return false;}
            if(!double.IsFinite(syllable.Start)||!double.IsFinite(syllable.End)){reason="tempo não finito";return false;}
            if(syllable.Confidence is double conf&&(!double.IsFinite(conf)||conf is <0 or >1)){reason="confiança silábica fora de [0, 1]";return false;}
            if(syllable.CharacterStart!=character||syllable.CharacterLength<1||character+syllable.CharacterLength>word.Text.Length||word.Text.Substring(character,syllable.CharacterLength)!=syllable.Text){reason="faixa de caracteres não corresponde à palavra";return false;}
            if(syllable.Start<word.Start-1e-6||syllable.Start<previous-1e-6||syllable.End>word.End+1e-6||syllable.End<=syllable.Start){reason="tempo fora da palavra ou sobreposto";return false;}
            previous=syllable.End;character+=syllable.CharacterLength;
        }
        if(character!=word.Text.Length){reason="divisão incompleta da palavra";return false;}
        return true;
    }
    internal static KaraokeLyricsDocument SanitizeDocumentSyllables(KaraokeLyricsDocument document)
    {
        var dropped=0;var lines=new List<KaraokeLine>(document.Lines.Count);
        foreach(var line in document.Lines)
        {
            var words=new List<KaraokeWord>(line.Words.Count);
            foreach(var word in line.Words)
            {
                if(word.Syllables is not {Count:>0}){words.Add(word);continue;}
                if(word.Syllables.Count<=KaraokeSynchronizer.MaximumSyllablesPerWord&&TryNormalize(word,out var normalized,out _))
                    words.Add(word with{Syllables=normalized});
                else{dropped++;words.Add(word with{Syllables=null});}
            }
            lines.Add(line with{Words=words});
        }
        if(dropped==0)return document;
        var warnings=document.Warnings.ToList();
        warnings.Add($"{dropped} palavra(s) tiveram sugestões silábicas inválidas descartadas.");
        return document with{Lines=lines,Warnings=warnings};
    }
    internal static KaraokeLyricsDocument PrepareAugmentation(KaraokeLyricsDocument original,KaraokeLyricsDocument result)
    {
        // Reject changed text/timing, but isolate a bad syllable proposal to its own word.
        if(result.Lines.Count!=original.Lines.Count)throw new FormatException("O alinhamento alterou as frases da letra.");
        var warnings=result.Warnings.ToList();var lines=new List<KaraokeLine>();var rejected=0;var preservedMissing=0;
        for(var li=0;li<result.Lines.Count;li++)
        {
            var before=original.Lines[li];var after=result.Lines[li];
            if(before.Text!=after.Text||before.Start!=after.Start||before.End!=after.End||before.Words.Count!=after.Words.Count)throw new FormatException("O alinhamento deve preservar a letra e os tempos originais.");
            var words=new List<KaraokeWord>();
            for(var wi=0;wi<after.Words.Count;wi++)
            {
                var a=before.Words[wi];var b=after.Words[wi];
                if(a.Text!=b.Text||a.Start!=b.Start||a.End!=b.End||a.JoinWithPrevious!=b.JoinWithPrevious)throw new FormatException("O alinhamento alterou uma palavra original.");
                if(b.Syllables is not {Count:>0})
                {
                    if(a.Syllables is {Count:>0}&&TryNormalize(a,out var priorValid,out _)){preservedMissing++;words.Add(a with{Syllables=priorValid});}
                    else words.Add(a with{Syllables=null});
                }
                else if(b.Syllables.Count<=KaraokeSynchronizer.MaximumSyllablesPerWord&&TryNormalize(b,out var normalized,out _))words.Add(a with{Syllables=normalized});
                else{rejected++;words.Add(b with{Syllables=TryNormalize(a,out var previous,out _)?previous:null});}
            }
            lines.Add(after with{Words=words});
        }
        if(rejected>0)warnings.Add($"{rejected} palavra(s) com limites silábicos inválidos foram ignoradas; a letra, os tempos e as divisões anteriores foram preservados. As demais sugestões continuam disponíveis.");
        if(preservedMissing>0)warnings.Add($"{preservedMissing} palavra(s) sem nova proposta silábica mantiveram a divisão anterior.");
        var prepared=result with{Lines=lines,Warnings=warnings,SourceSha256=result.SourceSha256??original.SourceSha256};ValidateAugmentation(original,prepared);return prepared;
    }
    internal static bool Suggest(MusicReviewEvent item,KaraokeLyricsDocument document,double start,double end)
    {
        if(item.LyricStart is not null||item.LyricEnd is not null)return false;
        var best=document.Lines.SelectMany((line,li)=>line.Words.SelectMany((word,wi)=>(word.Syllables??[]).Select(s=>(Line:li,Word:wi,Syllable:s,Overlap:Math.Min(end,s.End)-Math.Max(start,s.Start)))))
            .OrderByDescending(s=>s.Overlap).FirstOrDefault();
        if(best.Overlap<=0)return false;
        MusicEventReview.Bind(item,document,best.Line,best.Word,"syllable",best.Syllable.CharacterStart,best.Syllable.CharacterLength);return true;
    }
}
