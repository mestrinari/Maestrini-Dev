using MaestriniDev.Services;

TestDefaultWhenEmpty();
TestBackgroundFlag();
TestExplicitFlags();
TestPositionalClassification();
TestRelativePathsWithSpacesAndQuotes();
TestMultipleFiles();
TestRegistrySpecDefaults();
TestRegistrySpecOptions();

Console.WriteLine("PASS: todos os testes de WindowsIntegration.Core concluídos com sucesso.");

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

