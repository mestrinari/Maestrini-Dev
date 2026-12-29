using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;
using Microsoft.Win32;
namespace MaestriniDev.Windows;
public partial class StemMixerWindow
{
    private CancellationTokenSource? _fullAnalysisCancellation;
    private Task? _fullAnalysisTask;
    private void AnalyzeEverything_Click(object sender, RoutedEventArgs e) => ShowFullAnalysis();

    private void ShowFullAnalysis(bool startAutomatically = false)
    {
        if(!CanChangeAnalysis||_karaokeTask is {IsCompleted:false}||_mixdownCancellation is not null||_rows.Length==0){KaraokeStatusText.Text="Abra uma mesa e aguarde as análises em andamento.";return;}
        var dialog=new Window{Title="Analisar tudo",Owner=DialogOwner,Width=730,Height=670,MinWidth=560,MinHeight=480,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/Maestrini Dev;component/Resources/NativeTheme.xaml",UriKind.Relative)});
        var panel=new DockPanel{Margin=new Thickness(16)};dialog.Content=panel;
        var options=new StackPanel();DockPanel.SetDock(options,Dock.Top);panel.Children.Add(options);
        options.Children.Add(new TextBlock{Text="Análises completas, uma etapa de cada vez",FontSize=18,FontWeight=FontWeights.SemiBold});
        options.Children.Add(new TextBlock{Text="Usa os áudios desta mesa e a precisão configurada. Mantém correções e rascunhos; resultados novos continuam pendentes de revisão. A letra existente será preservada.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)});
        CheckBox Option(string name,bool enabled=true){var box=new CheckBox{Content=name,IsChecked=enabled,IsEnabled=enabled,Margin=new Thickness(0,4,0,4)};options.Children.Add(box);return box;}
        var lyrics=Option("1. Reconhecer e sincronizar letra (se ainda não houver)",_vocalsTrackIndex>=0);
        var voice=Option("2. Analisar notas da voz",_vocalsTrackIndex>=0);
        var harmony=Option("3. Analisar acordes da música inteira");
        var instruments=Option("4. Notas, acordes e ritmo de cada instrumento");
        var structure=Option("5. Identificar partes da música");
        var maestro=Option("6. Gerar os quatro tópicos do Maestro com todos os resultados");
        var mixPolicyText=new TextBlock{Text="Política de mixagem: "+_detectionSettings.MixPolicyDescription,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,6)};options.Children.Add(mixPolicyText);
        var buttons=new WrapPanel{Margin=new Thickness(0,8,0,8)};options.Children.Add(buttons);
        var config=new Button{Content="Precisão dos motores…"};var run=new Button{Content="Analisar tudo em sequência"};var cancel=new Button{Content="Cancelar",IsEnabled=false};var checkpoint=new Button{Content="Checkpoint de ritmo…"};buttons.Children.Add(config);buttons.Children.Add(checkpoint);buttons.Children.Add(run);buttons.Children.Add(cancel);
        var save = new Button { Content = "Salvar .panda…" };
        buttons.Children.Add(save);
        save.Click += async (_, _) =>
        {
            save.IsEnabled = false;
            try { await ChoosePackageExportAsync(dialog); }
            finally { save.IsEnabled = true; }
        };
        var log=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,AcceptsReturn=true};panel.Children.Add(log);
        config.Click+=(_,_)=>{var settings=new KaraokeDetectionSettingsWindow(_detectionSettings){Owner=dialog};if(settings.ShowDialog()==true){_detectionSettings=settings.Result;SyncVocalMelodyFitBox();mixPolicyText.Text="Política de mixagem: "+_detectionSettings.MixPolicyDescription;MarkPackageChanged();}};
        checkpoint.Click+=(_,_)=>
        {
            var file=new OpenFileDialog{Filter="Checkpoint Beat This! (*.ckpt)|*.ckpt",CheckFileExists=true};
            if(file.ShowDialog(dialog)!=true)return;
            try
            {
                if(!BeatCheckpointSettings.IsAvailable(file.FileName))throw new FormatException("Selecione um checkpoint .ckpt válido em uma unidade Windows.");
                new BeatCheckpointSettings(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Panda","MusicTutor")).Save(file.FileName);
                log.AppendText("Checkpoint de ritmo: "+file.FileName+Environment.NewLine);
            }
            catch(Exception error){log.AppendText(error.Message+Environment.NewLine);}
        };
        cancel.Click+=(_,_)=>_fullAnalysisCancellation?.Cancel();
        dialog.Closing+=(_,args)=>{if(_fullAnalysisCancellation is not null){args.Cancel=true;_fullAnalysisCancellation.Cancel();}};
        run.Click+=async (_,_)=>
        {
            if (_fullAnalysisTask is { IsCompleted: false }) return;
            await (_fullAnalysisTask = RunFullAnalysisAsync());
        };
        async Task RunFullAnalysisAsync()
        {
            if(_fullAnalysisCancellation is not null)return;
            try {CaptureEditorDrafts();}catch(FormatException error){log.Text=error.Message;return;}
            using var work=new CancellationTokenSource();_fullAnalysisCancellation=work;run.IsEnabled=config.IsEnabled=checkpoint.IsEnabled=save.IsEnabled=false;cancel.IsEnabled=true;
            foreach(var box in options.Children.OfType<CheckBox>())box.IsEnabled=false;
            var generation=_packageLoadGeneration;
            void Report(string text){if(!_closed){log.AppendText(text+Environment.NewLine);log.ScrollToEnd();KaraokeStatusText.Text=text;}}
            var progress=new Progress<string>(Report);
            try
            {
                await ChangePlaybackAsync(null);
                var steps=BuildFullAnalysisSteps(lyrics.IsChecked==true,voice.IsChecked==true,harmony.IsChecked==true,instruments.IsChecked==true,structure.IsChecked==true,maestro.IsChecked==true,generation);
                var results=await MusicAnalysisSequence.RunAsync(steps,progress,work.Token);
                Report($"Fluxo encerrado: {results.Count(r=>r.Completed)} concluída(s), {results.Count(r=>!r.Completed)} falha(s). Salve o .panda para preservar tudo. Revise os eventos antes de gerar a partitura.");
            }
            catch(OperationCanceledException){Report("Cancelado. As etapas concluídas e o histórico foram mantidos.");}
            catch(Exception error){Report("Não foi possível concluir: "+error.Message);}
            finally
            {
                _fullAnalysisCancellation=null;run.IsEnabled=config.IsEnabled=checkpoint.IsEnabled=save.IsEnabled=true;cancel.IsEnabled=false;
                foreach(var box in options.Children.OfType<CheckBox>())box.IsEnabled=box!=lyrics&&box!=voice||_vocalsTrackIndex>=0;
                if (!_closed && !_closing && generation == _packageLoadGeneration)
                {
                    RefreshFullAnalysisViews();
                    UpdatePackageCommands();
                }
            }
        }
        if (startAutomatically)
            dialog.Loaded += (_, _) => run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        dialog.ShowDialog();
    }
    private List<MusicAnalysisStep> BuildFullAnalysisSteps(bool lyrics,bool voice,bool harmony,bool instruments,bool structure,bool maestro,int generation)
    {
        var steps=new List<MusicAnalysisStep>();
        var stepStatuses=new Dictionary<string,MaestroStepStatus>(StringComparer.Ordinal);
        void InitStep(string name)=>stepStatuses[name]=new(name,"not_run");
        if(lyrics&&_vocalsTrackIndex>=0){InitStep("Letra e sincronia");InitStep("Sílabas para revisão da voz");InitStep("Sílabas e tempos da letra");}else InitStep("Letra e sincronia");
        if(voice&&_vocalsTrackIndex>=0)InitStep("Notas da voz");else InitStep("Notas da voz");
        InitStep("Acordes da mixagem");
        InitStep("Instrumentos");
        InitStep("Partes da música");
        void Guard(CancellationToken token){token.ThrowIfCancellationRequested();if(_closed||_closing||generation!=_packageLoadGeneration)throw new OperationCanceledException(token);}
        void Add(string name,Func<CancellationToken,Task<string>> action,string? statusKey=null)=>steps.Add(new(name,async token=>
        {
            var key=statusKey??name;
            var startedAt=DateTimeOffset.UtcNow;
            var sw=System.Diagnostics.Stopwatch.StartNew();
            try
            {
                Guard(token);var message=await action(token);Guard(token);
                var skipped=stepStatuses.TryGetValue(key,out var existing)&&existing.Status=="skipped";
                if(!skipped&&(!stepStatuses.TryGetValue(key,out existing)||existing.Status=="not_run"))
                    stepStatuses[key]=new(key,"completed",message);
                _operationTracker.Record(new(Guid.NewGuid().ToString("N")[..12],_operationTracker.SessionId,name,null,generation,null,
                    "full-analysis",_detectionSettings.MixPolicy,skipped?KaraokeOperationState.SkippedExisting:KaraokeOperationState.Completed,
                    startedAt,Math.Round(sw.Elapsed.TotalMilliseconds,2),Environment.WorkingSet,0,0,message));
                RefreshFullAnalysisViews();MarkPackageChanged();await RefreshLeadSheetPreviewsAsync();return message;
            }
            catch(OperationCanceledException)
            {
                var state=_closed||_closing||generation!=_packageLoadGeneration?KaraokeOperationState.DiscardedByContextChange:KaraokeOperationState.Canceled;
                _operationTracker.Record(new(Guid.NewGuid().ToString("N")[..12],_operationTracker.SessionId,name,null,generation,null,
                    "full-analysis",_detectionSettings.MixPolicy,state,startedAt,Math.Round(sw.Elapsed.TotalMilliseconds,2),Environment.WorkingSet,0,0,"Cancelada/descartada."));
                throw;
            }
            catch(Exception error)
            {
                stepStatuses[key]=new(key,"failed",error.Message);
                _operationTracker.Record(new(Guid.NewGuid().ToString("N")[..12],_operationTracker.SessionId,name,null,generation,null,
                    "full-analysis",_detectionSettings.MixPolicy,KaraokeOperationState.Failed,startedAt,Math.Round(sw.Elapsed.TotalMilliseconds,2),Environment.WorkingSet,0,1,error.Message));
                throw;
            }
        }));
        if(lyrics&&_vocalsTrackIndex>=0)Add("Letra e sincronia",async token=>
        {
            if(_karaokeDoc is not null){stepStatuses["Letra e sincronia"]=new("Letra e sincronia","skipped","Letra existente preservada.");return "Letra existente preservada.";}
            var doc=await WslLyricsService.TranscribeAndAlignAsync(_rows[_vocalsTrackIndex].Track.Path,KaraokeModelBox.SelectedValue as string??"large-v3",KaraokeLanguageBox.SelectedValue as string??"auto",KaraokeCtcAlignBox.IsChecked==true,allowDownload:true,token);
            Guard(token);
            if (doc.Lines.Count == 0) return "Nenhuma palavra reconhecida na faixa de voz.";
            ApplyKaraokeDocument(doc, "Letra e sincronia geradas.", preserveDraft: true);
            return $"{doc.Lines.Count} linhas.";
        });
        if (lyrics && _vocalsTrackIndex >= 0) Add("Sílabas para revisão da voz", async token =>
        {
            if (_karaokeDoc is not { } original || original.Lines.SelectMany(line => line.Words)
                .Any(word => word.Syllables is { Count: > 0 }))
            {
                stepStatuses["Sílabas para revisão da voz"] = new("Sílabas para revisão da voz", "skipped", "Sem letra nova para alinhar.");
                return "Sem letra nova para alinhar.";
            }
            var result = await WslLyricsService.AlignSyllablesAsync(_rows[_vocalsTrackIndex].Track.Path, original,
                KaraokeLanguageBox.SelectedValue as string ?? "auto", token);
            Guard(token);
            if (!ReferenceEquals(original, _karaokeDoc))
                throw new InvalidOperationException("A letra mudou durante o alinhamento.");
            ApplySyllableDocument(original, result);
            return "Sílabas sugeridas para a revisão da voz.";
        });
        if(lyrics&&_vocalsTrackIndex>=0)Add("Sílabas e tempos da letra",async token=>
        {
            if(_karaokeDoc is null){stepStatuses["Sílabas e tempos da letra"]=new("Sílabas e tempos da letra","skipped","Sem letra para alinhar.");return "Sem letra para alinhar.";}
            if (_playbackLyrics is not null)
            {
                stepStatuses["Sílabas e tempos da letra"] = new("Sílabas e tempos da letra", "skipped", "Letra do player preservada.");
                return "Letra do player preservada.";
            }
            var original = _karaokeDoc;
            var result = original.Lines.SelectMany(line => line.Words).Any(word => word.Syllables is { Count: > 0 })
                ? original
                : await WslLyricsService.AlignSyllablesAsync(_rows[_vocalsTrackIndex].Track.Path, original,
                    KaraokeLanguageBox.SelectedValue as string ?? "auto", token);
            Guard(token);
            if (!ReferenceEquals(original, _karaokeDoc))
                throw new InvalidOperationException("A letra mudou durante o alinhamento.");
            var playback = KaraokeSyllableAlignment.PrepareAugmentation(original, result);
            KaraokeSyllableAlignment.ValidateForPlayback(playback);
            _playbackLyrics = playback;
            return "Tempos das sílabas gravados na trilha independente do player.";
        });
        if(voice&&_vocalsTrackIndex>=0)Add("Notas da voz",async token=>
        {
            var id=_rows[_vocalsTrackIndex].Track.Id;var detected=await VocalPitchAnalyzer.LearnDetailedAsync(_rows[_vocalsTrackIndex].Track.Path,token,_detectionSettings);Guard(token);
            ArchiveVoiceOriginal(_vocalPitchRef);ArchiveVoiceOriginal(detected.Reference);var raw=RecordRawVoice(id,detected);
            if(!_eventReview.Drafts.ContainsKey(id)&&(!_eventReview.Tracks.TryGetValue(id,out var old)||!old.Edited)){_vocalPitchRef=detected.Reference;SeedVoiceReview(detected.Reference,analysisId:raw);}
            return "Referência de voz registrada." + VocalCoverageWarning(id, _eventReview.Drafts.GetValueOrDefault(id) ?? _eventReview.Tracks.GetValueOrDefault(id));
        });
        if(harmony)Add("Acordes da mixagem",async token=>
        {
            var mix=CapturePackageSession();
            var (payload,effectiveMix)=await KaraokeChordAnalyzer.AnalyzeDetailedAsync(mix,token,settings:_detectionSettings);Guard(token);
            var preserve=_eventReview.Drafts.ContainsKey(MasterReviewId)||_eventReview.Tracks.TryGetValue(MasterReviewId,out var old)&&old.Edited;
            if(preserve){ArchiveHarmonyOriginal();_eventReview.OriginalHarmonyRuns.Add(JsonSerializer.SerializeToElement(new{harmony=payload.Harmony,harmonyTimeBase="timeline",effectiveMix}));}
            else ApplyKaraokeChordAnalysis(payload,effectiveMix);
            return preserve?"Nova execução arquivada; revisão manual mantida.":$"{payload.Harmony?.Chords.Count??0} acordes.";
        });
        if(instruments)foreach(var row in _rows.ToArray())
        {
            var index=row.Index;var id=row.Track.Id;
            if(voice&&index==_vocalsTrackIndex) // Voice notes have their own specialized engine; rhythm/chords remain independent.
                Add("Ritmo e acordes · "+row.Track.Name,token=>AnalyzeTrack(index,id,false,token),"Instrumentos");
            else Add("Notas, acordes e ritmo · "+row.Track.Name,token=>AnalyzeTrack(index,id,true,token),"Instrumentos");
        }
        async Task<string> AnalyzeTrack(int index,string id,bool notes,CancellationToken token)
        {
            var result=await AnalyzeInstrumentAsync(index,notes,true,true,token);Guard(token);
            RecordInstrumentAnalysis(id,result);
            var failed=result.GetProperty("results").EnumerateObject().Where(p=>p.Value.GetProperty("status").GetString()=="failed").Select(p=>p.Name+": "+p.Value.GetProperty("error").GetString()).ToArray();
            if(failed.Length>0)throw new InvalidOperationException("Resultado parcial salvo. "+string.Join("; ",failed));
            return "Eventos e JSON atualizados.";
        }
        if(structure)Add("Partes da música",async token=>{var parts=await AnalyzeSongPartsAsync(token);Guard(token);_songParts=parts;_songPartsStale=false;return "Partes salvas para organizar os acordes.";});
        if(maestro)Add("Maestro · quatro tópicos",async token=>
        {
            var models=await PergunteAoMaestroIa.ListModelsAsync(token);var model=PergunteAoMaestroIa.ChooseModel(models,models.Any(m=>m.Name==_maestroSummary?.Model)?_maestroSummary?.Model:null);
            var temporary=Path.Combine(Path.GetTempPath(),"panda-complete-"+Guid.NewGuid().ToString("N")+".wav");
            try
            {
                var session=CapturePackageSession();
                var effectiveSession=KaraokeChordAnalyzer.ApplyMixPolicy(session,_detectionSettings.MixPolicy);
                await Task.Run(()=>StemMixdown.Export(effectiveSession,temporary,token),token);Guard(token);
                var renderedSha=await StageArtifactStore.HashFileAsync(temporary,token);
                var effectiveMix=KaraokeChordAnalyzer.DescribeEffectiveMix(session,_detectionSettings.MixPolicy,renderedSha);
                var anySolo=effectiveSession.Tracks.Any(t=>t.Enabled&&t.Solo);
                var trackDigests=_rows.Select((r,idx)=>
                {
                    var t=effectiveSession.Tracks[idx];
                    var active=t.Enabled&&(anySolo?t.Solo:!t.Muted);
                    var ev=_eventReview.Tracks.GetValueOrDefault(r.Track.Id)?.Events;
                    return new MaestroTrackDigest(r.Track.Name,active,
                        ev?.Count(e=>e.Kind=="note")??0,
                        ev?.Count(e=>e.Kind=="beat")??0,
                        ev?.Where(e=>e.Kind=="chord").Select(e=>e.Label).Distinct().ToArray()??[]);
                }).ToArray();
                var context=BuildMaestroContext();
                var detail=PergunteAoMaestroIa.BuildSupplementalAnalysisContext(
                    context,_maestroReferences,"",stepStatuses.Values.ToArray(),
                    _songParts,_songPartsStale,trackDigests,effectiveMix);
                var (summary,_)=await PergunteAoMaestroIa.SummarizeAsync(
                    new(temporary, context.Title, context.Artist ?? "", "", context, _maestroReferences, AnalysisContext: detail),
                    model, false, null, token);
                Guard(token);
                _maestroReferences=summary.References??_maestroReferences;_maestroContext=summary.KnownSong??_maestroContext;ApplyMaestroSummary(summary);return "Resumo e fontes atualizados.";
            }
            finally{if(File.Exists(temporary))File.Delete(temporary);}
        });
        return steps;
    }
    private void RefreshFullAnalysisViews()
    {
        UpdateDetectedLeadSheetTiming();
        foreach(var (id,editor) in _eventEditors)
            if(!_eventReview.Drafts.ContainsKey(id)&&_eventReview.Tracks.TryGetValue(id,out var review)){editor.AcceptApplied(WithReviewWords(id,review));editor.UpdateLyricsContext(_karaokeDoc);}
        UpdateKaraokeHarmonyCard();RefreshEventOverlays();UpdateKaraokeDisplayForPosition(PositionSlider.Value);
    }
}
