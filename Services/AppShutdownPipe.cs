using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace MaestriniDev.Services;

public enum AppShutdownReply : byte
{
    NoResponse,
    Approved,
    Declined,
    InProgress
}

[SupportedOSPlatform("windows")]
internal static class AppShutdownPipe
{
    private const byte Request = 1;
    private static readonly TimeSpan TransferTimeout = TimeSpan.FromSeconds(2);

    internal static async Task ListenAsync(Func<Func<AppShutdownReply, Task>, Task> handleRequest, CancellationToken stop)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new InvalidOperationException("Não foi possível identificar a conta para o canal de saída.");
        var permissions = new PipeSecurity();
        permissions.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        permissions.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl,
            System.Security.AccessControl.AccessControlType.Allow));

        while (!stop.IsCancellationRequested)
        {
            // Explicit same-user ACL also permits the same account's elevated installer.
            using var server = NamedPipeServerStreamAcl.Create(PipeName(Environment.ProcessId), PipeDirection.InOut,
                1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, permissions);
            try
            {
                await server.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using (var read = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    read.CancelAfter(TransferTimeout);
                    var buffer = new byte[1];
                    await server.ReadExactlyAsync(buffer, read.Token).ConfigureAwait(false);
                    if (buffer[0] != Request) continue;
                }

                await handleRequest(async reply =>
                {
                    using var write = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    write.CancelAfter(TransferTimeout);
                    try { await server.WriteAsync(new[] { (byte)reply }, write.Token).ConfigureAwait(false); }
                    catch (Exception error) when (error is IOException or OperationCanceledException)
                    {
                        // The requester may stop waiting while the user is deciding.
                    }
                }).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException)
            {
                // A disconnected or silent client cannot prevent later requests.
            }
        }
    }

    internal static async Task<AppShutdownReply> RequestAsync(int processId, CancellationToken deadline)
    {
        using var client = new NamedPipeClientStream(".", PipeName(processId), PipeDirection.InOut,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try
        {
            await client.ConnectAsync(deadline).ConfigureAwait(false);
            if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out var serverProcessId) || serverProcessId != (uint)processId)
                return AppShutdownReply.NoResponse;

            await client.WriteAsync(new byte[] { Request }, deadline).ConfigureAwait(false);
            var reply = new byte[1];
            await client.ReadExactlyAsync(reply, deadline).ConfigureAwait(false);
            return reply[0] switch
            {
                (byte)AppShutdownReply.Approved => AppShutdownReply.Approved,
                (byte)AppShutdownReply.Declined => AppShutdownReply.Declined,
                (byte)AppShutdownReply.InProgress => AppShutdownReply.InProgress,
                _ => AppShutdownReply.NoResponse
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return AppShutdownReply.NoResponse;
        }
    }

    private static string PipeName(int processId) => FormattableString.Invariant($"MaestriniDev.Shutdown.V1.{processId}");

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);
}
