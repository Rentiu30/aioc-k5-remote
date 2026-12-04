// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Safety;
using AiocK5Remote.Radios.Quansheng.Mirror;

namespace AiocK5Remote.Server.Tx;

/// <summary>
/// Watches the radio display after a granted PTT key and decides once whether the radio transmits: confirmed by the
/// status-bar TX flag or the <c>TX</c> label on the main VFO, refused by a refusal state text (for example
/// <c>TX DISABLE</c>) or when neither arrives within the timeout (see <see cref="TxCoordinator.RadioConfirmTimeout"/>).
/// </summary>
/// <remarks>Handlers are short and never block; the decision callback runs exactly once, on the driver's or the timer's thread.</remarks>
internal sealed class RadioTxConfirmation : IDisposable
{
    /// <summary>The refusal text reported when no TX indicator arrived in time.</summary>
    public const string NoIndicator = "no TX indicator";

    private readonly QuanshengMirrorDriver _driver;
    private readonly TimeSpan _timeout;
    private readonly TimeProvider _time;
    private readonly long _keyRequestedAt;
    private readonly Action<RadioTxConfirmation, string?, TimeSpan> _decided;
    private ITimer? _timer;
    private int _done;
    private int _disposed;

    /// <summary>Create the confirmation; call <see cref="Start"/> to begin watching.</summary>
    /// <param name="driver">The radio driver.</param>
    /// <param name="lease">The granted lease.</param>
    /// <param name="timeout">How long to wait for a TX indicator.</param>
    /// <param name="time">Clock.</param>
    /// <param name="keyRequestedAt">The <see cref="TimeProvider.GetTimestamp"/> value taken when the key was requested.</param>
    /// <param name="decided">Called once with the refusal text (<see langword="null"/> when confirmed) and the time since the key request.</param>
    public RadioTxConfirmation(
        QuanshengMirrorDriver driver,
        TxLease lease,
        TimeSpan timeout,
        TimeProvider time,
        long keyRequestedAt,
        Action<RadioTxConfirmation, string?, TimeSpan> decided)
    {
        ArgumentNullException.ThrowIfNull(driver);
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(decided);
        _driver = driver;
        Lease = lease;
        _timeout = timeout;
        _time = time;
        _keyRequestedAt = keyRequestedAt;
        _decided = decided;
    }

    /// <summary>Gets the lease being confirmed.</summary>
    public TxLease Lease { get; }

    /// <summary>Gets the timeout.</summary>
    public TimeSpan Timeout => _timeout;

    /// <summary>Subscribe to the display, start the timer and evaluate what the display already shows.</summary>
    public void Start()
    {
        _timer = _time.CreateTimer(_ => Evaluate(final: true), null, _timeout, System.Threading.Timeout.InfiniteTimeSpan);
        _driver.MirrorStateChanged += OnMirrorStateChanged;
        if (Volatile.Read(ref _done) != 0)
        {
            // Decided (or disposed) while subscribing: make sure nothing stays attached.
            Stop();
            return;
        }

        Evaluate(final: false);
    }

    /// <summary>Stop watching (idempotent); no decision is reported afterwards.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Interlocked.Exchange(ref _done, 1);
        Stop();
    }

    private void OnMirrorStateChanged(object? sender, EventArgs e) => Evaluate(final: false);

    private void Evaluate(bool final)
    {
        if (Volatile.Read(ref _done) != 0)
        {
            return;
        }

        var indication = _driver.TxIndicationSinceLastPress;
        string? refusal;
        if (indication is { Transmitting: true })
        {
            refusal = null;
        }
        else if (indication?.Refusal is { } shown)
        {
            refusal = shown;
        }
        else if (final)
        {
            refusal = NoIndicator;
        }
        else
        {
            return;
        }

        if (Interlocked.Exchange(ref _done, 1) != 0)
        {
            return;
        }

        Stop();
        _decided(this, refusal, _time.GetElapsedTime(_keyRequestedAt));
    }

    private void Stop()
    {
        _driver.MirrorStateChanged -= OnMirrorStateChanged;
        _timer?.Dispose();
    }
}
