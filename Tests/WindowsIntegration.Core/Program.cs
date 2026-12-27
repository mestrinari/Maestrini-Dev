using MaestriniDev.Services;

TestDefaultWhenEmpty();
TestBackgroundFlag();
TestExplicitFlags();
TestPositionalClassification();
TestRelativePathsWithSpacesAndQuotes();
TestMultipleFiles();
TestKaraokeActivation();
TestRegistrySpecDefaults();
TestRegistrySpecOptions();
TestScreenshotDeduplicator();
TestWindowsIntegrationSettingsStore();
TestUnreadableScreenshotPreferences();
TestPetBodyHitTest();
TestPetDoubleClickTracker();
if (OperatingSystem.IsWindows())
    await TestShutdownCoordinationAsync();

Console.WriteLine("PASS: todos os testes de WindowsIntegration.Core concluídos com sucesso.");

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static async Task TestShutdownCoordinationAsync()
{
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var attempts = 0;
    var coordinator = new AppExitCoordinator(() =>
    {
        if (Interlocked.Increment(ref attempts) != 1) return Task.FromResult(true);
        entered.SetResult();
        return decision.Task;
    }, () => completed.TrySetResult());

    using var serverLifetime = new CancellationTokenSource();
    var server = AppShutdownPipe.ListenAsync(coordinator.RequestAsync, serverLifetime.Token);
    try
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var pending = AppShutdownPipe.RequestAsync(Environment.ProcessId, deadline.Token);
        await entered.Task.WaitAsync(deadline.Token);
        Check(!pending.IsCompleted && !completed.Task.IsCompleted,
            "Receber o pedido pelo IPC não confirma a saída enquanto a janela estiver decidindo.");

        await coordinator.RequestAsync(reply =>
        {
            Check(reply == AppShutdownReply.InProgress, "O pedido concorrente encontra a coordenação em andamento.");
            return Task.CompletedTask;
        });
        Check(attempts == 1, "Pedidos pela bandeja e pelo IPC não repetem o fechamento em paralelo.");

        decision.SetResult(false);
        Check(await pending == AppShutdownReply.Declined && !completed.Task.IsCompleted,
            "O IPC informa a recusa da janela e o processo permanece ativo.");
        Check(await AppShutdownPipe.RequestAsync(Environment.ProcessId, deadline.Token) == AppShutdownReply.Approved,
            "Um novo pedido recebe autorização após a recusa anterior.");
        await completed.Task.WaitAsync(deadline.Token);
    }
    finally
    {
        decision.TrySetResult(false);
        serverLifetime.Cancel();
        await server.WaitAsync(TimeSpan.FromSeconds(5));
    }

    var responseStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var responseSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var shutdown = false;
    var exit = new AppExitCoordinator(() => Task.FromResult(true), () => shutdown = true);
    var request = exit.RequestAsync(reply =>
    {
        Check(reply == AppShutdownReply.Approved, "O fechamento concluído autoriza a saída.");
        responseStarted.SetResult();
        return responseSent.Task;
    });
    await responseStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Check(!shutdown && exit.IsInProgress, "O encerramento aguarda a entrega da resposta IPC.");
    responseSent.SetResult();
    await request;
    Check(shutdown && !exit.IsInProgress, "O encerramento ocorre depois da resposta.");
    Console.WriteLine("PASS: IPC de saída aguarda decisão, propaga recusa e confirma antes de encerrar.");
}

static void TestDefaultWhenEmpty()
{
    var plan = AppActivationCommand.Parse(Array.Empty<string>());
    Check(!plan.StartBackground, "Sem --background, StartBackground deve ser false.");
    Check(plan.Requests.Count == 1 && plan.Requests[0].Kind == AppActivationKind.Default,
        "Sem argumentos, deve abrir o modo Default.");
    Console.WriteLine("PASS: ativação padrão sem argumentos.");
}

static void TestBackgroundFlag()
{
    var plan = AppActivationCommand.Parse(["--background"]);
    Check(plan.StartBackground, "--background deve marcar StartBackground.");
    Check(plan.Requests.Count == 0, "--background sozinho não deve abrir Default.");
    Console.WriteLine("PASS: flag --background.");
}

static void TestExplicitFlags()
{
    var plan = AppActivationCommand.Parse([
        "--open-text", @"C:\temp\nota.txt",
        "--open-tasknote", @"C:\temp\tarefa.manote",
        "--open-image", @"C:\temp\foto.png",
        "--open-image-project", @"C:\temp\projeto.maimage",
        "--capture-region",
        "--capture-fullscreen"
    ]);

    Check(plan.Requests.Count == 6, "Deve extrair todas as 6 ações explícitas.");
    Check(plan.Requests[0] == new AppActivationRequest(AppActivationKind.OpenText, @"C:\temp\nota.txt"), "Flag --open-text.");
    Check(plan.Requests[1] == new AppActivationRequest(AppActivationKind.OpenTaskNote, @"C:\temp\tarefa.manote"), "Flag --open-tasknote.");
    Check(plan.Requests[2] == new AppActivationRequest(AppActivationKind.OpenImage, @"C:\temp\foto.png"), "Flag --open-image.");
    Check(plan.Requests[3] == new AppActivationRequest(AppActivationKind.OpenImageProject, @"C:\temp\projeto.maimage"), "Flag --open-image-project.");
    Check(plan.Requests[4].Kind == AppActivationKind.CaptureRegion, "Flag --capture-region.");
    Check(plan.Requests[5].Kind == AppActivationKind.CaptureFullscreen, "Flag --capture-fullscreen.");
    Console.WriteLine("PASS: flags explícitas de ativação.");
}

static void TestPositionalClassification()
{
    var plan = AppActivationCommand.Parse([
        @"C:\docs\a.txt",
        @"C:\docs\b.md",
        @"C:\docs\c.cs",
        @"C:\docs\d.manote",
        @"C:\img\e.png",
        @"C:\img\f.JPG",
        @"C:\img\g.maimage"
    ]);

    Check(plan.Requests.Count == 7, "Deve classificar todos os 7 caminhos posicionais.");
    Check(plan.Requests[0].Kind == AppActivationKind.OpenText, ".txt");
    Check(plan.Requests[1].Kind == AppActivationKind.OpenText, ".md");
    Check(plan.Requests[2].Kind == AppActivationKind.OpenText, ".cs");
    Check(plan.Requests[3].Kind == AppActivationKind.OpenTaskNote, ".manote");
    Check(plan.Requests[4].Kind == AppActivationKind.OpenImage, ".png");
    Check(plan.Requests[5].Kind == AppActivationKind.OpenImage, ".JPG");
    Check(plan.Requests[6].Kind == AppActivationKind.OpenImageProject, ".maimage");
    Console.WriteLine("PASS: classificação automática por extensão.");
}

static void TestRelativePathsWithSpacesAndQuotes()
{
    var baseDir = Path.Combine(Path.GetTempPath(), "MaestriniTestBase");
    var plan = AppActivationCommand.Parse(["\"sub pasta\\meu arquivo.txt\""], baseDir);

    var expected = Path.GetFullPath(Path.Combine(baseDir, @"sub pasta\meu arquivo.txt"));
    Check(plan.Requests.Count == 1, "Deve gerar 1 request.");
    Check(plan.Requests[0].Kind == AppActivationKind.OpenText, "Deve classificar como texto.");
    Check(string.Equals(plan.Requests[0].FilePath, expected, StringComparison.OrdinalIgnoreCase),
        $"Caminho normalizado esperado '{expected}', obtido '{plan.Requests[0].FilePath}'.");
    Console.WriteLine("PASS: caminhos relativos com espaços e aspas.");
}

static void TestMultipleFiles()
{
    var plan = AppActivationCommand.Parse([@"C:\a\1.png", @"C:\a\2.png", @"C:\a\3.txt"]);
    Check(plan.Requests.Count == 3, "Deve preservar múltiplos arquivos na mesma chamada.");
    Check(plan.Requests[0].Kind == AppActivationKind.OpenImage &&
          plan.Requests[1].Kind == AppActivationKind.OpenImage &&
          plan.Requests[2].Kind == AppActivationKind.OpenText,
        "Ordem e tipos preservados.");
    Console.WriteLine("PASS: múltiplos arquivos.");
}

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException("FALHA: " + message);
}

static void TestKaraokeActivation()
{
    var folder = Path.Combine(Path.GetTempPath(), "Panda activation test");
    var expected = Path.GetFullPath("Minha música.PANDA", folder);
    foreach (var args in new[]
    {
        new[] { "Minha música.PANDA" },
        new[] { "--open-karaoke", "Minha música.PANDA" },
        new[] { "--open-karaoke=Minha música.PANDA" }
    })
    {
        var plan = AppActivationCommand.Parse(args, folder);
        Check(plan.Requests.Count == 1 && plan.Requests[0] ==
            new AppActivationRequest(AppActivationKind.OpenKaraokePackage, expected),
            "Pacote .panda deve chegar ao karaokê com caminho completo e espaços preservados.");
    }
    var entries = WindowsIntegrationRegistrySpec.BuildCurrentUserEntries(@"C:\Program Files\Panda\Maestrini Dev.exe");
    var automatic = WindowsIntegrationRegistrySpec.BuildKaraokePackageEntries(@"C:\Program Files\Panda\Maestrini Dev.exe");
    var karaokeIconKey = @"Software\Classes\MaestriniDev.KaraokePackage\DefaultIcon";
    var expectedIcon = "\"C:\\Program Files\\Panda\\assets\\Cantando.ico\",0";
    Check(automatic.Any(entry => entry.SubKey == karaokeIconKey && entry.Value == expectedIcon)
        && entries.Any(entry => entry.SubKey == karaokeIconKey && entry.Value == expectedIcon),
        "Registro automático e manual devem usar o ícone de karaokê derivado de Cantando.png.");
    Check(!automatic.Any(entry => entry.SubKey.Contains(".txt") || entry.SubKey.Contains(".zip") ||
        entry.SubKey.Contains("SystemFileAssociations") || entry.SubKey.Contains("CurrentVersion\\Run")),
        "Registro automático deve atuar apenas no pacote Panda e seus metadados de aplicação.");
    Check(entries.Any(entry => entry.SubKey == @"Software\Classes\.panda" &&
        entry.Value == WindowsIntegrationRegistrySpec.KaraokePackageProgId), "Associação proprietária .panda.");
    Check(entries.Any(entry => entry.SubKey == @"Software\Classes\MaestriniDev.KaraokePackage\shell\open\command" &&
        entry.Value == "\"C:\\Program Files\\Panda\\Maestrini Dev.exe\" --open-karaoke \"%1\""),
        "Duplo clique deve enviar o pacote com aspas ao karaokê.");
    Check(!entries.Any(entry => entry.SubKey.StartsWith(@"Software\Classes\.zip", StringComparison.OrdinalIgnoreCase)),
        "Registro de .panda deve preservar a associação geral dos ZIPs.");
    Console.WriteLine("PASS: ativação e registro do pacote .panda, preservando .zip.");
}

static void TestRegistrySpecDefaults()
{
    const string exe = @"C:\Program Files\Maestrini Dev\Maestrini Dev.exe";
    var entries = WindowsIntegrationRegistrySpec.BuildCurrentUserEntries(exe);

    var commands = entries.Where(e => e.SubKey.EndsWith(@"\command", StringComparison.OrdinalIgnoreCase)).ToList();
    Check(commands.Count >= 6, "Deve gerar comandos para os ProgIDs, Applications e menu de contexto.");
    foreach (var cmd in commands)
    {
        Check(cmd.Value.Contains($"\"{exe}\"", StringComparison.Ordinal) &&
              cmd.Value.Contains("\"%1\"", StringComparison.Ordinal),
            $"Comando inválido sem aspas adequadas: {cmd.SubKey} => {cmd.Value}");
    }

    Check(entries.Any(e => e.SubKey == WindowsIntegrationRegistrySpec.RegisteredApplicationsPath &&
                           e.ValueName == WindowsIntegrationRegistrySpec.AppDisplayName &&
                           e.Value == WindowsIntegrationRegistrySpec.CapabilitiesPath &&
                           !e.DeleteKeyOnUninstall),
        "RegisteredApplications deve apontar para Capabilities sem apagar a chave compartilhada.");

    Check(entries.Any(e => e.SubKey == @"Software\Classes\.txt\OpenWithProgids" &&
                           e.ValueName == WindowsIntegrationRegistrySpec.TextFileProgId &&
                           !e.DeleteKeyOnUninstall),
        ".txt deve aparecer em OpenWithProgids sem apagar a chave .txt na desinstalação.");

    Check(entries.Any(e => e.SubKey == @"Software\Classes\.png\OpenWithProgids" &&
                           e.ValueName == WindowsIntegrationRegistrySpec.ImageFileProgId &&
                           !e.DeleteKeyOnUninstall),
        ".png deve aparecer em OpenWithProgids.");

    Check(entries.Any(e => e.SubKey == $@"{WindowsIntegrationRegistrySpec.CapabilitiesPath}\FileAssociations" &&
                           e.ValueName == ".manote" &&
                           e.Value == WindowsIntegrationRegistrySpec.TaskNoteProgId),
        "Capabilities deve mapear .manote.");

    Console.WriteLine("PASS: especificação padrão de registro no Windows.");
}

static void TestRegistrySpecOptions()
{
    const string exe = @"C:\Apps\Maestrini Dev.exe";
    var noCtxWithAutostart = WindowsIntegrationRegistrySpec.BuildCurrentUserEntries(
        exe,
        new WindowsRegistrationOptions(
            RegisterFileAssociations: false,
            RegisterContextMenu: false,
            RegisterAutostart: true));

    Check(noCtxWithAutostart.Count == 1, "Somente entrada de Run deve ser gerada.");
    Check(noCtxWithAutostart[0].SubKey == WindowsIntegrationRegistrySpec.RunKeyPath &&
          noCtxWithAutostart[0].Value == $"\"{exe}\" --background",
        "Entrada de autostart deve passar --background.");

    Console.WriteLine("PASS: opções seletivas de registro no Windows.");
}

static void TestScreenshotDeduplicator()
{
    var dedup = new ScreenshotDeduplicator(TimeSpan.FromSeconds(4));
    var t0 = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
    var hashA = ScreenshotDeduplicator.ComputeHash("imagem-a"u8);
    var hashB = ScreenshotDeduplicator.ComputeHash("imagem-b"u8);

    Check(dedup.ShouldProcess(hashA, t0), "Primeira ocorrência deve ser processada.");
    Check(!dedup.ShouldProcess(hashA, t0.AddSeconds(1)), "Mesmo hash dentro da janela deve ser ignorado.");
    Check(dedup.ShouldProcess(hashA, t0.AddSeconds(5)), "Mesmo hash após expirar a janela pode ser processado.");

    dedup.MarkInternalHash(hashB, t0.AddSeconds(6));
    Check(!dedup.ShouldProcess(hashB, t0.AddSeconds(7)), "Hash marcado como cópia interna deve ser suprimido.");
    Console.WriteLine("PASS: deduplicação e supressão de cópia interna de screenshots.");
}

static void TestWindowsIntegrationSettingsStore()
{
    var tempDir = Directory.CreateTempSubdirectory("maestrini-winint-settings-");
    try
    {
        var path = Path.Combine(tempDir.FullName, "windows-integration.json");
        var settings = new WindowsIntegrationSettings
        {
            EnableGlobalPrintScreenHotkey = false,
            OnCaptureAction = ScreenshotPreviewAction.OpenDirectlyInEditor,
            PreviewDurationSeconds = 99,
            KeepRunningInTray = true
        };

        WindowsIntegrationSettingsStore.Save(settings, path);
        var loaded = WindowsIntegrationSettingsStore.Load(path);

        Check(!loaded.EnableGlobalPrintScreenHotkey, "EnableGlobalPrintScreenHotkey persistido.");
        Check(loaded.OnCaptureAction == ScreenshotPreviewAction.OpenDirectlyInEditor, "OnCaptureAction persistido.");
        Check(loaded.PreviewDurationSeconds == 30, "PreviewDurationSeconds deve ser limitado a 30.");
        Check(loaded.KeepRunningInTray, "KeepRunningInTray persistido.");
        Console.WriteLine("PASS: persistência de WindowsIntegrationSettingsStore.");
    }
    finally
    {
        tempDir.Delete(recursive: true);
    }
}

static void TestUnreadableScreenshotPreferences()
{
    var directory = Directory.CreateTempSubdirectory("maestrini-winint-capture-");
    try
    {
        var path = Path.Combine(directory.FullName, "windows-integration.json");
        Check(WindowsIntegrationSettingsStore.Load(path).EnableGlobalPrintScreenHotkey,
            "A primeira abertura sem preferência mantém o padrão inicial.");

        var enabled = new WindowsIntegrationSettings { KeepRunningInTray = true, PreviewDurationSeconds = 12 };
        WindowsIntegrationSettingsStore.Save(enabled, path);
        var previous = File.ReadAllBytes(path);
        foreach (var json in new[] { "null", "{", "{}", "{\"WatchWindowsSnippingClipboard\":true}" })
        {
            File.WriteAllText(path, json);
            CheckCapturePaused(WindowsIntegrationSettingsStore.Load(path));
            Check(File.ReadAllText(path) == json, "A abertura não substitui a preferência corrompida.");

            File.WriteAllBytes(path, previous);
            var reloaded = WindowsIntegrationSettingsStore.Load(path);
            CheckCapturePaused(reloaded);
            Check(reloaded.KeepRunningInTray && reloaded.PreviewDurationSeconds == 12,
                "A pausa das capturas preserva outras preferências quando o arquivo volta a ser legível.");

            reloaded.EnableGlobalPrintScreenHotkey = true;
            reloaded.WatchWindowsSnippingClipboard = true;
            WindowsIntegrationSettingsStore.Save(reloaded, path);
            var resumed = WindowsIntegrationSettingsStore.Load(path);
            Check(resumed.EnableGlobalPrintScreenHotkey && resumed.ShouldWatchClipboardImages(clipboardPaused: false)
                  && !resumed.ShouldWatchClipboardImages(clipboardPaused: true) && !resumed.WatchScreenshotsFolder
                  && !resumed.CaptureMouseGestureInternally && !resumed.EnableSecondaryRegionHotkey
                  && resumed.CapturePreferenceWarning is null,
                "A gravação explícita reativa só as opções escolhidas e respeita a pausa do clipboard.");
        }

        if (OperatingSystem.IsWindows())
        {
            File.WriteAllBytes(path, previous);
            using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                CheckCapturePaused(WindowsIntegrationSettingsStore.Load(path));
                try
                {
                    WindowsIntegrationSettingsStore.Save(enabled, path);
                    throw new InvalidOperationException("Salvar uma preferência bloqueada deveria falhar.");
                }
                catch (IOException) { }
            }
            CheckCapturePaused(WindowsIntegrationSettingsStore.Load(path));
            Check(File.ReadAllBytes(path).SequenceEqual(previous), "A falha de gravação preserva a preferência bloqueada.");
            WindowsIntegrationSettingsStore.Save(enabled, path);
            Check(WindowsIntegrationSettingsStore.Load(path).ShouldWatchClipboardImages(clipboardPaused: false),
                "Uma nova gravação explícita depois de liberar o arquivo pode reativar o observador.");
        }
    }
    finally { directory.Delete(recursive: true); }
    Console.WriteLine("PASS: preferência inválida ou bloqueada pausa imagens até reativação explícita, mesmo após recarga.");

    static void CheckCapturePaused(WindowsIntegrationSettings settings) =>
        Check(!settings.EnableGlobalPrintScreenHotkey && !settings.EnableSecondaryRegionHotkey &&
              !settings.CaptureMouseGestureInternally && !settings.ShouldWatchClipboardImages(clipboardPaused: false) &&
              !settings.WatchScreenshotsFolder && !settings.CopyInternalCaptureToClipboard &&
              settings.CapturePreferenceWarning is not null,
            "Uma preferência ilegível deve manter atalhos e observadores pausados e explicar a reativação.");
}

static void TestPetBodyHitTest()
{
    const double w = 192.0;
    const double h = 208.0;

    // Centros das 6 regiões (perspectiva invertida / anatômica do panda)
    Check(PetBodyHitTest.ResolveZone(96, 40, w, h) == PetBodyZone.Head, "Cabeça no centro superior.");
    Check(PetBodyHitTest.ResolveZone(30, 115, w, h) == PetBodyZone.RightHand, "Lado esquerdo da tela é mão direita do panda.");
    Check(PetBodyHitTest.ResolveZone(160, 115, w, h) == PetBodyZone.LeftHand, "Lado direito da tela é mão esquerda do panda.");
    Check(PetBodyHitTest.ResolveZone(96, 120, w, h) == PetBodyZone.Torso, "Centro é tronco.");
    Check(PetBodyHitTest.ResolveZone(50, 180, w, h) == PetBodyZone.RightLeg, "Inferior esquerdo da tela é perna direita do panda.");
    Check(PetBodyHitTest.ResolveZone(140, 180, w, h) == PetBodyZone.LeftLeg, "Inferior direito da tela é perna esquerda do panda.");

    // Escala 150% (288 x 312)
    Check(PetBodyHitTest.ResolveZone(144, 60, 288, 312) == PetBodyZone.Head, "Cabeça escalada.");
    Check(PetBodyHitTest.ResolveZone(45, 172, 288, 312) == PetBodyZone.RightHand, "Mão direita escalada.");
    Check(PetBodyHitTest.ResolveZone(240, 172, 288, 312) == PetBodyZone.LeftHand, "Mão esquerda escalada.");

    // Bordas entre regiões (normalizadas 100 x 100)
    Check(PetBodyHitTest.ResolveZone(50, 39.9, 100, 100) == PetBodyZone.Head, "Logo acima da borda da cabeça.");
    Check(PetBodyHitTest.ResolveZone(50, 40.0, 100, 100) == PetBodyZone.Torso, "Na borda superior do tronco.");
    Check(PetBodyHitTest.ResolveZone(50, 73.9, 100, 100) == PetBodyZone.Torso, "Logo acima da borda das pernas.");
    Check(PetBodyHitTest.ResolveZone(49.9, 74.0, 100, 100) == PetBodyZone.RightLeg, "Na borda das pernas à esquerda.");
    Check(PetBodyHitTest.ResolveZone(50.0, 74.0, 100, 100) == PetBodyZone.LeftLeg, "Na borda das pernas à direita.");
    Check(PetBodyHitTest.ResolveZone(32.9, 55, 100, 100) == PetBodyZone.RightHand, "Logo antes da borda da mão direita.");
    Check(PetBodyHitTest.ResolveZone(33.0, 55, 100, 100) == PetBodyZone.Torso, "Na borda esquerda do tronco.");
    Check(PetBodyHitTest.ResolveZone(67.0, 55, 100, 100) == PetBodyZone.Torso, "Na borda direita do tronco.");
    Check(PetBodyHitTest.ResolveZone(67.1, 55, 100, 100) == PetBodyZone.LeftHand, "Logo após a borda da mão esquerda.");

    // Dimensões inválidas
    Check(PetBodyHitTest.ResolveZone(10, 10, 0, 100) is null, "Largura zero deve retornar null.");
    Check(PetBodyHitTest.ResolveZone(10, 10, 100, -5) is null, "Altura negativa deve retornar null.");
    Check(PetBodyHitTest.ResolveZone(double.NaN, 10, 100, 100) is null, "NaN deve retornar null.");
    Check(PetBodyHitTest.GetZoneActionLabel(PetBodyZone.Head) == "Cabeça: Cubo de Voz",
        "Duplo clique na cabeça aponta para o Cubo de Voz.");

    Console.WriteLine("PASS: mapeamento de regiões do PetWindow (PetBodyHitTest).");
}

static void TestPetDoubleClickTracker()
{
    var tracker = new PetDoubleClickTracker();
    var t0 = new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);
    var window = TimeSpan.FromMilliseconds(500);

    // 1. Dois cliques na barriga com wpfClickCount=1 (após CaptureMouse/ReleaseMouseCapture) e drift de 10px
    Check(!tracker.RegisterClick(t0, 96, 120, PetBodyZone.Torso, wpfClickCount: 1, window),
        "Primeiro clique no tronco aguarda o segundo.");
    Check(tracker.RegisterClick(t0.AddMilliseconds(220), 104, 126, PetBodyZone.Torso, wpfClickCount: 1, window),
        "Segundo clique no tronco com wpfClickCount=1 e drift de 10px dispara duplo clique.");

    // 2. Mesma zona (Torso) dentro de 28px
    Check(!tracker.RegisterClick(t0.AddSeconds(2), 90, 115, PetBodyZone.Torso, wpfClickCount: 1, window),
        "Novo primeiro clique no tronco.");
    Check(tracker.RegisterClick(t0.AddSeconds(2).AddMilliseconds(250), 114, 115, PetBodyZone.Torso, wpfClickCount: 1, window),
        "Segundo clique na mesma zona (24px) dispara duplo clique.");

    // 3. Zonas diferentes > 16px de distância não disparam
    Check(!tracker.RegisterClick(t0.AddSeconds(4), 96, 35, PetBodyZone.Head, wpfClickCount: 1, window),
        "Clique na cabeça.");
    Check(!tracker.RegisterClick(t0.AddSeconds(4).AddMilliseconds(180), 96, 120, PetBodyZone.Torso, wpfClickCount: 1, window),
        "Segundo clique em outra zona > 16px não dispara duplo clique.");

    // 4. Intervalo maior que a janela não dispara
    Check(!tracker.RegisterClick(t0.AddSeconds(5), 96, 120, PetBodyZone.Torso, wpfClickCount: 1, window),
        "Clique após expirar janela não dispara.");

    // 5. Triplo clique: 1=false, 2=true, 3=false
    tracker.Reset();
    Check(!tracker.RegisterClick(t0.AddSeconds(7), 96, 120, PetBodyZone.Torso, wpfClickCount: 1, window),
        "Triplo clique: 1o clique retorna false.");
    Check(tracker.RegisterClick(t0.AddSeconds(7).AddMilliseconds(150), 96, 120, PetBodyZone.Torso, wpfClickCount: 1, window),
        "Triplo clique: 2o clique retorna true.");
    Check(!tracker.RegisterClick(t0.AddSeconds(7).AddMilliseconds(300), 96, 120, PetBodyZone.Torso, wpfClickCount: 1, window),
        "Triplo clique: 3o clique inicia nova contagem sem duplicar.");

    // 6. Reset após arraste/hold limpa o clique anterior
    tracker.Reset();
    Check(!tracker.RegisterClick(t0.AddSeconds(8), 96, 120, PetBodyZone.Torso, wpfClickCount: 1, window),
        "Após Reset(), próximo clique retorna false.");

    // 7. ClickCount nativo >= 2 sempre dispara e reseta estado
    Check(tracker.RegisterClick(t0.AddSeconds(10), 96, 120, PetBodyZone.Torso, wpfClickCount: 2, window),
        "ClickCount nativo = 2 sempre dispara.");
    Check(!tracker.RegisterClick(t0.AddSeconds(10).AddMilliseconds(100), 96, 120, PetBodyZone.Torso, wpfClickCount: 1, window),
        "Após ClickCount=2, próximo clique retorna false.");

    Console.WriteLine("PASS: rastreador de duplo clique do PetWindow (PetDoubleClickTracker).");
}

