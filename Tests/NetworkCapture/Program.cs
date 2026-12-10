using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Security.Cryptography.X509Certificates;
using MaestriniDev.Services;

if (args is ["--packet-process-probe", var mode, var marker])
{
    if (mode == "complete")
    {
        Console.Out.Write(new string('a', 40_000));
        Console.Error.Write(new string('b', 40_000));
        Environment.ExitCode = 7;
    }
    else
    {
        using var self = Process.GetCurrentProcess();
        File.WriteAllText(marker, $"{self.Id} {self.StartTime.ToUniversalTime().Ticks}");
        await Task.Delay(Timeout.InfiniteTimeSpan);
    }
    return;
}

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    Console.WriteLine("PASS: " + message);
}
static int FreePort()
{
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    return ((IPEndPoint)listener.LocalEndpoint).Port;
}

static void TestCertificateRecovery()
{
    var directory = Directory.CreateTempSubdirectory();
    try
    {
        string Record(char hash, int pid, string? recordedHash = null, string? sha256 = null)
        {
            var thumbprint = new string(hash, 40);
            var path = Path.Combine(directory.FullName, thumbprint + ".json");
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new
            {
                Pid = pid, Started = 42, Thumbprint = recordedHash ?? thumbprint, Sha256 = sha256
            }));
            return path;
        }

        var live = Record('A', 17);
        var orphan = Record('B', 18, new string('b', 40));
        var mismatch = Record('C', 18, new string('A', 40));
        var invalidOwner = Record('D', 0);
        var damaged = Record('E', 18);
        File.WriteAllText(damaged, "null");
        var denied = Record('F', 19);
        var strongHash = new string('9', 64);
        var newOrphan = Record('0', 18, sha256: strongHash);
        var invalidHash = Record('1', 18, sha256: "bad-hash");
        var removed = new Dictionary<string, string?>();

        try
        {
            TemporaryRootTrust.RecoverOrphaned(directory.FullName, (pid, _) => pid == 19
                ? throw new System.ComponentModel.Win32Exception(5)
                : pid == 17, removed.Add);
            throw new InvalidOperationException("Expected invalid certificate recovery records to be reported.");
        }
        catch (IOException error)
        {
            Check(removed.Count == 2 && removed.TryGetValue(new string('b', 40), out var legacyHash) && legacyHash is null
                && removed.GetValueOrDefault(new string('0', 40)) == strongHash
                && !File.Exists(orphan) && !File.Exists(newOrphan) && File.Exists(live),
                "Only verified legacy and SHA-256 orphans are removed; a live session is preserved");
            Check(new[] { mismatch, invalidOwner, damaged, denied, invalidHash }.All(path => File.Exists(path)
                    && error.Message.Contains(Path.GetFileName(path), StringComparison.Ordinal)),
                "Mismatched, incomplete and inaccessible records are preserved and reported");
        }
    }
    finally { directory.Delete(recursive: true); }
}

static void TestCertificateJournal(X509Certificate2 certificate)
{
    var directory = Directory.CreateTempSubdirectory();
    try
    {
        var path = Path.Combine(directory.FullName, certificate.Thumbprint + ".json");
        var installed = false;
        var removals = 0;
        void Add()
        {
            Check(File.Exists(path) && !Directory.EnumerateFiles(directory.FullName, "*.tmp").Any(),
                "Complete recovery record is published before the certificate store changes");
            installed = true;
        }
        void Remove(string thumbprint, string? sha256)
        {
            Check(TemporaryRootTrust.MatchesCertificate(certificate, thumbprint, sha256),
                "Certificate mutation receives the journal identity");
            installed = false;
            removals++;
        }
        try
        {
            _ = new TemporaryRootTrust(certificate, directory.FullName, () => true, Add, Remove);
            throw new Exception("Pre-existing trust should not be adopted or removed.");
        }
        catch (InvalidOperationException)
        {
            Check(!File.Exists(path) && !installed && removals == 0,
                "Pre-existing trust is preserved without creating an ownership record");
        }

        using (var active = new TemporaryRootTrust(certificate, directory.FullName, () => false, Add, Remove))
        {
            var original = File.ReadAllText(path);
            using (RecoveryJournalFile.AcquireLock(Path.Combine(directory.FullName, "certificate-recovery"), "busy"))
            {
                try
                {
                    TemporaryRootTrust.RecoverOrphaned(directory.FullName, (_, _) => false, Remove);
                    throw new InvalidOperationException("Recovery should respect the shared lock.");
                }
                catch (IOException)
                {
                    Check(installed && removals == 0 && File.Exists(path),
                        "Busy certificate journal prevents concurrent recovery");
                }
            }
            try
            {
                _ = new TemporaryRootTrust(certificate, directory.FullName, () => false, Add, Remove);
                throw new Exception("Duplicate journal should block installation.");
            }
            catch (InvalidOperationException)
            {
                Check(File.ReadAllText(path) == original && installed && removals == 0,
                    "A second installation preserves the active certificate and journal");
            }
            File.WriteAllText(path, "null");
            try
            {
                active.Dispose();
                throw new InvalidOperationException("Changed ownership should block cleanup.");
            }
            catch (IOException)
            {
                Check(installed && removals == 0 && File.ReadAllText(path) == "null",
                    "Cleanup preserves a replaced journal and skips certificate removal");
            }
            File.WriteAllText(path, original);
            active.Dispose();
            active.Dispose();
            Check(!installed && removals == 1 && !File.Exists(path), "Owned cleanup is idempotent");
        }

        try
        {
            _ = new TemporaryRootTrust(certificate, directory.FullName, () => false, () =>
            {
                Add();
                throw new IOException("simulated install failure");
            }, (_, _) => throw new IOException("simulated cleanup failure"));
            throw new InvalidOperationException("Expected installation and rollback to fail.");
        }
        catch (AggregateException error)
        {
            Check(error.InnerExceptions.Count == 2 && installed && File.Exists(path),
                "Failed installation and rollback preserve both errors and the recovery record");
        }

        TemporaryRootTrust.RecoverOrphaned(directory.FullName, (_, _) => false, Remove);
        Check(!installed && removals == 2 && !File.Exists(path), "Orphan recovery completes deferred certificate cleanup");

        var shutdownTrust = new TemporaryRootTrust(certificate, directory.FullName, () => installed,
            () => installed = true, (_, _) => throw new IOException("simulated shutdown cleanup failure"));
        try { shutdownTrust.Dispose(); }
        catch (IOException error) when (error.Message == "simulated shutdown cleanup failure") { }
        TemporaryRootTrust.RecoverOrphaned(directory.FullName, (_, _) => true, Remove);
        Check(installed && File.Exists(path) && removals == 2,
            "Failed shutdown retains certificate recovery and recovery leaves a live owner alone");

        var otherCertificate = new string('F', 40);
        var trusted = new HashSet<string> { certificate.Thumbprint, otherCertificate };
        TemporaryRootTrust.RecoverOrphaned(directory.FullName, (_, _) => false, (thumbprint, digest) =>
        {
            trusted.Remove(thumbprint);
            Remove(thumbprint, digest);
        });
        Check(!installed && !File.Exists(path) && removals == 3 && trusted.SetEquals([otherCertificate]),
            "The next opening removes only the certificate recorded by the failed session");
    }
    finally { directory.Delete(recursive: true); }
}

static void TestProxyRecoveryAfterFailedExit()
{
    var directory = Directory.CreateTempSubdirectory();
    try
    {
        var path = Path.Combine(directory.FullName, "proxy.json");
        var server = ProxySettingsBackup.ServerForPort(8123);
        var settings = ProxySettingsRollback.InstalledValues(server);
        var saved = new Dictionary<string, object?>
        {
            ["ProxyServer"] = "original.example:8080", ["ProxyEnable"] = 0,
            ["ProxyOverride"] = "original-only", ["AutoConfigURL"] = "https://example.net/original.pac"
        };
        var backup = new ProxySettingsBackup(123, 456, server,
            saved.Select(item => ProxySavedValue.Capture(item.Key, item.Value)).ToArray()) { SessionId = Guid.NewGuid() };
        backup.Publish(path);
        var failRefresh = true;
        var writes = 0;
        var refreshes = 0;
        void Restore(ProxySettingsBackup record) => ProxySettingsRollback.Restore(record.Server,
            record.Values.ToDictionary(value => value.Name, value => value.ToRegistryValue()),
            name => settings[name], (name, value) => { writes++; settings[name] = value; }, () =>
            {
                refreshes++;
                if (failRefresh) throw new IOException("simulated refresh failure");
            });

        settings["ProxyOverride"] = "third-party-override";
        SystemProxyLease.RecoverOrphaned(path, _ => true, Restore);
        Check(writes == 0 && File.Exists(path), "Proxy recovery leaves a live owner's journal and settings alone");
        try { SystemProxyLease.RecoverOrphaned(path, _ => false, Restore); }
        catch (IOException error) when (error.Message == "simulated refresh failure") { }
        Check(writes > 0 && refreshes == 1 && File.Exists(path) && Equals(settings["ProxyServer"], saved["ProxyServer"]),
            "A failed proxy refresh after restoring registry values retains the recovery journal");

        var completedWrites = writes;
        failRefresh = false;
        SystemProxyLease.RecoverOrphaned(path, _ => false, Restore);
        Check(writes == completedWrites && refreshes == 2 && !File.Exists(path)
            && Equals(settings["ProxyOverride"], "third-party-override"),
            "The next proxy recovery finishes the refresh and preserves a third-party override");

        backup.Publish(path);
        settings["ProxyServer"] = "third-party.example:8080";
        settings["ProxyEnable"] = 1;
        SystemProxyLease.RecoverOrphaned(path, _ => false, Restore);
        Check(writes == completedWrites && refreshes == 2 && !File.Exists(path)
            && Equals(settings["ProxyServer"], "third-party.example:8080") && Equals(settings["ProxyEnable"], 1),
            "A full third-party proxy replacement survives orphan recovery");
    }
    finally { directory.Delete(recursive: true); }
}

static async Task TestCaptureTransitionsAsync()
{
    using var startGate = new ManualResetEventSlim();
    using var stopGate = new ManualResetEventSlim();
    var startEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var stopEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var fake = new CallbackProxyLease(
        () => { startEntered.SetResult(); if (!startGate.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException(); },
        () => { stopEntered.SetResult(); if (!stopGate.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException(); });
    var port = FreePort();
    using var capture = new HttpCaptureService(_ => throw new InvalidOperationException("Unexpected trust setup."), () => fake);

    Check(capture.State == HttpCaptureState.Stopped, "Capture starts in Stopped");
    var start = Task.Run(() => capture.Start(port, decryptHttps: false, systemProxy: true));
    try
    {
        await startEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Check(capture.State == HttpCaptureState.Starting, "Activation reports Starting until the lease is enabled");
        ExpectTransitionRejected(capture.Dispose);
        ExpectTransitionRejected(() => capture.Start(port, false, true));
        Check(capture.State == HttpCaptureState.Starting, "Overlapping operations leave startup intact");
    }
    finally { startGate.Set(); await start; }
    Check(capture.State == HttpCaptureState.Running && capture.Running, "Successful startup reports Running");

    var stop = Task.Run(capture.Dispose);
    try
    {
        await stopEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Check(capture.State == HttpCaptureState.Stopping && capture.Running,
            "Shutdown reports Stopping while restoring the system proxy");
        ExpectTransitionRejected(capture.Dispose);
        ExpectTransitionRejected(() => capture.Start(port, false, true));
        Check(capture.State == HttpCaptureState.Stopping, "Overlapping operations leave shutdown intact");
    }
    finally { stopGate.Set(); await stop; }
    capture.Dispose();
    Check(capture.State == HttpCaptureState.Stopped && !capture.Running, "Completed shutdown is idempotent");
}

static void ExpectTransitionRejected(Action operation)
{
    try { operation(); }
    catch (InvalidOperationException) { return; }
    throw new Exception("Expected overlapping capture operation to be rejected.");
}

static async Task TestCaptureSessionCompletionAsync()
{
    static Guid Begin(string suffix) =>
        ApiTrafficMonitor.BeginExternal("GET", $"http://localhost/{suffix}", "Session test", "");
    static void CloseRequest(HttpCaptureSession.Request request) =>
        ApiTrafficMonitor.Fail(request.Id, "Captura encerrada", request.Clock.ElapsedMilliseconds, "");
    static string Status(HttpCaptureSession.Request request) =>
        ApiTrafficMonitor.Snapshot().Entries.Single(item => item.Id == request.Id).State;

    var session = new HttpCaptureSession();
    var completed = session.Begin(() => Begin("completed"), hasBody: true)!;
    var pending = session.Begin(() => Begin("pending"), hasBody: false)!;
    using var allowCompletion = new ManualResetEventSlim();
    var completionEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var completion = Task.Run(() => session.Update(completed, complete: true, () =>
    {
        completionEntered.TrySetResult();
        if (!allowCompletion.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
        ApiTrafficMonitor.Fail(completed.Id, "Concluída", 0, "");
    }));
    Task? close = null;
    try
    {
        await completionEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        close = Task.Run(() => session.Close(CloseRequest));
    }
    finally
    {
        allowCompletion.Set();
        await completion;
    }
    await close!;
    Check(Status(completed) == "Concluída" && Status(pending) == "Captura encerrada",
        "Shutdown keeps completed requests and closes only pending requests");
    session.Update(pending, complete: true, () => throw new Exception("Late completion must be ignored."));
    session.Update(completed, complete: false, () => throw new Exception("Late progress must be ignored."));
    session.WhileOpen(() => throw new Exception("A late tunnel must not be recorded."));
    Check(session.Begin(() => throw new Exception("A late request must not be recorded."), hasBody: false) is null
        && Status(pending) == "Captura encerrada", "Closed sessions reject new requests, tunnels and late callbacks");

    var next = new HttpCaptureSession();
    var request = next.Begin(() => Begin("next"), hasBody: false)!;
    next.Update(pending, complete: true, () => throw new Exception("Cannot update a different session."));
    next.Update(request, complete: false, () => ApiTrafficMonitor.Fail(request.Id, "Recebendo", 0, ""));
    Check(Status(request) == "Recebendo" && Status(pending) == "Captura encerrada",
        "A restarted capture has an independent request lifecycle");
    try
    {
        next.Update(request, complete: true, () => throw new IOException("simulated history failure"));
        throw new InvalidOperationException("Expected the completion write to fail.");
    }
    catch (IOException)
    {
        next.Close(CloseRequest);
        Check(Status(request) == "Captura encerrada", "A failed completion write can still be closed by shutdown");
    }
}

static async Task TestFlowExportAsync()
{
    var directory = Directory.CreateTempSubdirectory();
    try
    {
        var date = DateTimeOffset.UtcNow;
        var id = ApiTrafficMonitor.BeginExternal("GET", "http://localhost/private-path?token=auth-secret",
            "source-private", "Authorization: Bearer auth-secret\r\n folded-secret\nX-Trace: visible");
        ApiTrafficMonitor.ExternalDetails(id, false, "Set-Cookie: auth-secret", false, 200, 25, 4, "Concluída");
        var entry = ApiTrafficMonitor.Snapshot().Entries.Single(item => item.Id == id) with
        {
            RequestBody = "request-payload-private",
            ResponseBody = "response-payload-private"
        };
        var connection = new NetworkConnection(date, date, "TCPv4", 4, "app-private",
            "127.0.0.1:8443", "192.0.2.8:443", "Established", true);
        var path = Path.Combine(directory.FullName, "flow.json");
        File.WriteAllText(path, "previous export");

        await FlowHistoryExport.WriteAsync(path, [entry], [connection, connection with { Active = false }], includeDetails: false);
        var summary = File.ReadAllText(path);
        using (var document = System.Text.Json.JsonDocument.Parse(summary))
        {
            var root = document.RootElement;
            var counts = root.GetProperty("ConnectionSummary")[0];
            Check(!root.GetProperty("IncludesDetails").GetBoolean() && root.GetProperty("Connections").GetArrayLength() == 0
                && counts.GetProperty("Total").GetInt32() == 2 && counts.GetProperty("Active").GetInt32() == 1
                && root.GetProperty("Http")[0].GetProperty("Status").GetInt32() == 200,
                "Default export retains HTTP status and aggregate connection counts");
        }
        Check(!summary.Contains("private", StringComparison.Ordinal) && !summary.Contains("192.0.2.8", StringComparison.Ordinal),
            "Default export omits URLs, headers, endpoint details, process names and raw bodies");

        await FlowHistoryExport.WriteAsync(path, [entry], [connection], includeDetails: true);
        var details = File.ReadAllText(path);
        Check(details.Contains("private-path") && details.Contains("app-private") && details.Contains("192.0.2.8")
            && details.Contains("Authorization") && details.Contains("X-Trace") && !details.Contains("auth-secret")
            && !details.Contains("folded-secret") && !details.Contains("payload-private"),
            "Detailed export includes opted-in metadata while keeping masked fields and suppressing raw bodies");

        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        try
        {
            await FlowHistoryExport.WriteAsync(path, [entry], [connection], includeDetails: false, canceled.Token);
            throw new InvalidOperationException("Expected canceled history export.");
        }
        catch (OperationCanceledException)
        {
            Check(File.ReadAllText(path) == details, "Canceled export preserves a previous document");
        }

        var blockedPath = Path.Combine(directory.FullName, "blocked.json");
        Directory.CreateDirectory(blockedPath);
        try
        {
            await FlowHistoryExport.WriteAsync(blockedPath, [entry], [connection], includeDetails: false);
            throw new InvalidOperationException("Expected export publication to fail.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Check(Directory.Exists(blockedPath) && !Directory.EnumerateFiles(directory.FullName, "*.tmp").Any(),
                "Failed publication preserves its destination and removes the staged file");
        }
    }
    finally { directory.Delete(recursive: true); }
}

static async Task TestConnectionHistoryAsync()
{
    var time = new SampleTime();
    var first = new NetworkConnection(time.UtcNow, time.UtcNow, "TCPv4", 4, "test", "127.0.0.1:8443",
        "192.0.2.8:443", "Established", true);
    NetworkConnection[] rows = [first];
    var fail = false;
    var monitor = new SystemNetworkMonitor(() => fail ? throw new IOException("sample failed") : rows, time);
    var original = monitor.Refresh().Single();
    rows = [];
    time.UtcNow = time.UtcNow.AddSeconds(1);
    var missed = monitor.Refresh().Single();
    Check(!missed.Active && missed.LastSeen == original.LastSeen, "A missing connection becomes inactive without losing its last observation");
    rows = [first];
    time.UtcNow = time.UtcNow.AddSeconds(1);
    Check(monitor.Refresh().Single().FirstSeen == original.FirstSeen, "Briefly missing connections preserve their first observation");
    time.UtcNow = time.UtcNow.AddSeconds(4);
    Check(monitor.Refresh().Single().FirstSeen == time.UtcNow, "A connection observed after the continuity window starts a new observation");
    var beforeFailure = time.UtcNow;
    time.UtcNow = time.UtcNow.AddSeconds(1);
    fail = true;
    try
    {
        monitor.Refresh();
        throw new InvalidOperationException("Expected sample to fail.");
    }
    catch (IOException)
    {
        fail = false;
        Check(monitor.Refresh().Single().FirstSeen == beforeFailure, "A failed sample preserves connection history");
    }

    rows = Enumerable.Range(0, SystemNetworkMonitor.Limit)
        .Select(index => first with { Local = $"127.0.0.1:{9000 + index}" }).ToArray();
    var bounded = monitor.Refresh();
    Check(bounded.Length == SystemNetworkMonitor.Limit && bounded.All(row => row.Active),
        "Connection history evicts inactive rows before observed rows at its limit");

    using var allowRead = new ManualResetEventSlim();
    var readEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var readCount = 0;
    var concurrent = new SystemNetworkMonitor(() =>
    {
        if (Interlocked.Increment(ref readCount) != 1) return [];
        readEntered.SetResult();
        if (!allowRead.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
        return [first];
    }, time);
    var sampling = Task.Run(concurrent.Refresh);
    try
    {
        await readEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Run(concurrent.Clear).WaitAsync(TimeSpan.FromSeconds(5));
    }
    finally { allowRead.Set(); }
    Check((await sampling).Length == 0 && concurrent.Refresh().Length == 0,
        "Clearing while a sample is in progress discards stale history without waiting for native reads");

    var view = new ConnectionViewState();
    var generation = view.Generation;
    Check(view.Publish(generation, [original]), "Live connections accept new samples");
    view.SetPaused(true);
    Check(!view.Publish(generation, [missed]) && view.Visible.Single() == original,
        "Paused view stays frozen while collecting new samples");
    view.SetPaused(false);
    Check(view.Visible.Single() == missed, "Resuming immediately shows the latest sample");
    view.SetPaused(true);
    view.Clear();
    Check(!view.Publish(generation, [original]) && view.Visible.Length == 0,
        "Clearing a paused view rejects in-flight results from the old generation");
}

static void TestFlowFilters()
{
    var date = DateTimeOffset.UtcNow;
    ApiTrafficEntry Entry(string state, int? status, string method = "GET", string path = "/ready") =>
        new(Guid.NewGuid(), date, "Proxy local", method, "http://localhost" + path, state, status,
            0, 0, "", "", "", "", "");
    var waiting = Entry("Pendente", null);
    var receiving = Entry("Recebendo", 200);
    var successful = Entry("Concluída", 302, "POST", "/tasks");
    var resultError = Entry("Erro HTTP", 404);
    var timeout = Entry("Timeout", null);
    var transportError = Entry("Falha", 200);
    var canceled = Entry("Cancelada", null);
    var shutDown = Entry("Captura encerrada", 200);
    var tunnel = Entry("Túnel solicitado", null);
    ApiTrafficEntry[] entries = [waiting, receiving, successful, resultError, timeout, transportError, canceled, shutDown, tunnel];

    Check(FlowHistoryFilter.Http(entries, "", FlowHttpFilter.InProgress).SequenceEqual(new[] { waiting, receiving })
        && entries.Count(FlowHistoryFilter.IsInProgress) == 2, "In-progress filter and count include receiving responses");
    Check(FlowHistoryFilter.Http(entries, "", FlowHttpFilter.Success).SequenceEqual(new[] { successful }),
        "A 2xx status does not count as success for incomplete or failed captures");
    Check(FlowHistoryFilter.Http(entries, "", FlowHttpFilter.Errors).SequenceEqual(new[] { resultError, timeout, transportError }),
        "Error filter includes HTTP errors, timeouts and request failures");
    Check(FlowHistoryFilter.Http(entries, "", FlowHttpFilter.Interrupted).SequenceEqual(new[] { canceled, shutDown }),
        "Interrupted filter includes both canceled requests and ended captures");
    Check(FlowHistoryFilter.Http(entries, "  TASKS  post 302 ", FlowHttpFilter.Success).SequenceEqual(new[] { successful })
        && FlowHistoryFilter.Http(entries, "post 404", FlowHttpFilter.All).Length == 0
        && FlowHistoryFilter.Http(entries, "   ", FlowHttpFilter.All).SequenceEqual(entries),
        "HTTP search matches all terms across fields and preserves empty-query results");

    var connection = new NetworkConnection(date, date, "TCPv4", 637, "LocalDev",
        "127.0.0.1:5000", "192.0.2.8:443", "Established", true);
    Check(FlowHistoryFilter.Connections([connection, connection with { Pid = 82 }], "637 tcpV4 192.0.2.8")
            .SequenceEqual(new[] { connection })
        && FlowHistoryFilter.Connections([connection], "LocalDev UDP").Length == 0,
        "Connection search combines PID, protocol, endpoint and process terms");
}

static byte[] PcapngSection() => Convert.FromHexString("0A0D0D0A1C0000004D3C2B1A01000000FFFFFFFFFFFFFFFF1C000000");

static void TestPcapngValidation()
{
    var directory = Directory.CreateTempSubdirectory();
    try
    {
        var path = Path.Combine(directory.FullName, "test.pcapng");
        var bigEndian = Convert.FromHexString("0A0D0D0A0000001C1A2B3C4D00010000FFFFFFFFFFFFFFFF0000001C");
        var interfaceBlock = Convert.FromHexString("0000000100000014000100000000FFFF00000014");
        File.WriteAllBytes(path, [.. PcapngSection(), .. bigEndian, .. interfaceBlock]);
        PacketCaptureService.ValidatePcapng(path, CancellationToken.None);
        Check(true, "PCAPNG validates multiple sections with different byte orders");

        foreach (var (label, data) in new (string, byte[])[]
        {
            ("missing section header", interfaceBlock),
            ("partial trailing block", [.. PcapngSection(), .. bigEndian, .. interfaceBlock[..^1]]),
            ("wrong trailing block length", [.. PcapngSection(), .. bigEndian, .. interfaceBlock[..^1], 0x18]),
            ("invalid byte-order marker", [.. PcapngSection()[..8], 0, 0, 0, 0, .. PcapngSection()[12..]])
        })
        {
            File.WriteAllBytes(path, data);
            try
            {
                PacketCaptureService.ValidatePcapng(path, CancellationToken.None);
                throw new InvalidOperationException("Expected invalid PCAPNG to fail.");
            }
            catch (InvalidDataException)
            {
                Check(true, $"PCAPNG validation rejects {label}");
            }
        }
    }
    finally { directory.Delete(recursive: true); }
}

static PacketCaptureService CreatePacketCapture(Func<string[], CancellationToken, Task> run,
    Func<bool> isAdministrator, string lockPath)
{
    string? activePath = null;
    return new PacketCaptureService(async (args, cancellation) =>
    {
        await run(args, cancellation);
        if (args[0] == "start") activePath = args[^1];
        if (args[0] == "stop") activePath = null;
    }, isAdministrator, () => activePath, lockPath);
}

static async Task TestPacketCaptureRecoveryAsync()
{
    var directory = Directory.CreateTempSubdirectory();
    try
    {
        var etl = Path.Combine(directory.FullName, "capture.etl");
        var existing = Path.ChangeExtension(etl, ".pcapng");
        File.WriteAllText(existing, "previous");
        var commands = new List<string>();
        var failStop = true;
        var convertAttempts = 0;
        var stopEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = CreatePacketCapture(async (args, _) =>
        {
            commands.Add(args[0]);
            switch (args[0])
            {
                case "start":
                    File.WriteAllText(etl, "synthetic ETL");
                    break;
                case "stop":
                    if (failStop) throw new IOException("simulated stop failure");
                    stopEntered.SetResult();
                    await releaseStop.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    break;
                case "etl2pcap":
                    if (++convertAttempts <= 2)
                    {
                        File.WriteAllText(args[^1], "partial");
                        if (convertAttempts == 1) throw new TimeoutException("simulated deadline");
                        throw new IOException("simulated conversion failure");
                    }
                    if (convertAttempts == 4) File.WriteAllBytes(args[^1], PcapngSection()[..^1]);
                    if (convertAttempts > 4) File.WriteAllBytes(args[^1], PcapngSection());
                    break;
            }
        }, () => true, Path.Combine(directory.FullName, "capture"));

        var denied = CreatePacketCapture((_, _) => throw new Exception("Command must not run without privilege."), () => false, Path.Combine(directory.FullName, "capture"));
        try
        {
            await denied.StartAsync(etl);
            throw new Exception("Expected privilege validation.");
        }
        catch (InvalidOperationException)
        {
            Check(denied.FilePath is null, "Packet capture validates privileges before invoking the command");
        }

        await service.StartAsync(etl);
        await ExpectIoAsync(service.StopAsync, "simulated stop failure");
        Check(service.Running && !service.ConversionPending && commands.SequenceEqual(new[] { "start", "stop" }),
            "A failed stop leaves the capture active without attempting conversion");

        failStop = false;
        var stop = service.StopAsync();
        await stopEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            await service.StartAsync(etl);
            throw new Exception("Expected overlapping start to be rejected.");
        }
        catch (InvalidOperationException) { }
        finally { releaseStop.SetResult(); }
        try
        {
            await stop;
            throw new InvalidOperationException("Expected the conversion deadline to expire.");
        }
        catch (TimeoutException)
        {
            Check(service.ConversionPending && File.Exists(etl)
                && !Directory.EnumerateFiles(directory.FullName, ".pktmon-*.pcapng").Any(),
                "Conversion timeout preserves the ETL and leaves only conversion pending");
        }
        await ExpectIoAsync(service.StopAsync, "simulated conversion failure");
        Check(!service.Running && service.ConversionPending && File.Exists(etl) && File.ReadAllText(existing) == "previous"
            && !Directory.EnumerateFiles(directory.FullName, ".pktmon-*.pcapng").Any(),
            "Conversion failure preserves the ETL and existing export and removes partial output");
        await ExpectIoAsync(service.StopAsync, "O Pktmon não gerou um arquivo PCAPNG.");
        Check(service.ConversionPending, "Successful command without output still leaves conversion pending");
        try
        {
            await service.StopAsync();
            throw new InvalidOperationException("Expected invalid converter output.");
        }
        catch (InvalidDataException)
        {
            Check(service.ConversionPending && File.Exists(etl) && File.ReadAllText(existing) == "previous"
                && !Directory.EnumerateFiles(directory.FullName, ".pktmon-*.pcapng").Any(),
                "Invalid converter output preserves ETL and the previous export");
        }
        var saved = await service.StopAsync();
        Check(!service.ConversionPending && saved != existing && File.ReadAllBytes(saved).SequenceEqual(PcapngSection())
            && File.ReadAllText(existing) == "previous" && File.Exists(etl) && commands.Count(command => command == "stop") == 2,
            "Conversion retry publishes output without stopping another capture or overwriting existing files");

        using var diagnostic = new StringReader(new string('a', 30_000));
        var preview = await PacketCaptureService.ReadDiagnosticAsync(diagnostic);
        Check(preview.Length < 4200 && preview.Contains("saída limitada") && diagnostic.Peek() == -1,
            "Diagnostic output is bounded while the full stream is drained");
    }
    finally { directory.Delete(recursive: true); }

    static async Task ExpectIoAsync(Func<Task<string>> action, string message)
    {
        try
        {
            await action();
            throw new InvalidOperationException("Expected packet operation to fail.");
        }
        catch (IOException error) when (error.Message == message) { }
    }
}

static async Task TestPacketRecoveryAcrossOpeningsAsync()
{
    var directory = Directory.CreateTempSubdirectory();
    var lockPath = Path.Combine(directory.FullName, "capture");
    var recovery = lockPath + "-recovery";
    var activeRecord = Path.Combine(recovery, "active.json");
    var etl = Path.Combine(directory.FullName, "capture.etl");
    var thirdPartyEtl = Path.Combine(directory.FullName, "third-party.etl");
    var previousExport = Path.ChangeExtension(etl, ".pcapng");
    string? activePath = null;
    var stopCalls = 0;
    var failStart = true;
    var failStop = true;
    Task Run(string[] command, CancellationToken cancellation)
    {
        switch (command[0])
        {
            case "start":
                Check(File.Exists(activeRecord), "Pktmon start has a durable recovery record before changing capture state");
                activePath = command[^1];
                File.WriteAllText(activePath, "synthetic ETL");
                if (failStart) throw new TimeoutException("start confirmation lost");
                break;
            case "stop":
                Check(activePath == etl, "Recovery only sends stop for the recorded ETL");
                stopCalls++;
                if (failStop) throw new TimeoutException("stop confirmation lost");
                activePath = null;
                break;
            case "etl2pcap":
                File.WriteAllBytes(command[^1], PcapngSection());
                break;
        }
        return Task.CompletedTask;
    }

    PacketCaptureService Open(Func<bool> administrator) => new(Run, administrator, () => activePath, lockPath);
    var first = Open(() => true);
    try
    {
        File.WriteAllText(previousExport, "previous export");
        try { await first.StartAsync(etl); }
        catch (TimeoutException error) when (error.Message == "start confirmation lost") { }
        Check(first.Running && File.Exists(activeRecord), "An uncertain start keeps the recovery record and capture ownership");
        try { await first.StopForExitAsync(); }
        catch (TimeoutException error) when (error.Message == "stop confirmation lost") { }
        Check(stopCalls == 1 && File.Exists(activeRecord), "Failed stop on exit leaves a durable pending capture");
        first.LeavePendingForExit();

        try { await Open(() => false).RecoverPendingAsync(); }
        catch (IOException error) when (error.Message.Contains("administrador", StringComparison.Ordinal)) { }
        Check(stopCalls == 1 && File.Exists(activeRecord), "Recovery without elevation keeps the record and never runs stop");

        var reopened = Open(() => true);
        failStop = false;
        await reopened.RecoverPendingAsync(loadConversion: false);
        Check(stopCalls == 2 && activePath is null && !File.Exists(activeRecord),
            "Startup retries stopping the owned trace and records that only conversion is pending");

        var pending = Directory.GetFiles(recovery, "conversion-*.json").Single();
        var id = Path.GetFileNameWithoutExtension(pending)["conversion-".Length..];
        var partial = Path.Combine(directory.FullName, $".pktmon-{id}.pcapng");
        File.WriteAllText(partial, "interrupted conversion");
        await reopened.RecoverPendingAsync();
        Check(reopened.ConversionPending && reopened.FilePath == etl,
            "Reopening the panel restores the ETL queued for conversion");
        var converted = await reopened.StopAsync();
        Check(stopCalls == 2 && !File.Exists(pending) && !File.Exists(partial)
            && File.ReadAllText(etl) == "synthetic ETL" && File.ReadAllText(previousExport) == "previous export"
            && File.ReadAllBytes(converted).SequenceEqual(PcapngSection()),
            "Resumed conversion removes its partial output and preserves the previous export and source ETL");

        var secondEtl = Path.Combine(directory.FullName, "second.etl");
        failStart = false;
        await first.StartAsync(secondEtl);
        first.LeavePendingForExit();
        activePath = string.Empty;
        try { await reopened.RecoverPendingAsync(); }
        catch (IOException error) when (error.Message.Contains("propriedade", StringComparison.Ordinal)) { }
        Check(stopCalls == 2 && File.Exists(activeRecord), "An unidentified trace is left alone with the journal pending");

        activePath = thirdPartyEtl;
        File.WriteAllText(thirdPartyEtl, "third-party capture");
        var corruptRecord = Path.Combine(recovery, "conversion-00000000000000000000000000000001.json");
        File.WriteAllText(corruptRecord, "{invalid journal");
        await reopened.RecoverPendingAsync();
        Check(stopCalls == 2 && activePath == thirdPartyEtl && File.ReadAllText(thirdPartyEtl) == "third-party capture"
            && reopened.ConversionPending && reopened.FilePath == secondEtl,
            "Recovery leaves a replacement capture from a third party untouched and resumes the old ETL");
        Check(File.ReadAllText(corruptRecord) == "{invalid journal",
            "An unreadable conversion record survives without blocking a valid pending capture");
    }
    finally
    {
        first.LeavePendingForExit();
        directory.Delete(recursive: true);
    }
}

static async Task TestConvertExistingEtlAsync()
{
    var directory = Directory.CreateTempSubdirectory();
    try
    {
        var etl = Path.Combine(directory.FullName, "previous capture.ETL");
        var other = Path.Combine(directory.FullName, "other.etl");
        File.WriteAllText(etl, "synthetic ETL");
        File.WriteAllText(other, "other capture");
        var calls = new List<string[]>();
        var service = CreatePacketCapture((args, _) =>
        {
            calls.Add(args);
            if (args[0] != "etl2pcap") throw new Exception("Offline conversion must never change capture state.");
            if (calls.Count == 1 || args[1] == other) throw new IOException("simulated conversion failure");
            File.WriteAllBytes(args[^1], PcapngSection());
            return Task.CompletedTask;
        }, () => throw new Exception("Offline conversion must not require capture privileges."), Path.Combine(directory.FullName, "capture"));

        try
        {
            await service.ConvertExistingAsync(Path.ChangeExtension(etl, ".txt"), CancellationToken.None);
            throw new InvalidOperationException("Invalid file should be rejected.");
        }
        catch (IOException error) when (error.Message == "Selecione um arquivo ETL existente.")
        {
            Check(calls.Count == 0 && !service.ConversionPending, "Missing or invalid ETL is rejected before conversion");
        }

        try
        {
            await service.ConvertExistingAsync(etl, CancellationToken.None);
            throw new InvalidOperationException("Expected conversion failure.");
        }
        catch (IOException error) when (error.Message == "simulated conversion failure")
        {
            Check(service.ConversionPending && !service.Running && service.FilePath == etl && calls[0][1] == etl,
                "An imported ETL is retained after failure without starting or stopping capture");
        }
        try
        {
            await service.ConvertExistingAsync(other, CancellationToken.None);
            throw new Exception("A pending ETL should block another selection.");
        }
        catch (InvalidOperationException)
        {
            Check(calls.Count == 1 && service.FilePath == etl, "Another selection cannot replace the pending ETL");
        }

        var saved = await service.StopAsync();
        Check(!service.ConversionPending && File.ReadAllBytes(saved).SequenceEqual(PcapngSection()) && File.ReadAllText(etl) == "synthetic ETL"
            && calls.Count == 2 && calls.All(args => args[0] == "etl2pcap" && args[1] == etl),
            "Retry converts the original ETL without any capture command or source mutation");

        try
        {
            await service.ConvertExistingAsync(other, CancellationToken.None);
            throw new InvalidOperationException("Expected conversion failure.");
        }
        catch (IOException error) when (error.Message == "simulated conversion failure")
        {
            Check(service.DeferConversion() == other && !service.ConversionPending && File.ReadAllText(other) == "other capture",
                "Deferring releases the selection and preserves the ETL");
        }
    }
    finally { directory.Delete(recursive: true); }
}

static async Task TestPacketConversionCancellationAsync()
{
    var directory = Directory.CreateTempSubdirectory();
    try
    {
        var etl = Path.Combine(directory.FullName, "capture.etl");
        var stopped = 0;
        var conversions = 0;
        var converting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = CreatePacketCapture(async (args, token) =>
        {
            if (args[0] == "start") File.WriteAllText(etl, "synthetic ETL");
            else if (args[0] == "stop")
            {
                Check(!token.CanBeCanceled, "Stopping capture is independent of conversion cancellation");
                stopped++;
            }
            else if (args[0] == "etl2pcap")
            {
                File.WriteAllBytes(args[^1], PcapngSection());
                if (++conversions == 1)
                {
                    converting.SetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
            }
        }, () => true, Path.Combine(directory.FullName, "capture"));
        await service.StartAsync(etl);

        using var skipped = new CancellationTokenSource();
        skipped.Cancel();
        try
        {
            await service.StopAsync(skipped.Token);
            throw new InvalidOperationException("Expected conversion to be skipped.");
        }
        catch (OperationCanceledException)
        {
            Check(stopped == 1 && conversions == 0 && service.ConversionPending, "Cancellation before conversion still stops capture");
        }

        using var active = new CancellationTokenSource();
        var convertingTask = service.StopAsync(active.Token);
        await converting.Task.WaitAsync(TimeSpan.FromSeconds(10));
        active.Cancel();
        try
        {
            await convertingTask.WaitAsync(TimeSpan.FromSeconds(10));
            throw new InvalidOperationException("Expected active conversion to be canceled.");
        }
        catch (OperationCanceledException)
        {
            Check(service.ConversionPending && File.Exists(etl)
                && !Directory.EnumerateFiles(directory.FullName, "*.pcapng").Any(),
                "Canceling active conversion preserves ETL and clears partial output");
        }

        var saved = await service.StopAsync();
        Check(File.Exists(saved) && stopped == 1 && conversions == 2 && !service.ConversionPending,
            "Canceling conversion allows a successful retry without a second stop");
    }
    finally { directory.Delete(recursive: true); }
}

static async Task TestPacketCaptureOwnershipAsync()
{
    var directory = Directory.CreateTempSubdirectory();
    try
    {
        var lockPath = Path.Combine(directory.FullName, "capture");
        var existing = Path.Combine(directory.FullName, "existing.etl");
        var firstPath = Path.Combine(directory.FullName, "first.etl");
        var secondPath = Path.Combine(directory.FullName, "second.etl");
        File.WriteAllText(existing, "previous capture");
        var failStart = true;
        var failStop = true;
        var firstCommands = 0;
        var secondCommands = 0;
        var first = CreatePacketCapture((args, _) =>
        {
            firstCommands++;
            if (args[0] == "start" && failStart) throw new IOException("simulated start failure");
            if (args[0] == "stop" && failStop) throw new IOException("simulated stop failure");
            return Task.CompletedTask;
        }, () => true, lockPath);
        var second = CreatePacketCapture((args, _) =>
        {
            secondCommands++;
            if (args[0] == "etl2pcap") File.WriteAllBytes(args[^1], PcapngSection());
            return Task.CompletedTask;
        }, () => true, lockPath);

        await ExpectIo(() => first.StartAsync(existing));
        await ExpectIo(() => first.StartAsync(Path.ChangeExtension(existing, ".txt")));
        Check(firstCommands == 0 && File.ReadAllText(existing) == "previous capture",
            "An existing ETL or invalid extension is rejected before Pktmon runs");
        await ExpectIo(() => first.StartAsync(firstPath));
        using (RecoveryJournalFile.AcquireLock(lockPath, "busy"))
            Check(!first.Running && first.FilePath is null, "Start failure releases ownership");

        failStart = false;
        await first.StartAsync(firstPath);
        await ExpectIo(() => second.StartAsync(secondPath));
        await ExpectIo(first.StopAsync);
        await ExpectIo(() => second.StartAsync(secondPath));
        Check(first.Running && secondCommands == 0, "A competing instance remains blocked until a successful stop");

        failStop = false;
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        try { await first.StopAsync(canceled.Token); }
        catch (OperationCanceledException) { }
        await second.StartAsync(secondPath);
        await second.StopAsync();
        Check(first.ConversionPending && !second.Running && secondCommands == 3,
            "A stopped capture releases ownership even with conversion pending");
    }
    finally { directory.Delete(recursive: true); }

    static async Task ExpectIo(Func<Task> action)
    {
        try { await action(); }
        catch (IOException) { return; }
        throw new InvalidOperationException("Expected the packet command to fail.");
    }
}

static async Task TestPacketCommandDeadlineAsync()
{
    var directory = Directory.CreateTempSubdirectory();
    try
    {
        var marker = Path.Combine(directory.FullName, "child.txt");
        ProcessStartInfo Probe(string mode)
        {
            var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Test executable unavailable.");
            var info = new ProcessStartInfo(executable)
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
            };
            if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                info.ArgumentList.Add(System.Reflection.Assembly.GetExecutingAssembly().Location);
            info.ArgumentList.Add("--packet-process-probe");
            info.ArgumentList.Add(mode);
            info.ArgumentList.Add(marker);
            return info;
        }

        var result = await PacketCaptureService.RunDiagnosticProcessAsync(Probe("complete"), TimeSpan.FromSeconds(15));
        Check(result.ExitCode == 7 && result.Output.StartsWith("aaaa") && result.Error.StartsWith("bbbb")
            && result.Output.Contains("saída limitada") && result.Error.Contains("saída limitada"),
            "Packet command drains both pipes and reports the exit code with bounded diagnostics");

        try
        {
            await PacketCaptureService.RunDiagnosticProcessAsync(Probe("hang"), TimeSpan.FromSeconds(4));
            throw new InvalidOperationException("Expected the test process to time out.");
        }
        catch (TimeoutException)
        {
            var identity = File.ReadAllText(marker).Split(' ');
            Check(!ProcessIdentity.IsRunning(int.Parse(identity[0]), long.Parse(identity[1])),
                "A timed-out conversion command terminates its own child process before returning");
        }

        File.Delete(marker);
        using var cancellation = new CancellationTokenSource();
        var pending = PacketCaptureService.RunDiagnosticProcessAsync(Probe("hang"), TimeSpan.FromSeconds(15), cancellation.Token);
        using var readiness = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!File.Exists(marker) || new FileInfo(marker).Length == 0)
            await Task.Delay(10, readiness.Token);
        cancellation.Cancel();
        try
        {
            await pending.WaitAsync(TimeSpan.FromSeconds(10));
            throw new InvalidOperationException("Expected user cancellation.");
        }
        catch (OperationCanceledException error) when (error.CancellationToken == cancellation.Token)
        {
            var identity = File.ReadAllText(marker).Split(' ');
            Check(!ProcessIdentity.IsRunning(int.Parse(identity[0]), long.Parse(identity[1])),
                "User cancellation shuts down the converter and surfaces the caller's cancellation");
        }
    }
    finally { directory.Delete(recursive: true); }
}

static void TestWindowsNetworkTables()
{
    var calls = 0;
    var bytes = SystemNetworkMonitor.ReadTable((IntPtr pointer, ref int size) =>
    {
        calls++;
        if (pointer == IntPtr.Zero) { size = 4; return 122; }
        if (size == 4) { size = 64; return 122; }
        size = 8;
        System.Runtime.InteropServices.Marshal.Copy(new byte[] { 0, 0, 0, 0, 1, 2, 3, 4 }, 0, pointer, size);
        return 0;
    });
    Check(calls == 3 && bytes.SequenceEqual(new byte[] { 0, 0, 0, 0, 1, 2, 3, 4 }),
        "Network table retries after growth and copies only the returned size");

    calls = 0;
    try
    {
        SystemNetworkMonitor.ReadTable((IntPtr _, ref int size) => { calls++; size += 4; return 122; });
        throw new InvalidOperationException("Expected retry limit.");
    }
    catch (IOException) { Check(calls == 6, "Continuously changing tables have bounded retries"); }

    foreach (var badSize in new[] { 3, 64 * 1024 * 1024 + 1 })
    {
        try
        {
            SystemNetworkMonitor.ReadTable((IntPtr pointer, ref int size) =>
            {
                if (pointer != IntPtr.Zero) throw new Exception("Invalid table size must not be allocated.");
                size = badSize;
                return 122;
            });
            throw new InvalidOperationException("Expected table size validation.");
        }
        catch (InvalidDataException) { Check(true, $"Invalid advertised table size is rejected ({badSize})"); }
    }

    try
    {
        SystemNetworkMonitor.ReadTable((IntPtr pointer, ref int size) =>
        {
            size = pointer == IntPtr.Zero ? 4 : 8;
            return pointer == IntPtr.Zero ? 122u : 0u;
        });
        throw new InvalidOperationException("Expected returned size validation.");
    }
    catch (InvalidDataException) { Check(true, "Reported success cannot read beyond the allocated buffer"); }

    var now = DateTimeOffset.UtcNow;
    foreach (var tcp in new[] { true, false })
    foreach (var ipv6 in new[] { false, true })
    {
        var data = new byte[4 + (tcp ? ipv6 ? 56 : 24 : ipv6 ? 28 : 12)];
        BitConverter.GetBytes(1).CopyTo(data, 0);
        var address = ipv6 ? IPAddress.IPv6Loopback : IPAddress.Loopback;
        address.GetAddressBytes().CopyTo(data, 4 + (tcp && !ipv6 ? 4 : 0));
        data[4 + (ipv6 ? 20 : tcp ? 8 : 4) + 1] = 80;
        BitConverter.GetBytes(42).CopyTo(data, 4 + (tcp ? ipv6 ? 52 : 20 : ipv6 ? 24 : 8));
        var rows = new List<NetworkConnection>();
        SystemNetworkMonitor.AppendTable(data, tcp, ipv6, _ => "fixture", now, rows);
        var row = rows.Single();
        Check(row.Pid == 42 && row.Process == "fixture" && row.LastSeen == now
            && row.Local == (ipv6 ? "[::1]:80" : "127.0.0.1:80"),
            $"Network table reads {row.Protocol} metadata correctly");
        try
        {
            SystemNetworkMonitor.AppendTable(data[..^1], tcp, ipv6, _ => throw new Exception("Invalid table must not resolve a PID."), now, rows);
            throw new InvalidOperationException("Expected truncated table to fail.");
        }
        catch (InvalidDataException) { Check(rows.Count == 1, $"Network table rejects truncated {row.Protocol} rows"); }
    }
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static void TestNativeRegistryRollback()
{
    const string expanded = "%TEMP%/local-test.pac";
    const string originalServer = "original.example:8080";
    const string otherServer = "external.example:8081";
    var path = $@"Software\MaestriniDev-Validation-{Guid.NewGuid():N}";
    try
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(path)
            ?? throw new InvalidOperationException("Could not create the isolated test registry key.");
        key.SetValue("ProxyServer", originalServer, Microsoft.Win32.RegistryValueKind.String);
        key.SetValue("ProxyEnable", 0, Microsoft.Win32.RegistryValueKind.DWord);
        key.SetValue("AutoConfigURL", expanded, Microsoft.Win32.RegistryValueKind.ExpandString);

        var server = ProxySettingsBackup.ServerForPort(8123);
        var installed = ProxySettingsRollback.InstalledValues(server);
        var saved = SystemProxyLease.ReadSettings(key, installed.Keys);
        Check(Equals(saved.Single(value => value.Name == "AutoConfigURL").ToRegistryValue(), new ProxyExpandableString(expanded))
            && !saved.Single(value => value.Name == "ProxyOverride").Exists, "Native registry captures the original expandable and absent values");

        var backup = new ProxySettingsBackup(Environment.ProcessId, DateTime.UtcNow.Ticks, server, saved);
        key.SetValue("ProxyServer", server);
        key.SetValue("ProxyEnable", 1);
        key.SetValue("ProxyOverride", "<-loopback>");
        key.DeleteValue("AutoConfigURL");

        var refreshes = 0;
        SystemProxyLease.RestoreSettings(key, backup, () => refreshes++);
        Check(Equals(key.GetValue("ProxyServer"), originalServer) && Equals(key.GetValue("ProxyEnable"), 0)
            && key.GetValueKind("ProxyEnable") == Microsoft.Win32.RegistryValueKind.DWord
            && key.GetValue("ProxyOverride") is null && refreshes == 1, "Native registry restores previous values and removes values that were absent");
        Check(key.GetValueKind("AutoConfigURL") == Microsoft.Win32.RegistryValueKind.ExpandString
            && Equals(key.GetValue("AutoConfigURL", null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames), expanded),
            "Native registry restores REG_EXPAND_SZ without expanding the stored text");

        key.SetValue("ProxyServer", otherServer);
        key.SetValue("ProxyEnable", 1);
        SystemProxyLease.RestoreSettings(key, backup, () => refreshes++);
        Check(Equals(key.GetValue("ProxyServer"), otherServer) && Equals(key.GetValue("ProxyEnable"), 1) && refreshes == 1,
            "Native registry rollback preserves a proxy chosen externally");
    }
    finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false); }
}

static void TestNativeNetworkTables()
{
    using var tcp = new TcpListener(IPAddress.Loopback, 0);
    tcp.Start();
    using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
    var udpEndpoint = udp.Client.LocalEndPoint!.ToString();
    var network = new SystemNetworkMonitor();
    var connections = network.Refresh();
    Check(connections.Any(row => row.Pid == Environment.ProcessId && row.Protocol == "TCPv4"
        && row.Local == tcp.LocalEndpoint.ToString()), "Native table reports the local TCP IPv4 endpoint and PID");
    Check(connections.Any(row => row.Pid == Environment.ProcessId && row.Protocol == "UDPv4"
        && row.Local == udpEndpoint), "Native table reports the local UDP IPv4 endpoint and PID");

    if (Socket.OSSupportsIPv6)
    {
        using var tcp6 = new TcpListener(IPAddress.IPv6Loopback, 0);
        tcp6.Start();
        using var udp6 = new UdpClient(new IPEndPoint(IPAddress.IPv6Loopback, 0));
        connections = network.Refresh();
        Check(connections.Any(row => row.Pid == Environment.ProcessId && row.Protocol == "TCPv6"
            && row.Local == tcp6.LocalEndpoint.ToString()), "Native table reports the local TCP IPv6 endpoint and PID");
        Check(connections.Any(row => row.Pid == Environment.ProcessId && row.Protocol == "UDPv6"
            && row.Local == udp6.Client.LocalEndPoint!.ToString()), "Native table reports the local UDP IPv6 endpoint and PID");
    }

    udp.Dispose();
    Check(network.Refresh().Any(row => row.Pid == Environment.ProcessId && row.Protocol == "UDPv4"
        && row.Local == udpEndpoint && !row.Active), "Native sample marks a closed endpoint unobserved");
    network.Clear();
    Check(!network.Refresh().Any(row => row.Pid == Environment.ProcessId && row.Protocol == "UDPv4"
        && row.Local == udpEndpoint), "Clearing history removes the closed endpoint");
}

static async Task TestLoopbackForwardingAsync(TcpListener origin, HttpClient client)
{
    var originPort = ((IPEndPoint)origin.LocalEndpoint).Port;
    async Task<string> RoundTrip(string responseBody, bool chunked = false)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serve = Task.Run(async () =>
        {
            using var connection = await origin.AcceptTcpClientAsync(budget.Token);
            using var stream = connection.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, false, leaveOpen: true);
            string? line;
            while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(budget.Token))) { }
            var payload = chunked ? $"{Encoding.UTF8.GetByteCount(responseBody):X}\r\n{responseBody}\r\n0\r\n\r\n" : responseBody;
            var framing = chunked ? "Transfer-Encoding: chunked" : $"Content-Length: {Encoding.UTF8.GetByteCount(responseBody)}";
            await stream.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nSet-Cookie: secret=value\r\n{framing}\r\nConnection: close\r\n\r\n{payload}"));
        });
        var endpoint = $"/test/{Guid.NewGuid():N}";
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{originPort}{endpoint}?token=private&visible=yes");
        request.Headers.Add("Authorization", "Bearer private");
        using var response = await client.SendAsync(request, budget.Token);
        var body = await response.Content.ReadAsStringAsync();
        await serve;
        while (!ApiTrafficMonitor.Snapshot().Entries.Any(item => item.Url.Contains(endpoint, StringComparison.Ordinal) && item.State == "Concluída"))
            await Task.Delay(10, budget.Token);
        return body;
    }
    Check(await RoundTrip("{\"ok\":true}") == "{\"ok\":true}", "HTTP response forwarded intact");
    var entry = ApiTrafficMonitor.Snapshot().Entries.First(x => x.Method == "GET");
    Check(entry.Status == 200 && entry.State == "Concluída" && entry.ResponseBody.Contains("corpo omitido"), "HTTP status recorded and body omitted");
    Check(!entry.RequestHeaders.Contains("private") && !entry.Url.Contains("private") && !entry.ResponseHeaders.Contains("secret=value"), "Authorization, URL token and cookie masked");
    var large = new string('a', 100_000);
    Check(await RoundTrip(large) == large, "Large body forwarded without truncation");
    Check(ApiTrafficMonitor.Snapshot().Entries.First().ResponseBody.Contains("corpo omitido"), "Large response body omitted from history");
    Check(await RoundTrip("{\"stream\":true}", chunked: true) == "{\"stream\":true}", "Chunked response forwarded intact");
}

var validateLocal = args.Contains("--validate-local");
if (validateLocal || args.Contains("--shutdown-retry"))
{
    var fakeLease = new RetryProxyLease();
    var capturePort = FreePort();
    using var retryCapture = new HttpCaptureService(_ => throw new InvalidOperationException("Unexpected trust setup."),
        () => fakeLease);
    retryCapture.Start(capturePort, decryptHttps: false, systemProxy: true);
    try
    {
        retryCapture.Dispose();
        throw new InvalidOperationException("Expected simulated recovery failure.");
    }
    catch (IOException error) when (error.Message == RetryProxyLease.Failure)
    {
        Check(retryCapture.CleanupPending && retryCapture.Running,
            "A failed restore exposes pending cleanup and keeps the listener available");
    }

    try
    {
        retryCapture.Start(capturePort, decryptHttps: false, systemProxy: true);
        throw new Exception("Start should reject a pending shutdown.");
    }
    catch (InvalidOperationException)
    {
        Check(retryCapture.CleanupPending && fakeLease.Attempts == 1, "Pending cleanup prevents an overlapping start");
    }
    retryCapture.Dispose();
    Check(!retryCapture.CleanupPending && !retryCapture.Running && fakeLease.Attempts == 2,
        "Retry restores the proxy and stops the listener");
    using var probe = new TcpListener(IPAddress.Loopback, capturePort);
    probe.Start();
    Check(true, "Retry releases the local port");

    foreach (var failFirstRestore in new[] { false, true })
    {
        var startupLease = new RetryProxyLease(failActivation: true, failFirstRestore: failFirstRestore);
        var startupPort = FreePort();
        using var startupCapture = new HttpCaptureService(
            _ => throw new InvalidOperationException("Unexpected trust setup."), () => startupLease);
        try
        {
            startupCapture.Start(startupPort, decryptHttps: false, systemProxy: true);
            throw new InvalidOperationException("Expected simulated activation failure.");
        }
        catch (IOException error) when (!failFirstRestore && error.Message == RetryProxyLease.ActivationFailure)
        {
            Check(!startupCapture.CleanupPending && !startupCapture.Running && startupLease.Attempts == 1,
                "Activation failure cleans up and surfaces the original error");
        }
        catch (AggregateException error) when (failFirstRestore)
        {
            Check(error.InnerExceptions.Select(cause => cause.Message)
                    .SequenceEqual(new[] { RetryProxyLease.ActivationFailure, RetryProxyLease.Failure })
                && startupCapture.CleanupPending && startupCapture.Running && startupLease.Attempts == 1,
                "Activation and rollback failure retain both errors and leave cleanup pending");
            startupCapture.Dispose();
            Check(!startupCapture.CleanupPending && !startupCapture.Running && startupLease.Attempts == 2,
                "Retry completes cleanup after a failed activation and rollback");
        }

        using var startupProbe = new TcpListener(IPAddress.Loopback, startupPort);
        startupProbe.Start();
        Check(true, "Failed activation releases the port after cleanup");
    }

    var trust = new RetryProxyLease();
    X509Certificate2? root = null;
    var trustPort = FreePort();
    using var trustCapture = new HttpCaptureService(certificate =>
    {
        root = certificate;
        return trust;
    });
    trustCapture.Start(trustPort, decryptHttps: true, systemProxy: false);
    Check(root is { HasPrivateKey: true }, "Temporary certificate is initialized with its private key");
    TestCertificateJournal(root!);
    var sha256 = root!.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256);
    Check(TemporaryRootTrust.MatchesCertificate(root, root.Thumbprint, sha256)
        && TemporaryRootTrust.MatchesCertificate(root, root.Thumbprint, null)
        && !TemporaryRootTrust.MatchesCertificate(root, root.Thumbprint, new string('0', 64)),
        "Certificate matching verifies SHA-256 when available and recognizes legacy identity");
    try
    {
        trustCapture.Dispose();
        throw new InvalidOperationException("Expected simulated trust cleanup failure.");
    }
    catch (IOException error) when (error.Message == RetryProxyLease.Failure)
    {
        Check(trustCapture.CleanupPending && !trustCapture.Running && root!.Handle == IntPtr.Zero,
            "Trust cleanup failure stops the listener and releases the private key");
    }
    using var trustProbe = new TcpListener(IPAddress.Loopback, trustPort);
    trustProbe.Start();
    trustCapture.Dispose();
    Check(!trustCapture.CleanupPending && trust.Attempts == 2,
        "Trust removal can be retried after the private key and port are released");

    TestCertificateRecovery();
    TestProxyRecoveryAfterFailedExit();
    await TestCaptureTransitionsAsync();
    await TestCaptureSessionCompletionAsync();
    await TestFlowExportAsync();
    await TestConnectionHistoryAsync();
    TestFlowFilters();
    await TestPacketCaptureRecoveryAsync();
    await TestPacketRecoveryAcrossOpeningsAsync();
    await TestPacketCommandDeadlineAsync();
    await TestPacketConversionCancellationAsync();
    await TestConvertExistingEtlAsync();
    await TestPacketCaptureOwnershipAsync();
    TestPcapngValidation();
    TestWindowsNetworkTables();
    if (validateLocal)
    {
        if (OperatingSystem.IsWindows())
        {
            TestNativeNetworkTables();
            TestNativeRegistryRollback();
        }
        else Console.WriteLine("SKIP: native IP Helper tables and registry rollback require Windows.");

        using var localOrigin = new TcpListener(IPAddress.Loopback, 0);
        localOrigin.Start();
        using var localCapture = new HttpCaptureService();
        var localProxyPort = FreePort();
        localCapture.Start(localProxyPort, decryptHttps: false, systemProxy: false);
        using var localHandler = new HttpClientHandler { Proxy = new WebProxy("127.0.0.1", localProxyPort), UseProxy = true };
        using var localClient = new HttpClient(localHandler) { Timeout = TimeSpan.FromSeconds(15) };
        await TestLoopbackForwardingAsync(localOrigin, localClient);
    }
    return;
}

using var origin = new TcpListener(IPAddress.Loopback, 0);
origin.Start();
var originPort = ((IPEndPoint)origin.LocalEndpoint).Port;
TestNativeNetworkTables();
using var capture = new HttpCaptureService();
var proxyPort = FreePort();
capture.Start(proxyPort, decryptHttps: false, systemProxy: false);
using var handler = new HttpClientHandler { Proxy = new WebProxy("127.0.0.1", proxyPort), UseProxy = true };
using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };

await TestLoopbackForwardingAsync(origin, client);

// A real TLS handshake through CONNECT must remain end-to-end when inspection is off.
using var originKey = System.Security.Cryptography.RSA.Create(2048);
var certificateRequest = new CertificateRequest("CN=localhost", originKey, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
using var generatedOriginCertificate = certificateRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
using var originCertificate = X509CertificateLoader.LoadPkcs12(generatedOriginCertificate.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.DefaultKeySet);
var tunnelOrigin = Task.Run(async () =>
{
    using var socket = await origin.AcceptTcpClientAsync();
    using var ssl = new System.Net.Security.SslStream(socket.GetStream());
    try { await ssl.AuthenticateAsServerAsync(originCertificate); } catch (Exception ex) { Console.WriteLine("ORIGIN TLS: " + ex); throw; }
    using var reader = new StreamReader(ssl, Encoding.ASCII, false, leaveOpen: true);
    while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }
    await ssl.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 4\r\nConnection: close\r\n\r\npong"));
});
using (var tunnelHandler = new HttpClientHandler { Proxy = new WebProxy("127.0.0.1", proxyPort), UseProxy = true })
{
    tunnelHandler.ServerCertificateCustomValidationCallback = (_, certificate, _, _) => certificate?.Thumbprint == originCertificate.Thumbprint;
    using var tunnelClient = new HttpClient(tunnelHandler) { Timeout = TimeSpan.FromSeconds(15) };
    try { Check(await tunnelClient.GetStringAsync($"https://127.0.0.1:{originPort}/") == "pong", "TLS CONNECT forwarded intact with original server certificate"); } catch { foreach(var row in ApiTrafficMonitor.Snapshot().Entries) Console.WriteLine($"{row.Method} {row.State} {row.Error}"); throw; }
}
await tunnelOrigin;
Check(ApiTrafficMonitor.Snapshot().Entries.Any(x => x.Method == "CONNECT" && x.State == "Túnel solicitado"), "CONNECT metadata recorded");
try { await client.GetAsync($"http://127.0.0.1:{FreePort()}/unavailable"); } catch (HttpRequestException) { }
await Task.Delay(100);
Check(ApiTrafficMonitor.Snapshot().Entries.First(x => x.Url.Contains("unavailable")).State != "Pendente", "Origin failure does not remain pending");

using (var conflicting = new HttpCaptureService())
{
    bool failed = false;
    try { conflicting.Start(proxyPort, false, false); } catch { failed = true; }
    Check(failed && capture.Running, "Port conflict leaves original capture running");
}
capture.Dispose();
Check(!capture.Running, "Proxy stopped");
using var reuse = new TcpListener(IPAddress.Loopback, proxyPort);
reuse.Start();
Check(true, "Proxy port released after stop");
if (args.Contains("--https"))
{
    X509Certificate2? root = null;
    using var tlsCapture = new HttpCaptureService(certificate =>
    {
        root = X509CertificateLoader.LoadCertificate(certificate.Export(X509ContentType.Cert));
        return new NoopDisposable(); // Trust is local to this test client, never to Windows.
    });
    var tlsPort = FreePort();
    tlsCapture.Start(tlsPort, true, false);
    using var tlsHandler = new HttpClientHandler { Proxy = new WebProxy("127.0.0.1", tlsPort), UseProxy = true };
    tlsHandler.ServerCertificateCustomValidationCallback = (_, certificate, _, errors) =>
    {
        if ((errors & System.Net.Security.SslPolicyErrors.RemoteCertificateNameMismatch) != 0 || certificate == null) return false;
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(root!);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(certificate);
    };
    using var tlsClient = new HttpClient(tlsHandler) { Timeout = TimeSpan.FromSeconds(30) };
    var tlsResponse = await tlsClient.GetAsync("https://example.com/");
    Check(tlsResponse.IsSuccessStatusCode, "HTTPS decrypted using test-client-only CA trust");
    await Task.Delay(100);
    Check(ApiTrafficMonitor.Snapshot().Entries.Any(x => x.Method == "GET" && x.Url == "https://example.com/" && x.Status == 200), "HTTPS request recorded separately from CONNECT");
    tlsCapture.Dispose();
    root?.Dispose();
}
Console.WriteLine("Network capture smoke tests passed. No system proxy or trusted certificates changed.");

sealed class NoopDisposable : IDisposable { public void Dispose() { } }




sealed class RetryProxyLease(bool failActivation = false, bool failFirstRestore = true) : ISystemProxyLease
{
    public const string Failure = "Simulated proxy restore failure.";
    public int Attempts { get; private set; }
    public const string ActivationFailure = "Simulated proxy activation failure.";
    public void Enable(int port)
    {
        if (failActivation) throw new IOException(ActivationFailure);
    }

    public void Dispose()
    {
        Attempts++;
        if (failFirstRestore && Attempts == 1) throw new IOException(Failure);
    }
}


sealed class CallbackProxyLease(Action enable, Action dispose) : ISystemProxyLease
{
    public void Enable(int port) => enable();
    public void Dispose() => dispose();
}


sealed class SampleTime : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UnixEpoch;
    public override DateTimeOffset GetUtcNow() => UtcNow;
}
