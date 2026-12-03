// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Radios.Quansheng.Mirror;

namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>
/// EEPROM access through a <see cref="QuanshengMirrorDriver"/>: exclusive sessions that read and write the radio's
/// memory one frame at a time through the driver's single writer, and that never overlap with the mirror PTT.
/// </summary>
/// <remarks>
/// <para>
/// EEPROM frames are only sent from a <see cref="QuanshengEepromSession"/> inside <see cref="RunSessionAsync"/>. A
/// session is refused while the mirror PTT is keyed or a key request is in flight, while a mirrored keypad key is held
/// or a function macro runs, without a version reply on the
/// current link, on a radio with a custom AES key or lock screen, and on firmware other than QuanshengDock 0.32.21q.
/// </para>
/// <para>
/// While a session runs, and for <see cref="QuanshengMirrorOptions.SerialConfigHoldOff"/> after a session that sent a
/// frame (the firmware's 6 s serial-configuration window, <c>misc.h:342</c>), the mirror PTT refuses to key
/// (<see cref="BlocksPtt"/>). Both checks run under the driver's lock, so a key request and a session start can never
/// both proceed.
/// </para>
/// <para>
/// While a session runs the driver also refuses mirrored keypad presses and function macros (a key event can make the
/// firmware write its settings back from RAM over a block just written, <c>app/app.c:1566-1576</c>,
/// <c>app/app.c:1846-1851</c>) and skips the redraw recovery; key releases are always sent.
/// </para>
/// </remarks>
public sealed class QuanshengEepromEngine
{
    private readonly QuanshengMirrorDriver _driver;

    // Guarded by the driver lock.
    private bool _busy;
    private DateTimeOffset? _holdOffUntil;
    private ITimer? _holdOffTimer;

    /// <summary>Create the engine of a driver.</summary>
    /// <param name="driver">The driver whose link and writer the sessions use.</param>
    internal QuanshengEepromEngine(QuanshengMirrorDriver driver)
    {
        ArgumentNullException.ThrowIfNull(driver);
        _driver = driver;
    }

    /// <summary>
    /// Occurs when <see cref="IsBusy"/> or <see cref="BlocksPtt"/> changes: a session starts or ends, or the hold-off
    /// ends. Raised outside any lock; exceptions thrown by handlers are ignored.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>Gets a value indicating whether a session is running.</summary>
    public bool IsBusy
    {
        get
        {
            lock (_driver.Gate)
            {
                return _busy;
            }
        }
    }

    /// <summary>
    /// Gets when the PTT hold-off after the last session that sent a frame ends, or <see langword="null"/> when no
    /// such session ran. The value stays after it passed; compare with the clock or use <see cref="BlocksPtt"/>.
    /// </summary>
    public DateTimeOffset? HoldOffUntil
    {
        get
        {
            lock (_driver.Gate)
            {
                return _holdOffUntil;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the mirror PTT must refuse to key: a session runs, or the hold-off after the last
    /// session has not ended yet.
    /// </summary>
    public bool BlocksPtt
    {
        get
        {
            lock (_driver.Gate)
            {
                return BlocksPttLocked();
            }
        }
    }

    /// <summary>
    /// Run an exclusive EEPROM session. The session object is only valid until <paramref name="body"/> returns.
    /// </summary>
    /// <typeparam name="T">The result of the body.</typeparam>
    /// <param name="body">Reads and writes through the session.</param>
    /// <param name="cancellationToken">Passed to the body; cancels waiting for the writer and for replies.</param>
    /// <returns>The body's result.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> is <see langword="null"/>.</exception>
    /// <exception cref="QuanshengEepromException">
    /// The session was refused (<see cref="QuanshengEepromRefusal.NotConnected"/>,
    /// <see cref="QuanshengEepromRefusal.Busy"/>, <see cref="QuanshengEepromRefusal.Transmitting"/>,
    /// <see cref="QuanshengEepromRefusal.NoVersionReply"/>, <see cref="QuanshengEepromRefusal.Locked"/>,
    /// <see cref="QuanshengEepromRefusal.UnsupportedFirmware"/>) before any frame was sent, or the body failed.
    /// </exception>
    public async Task<T> RunSessionAsync<T>(Func<QuanshengEepromSession, CancellationToken, Task<T>> body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        cancellationToken.ThrowIfCancellationRequested();
        QuanshengEepromSession session;
        lock (_driver.Gate)
        {
            // Same lock as the PTT encoder's BlocksPtt check: IsKeyed is true from the start of a key request, so either
            // this start sees the request, or the request's encoder sees _busy.
            var link = _driver.ConnectedLinkLocked;
            var version = _driver.VersionInfoLocked;
            (QuanshengEepromRefusal Refusal, string Message)? refusal =
                link is null ? (QuanshengEepromRefusal.NotConnected, "The radio is not connected.")
                : _busy ? (QuanshengEepromRefusal.Busy, "Another radio memory operation is running.")
                : _driver.MirrorPtt.IsKeyed ? (QuanshengEepromRefusal.Transmitting, "The radio is transmitting (or a transmit request is in flight).")
                : _driver.KeypadActiveLocked ? (QuanshengEepromRefusal.KeypadActive, "A keypad key is held or a function button runs; try again when it has ended.")
                : version is null ? (QuanshengEepromRefusal.NoVersionReply, "The radio has not answered the dock Hello; its lock state is unknown.")
                : version.HasCustomAesKey || version.IsInLockScreen
                    ? (QuanshengEepromRefusal.Locked, "The radio is locked (custom AES key or lock screen); it would answer reads with zeros and skip writes.")
                : !version.IsSupportedFirmware
                    ? (QuanshengEepromRefusal.UnsupportedFirmware, $"Firmware '{version.Version}' is not QuanshengDock 0.32.21q; the memory layout is only verified for that version.")
                : null;
            if (refusal is { } refused)
            {
                throw new QuanshengEepromException(refused.Refusal, refused.Message);
            }

            _busy = true;
            session = new QuanshengEepromSession(_driver, link!);
        }

        RaiseChanged();
        try
        {
            return await body(session, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            session.Close();
            ITimer? replaced = null;
            var holdOff = _driver.Options.SerialConfigHoldOff;
            lock (_driver.Gate)
            {
                _busy = false;
                if (session.FramesSent && holdOff > TimeSpan.Zero)
                {
                    _holdOffUntil = _driver.Time.GetUtcNow() + holdOff;
                    replaced = _holdOffTimer;
                    _holdOffTimer = _driver.Time.CreateTimer(_ => RaiseChanged(), null, holdOff, Timeout.InfiniteTimeSpan);
                }
            }

            replaced?.Dispose();
            RaiseChanged();
        }
    }

    /// <summary>Gets a value indicating whether a session is running. The caller holds the driver lock.</summary>
    internal bool IsBusyLocked => _busy;

    /// <summary>Check whether the mirror PTT must refuse to key. The caller holds the driver lock.</summary>
    /// <returns><see langword="true"/> while a session runs or the hold-off has not ended.</returns>
    internal bool BlocksPttLocked() =>
        _busy || (_holdOffUntil is DateTimeOffset until && _driver.Time.GetUtcNow() < until);

    /// <summary>Stop the hold-off timer (the hold-off itself stays).</summary>
    internal void StopTimer()
    {
        ITimer? timer;
        lock (_driver.Gate)
        {
            timer = _holdOffTimer;
            _holdOffTimer = null;
        }

        timer?.Dispose();
    }

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception)
        {
            // A subscriber must not break a session.
        }
    }
}
