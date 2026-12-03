// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Text.Json;
using AiocK5Remote.Core.Safety;

namespace AiocK5Remote.Server.Safety;

/// <summary>
/// The read-only TX audit log API: <c>GET /api/audit/tx?limit=N</c> returns the newest audit entries first. Like every
/// <c>/api</c> path it is behind the login gate. A missing file is an empty log; a file that cannot be read is a 503.
/// </summary>
internal static class TxAuditLogEndpoints
{
    /// <summary>The number of entries returned when the request names no limit.</summary>
    public const int DefaultLimit = 500;

    /// <summary>The largest accepted limit; larger values are clamped.</summary>
    public const int MaxLimit = 5000;

    /// <summary>The error text of a read failure.</summary>
    public const string ReadError = "The TX audit log could not be read.";

    /// <summary>Map the endpoint.</summary>
    /// <param name="app">The route builder.</param>
    public static void MapTxAuditLogEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet("/api/audit/tx", GetAsync);
    }

    /// <summary>Read the newest entries of a JSON-lines audit file, newest first.</summary>
    /// <param name="path">The audit file.</param>
    /// <param name="limit">The maximum number of entries (at least 1).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The entries and counters; an empty log when the file does not exist.</returns>
    /// <exception cref="IOException">The file could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read.</exception>
    internal static async Task<TxAuditLogDto> ReadAsync(string path, int limit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        if (!File.Exists(path))
        {
            return new TxAuditLogDto([], 0, false, 0, null);
        }

        var total = 0;
        var kept = new Queue<string>();

        // The sink keeps appending while we read; ReadWrite sharing lets both proceed.
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        await using (stream.ConfigureAwait(false))
        {
            using var reader = new StreamReader(stream);
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                total++;
                kept.Enqueue(line);
                if (kept.Count > limit)
                {
                    kept.Dequeue();
                }
            }
        }

        var entries = new List<TxAuditEvent>(kept.Count);
        var skipped = 0;
        foreach (var line in kept)
        {
            TxAuditEvent? entry;
            try
            {
                entry = JsonSerializer.Deserialize(line, AuditJsonContext.Default.TxAuditEvent);
            }
            catch (JsonException)
            {
                entry = null;
            }

            if (entry is null)
            {
                skipped++;
            }
            else
            {
                entries.Add(entry);
            }
        }

        entries.Reverse();
        return new TxAuditLogDto(entries, total, total > limit, skipped, null);
    }

    private static async Task<IResult> GetAsync(FileTxAuditSink sink, int? limit, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var count = Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);
        try
        {
            var log = await ReadAsync(sink.FilePath, count, cancellationToken).ConfigureAwait(false);
            return Results.Json(log, AuditJsonContext.Default.TxAuditLogDto);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            loggers.CreateLogger(typeof(TxAuditLogEndpoints)).LogWarning(ex, "Reading the TX audit log {Path} failed.", sink.FilePath);
            return Results.Json(
                new TxAuditLogDto([], 0, false, 0, ReadError),
                AuditJsonContext.Default.TxAuditLogDto,
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}

/// <summary>The response of <c>GET /api/audit/tx</c>.</summary>
/// <param name="Entries">The audit entries, newest first, in the audit file's JSON shape.</param>
/// <param name="Total">The number of non-blank lines in the file.</param>
/// <param name="Truncated">Whether older lines were left out because of the limit.</param>
/// <param name="Skipped">The number of returned lines that could not be parsed and were left out.</param>
/// <param name="Error">Why the log could not be read; <see langword="null"/> on success.</param>
internal sealed record TxAuditLogDto(IReadOnlyList<TxAuditEvent> Entries, int Total, bool Truncated, int Skipped, string? Error);
