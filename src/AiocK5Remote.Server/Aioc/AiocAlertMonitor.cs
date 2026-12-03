// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Safety;
using AiocK5Remote.Hardware.Aioc;
using AiocK5Remote.Server.Configuration;
using AiocK5Remote.Server.Radio;
using Microsoft.Extensions.Options;

namespace AiocK5Remote.Server.Aioc;

/// <summary>
/// Watches the AIOC for states that key the radio outside the TX guard: a PTT source the radio profile refuses (for the
/// Quansheng profile SERIALRTS or SERIALNDTRRTS, set for example with aioc-util or stored in flash earlier), or a PTT
/// output that is active while the profile never keys through the AIOC. The AIOC is read every
/// <c>AiocK5Remote:Aioc:AlertCheckInterval</c> and whenever the settings page reads or writes it. The alert is shown as the
/// red banner on every console page and on the AIOC page, and each newly detected item is audited once
/// (<see cref="TxAuditKind.SettingAlert"/>). An unavailable AIOC clears the alert (nothing can be read).
/// </summary>
internal sealed class AiocAlertMonitor : BackgroundService
{
    private readonly AiocHidService _hid;
    private readonly RadioProfile _profile;
    private readonly ITxAuditSink _audit;
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;
    private readonly bool _disabled;
    private readonly ILogger<AiocAlertMonitor> _logger;
    private readonly Lock _gate = new();
    private IReadOnlyList<AiocTxRiskItem> _alerts = [];
    private string? _text;

    /// <summary>Create the monitor.</summary>
    /// <param name="hid">The AIOC HID connection.</param>
    /// <param name="radio">The radio host (for the profile).</param>
    /// <param name="audit">The TX audit sink.</param>
    /// <param name="time">Clock.</param>
    /// <param name="options">Server settings.</param>
    /// <param name="logger">Logger.</param>
    public AiocAlertMonitor(AiocHidService hid, RadioHost radio, ITxAuditSink audit, TimeProvider time, IOptions<AiocK5RemoteOptions> options, ILogger<AiocAlertMonitor> logger)
    {
        ArgumentNullException.ThrowIfNull(hid);
        ArgumentNullException.ThrowIfNull(radio);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _hid = hid;
        _profile = radio.Profile;
        _audit = audit;
        _time = time;
        _interval = options.Value.Aioc.AlertCheckInterval;
        _disabled = string.Equals(options.Value.Aioc.Hid, "none", StringComparison.OrdinalIgnoreCase);
        _logger = logger;
    }

    /// <summary>Gets the current alert items (empty when nothing is wrong or the AIOC cannot be read).</summary>
    public IReadOnlyList<AiocTxRiskItem> Alerts
    {
        get
        {
            lock (_gate)
            {
                return _alerts;
            }
        }
    }

    /// <summary>Gets the alert text for the console banner, or <see langword="null"/> when nothing is wrong.</summary>
    public string? AlertText
    {
        get
        {
            lock (_gate)
            {
                return _text;
            }
        }
    }

    /// <summary>Build the alert of a settings set read back from the AIOC.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="profile">The radio profile.</param>
    /// <returns>The alert items.</returns>
    public static IReadOnlyList<AiocTxRiskItem> AlertsOf(AiocSettings settings, RadioProfile profile)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(profile);
        return AiocTxRisk.KeyingAlerts(settings, profile.AiocPttSourcesRefused, profile.AiocPttSourcesUsed);
    }

    /// <summary>Build the banner text of alert items.</summary>
    /// <param name="alerts">The items.</param>
    /// <param name="profile">The radio profile (for the reason).</param>
    /// <returns>The text, or <see langword="null"/> when there is none.</returns>
    public static string? TextOf(IReadOnlyList<AiocTxRiskItem> alerts, RadioProfile profile)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(profile);
        if (alerts.Count == 0)
        {
            return null;
        }

        var text = $"AIOC alert: {string.Join("; ", alerts.Select(a => a.Description))}. This keys the radio outside aioc-k5-remote's TX guard. "
            + "Open the AIOC settings and clear the source now (clearing always works; loading the defaults needs TX enabled and armed).";
        var refused = alerts.Any(a => a.Id is AiocTxRisk.Ptt1SourceRefused or AiocTxRisk.Ptt2SourceRefused);
        return refused && profile.AiocRefusalReason.Length > 0 ? $"{text} ({profile.AiocRefusalReason})" : text;
    }

    /// <summary>Read the AIOC now and update the alert.</summary>
    /// <param name="cancellationToken">Cancels waiting for the device.</param>
    /// <returns>A task that completes when the AIOC was read.</returns>
    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        var (_, settings, _) = await _hid.RunAsync((client, ct) => client.ReadAllAsync(ct), cancellationToken).ConfigureAwait(false);
        Observe(settings);
    }

    /// <summary>Update the alert from a settings set the page just read back (<see langword="null"/>: unavailable).</summary>
    /// <param name="settings">The settings, or <see langword="null"/>.</param>
    public void Observe(AiocSettings? settings)
    {
        var alerts = settings is null ? [] : AlertsOf(settings, _profile);
        List<AiocTxRiskItem> detected;
        bool cleared;
        lock (_gate)
        {
            var before = _alerts.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            detected = [.. alerts.Where(a => !before.Contains(a.Id))];
            cleared = _alerts.Count > 0 && alerts.Count == 0;
            _alerts = alerts;
            _text = TextOf(alerts, _profile);
        }

        foreach (var item in detected)
        {
            _logger.LogWarning("AIOC alert: {Alert}; the radio can be keyed outside the TX guard.", item.Description);
            try
            {
                _audit.Record(new TxAuditEvent(_time.GetUtcNow(), TxAuditKind.SettingAlert, "aioc", AiocSettingsEndpoints.AuditPathId, null, TxRefusalReason.None, null, null, item.Description));
            }
            catch (Exception ex)
            {
                // The file sink never throws; a failing sink must not hide the alert.
                _logger.LogError(ex, "The AIOC alert could not be audited.");
            }
        }

        if (cleared)
        {
            _logger.LogInformation(settings is null ? "AIOC alert cleared: the AIOC cannot be read." : "AIOC alert cleared.");
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_disabled || _interval <= TimeSpan.Zero)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckAsync(stoppingToken).ConfigureAwait(false);
                await Task.Delay(_interval, _time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // AiocHidService already turns device failures into "unavailable"; anything else is logged and retried.
                _logger.LogWarning(ex, "Reading the AIOC for the alert failed.");
                try
                {
                    await Task.Delay(_interval, _time, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
