using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Maestrini.Setup.Core.Contracts;
using Maestrini.Setup.Core.Engine;
using Maestrini.Setup.Core.Progress;
using Maestrini.Setup.Core.Security;
using Maestrini.Setup.Core.StateMachine;
using Maestrini.Setup.Core.Validation;
using Maestrini.Setup.Infrastructure;
using MaestriniDev.Services;

if (args is ["--close-probe"])
{
    Console.WriteLine("ready");
    Console.ReadLine();
    return;
}

TestStateMachine();
TestTasksAndArguments();
if (OperatingSystem.IsWindows()) await TestGracefulAppCloseAsync();
TestDestinationPolicies();
TestExitCodeMapper();
TestJsonlProgressReader();
TestPackageIntegrityVerifier();
await TestAuthenticodePackageAsync();

Console.WriteLine("PASS: todos os testes de Maestrini.Setup.Core concluídos com sucesso.");

static void TestStateMachine()
{
    var sm = new SetupStateMachine();
    sm.TransitionTo(SetupState.Preflight);
    sm.TransitionTo(SetupState.Configuring);
    sm.TransitionTo(SetupState.Ready);
    sm.TransitionTo(SetupState.Configuring); // voltar permitido
    sm.TransitionTo(SetupState.Ready);
    sm.TransitionTo(SetupState.Staging);
    sm.TransitionTo(SetupState.Installing);
    sm.TransitionTo(SetupState.Verifying);
    sm.TransitionTo(SetupState.Succeeded);
    Check(sm.IsTerminal, "Succeeded deve ser estado terminal.");

    var threwTerminal = false;
    try { sm.TransitionTo(SetupState.Configuring); }
    catch (InvalidOperationException) { threwTerminal = true; }
    Check(threwTerminal, "Não pode sair de estado terminal.");

    var sm2 = new SetupStateMachine();
    var threwInvalid = false;
    try { sm2.TransitionTo(SetupState.Installing); }
    catch (InvalidOperationException) { threwInvalid = true; }
    Check(threwInvalid, "Não pode pular direto de Initializing para Installing.");

    Console.WriteLine("PASS: máquina de estados (UT-01).");
}

static void TestTasksAndArguments()
{
    var emptyPlan = new InstallPlan(1, "s1", SetupOperation.Install, "1.0.0", @"C:\Program Files\Maestrini Dev", Array.Empty<string>(), false);
    var argsEmpty = InstallPlanValidator.BuildInnoArguments(emptyPlan, @"C:\Temp\engine.log", @"C:\Temp\progress.jsonl");
    Check(argsEmpty.Contains("/TASKS="), "Seleção vazia deve emitir /TASKS= explícito.");
    Check(argsEmpty.Contains("/ALLUSERS"), "Escopo admin deve emitir /ALLUSERS.");

    var dupPlan = new InstallPlan(1, "s2", SetupOperation.Upgrade, "1.0.0", @"C:\Program Files\Maestrini Dev",
        ["desktopicon", "DESKTOPICON", "registerassoc", "contextmenu"], true);
    var argsDup = InstallPlanValidator.BuildInnoArguments(dupPlan, @"C:\Temp\engine.log", @"C:\Temp\progress.jsonl");
    Check(argsDup.Contains("/TASKS=desktopicon,registerassoc,contextmenu"), "Tarefas devem ser normalizadas e deduplicadas.");
    Check(argsDup.Contains("/NOCLOSEAPPLICATIONS") && argsDup.Contains("/NORESTARTAPPLICATIONS"),
        "O motor de upgrade deve respeitar o fechamento solicitado pelo aplicativo.");

    var invalidPlan = emptyPlan with { Tasks = ["unknown_task"] };
    Check(InstallPlanValidator.Validate(invalidPlan).Count > 0, "Tarefa desconhecida deve ser bloqueada.");

    Console.WriteLine("PASS: tarefas e argumentos Inno (UT-02).");
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static async Task TestGracefulAppCloseAsync()
{
    var requests = 0;
    var refused = await GracefulAppClose.RequestAsync(_ => { requests++; return Task.FromResult(AppShutdownReply.Declined); },
        _ => throw new InvalidOperationException("Uma recusa não deve iniciar espera ou encerramento."), CancellationToken.None);
    Check(requests == 1 && refused == AppShutdownReply.Declined, "Uma recusa deve ser propagada sem outro pedido de saída.");

    var processExit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var deadline = new CancellationTokenSource();
    var closing = GracefulAppClose.RequestAsync(_ => { requests++; return Task.FromResult(AppShutdownReply.Approved); },
        processExit.Task.WaitAsync, deadline.Token);
    Check(!closing.IsCompleted, "Um pedido entregue não significa que o aplicativo fechou.");
    deadline.Cancel();
    var approved = await closing.WaitAsync(TimeSpan.FromSeconds(5));
    Check(requests == 2 && approved == AppShutdownReply.Approved && !processExit.Task.IsCompleted,
        "Vencido o prazo com o aplicativo aberto, o instalador deve parar de esperar sem forçar o fechamento.");

    var retry = GracefulAppClose.RequestAsync(_ => Task.FromResult(AppShutdownReply.Approved),
        processExit.Task.WaitAsync, CancellationToken.None);
    processExit.SetResult();
    await retry.WaitAsync(TimeSpan.FromSeconds(5));
    Console.WriteLine("PASS: upgrade aguarda fechamento normal e respeita aplicação ainda aberta.");

    var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Executável de teste indisponível.");
    var start = new ProcessStartInfo(executable)
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardInput = true,
        RedirectStandardOutput = true
    };
    if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
    start.ArgumentList.Add("--close-probe");
    using var headless = Process.Start(start) ?? throw new InvalidOperationException("Processo de teste indisponível.");
    using var input = headless.StandardInput;
    Check(await headless.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)) == "ready",
        "O processo sem janela deve estar pronto antes do pedido de fechamento.");
    using var headlessDeadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
    var unavailable = await GracefulAppClose.RequestAsync(headless, headlessDeadline.Token);
    Check(unavailable == AppShutdownReply.NoResponse && !headless.HasExited,
        "Um processo anterior sem IPC deve continuar em execução e depender do fechamento manual.");
    input.Close();
    await headless.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
    Console.WriteLine("PASS: processo sem janela permanece aberto até sua saída normal.");
}

static void TestDestinationPolicies()
{
    string[] invalidPaths =
    [
        "",
        "relativo\\pasta",
        @"\\servidor\compartilhamento\pasta",
        @"C:\",
        Environment.GetFolderPath(Environment.SpecialFolder.Windows)
    ];

    foreach (var bad in invalidPaths)
    {
        var plan = new InstallPlan(1, "s3", SetupOperation.Install, "1.0.0", bad, Array.Empty<string>(), false);
        Check(InstallPlanValidator.Validate(plan).Count > 0, $"Destino proibido deveria falhar: '{bad}'.");
    }

    var unicodePlan = new InstallPlan(1, "s4", SetupOperation.Install, "1.0.0", @"C:\Programas\Maestrini Dev — Versão 1", ["desktopicon"], false);
    Check(InstallPlanValidator.Validate(unicodePlan).Count == 0, "Caminho válido com espaço e Unicode deve passar.");

    Console.WriteLine("PASS: validação de caminhos de destino (UT-03).");
}

static void TestExitCodeMapper()
{
    Check(EngineExitCodeMapper.Map(0).Classification == EngineExitClassification.SucceededPendingVerification, "0");
    Check(EngineExitCodeMapper.Map(3010).Classification == EngineExitClassification.RestartRequired, "3010");
    Check(EngineExitCodeMapper.Map(1223).Classification == EngineExitClassification.UacDenied, "1223");
    Check(EngineExitCodeMapper.Map(4).Classification == EngineExitClassification.FatalInstallError, "4");
    Check(EngineExitCodeMapper.Map(999).Classification == EngineExitClassification.Unknown, "999");
    Console.WriteLine("PASS: mapeamento de códigos de saída (UT-04).");
}

static void TestJsonlProgressReader()
{
    var tempDir = Directory.CreateTempSubdirectory("maestrini-setup-progress-");
    try
    {
        var path = Path.Combine(tempDir.FullName, "progress.jsonl");
        var reader = new JsonlProgressReader(path);

        // Escrita fragmentada sem \n
        File.WriteAllText(path, "{\"schemaVersion\":1,\"sequence\":1,\"type\":\"progress\"");
        Check(reader.ReadNewEvents().Count == 0, "Linha incompleta sem newline não deve ser emitida.");

        // Completa linha 1 + linha 2 duplicada + linha 3 válida
        File.AppendAllText(path, ",\"phase\":\"install\",\"current\":250,\"maximum\":1000,\"message\":\"ok\"}\n");
        File.AppendAllText(path, "{\"schemaVersion\":1,\"sequence\":1,\"type\":\"progress\",\"phase\":\"install\",\"current\":100,\"maximum\":1000}\n");
        File.AppendAllText(path, "{\"schemaVersion\":1,\"sequence\":2,\"type\":\"progress\",\"phase\":\"install\",\"current\":1200,\"maximum\":1000}\n");

        var events = reader.ReadNewEvents();
        Check(events.Count == 2, "Deve retornar apenas sequências crescentes (1 e 2).");
        Check(JsonlProgressReader.ComputePercent(events[0].Current, events[0].Maximum) == 25.0, "25% esperado.");
        Check(JsonlProgressReader.ComputePercent(events[1].Current, events[1].Maximum) == 100.0, "Clamp máximo 100%.");
        Check(JsonlProgressReader.ComputePercent(-5, 100) == 0.0, "Negativo vira 0%.");
        Check(JsonlProgressReader.ComputePercent(10, 0) is null, "Máximo <= 0 vira indeterminado (null).");

        // Simula lock exclusivo temporário do motor Inno durante escrita
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Check(reader.ReadNewEvents().Count == 0, "Lock exclusivo não deve lançar exceção.");
        }

        File.AppendAllText(path, "{\"schemaVersion\":1,\"sequence\":3,\"type\":\"engineCompleted\",\"phase\":\"done\",\"current\":100,\"maximum\":100}\n");
        var afterUnlock = reader.ReadNewEvents();
        Check(afterUnlock.Count == 1 && afterUnlock[0].Sequence == 3, "Após liberar o lock, novos eventos devem ser lidos.");

        Console.WriteLine("PASS: leitura incremental JSONL de progresso (UT-05).");
    }
    finally
    {
        tempDir.Delete(recursive: true);
    }
}

static void TestPackageIntegrityVerifier()
{
    var tempDir = Directory.CreateTempSubdirectory("maestrini-setup-hash-");
    try
    {
        var file = Path.Combine(tempDir.FullName, "engine.bin");
        File.WriteAllBytes(file, "conteudo-do-motor-v1"u8.ToArray());
        var hash = PackageIntegrityVerifier.ComputeSha256Hex(file);

        Check(PackageIntegrityVerifier.VerifySha256(file, hash), "Hash válido deve confirmar.");
        File.WriteAllBytes(file, "conteudo-adulterado"u8.ToArray());
        Check(!PackageIntegrityVerifier.VerifySha256(file, hash), "Arquivo adulterado deve ser rejeitado.");
        Console.WriteLine("PASS: integridade SHA-256 do pacote (UT-06).");
    }
    finally
    {
        tempDir.Delete(recursive: true);
    }
}

static async Task TestAuthenticodePackageAsync()
{
    var directory = Directory.CreateTempSubdirectory("maestrini-setup-authenticode-");
    try
    {
        var unsigned = Path.Combine(directory.FullName, "unsigned.exe");
        var signed = Path.Combine(directory.FullName, "signed.exe");
        var otherSignature = Path.Combine(directory.FullName, "other-signer.exe");
        var altered = Path.Combine(directory.FullName, "altered.exe");
        File.Copy(typeof(Program).Assembly.Location, unsigned);
        File.Copy(unsigned, signed);
        File.Copy(unsigned, otherSignature);

        // Identical subjects must not make certificates with different keys interchangeable.
        using var expected = CreateTestSigner();
        using var other = CreateTestSigner();
        var pin = expected.GetCertHashString(HashAlgorithmName.SHA256);
        ExpectPackageRejection(() => VerifyPackage(unsigned, PackageIntegrityVerifier.ComputeSha256Hex(unsigned), pin),
            "SETUP-SECURITY-SIGNATURE", "assinatura ausente apesar de SHA-256 correto");

        var signTool = FindSignTool();
        if (signTool is null)
        {
            Console.WriteLine("SKIP: fixtures assinadas requerem signtool.exe do Windows SDK.");
            return;
        }
        await SignTestFileAsync(signTool, signed, expected);
        await SignTestFileAsync(signTool, otherSignature, other);

        var signedHash = PackageIntegrityVerifier.ComputeSha256Hex(signed);
        VerifyPackage(signed, signedHash, pin);
        Console.WriteLine("PASS: assinatura real com certificado de laboratório fixado funciona offline sem timestamp.");

        ExpectPackageRejection(() => VerifyPackage(otherSignature, PackageIntegrityVerifier.ComputeSha256Hex(otherSignature), pin),
            "SETUP-SECURITY-SIGNER", "signatário divergente com o mesmo nome e SHA-256 correto");
        ExpectPackageRejection(() => VerifyPackage(signed, signedHash, null),
            "SETUP-SECURITY-SIGNER", "identidade esperada ausente no manifesto");
        ExpectPackageRejection(() => VerifyPackage(signed, signedHash, pin, laboratoryOffline: false),
            "SETUP-SECURITY-SIGNATURE", "certificado autoassinado de teste em modo de distribuição");

        File.Copy(signed, altered);
        using (var file = File.Open(altered, FileMode.Open, FileAccess.ReadWrite))
        using (var pe = new PEReader(file, PEStreamOptions.LeaveOpen))
        {
            var code = pe.PEHeaders.SectionHeaders.First(section => section.Name == ".text");
            file.Position = code.PointerToRawData;
            var value = file.ReadByte();
            file.Position = code.PointerToRawData;
            file.WriteByte((byte)(value ^ 1));
        }
        ExpectPackageRejection(() => VerifyPackage(altered, signedHash, pin),
            "SETUP-SECURITY-HASH", "conteúdo alterado depois de calcular SHA-256");
        ExpectPackageRejection(() => VerifyPackage(altered, PackageIntegrityVerifier.ComputeSha256Hex(altered), pin),
            "SETUP-SECURITY-SIGNATURE", "conteúdo alterado com hash recalculado e certificado original ainda presente");
    }
    finally { directory.Delete(recursive: true); }

    static X509Certificate2 CreateTestSigner()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Maestrini Setup Fixture", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.3") }, critical: true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(2));
    }

    static string? FindSignTool()
    {
        var configured = Environment.GetEnvironmentVariable("MAESTRINI_SIGNTOOL_PATH");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var executable = Path.Combine(entry.Trim('"'), "signtool.exe");
            if (File.Exists(executable)) return executable;
        }
        var kits = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Windows Kits", "10", "bin");
        if (Directory.Exists(kits))
        {
            var found = Directory.EnumerateFiles(kits, "signtool.exe", SearchOption.AllDirectories)
                .Where(path => string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "x64", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (found is not null) return found;
        }
        return null;
    }

    static async Task SignTestFileAsync(string signTool, string file, X509Certificate2 certificate)
    {
        const string fixturePassword = "maestrini-test-fixture";
        var pfxPath = Path.ChangeExtension(file, ".pfx");
        var pfx = certificate.Export(X509ContentType.Pfx, fixturePassword);
        try
        {
            File.WriteAllBytes(pfxPath, pfx);
            var start = new ProcessStartInfo(signTool) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in new[] { "sign", "/f", pfxPath, "/p", fixturePassword, "/fd", "SHA256", file })
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Não foi possível iniciar SignTool.");
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
            Check(process.ExitCode == 0, "SignTool não assinou a fixture: " + await output + await error);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pfx);
            File.Delete(pfxPath);
        }
    }

    static void VerifyPackage(string path, string hash, string? signer, bool laboratoryOffline = true)
    {
        using var payload = File.OpenRead(path);
        var extracted = Path.Combine(Path.GetDirectoryName(path)!, $"extracted-{Guid.NewGuid():N}.exe");
        var manifest = new EngineManifest("1.0.0", hash, signer, laboratoryOffline, null);
        var verified = false;
        try
        {
            using var engine = EnginePackageExtractor.StageVerifiedEngine(payload, manifest, extracted);
            verified = true;
            Check(File.Exists(engine.Name) && engine.Length == payload.Length, "Extração deve devolver o motor verificado.");
            try
            {
                using var writer = File.OpenWrite(extracted);
                throw new InvalidOperationException("O motor verificado não deve aceitar gravação enquanto aguarda execução.");
            }
            catch (IOException) { }
        }
        finally
        {
            if (verified) File.Delete(extracted);
            else Check(!File.Exists(extracted), "Um motor rejeitado não deve permanecer na pasta de execução.");
        }
    }

    static void ExpectPackageRejection(Action verification, string expected, string description)
    {
        try { verification(); }
        catch (InvalidOperationException error) when (error.Message.StartsWith(expected, StringComparison.Ordinal))
        {
            Console.WriteLine($"PASS: rejeita {description}.");
            return;
        }
        throw new InvalidOperationException("O verificador aceitou " + description + ".");
    }
}

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException("FALHA: " + message);
}

