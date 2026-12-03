// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using AiocK5Remote.Core.Safety;
using AiocK5Remote.Server.Configuration;

namespace AiocK5Remote.Server.Safety;

/// <summary>
/// Appends TX audit events as JSON lines to <c>&lt;data&gt;/audit/tx-audit.jsonl</c>. <see cref="Record"/> only
/// enqueues (the TX guard calls it under its lock); a background writer appends. Full queues and write failures are
/// counted and logged, never thrown.
/// </summary>
internal sealed class FileTxAuditSink : ITxAuditSink, IAsyncDisposable
{
    /// <summary>The audit file name inside <see cref="DataDirectory.AuditDirectory"/>.</summary>
    public const string FileName = "tx-audit.jsonl";

    /// <summary>The queue capacity.</summary>
    public const int Capacity = 1024;

    private static readonly byte[] NewLine = "\n"u8.ToArray();

    private readonly Channel<TxAuditEvent> _queue;
    private readonly ILogger _logger;
    private readonly Task _writer;
    private long _writeFailures;
    private long _dropped;

    /// <summary>Create a sink writing to the data directory's audit log.</summary>
    /// <param name="data">The data directory.</param>
    /// <param name="logger">Logger.</param>
    public FileTxAuditSink(DataDirectory data, ILogger<FileTxAuditSink> logger)
        : this(Path.Combine((data ?? throw new ArgumentNullException(nameof(data))).AuditDirectory, FileName), logger)
    {
    }

    /// <summary>Create a sink writing to <paramref name="path"/>.</summary>
    /// <param name="path">The JSON-lines file.</param>
    /// <param name="logger">Logger.</param>
    internal FileTxAuditSink(string path, ILogger logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(logger);
        FilePath = path;
        _logger = logger;
        _queue = Channel.CreateBounded<TxAuditEvent>(new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });
        _writer = Task.Run(WriteLoopAsync);
    }

    /// <summary>Gets the audit file path.</summary>
    public string FilePath { get; }

    /// <summary>Gets the number of batches that could not be written.</summary>
    public long WriteFailures => Interlocked.Read(ref _writeFailures);

    /// <summary>Gets the number of events dropped because the queue was full or already closed.</summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>Gets a task that completes when the sink was disposed and every queued event is written.</summary>
    internal Task Completion => _writer;

    /// <inheritdoc />
    public void Record(TxAuditEvent auditEvent)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        if (!_queue.Writer.TryWrite(auditEvent))
        {
            Interlocked.Increment(ref _dropped);
            _logger.LogError("TX audit event dropped (queue full or closed): {Kind} {TxPath}.", auditEvent.Kind, auditEvent.TxPathId);
        }
    }

    /// <summary>Stop accepting events and wait until the queued ones are written.</summary>
    /// <returns>A task that completes when the writer has stopped.</returns>
    public async ValueTask DisposeAsync()
    {
        _queue.Writer.TryComplete();
        await _writer.ConfigureAwait(false);
    }

    private async Task WriteLoopAsync()
    {
        var batch = new List<TxAuditEvent>();
        while (await _queue.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            batch.Clear();
            while (_queue.Reader.TryRead(out var next))
            {
                batch.Add(next);
            }

            try
            {
                await AppendAsync(batch).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Never let a failure stop the writer: later events must still be attempted.
                Interlocked.Increment(ref _writeFailures);
                _logger.LogError(ex, "Writing {Count} TX audit event(s) to {Path} failed.", batch.Count, FilePath);
            }
        }
    }

    private async Task AppendAsync(List<TxAuditEvent> batch)
    {
        var options = new FileStreamOptions { Mode = FileMode.Append, Access = FileAccess.Write, Share = FileShare.Read };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        var stream = new FileStream(FilePath, options);
        await using (stream.ConfigureAwait(false))
        {
            foreach (var auditEvent in batch)
            {
                await stream.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(auditEvent, AuditJsonContext.Default.TxAuditEvent)).ConfigureAwait(false);
                await stream.WriteAsync(NewLine).ConfigureAwait(false);
            }

            await stream.FlushAsync().ConfigureAwait(false);
        }
    }
}

/// <summary>Source-generated JSON metadata for the audit log (camelCase, enums as strings).</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(TxAuditEvent))]
[JsonSerializable(typeof(TxAuditLogDto))]
internal sealed partial class AuditJsonContext : JsonSerializerContext;
