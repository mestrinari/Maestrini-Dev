using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;
namespace MaestriniDev.Windows;
internal sealed partial class ReviewedLeadSheetWindow
{
    private LeadSheetArrangement? _arrangement;
    private bool _showOriginal = true, _arrangementApplied, _changingArrangement, _simplifying;
    private int _simplificationStamp;
    private string? _downbeatId;
    private double? _downbeatSeconds;
    private string? _selectedPreviewNote;
    private Action<LeadSheetArrangement?,ReviewedLeadSheetOptions>? _applyArrangement;
    private readonly TextBox _minimumBeats = new() { Text="0.5", Width=55 }, _repeatGap = new() { Text="0.125", Width=55 };
    private readonly ComboBox _simplifyGrid = new() { Width=120, ItemsSource=new[]{"Semínimas","Colcheias","Semicolcheias","Fusas","Tercinas"}, SelectedIndex=1 };
    private readonly ComboBox _anchorNotes = new() { Width=285, IsEditable=true, IsTextSearchEnabled=true, DisplayMemberPath="Value", SelectedValuePath="Key" };
    private readonly CheckBox _mergeRepeated = new() { Content="Unir repetidas", IsChecked=true }, _protectLyrics = new() { Content="Preservar ataques da letra", IsChecked=true }, _monophonicFit = new() { Content="Melodia única sem sobrepor + encaixar na letra", IsChecked=false };
    private readonly Button _previewSimplified = new() { Content="Gerar prévia simplificada" }, _applySimplified = new() { Content="Aplicar versão à partitura (.panda)", IsEnabled=false };
    private readonly TextBlock _simplifyInfo = new() { Text="A análise original não será alterada. Gere a prévia antes de aplicar.", TextWrapping=TextWrapping.Wrap };
    internal void ConfigureSimplification(LeadSheetArrangement? saved,Action<LeadSheetArrangement?,ReviewedLeadSheetOptions> apply)
    {
        _applyArrangement=apply; NumericFieldKeyboard.SetStep(_minimumBeats,0.125); NumericFieldKeyboard.SetStep(_repeatGap,0.025);
        var root=(DockPanel)Content;var panel=new StackPanel();var tools=new WrapPanel();panel.Children.Add(tools);
        void Field(string text,FrameworkElement control){tools.Children.Add(new TextBlock{Text=text,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,4,0)});tools.Children.Add(control);}
        Field("Grade de notas e palavras",_simplifyGrid);tools.Children.Add(_monophonicFit);tools.Children.Add(new TextBlock{Text="Todas as notas são preservadas; somente os tempos da partitura são arredondados.",TextWrapping=TextWrapping.Wrap});
        var anchors=new WrapPanel();panel.Children.Add(anchors);
        anchors.Children.Add(new TextBlock{Text="Referência do tempo 1:",VerticalAlignment=VerticalAlignment.Center});anchors.Children.Add(_anchorNotes);
        var pin=new Button{Content="Fixar nota no tempo 1"};var selected=new Button{Content="Usar nota clicada na prévia"};var clear=new Button{Content="Limpar referência"};anchors.Children.Add(pin);anchors.Children.Add(selected);anchors.Children.Add(clear);
        var actions=new WrapPanel();panel.Children.Add(actions);actions.Children.Add(_previewSimplified);
        var original=new Button{Content="Comparar: original"};var simplified=new Button{Content="Comparar: simplificada"};var restore=new Button{Content="Restaurar versão original"};
        actions.Children.Add(original);actions.Children.Add(simplified);actions.Children.Add(_applySimplified);actions.Children.Add(restore);panel.Children.Add(_simplifyInfo);
        var section=new Expander{Header="Real Book · simplificação e referência do primeiro tempo",IsExpanded=true,Content=panel,Margin=new Thickness(0,5,0,5)};DockPanel.SetDock(section,Dock.Top);root.Children.Insert(1,section);
        _previewSimplified.Click+=async(_,_)=>await PreviewSimplificationAsync();
        original.Click+=async(_,_)=>{_showOriginal=true;_changingArrangement=true;try{_detailed.IsChecked=true;}finally{_changingArrangement=false;}await GenerateAsync();UpdateSimplificationState();};
        simplified.Click+=async(_,_)=>{if(_arrangement is null){_simplifyInfo.Text="Gere primeiro uma prévia simplificada.";return;}_showOriginal=false;_changingArrangement=true;try{_detailed.IsChecked=false;}finally{_changingArrangement=false;}await GenerateAsync();UpdateSimplificationState();};
        _applySimplified.Click+=(_,_)=>ApplySimplifiedVersion();
        restore.Click+=async(_,_)=>{try{_arrangement=null;_showOriginal=true;_arrangementApplied=false;_detailed.IsChecked=true;var options=ReadOptions() with{SimplifiedNotation=false,DetailedTiming=true};_applyArrangement?.Invoke(null,options);await GenerateAsync();UpdateSimplificationState();}catch(Exception error)when(error is FormatException or InvalidOperationException){_simplifyInfo.Text=error.Message;}};
        pin.Click+=(_,_)=>TryPinAnchor(_anchorNotes.SelectedValue as string);
        selected.Click+=(_,_)=>TryPinAnchor(_selectedPreviewNote);
        clear.Click+=(_,_)=>{_downbeatId=null;_downbeatSeconds=null;_timingManual=true;InvalidatePreview();_simplifyInfo.Text="Referência removida. O campo de início volta a definir a grade.";};
        foreach(var input in new[]{_minimumBeats,_repeatGap})input.TextChanged+=(_,_)=>{if(!_changingArrangement){_applySimplified.IsEnabled=false;_simplificationStamp++;}};
        _simplifyGrid.SelectionChanged+=(_,_)=>{if(!_changingArrangement){_applySimplified.IsEnabled=false;_simplificationStamp++;}};
        _mergeRepeated.Click+=(_,_)=>{_applySimplified.IsEnabled=false;_simplificationStamp++;};_protectLyrics.Click+=(_,_)=>{_applySimplified.IsEnabled=false;_simplificationStamp++;};_monophonicFit.Click+=(_,_)=>{_applySimplified.IsEnabled=false;_simplificationStamp++;};
        Loaded+=(_,_)=>RefreshAnchorNotes();
        _anchorNotes.DropDownOpened+=(_,_)=>RefreshAnchorNotes();
        _changingArrangement=true;
        try
        {
            var current=_source((string?)_voice.SelectedValue??"",(string?)_harmony.SelectedValue??"master");
            if(saved is not null&&saved.Version>=2&&saved.Options.VoiceTrackId==_voice.SelectedValue as string&&saved.Options.ChordTrackId==_harmony.SelectedValue as string&&saved.SourceFingerprint==LeadSheetSimplifier.Fingerprint(current.Events)&&Math.Abs(saved.Options.Bpm-ReadOptions().Bpm)<0.000001)
            {
                _arrangement=saved;_arrangementApplied=true;_showOriginal=false;
                _minimumBeats.Text=saved.Settings.MinimumBeats.ToString(CultureInfo.InvariantCulture);_repeatGap.Text=saved.Settings.RepeatGapBeats.ToString(CultureInfo.InvariantCulture);
                _simplifyGrid.SelectedIndex=Array.IndexOf(new[]{4,8,16,32,12},saved.Settings.Subdivision);_mergeRepeated.IsChecked=saved.Settings.MergeRepeated;_protectLyrics.IsChecked=saved.Settings.PreserveLyricAttacks;_monophonicFit.IsChecked=saved.Settings.MonophonicFitLyrics;
            }
        }
        finally{_changingArrangement=false;}
        UpdateSimplificationState();
    }
    private void RefreshAnchorNotes()
    {
        try
        {
            var notes=_source((string?)_voice.SelectedValue??"",(string?)_harmony.SelectedValue??"master").Events.Where(e=>e.Kind=="note").OrderBy(e=>e.Start);
            _anchorNotes.ItemsSource=notes.Select(n=>new KeyValuePair<string,string>(n.Id,$"{TimeSpan.FromSeconds(n.Start):mm\\:ss\\.fff} · {n.Label} · {n.End-n.Start:0.000}s")).ToArray();
            if(_downbeatId is not null)_anchorNotes.SelectedValue=_downbeatId;
        }
        catch(InvalidOperationException error){_simplifyInfo.Text=error.Message;}
    }
    private void TryPinAnchor(string? id)
    {
        try { PinAnchor(id); } catch(Exception error) when(error is FormatException or InvalidOperationException) { _simplifyInfo.Text=error.Message; }
    }
    private void PinAnchor(string? id)
    {
        var source=_source((string?)_voice.SelectedValue??"",(string?)_harmony.SelectedValue??"master");var note=source.Events.FirstOrDefault(e=>e.Id==id&&e.Kind=="note");
        if(note is null){_simplifyInfo.Text="Selecione uma nota na lista ou clique numa nota da partitura.";return;}
        _downbeatId=note.Id;_downbeatSeconds=note.Start;_anchorNotes.SelectedValue=note.Id;_timingManual=true;
        var options=ResolveAnchor(ReadOptions(),source);
        _changingArrangement=true;try{_origin.Text=options.OriginSeconds.ToString("0.######",CultureInfo.InvariantCulture);}finally{_changingArrangement=false;}
        InvalidatePreview();_simplifyInfo.Text=$"{note.Label} em {note.Start:0.000}s fixada no tempo 1. As notas anteriores serão anacruse. Gere a prévia para conferir.";
    }
    private ReviewedLeadSheetOptions ResolveAnchor(ReviewedLeadSheetOptions options,ReviewedLeadSheetSource source)
    {
        if(_downbeatId is null)return options with{DownbeatAnchorSeconds=null,DownbeatAnchorId=null};
        var note=source.Events.FirstOrDefault(e=>e.Id==_downbeatId&&e.Kind=="note")??throw new FormatException("A nota do tempo 1 não está disponível. Selecione outra referência.");
        _downbeatSeconds=note.Start;
        return options with{DownbeatAnchorSeconds=note.Start,DownbeatAnchorId=note.Id,OriginSeconds=LeadSheetSimplifier.GridOrigin(note.Start,source.Events.Min(e=>e.Start),options.Bpm,options.Numerator,options.Denominator),TimingManual=true};
    }
    private async Task PreviewSimplificationAsync()
    {
        if(_busy||_simplifying)return;
        _simplifying=true;_previewSimplified.IsEnabled=false;var generation=_generation;var stamp=_simplificationStamp;
        try
        {
            var options=ReadOptions();var source=_source(options.VoiceTrackId,options.ChordTrackId);
            if(!double.TryParse(_minimumBeats.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out var minimum)||!double.TryParse(_repeatGap.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out var gap))throw new FormatException("Informe durações em tempos válidas.");
            var settings=new LeadSheetSimplificationSettings(minimum,gap,new[]{4,8,16,32,12}[Math.Max(0,_simplifyGrid.SelectedIndex)],_mergeRepeated.IsChecked==true,_protectLyrics.IsChecked==true,_downbeatId??"",_monophonicFit.IsChecked==true);
            var candidate=await Task.Run(()=>LeadSheetSimplifier.Simplify(source,options,settings));
            if(_closed)return;
            if(generation!=_generation||stamp!=_simplificationStamp||candidate.SourceFingerprint!=LeadSheetSimplifier.Fingerprint(_source(options.VoiceTrackId,options.ChordTrackId).Events)){_simplifyInfo.Text="As opções ou os eventos mudaram. Gere novamente a prévia.";return;}
            _changingArrangement=true;
            try{_grid.SelectedIndex=Array.IndexOf(new[]{4,8,16,32,12},settings.Subdivision);_origin.Text=candidate.Options.OriginSeconds.ToString("0.######",CultureInfo.InvariantCulture);_detailed.IsChecked=false;_timingManual=candidate.Options.TimingManual;}
            finally{_changingArrangement=false;}
            _arrangement=candidate;_arrangementApplied=false;_showOriginal=false;
            await GenerateAsync();UpdateSimplificationState();
        }
        catch(Exception error)when(error is FormatException or InvalidOperationException){_simplifyInfo.Text=error.Message;}
        finally{_simplifying=false;_previewSimplified.IsEnabled=true;}
    }
    private void ApplySimplifiedVersion()
    {
        try
        {
        if(_busy||_arrangement is null||_showOriginal||_score is null||!ParametersMatch())return;
        var current=_source(_arrangement.Options.VoiceTrackId,_arrangement.Options.ChordTrackId);
        if(LeadSheetSimplifier.Fingerprint(current.Events)!=_arrangement.SourceFingerprint){_simplifyInfo.Text="Os eventos originais mudaram. Gere outra prévia antes de aplicar.";_applySimplified.IsEnabled=false;return;}
        _applyArrangement?.Invoke(_arrangement,_arrangement.Options);_arrangementApplied=true;UpdateSimplificationState();
            }
        catch(Exception error)when(error is FormatException or InvalidOperationException){_simplifyInfo.Text=error.Message;}
    }
    private ReviewedLeadSheetSource NotationSource(ReviewedLeadSheetOptions options)
    {
        var source=_source(options.VoiceTrackId,options.ChordTrackId);
        if(_arrangement is null||_showOriginal)return source;
        if(_arrangement.SourceFingerprint!=LeadSheetSimplifier.Fingerprint(source.Events)){_arrangement=null;_showOriginal=true;UpdateSimplificationState();return source;}
        return new(_arrangement.SimplifiedEvents,source.Warnings.Append("Versão simplificada para notação; análise e áudio originais preservados.").ToArray());
    }
    private void InvalidateSimplification()
    {
        if(_changingArrangement)return;
        _arrangement=null;_showOriginal=true;_applySimplified.IsEnabled=false;
    }
    private bool ParametersMatch()
    {
        if(_arrangement is null)return false;
        var settings=_arrangement.Settings;
        return double.TryParse(_minimumBeats.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out var minimum)&&minimum==settings.MinimumBeats
            &&double.TryParse(_repeatGap.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out var gap)&&gap==settings.RepeatGapBeats
            &&new[]{4,8,16,32,12}[Math.Max(0,_simplifyGrid.SelectedIndex)]==settings.Subdivision
            &&(_mergeRepeated.IsChecked==true)==settings.MergeRepeated&&(_protectLyrics.IsChecked==true)==settings.PreserveLyricAttacks&&(_monophonicFit.IsChecked==true)==settings.MonophonicFitLyrics;
    }
    private void UpdateSimplificationState()
    {
        _undoScore.IsEnabled = _redoScore.IsEnabled = true;
        _applySimplified.IsEnabled=_arrangement is not null&&!_showOriginal&&!_arrangementApplied&&_score is not null&&!_busy&&ParametersMatch();
        if(_arrangement is null){_simplifyInfo.Text="A análise original não será alterada. Escolha a nota do tempo 1 e gere a prévia antes de aplicar.";return;}
        var s=_arrangement.Stats;
        _simplifyInfo.Text=$"{(_showOriginal?"Original":"Simplificada")}: {s.OriginalNotes} → {s.SimplifiedNotes} notas. Nenhuma nota excluída; {s.GridCollisions} coincidências na grade preservadas. "+(_arrangementApplied?"Versão aplicada à partitura; salve o .panda.":"Somente prévia: ainda não aplicada.");
    }
}
