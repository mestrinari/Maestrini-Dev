using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Maestrini.Setup.Core.Contracts;

namespace Maestrini.Setup.Core.Progress;

public sealed class JsonlProgressReader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly string _progressFilePath;
    private long _offset;
    private long _lastSequence;

    public JsonlProgressReader(string progressFilePath)
    {
        if (string.IsNullOrWhiteSpace(progressFilePath))
            throw new ArgumentException("Caminho do arquivo de progresso é obrigatório.", nameof(progressFilePath));
        _progressFilePath = progressFilePath;
    }

    public IReadOnlyList<ProgressEvent> ReadNewEvents()
    {
        if (!File.Exists(_progressFilePath))
            return Array.Empty<ProgressEvent>();

        var events = new List<ProgressEvent>();
        byte[] buffer;
        int read;

        try
        {
            using var stream = new FileStream(
                _progressFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length <= _offset)
                return events;

            stream.Seek(_offset, SeekOrigin.Begin);
            var remaining = (int)(stream.Length - _offset);
            buffer = new byte[remaining];
            read = stream.Read(buffer, 0, remaining);
        }
        catch (IOException)
        {
            return Array.Empty<ProgressEvent>();
        }
        catch (UnauthorizedAccessException)
        {
            return Array.Empty<ProgressEvent>();
        }

        if (read <= 0)
            return events;

        var lastNewline = Array.LastIndexOf(buffer, (byte)'\n', read - 1);
        if (lastNewline < 0)
            return events;

        var completeLength = lastNewline + 1;
        _offset += completeLength;

        var chunk = Encoding.UTF8.GetString(buffer, 0, completeLength);
        var lines = chunk.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
                continue;

            try
            {
                var ev = JsonSerializer.Deserialize<ProgressEvent>(line, JsonOptions);
                if (ev == null || ev.Sequence <= _lastSequence)
                    continue;

                _lastSequence = ev.Sequence;
                events.Add(ev);
            }
            catch
            {
            }
        }

        return events;
    }

    public static double? ComputePercent(long current, long maximum)
    {
        if (maximum <= 0)
            return null;
        if (current <= 0)
            return 0.0;
        return Math.Clamp(current * 100.0 / maximum, 0.0, 100.0);
    }
}

