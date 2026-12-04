// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AiocK5Remote.Core.Safety;
using AiocK5Remote.Radios.Quansheng.Eeprom;
using AiocK5Remote.Server.Auth;
using AiocK5Remote.Server.Security;
using Microsoft.AspNetCore.Http.Features;

namespace AiocK5Remote.Server.Memory;

/// <summary>
/// The radio memory API under <c>/api/memory</c> and the scan activity log under <c>/api/scan-log</c>. Like every
/// <c>/api</c> path it is behind the login gate. Every POST needs an allowed <c>Origin</c> (403), a JSON body (415) of
/// at most <see cref="MaxBodyBytes"/> (413); every write needs <c>confirm:true</c> (400 <c>confirm-required</c>).
/// Errors are <c>{code, message}</c> (plus <c>problems</c> or <c>write</c> where they apply). Kill and revive code
/// values are never serialised.
/// </summary>
/// <remarks>
/// Backups and writes run to completion even when the browser disconnects: a write cancelled between two chunks would
/// leave the radio half-written without the read-back verdict and the audit entry.
/// </remarks>
internal static class MemoryEndpoints
{
    /// <summary>The largest accepted request body.</summary>
    public const long MaxBodyBytes = 1024 * 1024;

    /// <summary>The CSV export file name.</summary>
    public const string CsvFileName = "uvk5-channels.csv";

    /// <summary>The <c>.chan</c> export file name.</summary>
    public const string ChanFileName = "uvk5-channels.chan";

    private static readonly IReadOnlyList<FrequencyRange> TxRanges = new TxGuardOptions().AllowedTxRanges;

    /// <summary>Map the endpoints and start the scan activity log.</summary>
    /// <param name="app">The route builder.</param>
    public static void MapMemoryEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The scan log records from the moment the server runs, not from its first request.
        app.ServiceProvider.GetRequiredService<ScanActivityLog>();

        app.MapGet("/api/memory/status", (RadioMemoryService memory) => Json(memory.Status(), MemoryJsonContext.Default.MemoryStatusDto));
        app.MapPost("/api/memory/backup", BackupAsync);
        app.MapGet("/api/memory/backups", (RadioMemoryService memory) =>
            Json(memory.Backups().Select(RadioMemoryService.ToDto).ToList(), MemoryJsonContext.Default.ListMemoryBackupDto));
        app.MapGet("/api/memory/backups/{id}", Download);
        app.MapPost("/api/memory/backups/{id}/delete", DeleteBackupAsync);
        app.MapPost("/api/memory/power-cycle-ack", PowerCycleAckAsync);
        app.MapGet("/api/memory/settings", (RadioMemoryService memory) => Run(() => Json(memory.Settings(), MemoryJsonContext.Default.MemorySettingsDto)));
        app.MapPost("/api/memory/settings/preview", SettingsPreviewAsync);
        app.MapPost("/api/memory/settings", SettingsWriteAsync);
        app.MapGet("/api/memory/channels", (RadioMemoryService memory) => Run(() => Json(memory.Channels(), MemoryJsonContext.Default.MemoryChannelsDto)));
        app.MapPost("/api/memory/channels/preview", ChannelsPreviewAsync);
        app.MapPost("/api/memory/channels", ChannelsWriteAsync);
        app.MapPost("/api/memory/channels/import", (Delegate)ImportAsync);
        app.MapPost("/api/memory/channels/export", ExportAsync);
        app.MapPost("/api/memory/restore/preview", RestorePreviewAsync);
        app.MapPost("/api/memory/restore", RestoreWriteAsync);
        app.MapGet("/api/scan-log", (ScanActivityLog log) =>
            Json(new ScanLogDto(log.Entries(), ScanActivityLog.Capacity), MemoryJsonContext.Default.ScanLogDto));
        app.MapPost("/api/scan-log/clear", ClearScanLog);
    }

    private static async Task<IResult> BackupAsync(HttpContext context, RadioMemoryService memory)
    {
        var (request, error) = await ReadAsync(context, MemoryJsonContext.Default.MemoryBackupRequest).ConfigureAwait(false);
        if (error is not null)
        {
            return error;
        }

        try
        {
            var info = await memory.BackupAsync(User(context), Holder(context, request!.ConnectionId), CancellationToken.None).ConfigureAwait(false);
            return Json(new MemoryBackupResultDto(RadioMemoryService.ToDto(info), memory.Status()), MemoryJsonContext.Default.MemoryBackupResultDto);
        }
        catch (MemoryException ex)
        {
            return Error(ex);
        }
    }

    private static async Task<IResult> DeleteBackupAsync(string id, HttpContext context, RadioMemoryService memory)
    {
        var (request, error) = await ReadAsync(context, MemoryJsonContext.Default.MemoryBackupRequest).ConfigureAwait(false);
        if (error is not null)
        {
            return error;
        }

        try
        {
            memory.DeleteBackup(id, User(context), Holder(context, request!.ConnectionId));
            return Json(memory.Status(), MemoryJsonContext.Default.MemoryStatusDto);
        }
        catch (MemoryException ex)
        {
            return Error(ex);
        }
    }

    private static IResult Download(string id, RadioMemoryService memory)
    {
        var backup = memory.Download(id);
        if (backup is not { } found)
        {
            return Error(StatusCodes.Status404NotFound, "unknown-backup", $"The backup '{id}' does not exist or cannot be read.");
        }

        return Results.File(found.Image, "application/octet-stream", EepromBackupStore.DownloadName(found.Info));
    }

    private static async Task<IResult> PowerCycleAckAsync(HttpContext context, RadioMemoryService memory)
    {
        var (_, error) = await ReadAsync(context, MemoryJsonContext.Default.MemoryAckRequest).ConfigureAwait(false);
        if (error is not null)
        {
            return error;
        }

        memory.AcknowledgePowerCycle();
        return Json(memory.Status(), MemoryJsonContext.Default.MemoryStatusDto);
    }

    private static async Task<IResult> SettingsPreviewAsync(HttpContext context, RadioMemoryService memory)
    {
        var (request, error) = await ReadAsync(context, MemoryJsonContext.Default.MemorySettingsRequest).ConfigureAwait(false);
        return error ?? Run(() => Json(
            memory.Preview(MemoryWriteKind.Settings, new MemoryChanges(Settings: request!.Changes ?? [])),
            MemoryJsonContext.Default.MemoryPreviewDto));
    }

    private static async Task<IResult> SettingsWriteAsync(HttpContext context, RadioMemoryService memory)
    {
        var (request, error) = await ReadAsync(context, MemoryJsonContext.Default.MemorySettingsRequest).ConfigureAwait(false);
        if (error is not null)
        {
            return error;
        }

        return request!.Confirm
            ? await WriteAsync(context, memory, MemoryWriteKind.Settings, new MemoryChanges(Settings: request.Changes ?? []), request.ConnectionId).ConfigureAwait(false)
            : ConfirmRequired();
    }

    private static async Task<IResult> ChannelsPreviewAsync(HttpContext context, RadioMemoryService memory)
    {
        var (request, error) = await ReadAsync(context, MemoryJsonContext.Default.MemoryChannelsRequest).ConfigureAwait(false);
        return error ?? Run(() => Json(
            memory.Preview(MemoryWriteKind.Channels, new MemoryChanges(Channels: request!.Changes ?? [])),
            MemoryJsonContext.Default.MemoryPreviewDto));
    }

    private static async Task<IResult> ChannelsWriteAsync(HttpContext context, RadioMemoryService memory)
    {
        var (request, error) = await ReadAsync(context, MemoryJsonContext.Default.MemoryChannelsRequest).ConfigureAwait(false);
        if (error is not null)
        {
            return error;
        }

        return request!.Confirm
            ? await WriteAsync(context, memory, MemoryWriteKind.Channels, new MemoryChanges(Channels: request.Changes ?? []), request.ConnectionId).ConfigureAwait(false)
            : ConfirmRequired();
    }

    private static async Task<IResult> RestorePreviewAsync(HttpContext context, RadioMemoryService memory)
    {
        var (request, error) = await ReadAsync(context, MemoryJsonContext.Default.MemoryRestoreRequest).ConfigureAwait(false);
        if (error is not null)
        {
            return error;
        }

        var changes = RestoreChanges(request!, out var invalid);
        return invalid ?? Run(() => Json(memory.Preview(MemoryWriteKind.Restore, changes!), MemoryJsonContext.Default.MemoryPreviewDto));
    }

    private static async Task<IResult> RestoreWriteAsync(HttpContext context, RadioMemoryService memory)
    {
        var (request, error) = await ReadAsync(context, MemoryJsonContext.Default.MemoryRestoreRequest).ConfigureAwait(false);
        if (error is not null)
        {
            return error;
        }

        if (!request!.Confirm)
        {
            return ConfirmRequired();
        }

        var changes = RestoreChanges(request, out var invalid);
        return invalid ?? await WriteAsync(context, memory, MemoryWriteKind.Restore, changes!, request.ConnectionId).ConfigureAwait(false);
    }

    private static async Task<IResult> ImportAsync(HttpContext context)
    {
        var (request, error) = await ReadAsync(context, MemoryJsonContext.Default.MemoryImportRequest).ConfigureAwait(false);
        if (error is not null)
        {
            return error;
        }

        if (!TryBase64(request!.ContentBase64, out var content))
        {
            return Error(StatusCodes.Status400BadRequest, "invalid-request", "contentBase64 is missing or not valid base64.");
        }

        QuanshengChannelImport import;
        switch (request.Format)
        {
            case "csv":
                string text;
                try
                {
                    text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(content);
                }
                catch (DecoderFallbackException)
                {
                    return Error(StatusCodes.Status400BadRequest, "invalid-request", "The CSV file is not valid UTF-8.");
                }

                import = QuanshengChannelFiles.ImportCsv(text);
                break;
            case "chan":
                import = QuanshengChannelFiles.ImportChan(content);
                break;
            default:
                return Error(StatusCodes.Status400BadRequest, "invalid-request", "format must be 'csv' or 'chan'.");
        }

        return Json(
            new MemoryImportDto(
                [.. import.Channels.Select(c => MemoryChannelMapper.ToDto(c, TxRanges))],
                [.. import.Problems.Select(p => new MemoryImportProblemDto(p.Row, p.Message))]),
            MemoryJsonContext.Default.MemoryImportDto);
    }

    private static async Task<IResult> ExportAsync(HttpContext context, RadioMemoryService memory)
    {
        var (request, error) = await ReadAsync(context, MemoryJsonContext.Default.MemoryExportRequest).ConfigureAwait(false);
        if (error is not null)
        {
            return error;
        }

        if (request!.Format is not ("csv" or "chan"))
        {
            return Error(StatusCodes.Status400BadRequest, "invalid-request", "format must be 'csv' or 'chan'.");
        }

        return Run(() =>
        {
            var image = memory.ImageWithChannels(request.Changes);
            return request.Format == "csv"
                ? Results.File(Encoding.UTF8.GetBytes(QuanshengChannelFiles.ExportCsv(QuanshengChannelCodec.DecodeAll(image))), "text/csv; charset=utf-8", CsvFileName)
                : Results.File(QuanshengChannelFiles.ExportChan(image), "application/octet-stream", ChanFileName);
        });
    }

    private static async Task<IResult> ClearScanLog(HttpContext context, ScanActivityLog log)
    {
        var (_, error) = await ReadAsync(context, MemoryJsonContext.Default.MemoryAckRequest).ConfigureAwait(false);
        if (error is not null)
        {
            return error;
        }

        log.Clear();
        return Json(new ScanLogDto(log.Entries(), ScanActivityLog.Capacity), MemoryJsonContext.Default.ScanLogDto);
    }

    private static async Task<IResult> WriteAsync(HttpContext context, RadioMemoryService memory, MemoryWriteKind kind, MemoryChanges changes, string? connectionId)
    {
        try
        {
            var write = await memory.WriteAsync(kind, changes, User(context), Holder(context, connectionId), CancellationToken.None).ConfigureAwait(false);
            return Json(new MemoryWriteResponseDto(write, memory.Status()), MemoryJsonContext.Default.MemoryWriteResponseDto);
        }
        catch (MemoryException ex)
        {
            return Error(ex);
        }
    }

    private static MemoryChanges? RestoreChanges(MemoryRestoreRequest request, out IResult? invalid)
    {
        invalid = null;
        bool hasBackup = !string.IsNullOrEmpty(request.BackupId);
        bool hasImage = !string.IsNullOrEmpty(request.ImageBase64);
        if (hasBackup == hasImage)
        {
            invalid = Error(StatusCodes.Status400BadRequest, "invalid-image", "Name either a backup (backupId) or an uploaded image (imageBase64).");
            return null;
        }

        if (hasBackup)
        {
            return new MemoryChanges(BackupId: request.BackupId);
        }

        if (!TryBase64(request.ImageBase64, out var image) || image.Length != QuanshengEepromMap.Size)
        {
            invalid = Error(StatusCodes.Status400BadRequest, "invalid-image", $"imageBase64 must be valid base64 of exactly {QuanshengEepromMap.Size} bytes.");
            return null;
        }

        return new MemoryChanges(Image: image);
    }

    private static bool TryBase64(string? text, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var buffer = new byte[(text.Length * 3 / 4) + 3];
        if (!Convert.TryFromBase64String(text, buffer, out int written))
        {
            return false;
        }

        bytes = buffer[..written];
        return true;
    }

    private static async Task<(T? Body, IResult? Error)> ReadAsync<T>(HttpContext context, JsonTypeInfo<T> type)
        where T : class
    {
        var origins = context.RequestServices.GetRequiredService<OriginPolicy>();
        if (!origins.IsAllowed(context.Request))
        {
            return (null, Results.StatusCode(StatusCodes.Status403Forbidden));
        }

        if (!context.Request.HasJsonContentType())
        {
            return (null, Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));
        }

        if (context.Request.ContentLength > MaxBodyBytes)
        {
            return (null, Error(StatusCodes.Status413PayloadTooLarge, "too-large", $"The request body is larger than {MaxBodyBytes} bytes."));
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = MaxBodyBytes;
        }

        try
        {
            var body = await context.Request.ReadFromJsonAsync(type, context.RequestAborted).ConfigureAwait(false);
            return body is null
                ? (null, Error(StatusCodes.Status400BadRequest, "invalid-request", "The request body is empty."))
                : (body, null);
        }
        catch (JsonException)
        {
            return (null, Error(StatusCodes.Status400BadRequest, "invalid-request", "The request body is not valid JSON."));
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return (null, Error(StatusCodes.Status413PayloadTooLarge, "too-large", $"The request body is larger than {MaxBodyBytes} bytes."));
        }
    }

    private static string User(HttpContext context) => context.User.Identity?.Name ?? "unknown";

    private static string Holder(HttpContext context, string? connectionId) => $"{SessionRegistry.SessionIdOf(context.User)}/{connectionId}";

    private static IResult Run(Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (MemoryException ex)
        {
            return Error(ex);
        }
    }

    private static IResult ConfirmRequired() =>
        Error(StatusCodes.Status400BadRequest, "confirm-required", "Writing the radio memory needs an explicit confirmation (confirm: true).");

    private static IResult Json<T>(T value, JsonTypeInfo<T> type) => Results.Json(value, type);

    private static IResult Error(MemoryException ex) =>
        Results.Json(new MemoryErrorDto(ex.Code, ex.Message, ex.Problems, ex.Write), MemoryJsonContext.Default.MemoryErrorDto, statusCode: ex.Status);

    private static IResult Error(int status, string code, string message) =>
        Results.Json(new MemoryErrorDto(code, message), MemoryJsonContext.Default.MemoryErrorDto, statusCode: status);
}
