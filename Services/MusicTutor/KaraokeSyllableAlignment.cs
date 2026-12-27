namespace MaestriniDev.Services.MusicTutor;
internal static class KaraokeSyllableAlignment
{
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
            if(!double.IsFinite(syllable.Start)||!double.IsFinite(syllable.End)){reason="tempo não finito";return false;}
            if(syllable.CharacterStart!=character||syllable.CharacterLength<1||character+syllable.CharacterLength>word.Text.Length||word.Text.Substring(character,syllable.CharacterLength)!=syllable.Text){reason="faixa de caracteres não corresponde à palavra";return false;}
            if(syllable.Start<word.Start-0.002||syllable.End>word.End+0.002||syllable.Start<previous-0.002){reason="tempo fora da palavra ou sobreposto";return false;}
            var start=Math.Max(previous,Math.Max(word.Start,syllable.Start));var end=Math.Min(word.End,syllable.End);
            if(end<=start){reason="duração nula após alinhamento";return false;}
            normalized.Add(syllable with{Start=start,End=end});previous=end;character+=syllable.CharacterLength;
        }
        if(character!=word.Text.Length){reason="divisão incompleta da palavra";return false;}
        result=normalized;return true;
    }
    internal static KaraokeLyricsDocument PrepareAugmentation(KaraokeLyricsDocument original,KaraokeLyricsDocument result)
    {
        // Reject changed text/timing, but isolate a bad syllable proposal to its own word.
        if(result.Lines.Count!=original.Lines.Count)throw new FormatException("O alinhamento alterou as frases da letra.");
        var warnings=result.Warnings.ToList();var lines=new List<KaraokeLine>();var rejected=0;
        for(var li=0;li<result.Lines.Count;li++)
        {
            var before=original.Lines[li];var after=result.Lines[li];
            if(before.Text!=after.Text||before.Start!=after.Start||before.End!=after.End||before.Words.Count!=after.Words.Count)throw new FormatException("O alinhamento deve preservar a letra e os tempos originais.");
            var words=new List<KaraokeWord>();
            for(var wi=0;wi<after.Words.Count;wi++)
            {
                var a=before.Words[wi];var b=after.Words[wi];
                if(a.Text!=b.Text||a.Start!=b.Start||a.End!=b.End||a.JoinWithPrevious!=b.JoinWithPrevious)throw new FormatException("O alinhamento alterou uma palavra original.");
                if(b.Syllables is not {Count:>0})words.Add(a);
                else if(TryNormalize(b,out var normalized,out _))words.Add(a with{Syllables=normalized});
                else{rejected++;words.Add(b with{Syllables=TryNormalize(a,out var previous,out _)?previous:null});}
            }
            lines.Add(after with{Words=words});
        }
        if(rejected>0)warnings.Add($"{rejected} palavra(s) com limites silábicos inválidos foram ignoradas; a letra, os tempos e as divisões anteriores foram preservados. As demais sugestões continuam disponíveis.");
        var prepared=result with{Lines=lines,Warnings=warnings};ValidateAugmentation(original,prepared);return prepared;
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
