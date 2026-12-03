// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Text.Json;
using System.Text.Json.Serialization;
using AiocK5Remote.Core.Safety;
using AiocK5Remote.Hardware.Aioc;
using AiocK5Remote.Server.Auth;
using AiocK5Remote.Server.Radio;
using AiocK5Remote.Server.Security;
using AiocK5Remote.Server.Tx;

namespace AiocK5Remote.Server.Aioc;

/// <summary>
/// The AIOC settings API: <c>GET /api/aioc</c>, <c>POST /api/aioc/settings</c>, <c>POST /api/aioc/store</c> and
/// <c>POST /api/aioc/defaults</c>. Every write needs <c>confirm:true</c>. A PTT source the radio profile refuses (for
/// the Quansheng profile SERIALRTS and SERIALNDTRRTS, which key the radio at once) is never written or stored,
/// whatever the TX enable stages say; the status lists the alerts of the read-back state. A change that can transmit on its own (VPTT
/// as a PTT source, any PTT source the radio profile does not use, a fox hunt interval above 0) needs both TX stages
/// (<c>Tx.Enabled</c> and the caller's page armed); "store to flash" is gated the same way while a transmit-capable
/// item beyond the firmware defaults is active. A refusal, every transmit-capable change the device accepted, and a
/// granted one that failed on the device are audited.
/// </summary>
internal static class AiocSettingsEndpoints
{
    /// <summary>The audit transmit path id of AIOC setting changes.</summary>
    public const string AuditPathId = "aioc.settings";

    /// <summary>Map the endpoints.</summary>
    /// <param name="app">The route builder.</param>
    public static void MapAiocSettingsEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet("/api/aioc", GetAsync);
        app.MapPost("/api/aioc/settings", WriteSettingsAsync);
        app.MapPost("/api/aioc/store", StoreAsync);
        app.MapPost("/api/aioc/defaults", DefaultsAsync);
    }

    /// <summary>Convert decoded settings to the API shape.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The DTO.</returns>
    internal static AiocSettingsDto ToDto(AiocSettings settings) => new(
        settings.MagicValid,
        AiocSourceNames.Format(settings.Ptt1Source),
        AiocSourceNames.Format(settings.Ptt2Source),
        AiocSourceNames.Format(settings.VolumeUpSource),
        AiocSourceNames.Format(settings.VolumeDownSource),
        AiocSourceNames.Format(settings.PlaybackMuteSource),
        AiocSourceNames.Format(settings.RecordMuteSource),
        settings.VpttThreshold,
        settings.VpttTimeoutMs,
        settings.VcosThreshold,
        settings.VcosTimeoutMs,
        settings.UsbVid,
        settings.UsbPid,
        settings.FoxhuntPresent,
        settings.FoxhuntVolume,
        settings.FoxhuntWpm,
        settings.FoxhuntInterval,
        settings.FoxhuntMessage,
        settings.RxGain,
        settings.TxBoost,
        settings.Ptt1Active,
        settings.Ptt2Active,
        settings.VpttActive,
        settings.VcosActive);

    /// <summary>Convert an API change set; <see langword="null"/> with an error when a value is invalid.</summary>
    /// <param name="dto">The change set.</param>
    /// <param name="error">The problem.</param>
    /// <returns>The change, or <see langword="null"/>.</returns>
    internal static AiocSettingsChange? ToChange(AiocChangesDto dto, out string? error)
    {
        error = null;
        AiocPttSource? Ptt(string? text, string name, ref string? problem)
        {
            if (text is null)
            {
                return null;
            }

            if (AiocSourceNames.TryParse(text, out AiocPttSource source))
            {
                return source;
            }

            problem ??= $"{name}: unknown PTT source '{text}'.";
            return null;
        }

        AiocButtonSource? Button(string? text, string name, ref string? problem)
        {
            if (text is null)
            {
                return null;
            }

            if (AiocSourceNames.TryParse(text, out AiocButtonSource source))
            {
                return source;
            }

            problem ??= $"{name}: unknown button source '{text}'.";
            return null;
        }

        var change = new AiocSettingsChange
        {
            Ptt1Source = Ptt(dto.Ptt1Source, "ptt1Source", ref error),
            Ptt2Source = Ptt(dto.Ptt2Source, "ptt2Source", ref error),
            VolumeUpSource = Button(dto.VolumeUpSource, "volumeUpSource", ref error),
            VolumeDownSource = Button(dto.VolumeDownSource, "volumeDownSource", ref error),
            PlaybackMuteSource = Button(dto.PlaybackMuteSource, "playbackMuteSource", ref error),
            RecordMuteSource = Button(dto.RecordMuteSource, "recordMuteSource", ref error),
            VpttThreshold = dto.VpttThreshold,
            VpttTimeoutMs = dto.VpttTimeoutMs,
            VcosThreshold = dto.VcosThreshold,
            VcosTimeoutMs = dto.VcosTimeoutMs,
            UsbVid = dto.UsbVid,
            UsbPid = dto.UsbPid,
            FoxhuntVolume = dto.FoxhuntVolume,
            FoxhuntWpm = dto.FoxhuntWpm,
            FoxhuntInterval = dto.FoxhuntInterval,
            FoxhuntMessage = dto.FoxhuntMessage,
        };
        return error is null ? change : null;
    }

    private static async Task<IResult> GetAsync(AiocHidService hid, RadioHost radio, AiocAlertMonitor alert, CancellationToken cancellationToken)
    {
        var (location, settings, error) = await hid.RunAsync((client, ct) => client.ReadAllAsync(ct), cancellationToken).ConfigureAwait(false);
        alert.Observe(settings);
        return Results.Json(Status(location, settings, error, radio.Profile), AiocJsonContext.Default.AiocStatusDto);
    }

    private static Task<IResult> WriteSettingsAsync(HttpContext context, AiocHidService hid, RadioHost radio, TxCoordinator tx, ITxAuditSink audit, AiocAlertMonitor alert, TimeProvider time, ILoggerFactory loggers) =>
        WriteAsync(context, hid, radio, tx, audit, alert, time, loggers, AiocOperation.Settings);

    private static Task<IResult> StoreAsync(HttpContext context, AiocHidService hid, RadioHost radio, TxCoordinator tx, ITxAuditSink audit, AiocAlertMonitor alert, TimeProvider time, ILoggerFactory loggers) =>
        WriteAsync(context, hid, radio, tx, audit, alert, time, loggers, AiocOperation.Store);

    private static Task<IResult> DefaultsAsync(HttpContext context, AiocHidService hid, RadioHost radio, TxCoordinator tx, ITxAuditSink audit, AiocAlertMonitor alert, TimeProvider time, ILoggerFactory loggers) =>
        WriteAsync(context, hid, radio, tx, audit, alert, time, loggers, AiocOperation.Defaults);

    private static async Task<IResult> WriteAsync(
        HttpContext context,
        AiocHidService hid,
        RadioHost radio,
        TxCoordinator tx,
        ITxAuditSink audit,
        AiocAlertMonitor alert,
        TimeProvider time,
        ILoggerFactory loggers,
        AiocOperation operation)
    {
        var logger = loggers.CreateLogger(typeof(AiocSettingsEndpoints));
        var origins = context.RequestServices.GetRequiredService<OriginPolicy>();
        if (!origins.IsAllowed(context.Request))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!context.Request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        AiocWriteRequest? request;
        try
        {
            request = await context.Request.ReadFromJsonAsync(AiocJsonContext.Default.AiocWriteRequest, context.RequestAborted).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid-request", "The request body is not valid JSON.");
        }

        if (request is not { Confirm: true })
        {
            return Error(StatusCodes.Status400BadRequest, "confirm-required", "Writing the AIOC needs an explicit confirmation (confirm: true).");
        }

        AiocSettingsChange? change = null;
        if (operation == AiocOperation.Settings)
        {
            change = ToChange(request.Changes ?? new AiocChangesDto(), out var problem);
            if (change is null)
            {
                return Error(StatusCodes.Status400BadRequest, "invalid-change", problem!);
            }
        }

        var sessionId = SessionRegistry.SessionIdOf(context.User);
        var holder = $"{sessionId}/{request.ConnectionId}";
        var profile = radio.Profile;
        var (location, outcome, error) = await hid.RunAsync<WriteOutcome>(
            async (client, ct) =>
            {
                var current = await client.ReadAllAsync(ct).ConfigureAwait(false);
                IReadOnlyList<(AiocRegister Register, uint Value)> writes = [];
                IReadOnlyList<AiocTxRiskItem> risks;
                IReadOnlyList<AiocTxRiskItem> refusedByProfile;
                switch (operation)
                {
                    case AiocOperation.Settings:
                        try
                        {
                            writes = current.Encode(change!);
                            var proposed = current.With(change!);
                            refusedByProfile = AiocTxRisk.RefusedChanges(current, proposed, profile.AiocPttSourcesRefused);
                            risks = AiocTxRisk.TransmitCapableChanges(current, proposed, profile.AiocPttSourcesUsed);
                        }
                        catch (ArgumentException ex)
                        {
                            return new WriteOutcome(null, [], ex.Message);
                        }

                        break;
                    case AiocOperation.Defaults:
                        refusedByProfile = AiocTxRisk.RefusedChanges(current, Factory(current), profile.AiocPttSourcesRefused);
                        risks = AiocTxRisk.TransmitCapableChanges(current, Factory(current), profile.AiocPttSourcesUsed);
                        break;
                    default:
                        // Store makes the current registers survive power cycles: every transmit-capable item beyond the
                        // firmware defaults (VPTT, a foreign PTT source, a fox hunt interval) is gated like a new change,
                        // and a source the profile refuses is never stored (it would key the radio at every start).
                        refusedByProfile = [.. AiocTxRisk.RefusedChanges(Factory(current), current, profile.AiocPttSourcesRefused)
                            .Select(r => r with { Description = $"Store to flash: {r.Description}" })];
                        risks = [.. AiocTxRisk.TransmitCapableChanges(Factory(current), current, profile.AiocPttSourcesUsed)
                            .Select(r => r with { Description = $"Store to flash: {r.Description}" })];
                        break;
                }

                // A source the radio profile refuses is never granted, whatever the TX enable stages say.
                if (refusedByProfile.Count > 0)
                {
                    foreach (var item in refusedByProfile)
                    {
                        Record(audit, time, TxAuditKind.SettingRefused, holder, TxRefusalReason.RefusedByProfile, item.Description);
                    }

                    return new WriteOutcome(null, refusedByProfile, null, TxRefusalReason.RefusedByProfile);
                }

                if (risks.Count > 0)
                {
                    var refusal = !tx.ServerEnabled ? TxRefusalReason.TxDisabled
                        : !tx.IsArmed(request.ConnectionId, sessionId) ? TxRefusalReason.NotArmed
                        : TxRefusalReason.None;
                    if (refusal != TxRefusalReason.None)
                    {
                        foreach (var risk in risks)
                        {
                            Record(audit, time, TxAuditKind.SettingRefused, holder, refusal, risk.Description);
                        }

                        return new WriteOutcome(null, risks, null, refusal);
                    }
                }

                try
                {
                    switch (operation)
                    {
                        case AiocOperation.Settings:
                            await client.WriteAsync(writes, ct).ConfigureAwait(false);
                            break;
                        case AiocOperation.Defaults:
                            await client.CommandAsync(AiocCommand.Defaults, ct).ConfigureAwait(false);
                            break;
                        default:
                            await client.CommandAsync(AiocCommand.Store, ct).ConfigureAwait(false);
                            break;
                    }
                }
                catch (Exception ex) when (risks.Count > 0)
                {
                    // The write may have been applied in part: record that its outcome is unknown, never a change.
                    foreach (var risk in risks)
                    {
                        Record(audit, time, TxAuditKind.SettingFailed, holder, TxRefusalReason.None, $"{risk.Description} (failed: {ex.Message})");
                    }

                    throw;
                }

                // Audited only once the device accepted the write.
                foreach (var risk in risks)
                {
                    Record(audit, time, TxAuditKind.SettingChanged, holder, TxRefusalReason.None, risk.Description);
                }

                logger.LogInformation(
                    "AIOC {Operation} by session {Session}: {Writes}.",
                    operation,
                    sessionId,
                    operation == AiocOperation.Settings ? string.Join(", ", writes.Select(w => $"{w.Register}=0x{w.Value:X8}")) : "command sent");
                return new WriteOutcome(await client.ReadAllAsync(ct).ConfigureAwait(false), risks, null);
            },
            context.RequestAborted).ConfigureAwait(false);

        if (outcome?.After is { } after)
        {
            alert.Observe(after);
        }

        if (outcome is null)
        {
            return Error(StatusCodes.Status503ServiceUnavailable, "unavailable", error ?? location.Reason ?? "The AIOC is not available.");
        }

        if (outcome.Invalid is { } invalid)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid-change", invalid);
        }

        if (outcome.Refusal is TxRefusalReason.RefusedByProfile)
        {
            return Results.Json(
                new AiocRefusalDto(
                    "profile-refused",
                    TxCoordinator.ErrorCode(TxRefusalReason.RefusedByProfile),
                    $"Refused for the radio profile {profile.Name}: {profile.AiocRefusalReason}",
                    [.. outcome.Risks.Select(r => new AiocFlagDto(r.Id, r.Description))]),
                AiocJsonContext.Default.AiocRefusalDto,
                statusCode: StatusCodes.Status409Conflict);
        }

        if (outcome.Refusal is { } refused)
        {
            var message = refused == TxRefusalReason.TxDisabled
                ? "This change can transmit on its own; it needs Tx.Enabled=true in the server configuration and Arm TX on this page."
                : "This change can transmit on its own; arm TX on this page first.";
            return Results.Json(
                new AiocRefusalDto("tx-capable-refused", TxCoordinator.ErrorCode(refused), message, [.. outcome.Risks.Select(r => new AiocFlagDto(r.Id, r.Description))]),
                AiocJsonContext.Default.AiocRefusalDto,
                statusCode: StatusCodes.Status409Conflict);
        }

        return Results.Json(Status(location, outcome.After, null, profile), AiocJsonContext.Default.AiocStatusDto);
    }

    private static AiocStatusDto Status(AiocHidLocation location, AiocSettings? settings, string? error, RadioProfile profile)
    {
        if (settings is null)
        {
            return new AiocStatusDto(false, error ?? location.Reason, null, null, [], [], profile.Id, AiocSourceNames.Format(profile.AiocPttSourcesUsed), AiocSourceNames.Format(profile.AiocPttSourcesRefused), profile.AiocRefusalReason);
        }

        var notes = new List<string>();
        if (settings.MagicValid)
        {
            notes.Add("Register interface present (firmware 1.3 or later).");
        }

        if (settings.FoxhuntPresent)
        {
            notes.Add("Fox hunt registers present (firmware 1.4 or later).");
        }

        return new AiocStatusDto(
            true,
            null,
            new AiocDeviceDto(location.Client?.Path ?? string.Empty, location.FirmwareHint, notes),
            ToDto(settings),
            [.. AiocTxRisk.ActiveTransmitCapable(settings, profile.AiocPttSourcesUsed).Select(r => new AiocFlagDto(r.Id, r.Description))],
            [.. AiocAlertMonitor.AlertsOf(settings, profile).Select(r => new AiocFlagDto(r.Id, r.Description))],
            profile.Id,
            AiocSourceNames.Format(profile.AiocPttSourcesUsed),
            AiocSourceNames.Format(profile.AiocPttSourcesRefused),
            profile.AiocRefusalReason);
    }

    private static AiocSettings Factory(AiocSettings current) => new(AiocDefaults.ApplyTo(current.Registers));

    private static void Record(ITxAuditSink audit, TimeProvider time, TxAuditKind kind, string holder, TxRefusalReason refusal, string detail)
    {
        try
        {
            audit.Record(new TxAuditEvent(time.GetUtcNow(), kind, holder, AuditPathId, null, refusal, null, null, detail));
        }
        catch (Exception)
        {
            // The file sink never throws; a failing sink must not hide the refusal.
        }
    }

    private static IResult Error(int status, string code, string message) =>
        Results.Json(new AiocErrorDto(code, message), AiocJsonContext.Default.AiocErrorDto, statusCode: status);

    private enum AiocOperation
    {
        Settings,
        Store,
        Defaults,
    }

    private sealed record WriteOutcome(AiocSettings? After, IReadOnlyList<AiocTxRiskItem> Risks, string? Invalid, TxRefusalReason? Refusal = null);
}

/// <summary>The body of the AIOC write endpoints.</summary>
/// <param name="ConnectionId">The caller's control connection (page), for the arm check.</param>
/// <param name="Confirm">Must be <see langword="true"/>.</param>
/// <param name="Changes">The changes (settings endpoint only).</param>
internal sealed record AiocWriteRequest(string? ConnectionId, bool Confirm, AiocChangesDto? Changes);

/// <summary>A change set; omitted fields stay as they are.</summary>
internal sealed record AiocChangesDto
{
    /// <summary>Gets the PTT1 sources, aioc-util style (<c>CM108GPIO3|SERIALDTRNRTS</c>, <c>NONE</c>).</summary>
    public string? Ptt1Source { get; init; }

    /// <summary>Gets the PTT2 sources.</summary>
    public string? Ptt2Source { get; init; }

    /// <summary>Gets the volume-up button source.</summary>
    public string? VolumeUpSource { get; init; }

    /// <summary>Gets the volume-down button source.</summary>
    public string? VolumeDownSource { get; init; }

    /// <summary>Gets the playback-mute button source.</summary>
    public string? PlaybackMuteSource { get; init; }

    /// <summary>Gets the record-mute button source.</summary>
    public string? RecordMuteSource { get; init; }

    /// <summary>Gets the VPTT threshold.</summary>
    public ushort? VpttThreshold { get; init; }

    /// <summary>Gets the VPTT trailing time in ms.</summary>
    public double? VpttTimeoutMs { get; init; }

    /// <summary>Gets the VCOS threshold.</summary>
    public ushort? VcosThreshold { get; init; }

    /// <summary>Gets the VCOS trailing time in ms.</summary>
    public double? VcosTimeoutMs { get; init; }

    /// <summary>Gets the USB vendor id.</summary>
    public ushort? UsbVid { get; init; }

    /// <summary>Gets the USB product id.</summary>
    public ushort? UsbPid { get; init; }

    /// <summary>Gets the fox hunt volume.</summary>
    public ushort? FoxhuntVolume { get; init; }

    /// <summary>Gets the fox hunt WPM.</summary>
    public byte? FoxhuntWpm { get; init; }

    /// <summary>Gets the fox hunt interval in seconds.</summary>
    public byte? FoxhuntInterval { get; init; }

    /// <summary>Gets the fox hunt message.</summary>
    public string? FoxhuntMessage { get; init; }
}

/// <summary>The decoded AIOC settings.</summary>
internal sealed record AiocSettingsDto(
    bool MagicValid,
    string Ptt1Source,
    string Ptt2Source,
    string VolumeUpSource,
    string VolumeDownSource,
    string PlaybackMuteSource,
    string RecordMuteSource,
    int VpttThreshold,
    double VpttTimeoutMs,
    int VcosThreshold,
    double VcosTimeoutMs,
    int UsbVid,
    int UsbPid,
    bool FoxhuntPresent,
    int FoxhuntVolume,
    int FoxhuntWpm,
    int FoxhuntInterval,
    string FoxhuntMessage,
    int RxGain,
    bool TxBoost,
    bool Ptt1Active,
    bool Ptt2Active,
    bool VpttActive,
    bool VcosActive);

/// <summary>The located device.</summary>
internal sealed record AiocDeviceDto(string Path, string? BcdDevice, IReadOnlyList<string> Firmware);

/// <summary>A transmit-capable item.</summary>
internal sealed record AiocFlagDto(string Id, string Description);

/// <summary>The response of <c>GET /api/aioc</c> and of a successful write.</summary>
internal sealed record AiocStatusDto(
    bool Available,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason,
    AiocDeviceDto? Device,
    AiocSettingsDto? Settings,
    IReadOnlyList<AiocFlagDto> Flags,
    IReadOnlyList<AiocFlagDto> Alerts,
    string Profile,
    string ProfilePttSources,
    string RefusedPttSources,
    string RefusedReason);

/// <summary>The 409 response for a refused transmit-capable change.</summary>
internal sealed record AiocRefusalDto(string Error, string Refusal, string Message, IReadOnlyList<AiocFlagDto> Items);

/// <summary>An error response.</summary>
internal sealed record AiocErrorDto(string Error, string Message);

/// <summary>Source-generated JSON metadata of the AIOC API (camelCase).</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(AiocWriteRequest))]
[JsonSerializable(typeof(AiocStatusDto))]
[JsonSerializable(typeof(AiocRefusalDto))]
[JsonSerializable(typeof(AiocErrorDto))]
internal sealed partial class AiocJsonContext : JsonSerializerContext;
