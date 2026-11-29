using System.IO;
using System.Text.Json;

namespace MaestriniDev.Services;

internal static class FlowHistoryExport
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static async Task WriteAsync(string destinationPath, IReadOnlyList<ApiTrafficEntry> http,
        IReadOnlyList<NetworkConnection> connections, bool includeDetails, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var document = new
        {
            ExportedAt = DateTimeOffset.Now,
            IncludesDetails = includeDetails,
            Http = http.Select(entry => entry with
            {
                Url = includeDetails ? entry.Url : "",
                Source = includeDetails ? entry.Source : "",
                RequestHeaders = includeDetails ? entry.RequestHeaders : "",
                ResponseHeaders = includeDetails ? entry.ResponseHeaders : "",
                RequestBody = "",
                ResponseBody = "",
                Error = includeDetails ? entry.Error : ""
            }).ToArray(),
            Connections = includeDetails ? connections : Array.Empty<NetworkConnection>(),
            ConnectionSummary = connections.GroupBy(connection => connection.Protocol)
                .Select(group => new { Protocol = group.Key, Total = group.Count(), Active = group.Count(row => row.Active) })
                .OrderBy(group => group.Protocol, StringComparer.Ordinal).ToArray()
        };

        var destination = Path.GetFullPath(destinationPath);
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".flow-export-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 4096, options: FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(file, document, Options, cancellation);
                await file.FlushAsync(cancellation);
            }
            cancellation.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
