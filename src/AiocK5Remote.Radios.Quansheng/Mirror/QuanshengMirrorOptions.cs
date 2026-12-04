// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>Timing settings of <see cref="QuanshengMirrorDriver"/>.</summary>
public sealed class QuanshengMirrorOptions
{
    /// <summary>Gets the time between the EXIT press and its release in the connect sequence. Default: 300 ms.</summary>
    public TimeSpan RedrawKeyGap { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Gets how long after the dock Hello the version reply may take before UI elements alone are accepted with a
    /// "No version reply" warning. Default: 2 s.
    /// </summary>
    public TimeSpan VersionReplyTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets how long the UI stream may stay silent before the dock Hello is sent again. Default: 3 s.</summary>
    public TimeSpan UiSilenceTimeout { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Gets the minimum time between two dock Hellos sent by the watchdog. Default: 5 s.</summary>
    public TimeSpan HelloRetryMinInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets the period of the silence watchdog. Default: 1 s.</summary>
    public TimeSpan WatchdogPeriod { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets the first back-off after the link is lost; it doubles per failed attempt. Default: 1 s.</summary>
    public TimeSpan ReconnectInitialDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets the longest back-off between reconnect attempts. Default: 10 s.</summary>
    public TimeSpan ReconnectMaxDelay { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets the deadline of one frame write; a missed deadline counts as link loss. Default: 1 s.</summary>
    public TimeSpan WriteTimeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets how long a function macro holds each key before releasing it. Default: 150 ms.</summary>
    public TimeSpan KeyPressDuration { get; init; } = TimeSpan.FromMilliseconds(150);

    /// <summary>Gets the pause between the F release and the next key of a function macro. Default: 250 ms.</summary>
    public TimeSpan FunctionKeyGap { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Gets how long a long-press macro (F long = key lock) holds the key. Default: 1500 ms.</summary>
    public TimeSpan LongPressDuration { get; init; } = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// Gets how long after the connect sequence's dock Hello the driver reports what the radio sent
    /// (<see cref="QuanshengLinkReportKind.ConnectSummary"/>). Default: 5 s.
    /// </summary>
    public TimeSpan ConnectReportDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets how long a connected link with an active UI stream may go without display content (after the dock Hello
    /// or the previous recovery attempt) before the driver makes a redraw recovery attempt (one EXIT click). Default: 3 s.
    /// </summary>
    public TimeSpan RedrawRecoveryDelay { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Gets the most redraw recovery attempts per link; skipped attempts (transmitting, key held, macro running) count
    /// too. 0 disables the recovery (the give-up report is still raised). Default: 2.
    /// </summary>
    public int MaxRedrawRecoveryAttempts { get; init; } = 2;

    /// <summary>
    /// Gets how long an EEPROM session waits for the radio's reply (0x051C data or 0x051E acknowledgement) to one
    /// EEPROM frame. Default: 1.5 s.
    /// </summary>
    public TimeSpan EepromReplyTimeout { get; init; } = TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// Gets how many times an EEPROM read chunk is retried after a reply timeout (writes are never retried; their
    /// read-back decides). 0 disables retries. Default: 2.
    /// </summary>
    public int EepromRetries { get; init; } = 2;

    /// <summary>
    /// Gets the pause after each EEPROM reply before the next EEPROM frame, so the radio's main loop can run.
    /// Default: 10 ms.
    /// </summary>
    public TimeSpan EepromFrameGap { get; init; } = TimeSpan.FromMilliseconds(10);

    /// <summary>
    /// Gets how long after the end of an EEPROM session that sent a frame the mirror PTT stays refused: the firmware's
    /// 6 s serial-configuration window (<c>misc.h:342</c>, during which it ends TX and ignores PTT) plus a margin.
    /// 0 disables the hold-off. Default: 6.5 s.
    /// </summary>
    public TimeSpan SerialConfigHoldOff { get; init; } = TimeSpan.FromSeconds(6.5);

    /// <summary>
    /// Gets how long a direct control (<see cref="QuanshengMirrorDriver.ExecuteControlAsync"/>) waits for the display to
    /// show the result of its keys before it counts the attempt as failed. A real capture measured about 50 ms from a key
    /// frame to the redraw it caused; the firmware redraws at once on a key (<c>gUpdateDisplay</c>). Default: 1.5 s.
    /// </summary>
    public TimeSpan ControlVerifyTimeout { get; init; } = TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// Gets how many times a direct control sends its keys before it gives up (the first attempt included; before a
    /// retry a long EXIT clears a half-typed entry or a pending F). Default: 3.
    /// </summary>
    public int ControlAttempts { get; init; } = 3;

    /// <summary>
    /// Gets how long the display must keep showing the goal of a direct control before it counts as reached, so a redraw
    /// still in progress is not taken for the result. Default: 150 ms.
    /// </summary>
    public TimeSpan ControlSettleTime { get; init; } = TimeSpan.FromMilliseconds(150);

    /// <summary>
    /// Gets how long the UI stream must stay quiet before a full redraw in progress (ClearLines of rows 1-7 and the
    /// slots drawn after it) counts as complete. Until then viewers keep the last complete frame
    /// (<see cref="QuanshengLcdModel.FrameOpen"/>). The firmware draws slot B 10-16 ms after slot A. Default: 40 ms.
    /// </summary>
    public TimeSpan FrameQuietTime { get; init; } = TimeSpan.FromMilliseconds(40);

    /// <summary>Check the settings.</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="RedrawKeyGap"/>, <see cref="SerialConfigHoldOff"/> or <see cref="ControlSettleTime"/> is negative,
    /// another duration (<see cref="FrameQuietTime"/> included) is zero or negative, <see cref="MaxRedrawRecoveryAttempts"/> or <see cref="EepromRetries"/> is
    /// negative, <see cref="ControlAttempts"/> is below 1, or <see cref="ReconnectInitialDelay"/> is longer than
    /// <see cref="ReconnectMaxDelay"/>.
    /// </exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(RedrawKeyGap, TimeSpan.Zero, nameof(RedrawKeyGap));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(VersionReplyTimeout, TimeSpan.Zero, nameof(VersionReplyTimeout));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(UiSilenceTimeout, TimeSpan.Zero, nameof(UiSilenceTimeout));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(HelloRetryMinInterval, TimeSpan.Zero, nameof(HelloRetryMinInterval));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(WatchdogPeriod, TimeSpan.Zero, nameof(WatchdogPeriod));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ReconnectInitialDelay, TimeSpan.Zero, nameof(ReconnectInitialDelay));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ReconnectMaxDelay, TimeSpan.Zero, nameof(ReconnectMaxDelay));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ReconnectInitialDelay, ReconnectMaxDelay, nameof(ReconnectInitialDelay));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(WriteTimeout, TimeSpan.Zero, nameof(WriteTimeout));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(KeyPressDuration, TimeSpan.Zero, nameof(KeyPressDuration));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(FunctionKeyGap, TimeSpan.Zero, nameof(FunctionKeyGap));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(LongPressDuration, TimeSpan.Zero, nameof(LongPressDuration));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ConnectReportDelay, TimeSpan.Zero, nameof(ConnectReportDelay));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(RedrawRecoveryDelay, TimeSpan.Zero, nameof(RedrawRecoveryDelay));
        ArgumentOutOfRangeException.ThrowIfNegative(MaxRedrawRecoveryAttempts, nameof(MaxRedrawRecoveryAttempts));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(EepromReplyTimeout, TimeSpan.Zero, nameof(EepromReplyTimeout));
        ArgumentOutOfRangeException.ThrowIfNegative(EepromRetries, nameof(EepromRetries));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(EepromFrameGap, TimeSpan.Zero, nameof(EepromFrameGap));
        ArgumentOutOfRangeException.ThrowIfLessThan(SerialConfigHoldOff, TimeSpan.Zero, nameof(SerialConfigHoldOff));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ControlVerifyTimeout, TimeSpan.Zero, nameof(ControlVerifyTimeout));
        ArgumentOutOfRangeException.ThrowIfLessThan(ControlAttempts, 1, nameof(ControlAttempts));
        ArgumentOutOfRangeException.ThrowIfLessThan(ControlSettleTime, TimeSpan.Zero, nameof(ControlSettleTime));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(FrameQuietTime, TimeSpan.Zero, nameof(FrameQuietTime));
    }
}
