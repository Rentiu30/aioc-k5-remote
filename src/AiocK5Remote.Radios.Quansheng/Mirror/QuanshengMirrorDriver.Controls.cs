// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Globalization;
using AiocK5Remote.Radios.Quansheng.Eeprom;
using AiocK5Remote.Radios.Quansheng.Protocol;

namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>
/// The direct controls of the mirror driver: goal-directed key sequences with read-back from the mirrored display.
/// </summary>
/// <remarks>
/// <para>
/// The radio only takes key presses, so every control reads the state from the display, sends the keys of the QuanshengDock
/// firmware 0.32.21q (<c>app/main.c</c>, <c>app/action.c</c>), and waits until the display shows the goal
/// (<see cref="QuanshengMirrorOptions.ControlVerifyTimeout"/>, held for <see cref="QuanshengMirrorOptions.ControlSettleTime"/>).
/// A failed attempt is retried up to <see cref="QuanshengMirrorOptions.ControlAttempts"/> times; before a retry a long EXIT
/// clears a half-typed entry or a pending F (<c>app/main.c:460-525</c>, <c>app/app.c:1730-1734</c>). Then the control gives up
/// with a message that names what the display shows.
/// </para>
/// <para>
/// A control runs under the function-macro lock (one at a time, refused at once while another runs), is refused while an
/// EEPROM session runs, while the mirror PTT is keyed or a key request is in flight, and while the radio shows that it
/// transmits. Every key frame re-checks the EEPROM session and the PTT under the writer lock and aborts the sequence when PTT
/// keyed meanwhile. A control never sends the PTT key, and it does not send its release when a PTT key frame replaced its key
/// (the firmware lets a held key go when another key is pressed, so that release would end the transmission).
/// </para>
/// </remarks>
public sealed partial class QuanshengMirrorDriver
{
    private const string PowerOrder = "LMH";
    private const int MaxBandPresses = 8;
    private const int MaxCorrectionSteps = 3;
    private const int MaxExitPresses = 3;
    private const int Band350 = 4;

    /// <summary>Occurs when a direct control or a function macro starts or ends (see <see cref="IsControlRunning"/>).</summary>
    public event EventHandler? ControlRunningChanged;

    /// <summary>
    /// Gets a value indicating whether a direct control or a function macro runs; the TX coordinator refuses PTT while it is
    /// <see langword="true"/>.
    /// </summary>
    public bool IsControlRunning
    {
        get
        {
            lock (_gate)
            {
                return _macroLock.CurrentCount == 0;
            }
        }
    }

    /// <summary>Reach the goal of a direct control with key presses, verified on the mirrored display.</summary>
    /// <param name="request">The control.</param>
    /// <param name="cancellationToken">Cancels the control; a held key is released first.</param>
    /// <returns>
    /// The result: <see cref="QuanshengControlResult.Ok"/> when the display shows the goal, otherwise one of the error ids of
    /// <see cref="QuanshengControlResult"/> with a message for the operator.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task<QuanshengControlResult> ExecuteControlAsync(QuanshengControlRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (MainScreen is null || !IsLinkUp)
        {
            return QuanshengControlResult.Failure(QuanshengControlResult.NotConnected, "The radio is not connected.", 0);
        }

        if (!await _macroLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return QuanshengControlResult.Failure(QuanshengControlResult.Busy, "Another radio control is still running; try again when it has finished.", 0);
        }

        RaiseControlRunningChanged();
        var run = new ControlRun(request);
        try
        {
            lock (_gate)
            {
                if (_eeprom.IsBusyLocked)
                {
                    return QuanshengControlResult.Failure(QuanshengControlResult.MemoryBusy, "The radio memory is being read or written; try again when it has finished.", 0);
                }
            }

            if (_mirrorPtt.IsKeyed)
            {
                return QuanshengControlResult.Failure(QuanshengControlResult.Transmitting, "The radio is transmitting; controls are locked until PTT is released.", 0);
            }

            return await RunControlAsync(run, cancellationToken).ConfigureAwait(false);
        }
        catch (ControlAbortException ex)
        {
            return QuanshengControlResult.Failure(ex.Error, ex.Message, run.KeysSent);
        }
        catch (QuanshengEepromException)
        {
            return QuanshengControlResult.Failure(QuanshengControlResult.MemoryBusy, "The radio memory is being read or written; the control stopped.", run.KeysSent);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException)
        {
            RecordError(ex);
            return QuanshengControlResult.Failure(QuanshengControlResult.NotConnected, "The radio link was lost; the control stopped.", run.KeysSent);
        }
        finally
        {
            _macroLock.Release();
            RaiseControlRunningChanged();
        }
    }

    private static QuanshengVfoReadout? SlotOf(QuanshengMainScreen screen, int slot) => slot == 0 ? screen.SlotA : screen.SlotB;

    private static string SlotName(int slot) => slot == 0 ? "A" : "B";

    private static string Mhz(long hz) =>
        string.Create(CultureInfo.InvariantCulture, $"{hz / 1_000_000}.{hz % 1_000_000 / 1000:D3} {hz % 1000 / 10:D2}");

    private static string Describe(QuanshengVfoReadout? slot) => slot switch
    {
        null => "nothing",
        { State: { } state } => state,
        { IsMemoryChannel: true, Channel: { } channel } => string.Create(CultureInfo.InvariantCulture, $"channel {channel}"),
        { IsMemoryChannel: true } => "a memory channel being selected",
        { FrequencyHz: { } hz } => Mhz(hz),
        { Display: QuanshengVfoDisplay.Frequency } => "a frequency of 1 GHz or more",
        _ => "no frequency (an entry may be pending)",
    };

    private static string ScreenText(QuanshengMainScreen screen) => screen.Kind switch
    {
        QuanshengScreenKind.Menu => "the menu",
        QuanshengScreenKind.Scanner => "the scanner",
        QuanshengScreenKind.FmRadio => "the FM radio",
        QuanshengScreenKind.Locked => "the keypad lock hint",
        QuanshengScreenKind.Main => "the main screen",
        QuanshengScreenKind.Unknown => "nothing yet",
        _ => "another screen",
    };

    private static QuanshengKey DigitKey(char digit) => (QuanshengKey)(digit - '0');

    private static ControlAbortException GiveUp(string message) => new(QuanshengControlResult.GaveUp, message);

    private static (QuanshengKey Key, bool Long)[] FThen(QuanshengKey key) => [(QuanshengKey.F, false), (key, false)];

    private async Task<QuanshengControlResult> RunControlAsync(ControlRun run, CancellationToken ct)
    {
        var request = run.Request;
        var screen = await WaitForAsync(s => s.Kind != QuanshengScreenKind.Unknown, _options.ControlVerifyTimeout, ct).ConfigureAwait(false)
            ?? Current();
        if (screen.Transmitting)
        {
            return QuanshengControlResult.Failure(QuanshengControlResult.Transmitting, "The radio is transmitting; controls are locked until it stops.", 0);
        }

        switch (request.Kind)
        {
            case QuanshengControlKind.StopScan:
                return await StopScanAsync(run, screen, ct).ConfigureAwait(false);
            case QuanshengControlKind.LeaveScanner:
                return await LeaveScannerAsync(run, screen, ct).ConfigureAwait(false);
            case QuanshengControlKind.LeaveScreen:
                return await LeaveScreenAsync(run, screen, ct).ConfigureAwait(false);
            case QuanshengControlKind.ToggleLock:
                Require(screen, QuanshengScreenKind.Main, QuanshengScreenKind.Locked, QuanshengScreenKind.FmRadio);
                return await ToggleLockAsync(run, screen, ct).ConfigureAwait(false);
            case QuanshengControlKind.FmRadio:
                RequireUnlocked(screen);
                Require(screen, QuanshengScreenKind.Main, QuanshengScreenKind.FmRadio);
                RequireNoScan(screen);
                return await ToggleAsync(run, s => s.FmRadio, FThen(QuanshengKey.Key0), on => on ? "The FM radio is on." : "The FM radio is off.", "FM radio", ct).ConfigureAwait(false);
            default:
                break;
        }

        RequireUnlocked(screen);
        Require(screen, QuanshengScreenKind.Main);
        if (request.Kind == QuanshengControlKind.StartScan)
        {
            return await StartScanAsync(run, screen, ct).ConfigureAwait(false);
        }

        RequireNoScan(screen);
        int slot = request.Slot ?? screen.MainSlot
            ?? throw new ControlAbortException(QuanshengControlResult.NotMainScreen, "The radio shows no main slot; go back to the main screen first.");
        return request.Kind switch
        {
            QuanshengControlKind.SelectSlot => await SelectSlotAsync(run, screen, slot, ct).ConfigureAwait(false),
            QuanshengControlKind.SetMode => await SetModeAsync(run, screen, slot, ct).ConfigureAwait(false),
            QuanshengControlKind.SetPower => await SetPowerAsync(run, screen, slot, ct).ConfigureAwait(false),
            QuanshengControlKind.SetBand => await SetBandAsync(run, screen, slot, ct).ConfigureAwait(false),
            QuanshengControlKind.SetFrequency => await SetFrequencyAsync(run, screen, slot, ct).ConfigureAwait(false),
            QuanshengControlKind.SelectChannel => await SelectChannelAsync(run, screen, slot, ct).ConfigureAwait(false),
            QuanshengControlKind.Step => await StepAsync(run, screen, slot, ct).ConfigureAwait(false),
            QuanshengControlKind.ToggleReverse => await ToggleReverseAsync(run, screen, slot, ct).ConfigureAwait(false),
            QuanshengControlKind.CodeScan => await OpenScannerAsync(run, QuanshengKey.Star, "The CTCSS/DCS code scanner runs; EXIT leaves it.", ct).ConfigureAwait(false),
            QuanshengControlKind.FrequencyCounter => await OpenScannerAsync(run, QuanshengKey.Key4, "The frequency counter runs; EXIT leaves it.", ct).ConfigureAwait(false),
            QuanshengControlKind.CallChannel => await CallChannelAsync(run, screen, ct).ConfigureAwait(false),
            QuanshengControlKind.OpenMenu => await OpenMenuAsync(run, ct).ConfigureAwait(false),
            _ => throw new ControlAbortException(QuanshengControlResult.UnknownControl, "Unknown control."),
        };
    }

    private static void Require(QuanshengMainScreen screen, params QuanshengScreenKind[] kinds)
    {
        if (!kinds.Contains(screen.Kind))
        {
            throw new ControlAbortException(
                QuanshengControlResult.NotMainScreen,
                $"The radio shows {ScreenText(screen)}; go back to the main screen first.");
        }
    }

    private static void RequireUnlocked(QuanshengMainScreen screen)
    {
        if (screen.KeyLock)
        {
            throw new ControlAbortException(QuanshengControlResult.NotMainScreen, "The radio keypad is locked; unlock it first.");
        }
    }

    private static void RequireNoScan(QuanshengMainScreen screen)
    {
        if (screen.ScanIndicator is not null)
        {
            throw new ControlAbortException(QuanshengControlResult.NotMainScreen, "A scan is running; stop it first.");
        }
    }

    private QuanshengMainScreen Current() =>
        MainScreen ?? throw new ControlAbortException(QuanshengControlResult.NotConnected, "The radio link was lost; the control stopped.");

    private async Task<QuanshengMainScreen> EnsureMainAsync(ControlRun run, QuanshengMainScreen screen, int slot, CancellationToken ct)
    {
        if (screen.MainSlot == slot)
        {
            return screen;
        }

        return await AchieveAsync(run, s => s.Kind == QuanshengScreenKind.Main && s.MainSlot == slot && SlotOf(s, slot) is not null, FThen(QuanshengKey.Key2), ct).ConfigureAwait(false)
            ?? throw GiveUp($"Slot {SlotName(slot)} did not become the main slot; the radio shows slot {SlotName(Current().MainSlot ?? 1 - slot)} as the main slot.");
    }

    private async Task<QuanshengControlResult> SelectSlotAsync(ControlRun run, QuanshengMainScreen screen, int slot, CancellationToken ct)
    {
        await EnsureMainAsync(run, screen, slot, ct).ConfigureAwait(false);
        return QuanshengControlResult.Success($"Slot {SlotName(slot)} is the main slot.", run.KeysSent);
    }

    private async Task<QuanshengControlResult> SetModeAsync(ControlRun run, QuanshengMainScreen screen, int slot, CancellationToken ct)
    {
        bool wantMr = run.Request.Value == "mr";
        string mode = wantMr ? "memory (MR)" : "VFO";
        if (SlotOf(screen, slot) is { } now && now.IsMemoryChannel == wantMr && now.Display != QuanshengVfoDisplay.Unknown)
        {
            return QuanshengControlResult.Success($"Slot {SlotName(slot)} is already in {mode} mode.", 0);
        }

        screen = await EnsureMainAsync(run, screen, slot, ct).ConfigureAwait(false);
        if (SlotOf(screen, slot) is { } r && r.IsMemoryChannel == wantMr && r.Display != QuanshengVfoDisplay.Unknown)
        {
            return QuanshengControlResult.Success($"Slot {SlotName(slot)} is in {mode} mode.", run.KeysSent);
        }

        var done = await AchieveAsync(
            run,
            s => s.MainSlot == slot && SlotOf(s, slot) is { } x && x.IsMemoryChannel == wantMr && x.Display != QuanshengVfoDisplay.Unknown,
            FThen(QuanshengKey.Key3),
            ct).ConfigureAwait(false);
        return done is not null
            ? QuanshengControlResult.Success($"Slot {SlotName(slot)} is in {mode} mode ({Describe(SlotOf(done, slot))}).", run.KeysSent)
            : throw GiveUp(wantMr
                ? $"Slot {SlotName(slot)} stayed in VFO mode: the radio has no memory channel to switch to."
                : $"Slot {SlotName(slot)} stayed in memory mode (VFO mode may be switched off on the radio); it shows {Describe(SlotOf(Current(), slot))}.");
    }

    private async Task<QuanshengControlResult> SetPowerAsync(ControlRun run, QuanshengMainScreen screen, int slot, CancellationToken ct)
    {
        char target = run.Request.Value![0];
        screen = await EnsureMainAsync(run, screen, slot, ct).ConfigureAwait(false);
        var readable = SlotOf(screen, slot)?.Power is not null
            ? screen
            : await WaitForAsync(s => SlotOf(s, slot)?.Power is not null, _options.ControlVerifyTimeout, ct).ConfigureAwait(false);
        if (readable is null || SlotOf(readable, slot)?.Power is not char current)
        {
            throw GiveUp($"The power of slot {SlotName(slot)} cannot be read from the display; it shows {Describe(SlotOf(Current(), slot))}.");
        }

        int presses = (PowerOrder.IndexOf(target, StringComparison.Ordinal) - PowerOrder.IndexOf(current, StringComparison.Ordinal) + 3) % 3;
        for (int i = 0; i < presses; i++)
        {
            char next = PowerOrder[(PowerOrder.IndexOf(current, StringComparison.Ordinal) + 1) % 3];
            var done = await AchieveAsync(run, s => s.MainSlot == slot && SlotOf(s, slot)?.Power == next, FThen(QuanshengKey.Key6), ct).ConfigureAwait(false)
                ?? throw GiveUp($"The power of slot {SlotName(slot)} did not change to {next}; the radio shows {SlotOf(Current(), slot)?.Power?.ToString() ?? "no power"}.");
            current = SlotOf(done, slot)!.Power!.Value;
        }

        return QuanshengControlResult.Success($"Slot {SlotName(slot)}: power {target}.", run.KeysSent);
    }

    private async Task<QuanshengControlResult> SetBandAsync(ControlRun run, QuanshengMainScreen screen, int slot, CancellationToken ct)
    {
        int target = int.Parse(run.Request.Value!, CultureInfo.InvariantCulture);
        if (SlotOf(screen, slot) is not { IsMemoryChannel: false })
        {
            return QuanshengControlResult.Failure(QuanshengControlResult.VfoOnly, $"The band is chosen on a VFO; switch slot {SlotName(slot)} to VFO mode first.", 0);
        }

        screen = await EnsureMainAsync(run, screen, slot, ct).ConfigureAwait(false);
        int? band = BandOfSlot(SlotOf(screen, slot));
        if (band is not int current)
        {
            throw GiveUp($"The band of slot {SlotName(slot)} cannot be read from the display; it shows {Describe(SlotOf(screen, slot))}.");
        }

        for (int press = 0; press < MaxBandPresses && current != target; press++)
        {
            var before = SlotOf(Current(), slot);
            var done = await AchieveAsync(
                run,
                s => s.MainSlot == slot && SlotOf(s, slot) is { IsMemoryChannel: false, Display: QuanshengVfoDisplay.Frequency } x
                    && BandOfSlot(x) is not null && (BandOfSlot(x) != BandOfSlot(before) || x.FrequencyHz != before?.FrequencyHz),
                FThen(QuanshengKey.Key1),
                ct).ConfigureAwait(false)
                ?? throw GiveUp($"The band of slot {SlotName(slot)} did not change; the radio shows F{current + 1} ({Describe(SlotOf(Current(), slot))}).");
            int next = BandOfSlot(SlotOf(done, slot))!.Value;
            if (target == Band350 && current == Band350 - 1 && next == Band350 + 1)
            {
                throw GiveUp("Band 350-400 MHz is switched off on the radio (menu 350 EN); the radio skipped from F4 to F6.");
            }

            current = next;
        }

        return current == target
            ? QuanshengControlResult.Success($"Slot {SlotName(slot)}: band F{target + 1} ({Describe(SlotOf(Current(), slot))}).", run.KeysSent)
            : throw GiveUp($"Band F{target + 1} was not reached after {MaxBandPresses} presses; the radio shows F{current + 1}.");
    }

    private static int? BandOfSlot(QuanshengVfoReadout? slot) =>
        slot?.VfoBand ?? (slot?.FrequencyHz is { } hz ? QuanshengFrequencyEntry.BandOf((uint)(hz / 10)) : null);

    private async Task<QuanshengControlResult> SetFrequencyAsync(ControlRun run, QuanshengMainScreen screen, int slot, CancellationToken ct)
    {
        long target = long.Parse(run.Request.Value!, CultureInfo.InvariantCulture);
        var r = SlotOf(screen, slot);
        if (r is not { IsMemoryChannel: false })
        {
            return QuanshengControlResult.Failure(QuanshengControlResult.VfoOnly, $"A frequency is typed on a VFO; switch slot {SlotName(slot)} to VFO mode first.", 0);
        }

        if (r.FrequencyHz is not long currentHz)
        {
            return QuanshengControlResult.Failure(
                QuanshengControlResult.NotMainScreen,
                $"The frequency of slot {SlotName(slot)} cannot be read from the display (it shows {Describe(r)}); nothing was sent.",
                0);
        }

        if (QuanshengFrequencyEntry.Validate(target, currentHz) is { } reason)
        {
            return QuanshengControlResult.Failure(QuanshengControlResult.InvalidValue, $"{Mhz(target)} MHz cannot be entered: {reason}.", 0);
        }

        int? step10Hz = run.Request.Step10Hz;
        var entry = QuanshengFrequencyEntry.Digits(target, currentHz, step10Hz);
        if (!entry.Exact)
        {
            string step = (step10Hz!.Value / 100m).ToString("0.##", CultureInfo.InvariantCulture);
            return QuanshengControlResult.Failure(
                QuanshengControlResult.InvalidValue,
                $"{Mhz(target)} MHz cannot be entered exactly with the {step} kHz step; nearest {Mhz(entry.PredictedHz!.Value)} MHz.",
                0);
        }

        long predicted = entry.PredictedHz ?? target;
        if (r.FrequencyHz == predicted && r.FrequencyExact)
        {
            return QuanshengControlResult.Success($"Slot {SlotName(slot)} already shows {Mhz(predicted)}.", 0);
        }

        screen = await EnsureMainAsync(run, screen, slot, ct).ConfigureAwait(false);
        bool Shows(QuanshengMainScreen s, long hz) =>
            s.MainSlot == slot && SlotOf(s, slot) is { IsMemoryChannel: false, Display: QuanshengVfoDisplay.Frequency, FrequencyExact: true } x && x.FrequencyHz == hz;
        bool Settled(QuanshengMainScreen s) =>
            s.MainSlot == slot && SlotOf(s, slot) is { IsMemoryChannel: false, Display: QuanshengVfoDisplay.Frequency, FrequencyHz: not null };

        for (int attempt = 1; attempt <= _options.ControlAttempts; attempt++)
        {
            if (attempt > 1)
            {
                await RecoverAsync(run, ct).ConfigureAwait(false);
            }

            foreach (char digit in entry.Digits)
            {
                await PressAsync(run, DigitKey(digit), longPress: false, ct).ConfigureAwait(false);
            }

            if (await WaitForAsync(s => Shows(s, predicted), _options.ControlVerifyTimeout, ct).ConfigureAwait(false) is not null)
            {
                return QuanshengControlResult.Success($"Slot {SlotName(slot)}: {Mhz(predicted)} MHz.", run.KeysSent);
            }

            if (Current() is var now && Settled(now))
            {
                // The radio took the entry but shows another value: correct a small offset with UP/DOWN, else give up.
                long shown = SlotOf(now, slot)!.FrequencyHz!.Value;
                if (step10Hz is { } s10 && Math.Abs(shown - predicted) <= MaxCorrectionSteps * s10 * 10L)
                {
                    var key = shown < predicted ? QuanshengKey.Up : QuanshengKey.Down;
                    for (int i = 0; i < MaxCorrectionSteps; i++)
                    {
                        long before = SlotOf(Current(), slot)?.FrequencyHz ?? shown;
                        await PressAsync(run, key, longPress: false, ct).ConfigureAwait(false);
                        var moved = await WaitForAsync(x => Settled(x) && SlotOf(x, slot)!.FrequencyHz != before, _options.ControlVerifyTimeout, ct).ConfigureAwait(false);
                        if (moved is null)
                        {
                            break;
                        }

                        if (Shows(moved, predicted))
                        {
                            return QuanshengControlResult.Success($"Slot {SlotName(slot)}: {Mhz(predicted)} MHz (corrected with {key.ToString().ToUpperInvariant()}).", run.KeysSent);
                        }

                        long after = SlotOf(moved, slot)!.FrequencyHz!.Value;
                        if (Math.Abs(after - predicted) >= Math.Abs(before - predicted))
                        {
                            // The radio's step differs from the one assumed: another press only moves further away.
                            break;
                        }
                    }
                }

                throw GiveUp($"Slot {SlotName(slot)} did not take {Mhz(predicted)} MHz; the radio shows {Describe(SlotOf(Current(), slot))}.");
            }
        }

        throw GiveUp($"Slot {SlotName(slot)} did not take {Mhz(predicted)} MHz; the radio shows {Describe(SlotOf(Current(), slot))}.");
    }

    private async Task<QuanshengControlResult> SelectChannelAsync(ControlRun run, QuanshengMainScreen screen, int slot, CancellationToken ct)
    {
        int channel = int.Parse(run.Request.Value!, CultureInfo.InvariantCulture);
        if (SlotOf(screen, slot) is not { IsMemoryChannel: true } r)
        {
            return QuanshengControlResult.Failure(QuanshengControlResult.MrOnly, $"A channel is chosen in memory mode; switch slot {SlotName(slot)} to MR first.", 0);
        }

        if (r.Channel == channel)
        {
            return QuanshengControlResult.Success($"Slot {SlotName(slot)} already shows channel {channel}.", 0);
        }

        await EnsureMainAsync(run, screen, slot, ct).ConfigureAwait(false);
        string digits = channel.ToString("D3", CultureInfo.InvariantCulture);
        var keys = digits.Select(d => (DigitKey(d), false)).ToArray();
        var done = await AchieveAsync(run, s => s.MainSlot == slot && SlotOf(s, slot) is { IsMemoryChannel: true } x && x.Channel == channel, keys, ct).ConfigureAwait(false);
        return done is not null
            ? QuanshengControlResult.Success($"Slot {SlotName(slot)}: channel {channel}{(SlotOf(done, slot)?.Name is { Length: > 0 } name ? " " + name : string.Empty)}.", run.KeysSent)
            : throw GiveUp($"Channel {channel} is empty or the radio refused it; slot {SlotName(slot)} shows {Describe(SlotOf(Current(), slot))}.");
    }

    private async Task<QuanshengControlResult> StepAsync(ControlRun run, QuanshengMainScreen screen, int slot, CancellationToken ct)
    {
        var key = run.Request.Value == "up" ? QuanshengKey.Up : QuanshengKey.Down;
        screen = await EnsureMainAsync(run, screen, slot, ct).ConfigureAwait(false);
        var before = SlotOf(screen, slot);
        var done = await AchieveAsync(
            run,
            s => s.MainSlot == slot && SlotOf(s, slot) is { Display: not QuanshengVfoDisplay.Unknown } x
                && (x.IsMemoryChannel ? x.Channel is not null && x.Channel != before?.Channel : x.FrequencyHz is not null && x.FrequencyHz != before?.FrequencyHz),
            [(key, false)],
            ct).ConfigureAwait(false);
        return done is not null
            ? QuanshengControlResult.Success($"Slot {SlotName(slot)}: {Describe(SlotOf(done, slot))}.", run.KeysSent)
            : throw GiveUp($"Slot {SlotName(slot)} did not change with {(key == QuanshengKey.Up ? "UP" : "DOWN")}; it shows {Describe(SlotOf(Current(), slot))}.");
    }

    private async Task<QuanshengControlResult> ToggleReverseAsync(ControlRun run, QuanshengMainScreen screen, int slot, CancellationToken ct)
    {
        screen = await EnsureMainAsync(run, screen, slot, ct).ConfigureAwait(false);
        bool before = SlotOf(screen, slot)?.Reverse ?? false;
        var done = await AchieveAsync(
            run,
            s => s.MainSlot == slot && SlotOf(s, slot) is { Display: not QuanshengVfoDisplay.Unknown } x && x.Reverse != before,
            FThen(QuanshengKey.Key8),
            ct).ConfigureAwait(false);
        return done is not null
            ? QuanshengControlResult.Success($"Slot {SlotName(slot)}: reverse {(before ? "off" : "on")}.", run.KeysSent)
            : throw GiveUp($"The reverse of slot {SlotName(slot)} did not change; it is still {(before ? "on" : "off")}.");
    }

    private async Task<QuanshengControlResult> StartScanAsync(ControlRun run, QuanshengMainScreen screen, CancellationToken ct)
    {
        if (screen.ScanIndicator is { } running)
        {
            return QuanshengControlResult.Success($"The scan is already running ({ScanText(running)}).", 0);
        }

        if (run.Request.Slot is int slot)
        {
            screen = await EnsureMainAsync(run, screen, slot, ct).ConfigureAwait(false);
        }

        var done = await AchieveAsync(run, s => s.ScanIndicator is not null, [(QuanshengKey.Star, true)], ct).ConfigureAwait(false)
            ?? throw GiveUp($"The scan did not start; the radio shows {ScreenText(Current())}.");
        return QuanshengControlResult.Success($"Scanning {ScanText(done.ScanIndicator!.Value)}; EXIT stops it.", run.KeysSent);
    }

    private static string ScanText(char indicator) => indicator switch
    {
        '1' => "the channels of scan list 1",
        '2' => "the channels of scan list 2",
        '*' => "all channels",
        _ => "frequencies",
    };

    private async Task<QuanshengControlResult> StopScanAsync(ControlRun run, QuanshengMainScreen screen, CancellationToken ct)
    {
        if (screen.ScanIndicator is null && screen.Kind != QuanshengScreenKind.Scanner)
        {
            return QuanshengControlResult.Success("No scan is running.", 0);
        }

        _ = await AchieveAsync(run, s => s.ScanIndicator is null && s.Kind != QuanshengScreenKind.Scanner, [(QuanshengKey.Exit, false)], ct, recover: false).ConfigureAwait(false)
            ?? throw GiveUp($"The scan did not stop; the radio shows {ScreenText(Current())} with scan indicator {Current().ScanIndicator}.");
        return QuanshengControlResult.Success("The scan stopped.", run.KeysSent);
    }

    private async Task<QuanshengControlResult> OpenScannerAsync(ControlRun run, QuanshengKey key, string message, CancellationToken ct)
    {
        _ = await AchieveAsync(run, s => s.Kind == QuanshengScreenKind.Scanner, FThen(key), ct).ConfigureAwait(false)
            ?? throw GiveUp($"The scanner did not open; the radio shows {ScreenText(Current())}.");
        return QuanshengControlResult.Success(message, run.KeysSent);
    }

    private async Task<QuanshengControlResult> LeaveScannerAsync(ControlRun run, QuanshengMainScreen screen, CancellationToken ct)
    {
        if (screen.Kind != QuanshengScreenKind.Scanner)
        {
            return QuanshengControlResult.Success("The scanner is not open.", 0);
        }

        _ = await AchieveAsync(run, s => s.Kind == QuanshengScreenKind.Main, [(QuanshengKey.Exit, false)], ct, recover: false).ConfigureAwait(false)
            ?? throw GiveUp($"The scanner did not close; the radio shows {ScreenText(Current())}.");
        return QuanshengControlResult.Success("The scanner closed.", run.KeysSent);
    }

    private async Task<QuanshengControlResult> LeaveScreenAsync(ControlRun run, QuanshengMainScreen screen, CancellationToken ct)
    {
        if (screen.Kind == QuanshengScreenKind.Main)
        {
            return QuanshengControlResult.Success("The radio shows the main screen.", 0);
        }

        for (int i = 0; i < MaxExitPresses; i++)
        {
            await PressAsync(run, QuanshengKey.Exit, longPress: false, ct).ConfigureAwait(false);
            if (await WaitForAsync(s => s.Kind == QuanshengScreenKind.Main, _options.ControlVerifyTimeout, ct).ConfigureAwait(false) is not null)
            {
                return QuanshengControlResult.Success("The radio shows the main screen.", run.KeysSent);
            }
        }

        throw GiveUp($"The radio still shows {ScreenText(Current())} after {MaxExitPresses} EXIT presses.");
    }

    private async Task<QuanshengControlResult> ToggleLockAsync(ControlRun run, QuanshengMainScreen screen, CancellationToken ct)
    {
        bool before = screen.KeyLock;
        _ = await AchieveAsync(run, s => s.KeyLock != before, [(QuanshengKey.F, true)], ct).ConfigureAwait(false)
            ?? throw GiveUp($"The keypad lock did not change; the keypad is still {(before ? "locked" : "unlocked")}.");
        return QuanshengControlResult.Success(before ? "The keypad is unlocked." : "The keypad is locked.", run.KeysSent);
    }

    private async Task<QuanshengControlResult> ToggleAsync(
        ControlRun run,
        Func<QuanshengMainScreen, bool> flag,
        (QuanshengKey Key, bool Long)[] keys,
        Func<bool, string> success,
        string what,
        CancellationToken ct)
    {
        bool before = flag(Current());
        var done = await AchieveAsync(run, s => flag(s) != before, keys, ct).ConfigureAwait(false)
            ?? throw GiveUp($"The {what} did not change; it is still {(before ? "on" : "off")}.");
        return QuanshengControlResult.Success(success(flag(done)), run.KeysSent);
    }

    private async Task<QuanshengControlResult> CallChannelAsync(ControlRun run, QuanshengMainScreen screen, CancellationToken ct)
    {
        int main = screen.MainSlot ?? 0;
        var before = SlotOf(screen, main);
        bool Changed(QuanshengMainScreen s) =>
            SlotOf(s, s.MainSlot ?? main) is { IsMemoryChannel: true, Channel: not null } x
            && (before is not { IsMemoryChannel: true } || x.Channel != before.Channel);
        if (before is { IsMemoryChannel: true, Channel: { } channel })
        {
            // Already on a memory channel: one attempt; no change means it is the call channel (or the call channel is empty).
            await SendKeysAsync(run, FThen(QuanshengKey.Key9), ct).ConfigureAwait(false);
            var moved = await WaitForAsync(Changed, _options.ControlVerifyTimeout, ct).ConfigureAwait(false);
            return moved is not null
                ? QuanshengControlResult.Success($"Call channel: {Describe(SlotOf(moved, moved.MainSlot ?? main))}.", run.KeysSent)
                : QuanshengControlResult.Success(
                    string.Create(CultureInfo.InvariantCulture, $"Slot {SlotName(main)} stays on channel {channel}: it is the call channel, or the call channel is empty."),
                    run.KeysSent);
        }

        var done = await AchieveAsync(run, Changed, FThen(QuanshengKey.Key9), ct).ConfigureAwait(false)
            ?? throw GiveUp($"The call channel is empty or the radio refused it; slot {SlotName(main)} shows {Describe(SlotOf(Current(), main))}.");
        return QuanshengControlResult.Success($"Call channel: {Describe(SlotOf(done, done.MainSlot ?? main))}.", run.KeysSent);
    }

    private async Task<QuanshengControlResult> OpenMenuAsync(ControlRun run, CancellationToken ct)
    {
        _ = await AchieveAsync(run, s => s.Kind is QuanshengScreenKind.Menu or QuanshengScreenKind.Other, [(QuanshengKey.Menu, false)], ct).ConfigureAwait(false)
            ?? throw GiveUp($"The menu did not open; the radio shows {ScreenText(Current())}.");
        return QuanshengControlResult.Success("The radio menu is open; EXIT leaves it.", run.KeysSent);
    }

    /// <summary>
    /// Send the keys and wait for the goal; retry (after a long EXIT that clears a half-typed entry or a pending F) up to
    /// <see cref="QuanshengMirrorOptions.ControlAttempts"/> times.
    /// </summary>
    /// <returns>The screen that shows the goal, or <see langword="null"/> after the last attempt.</returns>
    private async Task<QuanshengMainScreen?> AchieveAsync(
        ControlRun run,
        Func<QuanshengMainScreen, bool> goal,
        IReadOnlyList<(QuanshengKey Key, bool Long)> keys,
        CancellationToken ct,
        bool recover = true)
    {
        for (int attempt = 1; attempt <= _options.ControlAttempts; attempt++)
        {
            if (attempt > 1 && recover)
            {
                await RecoverAsync(run, ct).ConfigureAwait(false);

                // The earlier keys may have reached the goal late, or the EXIT reached it (FM off): do not undo it.
                if (await WaitForAsync(goal, _options.ControlSettleTime + _options.ControlSettleTime, ct).ConfigureAwait(false) is { } late)
                {
                    return late;
                }
            }

            await SendKeysAsync(run, keys, ct).ConfigureAwait(false);
            if (await WaitForAsync(goal, _options.ControlVerifyTimeout, ct).ConfigureAwait(false) is { } done)
            {
                return done;
            }
        }

        return null;
    }

    private async Task SendKeysAsync(ControlRun run, IReadOnlyList<(QuanshengKey Key, bool Long)> keys, CancellationToken ct)
    {
        foreach (var (key, isLong) in keys)
        {
            await PressAsync(run, key, isLong, ct).ConfigureAwait(false);
        }
    }

    /// <summary>A long EXIT: cancels a half-typed entry (and a pending F, <c>app/app.c:1730-1734</c>) before a retry.</summary>
    private Task RecoverAsync(ControlRun run, CancellationToken ct) => PressAsync(run, QuanshengKey.Exit, longPress: true, ct);

    /// <summary>
    /// Press one key for <see cref="QuanshengMirrorOptions.KeyPressDuration"/> (or the long press), release it and wait
    /// <see cref="QuanshengMirrorOptions.FunctionKeyGap"/>. The press frame is encoded under the writer lock only while no EEPROM
    /// session runs and the mirror PTT is not keyed (nor a key request in flight).
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="key"/> is <see cref="QuanshengKey.Ptt"/>.</exception>
    private async Task PressAsync(ControlRun run, QuanshengKey key, bool longPress, CancellationToken ct)
    {
        if (key == QuanshengKey.Ptt)
        {
            throw new InvalidOperationException("A direct control never sends the PTT key.");
        }

        try
        {
            await SendAsync(
                () =>
                {
                    if (_mirrorPtt.IsKeyed)
                    {
                        throw new ControlAbortException(QuanshengControlResult.Transmitting, "PTT was pressed while the control ran; it stopped. Controls are locked while transmitting.");
                    }

                    lock (_gate)
                    {
                        ThrowIfMemoryBusyLocked();
                    }

                    return QuanshengCommands.KeyPress(key);
                },
                ct).ConfigureAwait(false);
            run.KeysSent++;
            await Task.Delay(longPress ? _options.LongPressDuration : _options.KeyPressDuration, _time, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ControlAbortException or QuanshengEepromException)
        {
            // Refused in the encoder: this press was never written (the previous one was released already).
            throw;
        }
        catch (Exception)
        {
            // The press may have reached the radio (even a failed write can be half-written): release it.
            await ReleaseControlKeyAsync(CancellationToken.None, quiet: true).ConfigureAwait(false);
            throw;
        }

        await ReleaseControlKeyAsync(CancellationToken.None, quiet: false).ConfigureAwait(false);
        await Task.Delay(_options.FunctionKeyGap, _time, ct).ConfigureAwait(false);
    }

    /// <summary>Release the control's key, unless a PTT key frame replaced it (that release would end the transmission).</summary>
    private async Task ReleaseControlKeyAsync(CancellationToken ct, bool quiet)
    {
        try
        {
            await SendAsync(
                () => _mirrorPtt.HasKeyFrame ? throw new ReleaseSkippedException() : QuanshengCommands.KeyRelease(),
                ct).ConfigureAwait(false);
        }
        catch (ReleaseSkippedException)
        {
            // The firmware let the control's key go when the PTT key was pressed.
        }
        catch (Exception ex) when (quiet)
        {
            // Best effort: a lost link is released by the next connect sequence.
            RecordError(ex);
        }
    }

    /// <summary>
    /// Wait until the display shows the goal and keeps showing it for <see cref="QuanshengMirrorOptions.ControlSettleTime"/>
    /// (a redraw in progress is not the result), driven by <see cref="MirrorStateChanged"/> and the driver clock.
    /// </summary>
    /// <returns>The settled screen, or <see langword="null"/> when the timeout passed.</returns>
    private async Task<QuanshengMainScreen?> WaitForAsync(Func<QuanshengMainScreen, bool> goal, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = _time.GetUtcNow() + timeout;
        while (true)
        {
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnChanged(object? sender, EventArgs e) => changed.TrySetResult();
            MirrorStateChanged += OnChanged;
            try
            {
                var screen = Current();
                if (goal(screen))
                {
                    if (_options.ControlSettleTime > TimeSpan.Zero)
                    {
                        await Task.Delay(_options.ControlSettleTime, _time, ct).ConfigureAwait(false);
                        screen = Current();
                    }

                    if (goal(screen))
                    {
                        return screen;
                    }

                    if (_time.GetUtcNow() >= deadline)
                    {
                        return null;
                    }

                    continue;
                }

                var remaining = deadline - _time.GetUtcNow();
                if (remaining <= TimeSpan.Zero)
                {
                    return null;
                }

                using var wake = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var delay = Task.Delay(remaining, _time, wake.Token);
                await Task.WhenAny(changed.Task, delay).ConfigureAwait(false);
                await wake.CancelAsync().ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
            }
            finally
            {
                MirrorStateChanged -= OnChanged;
            }
        }
    }

    private void RaiseControlRunningChanged() => Raise(() => ControlRunningChanged?.Invoke(this, EventArgs.Empty));

    /// <summary>The state of one control run.</summary>
    private sealed class ControlRun(QuanshengControlRequest request)
    {
        public QuanshengControlRequest Request { get; } = request;

        public int KeysSent { get; set; }
    }

    /// <summary>Ends a control with an error result.</summary>
    private sealed class ControlAbortException(string error, string message) : Exception(message)
    {
        public string Error { get; } = error;
    }

    /// <summary>Thrown by the release encoder to skip the write without touching the link.</summary>
    private sealed class ReleaseSkippedException : Exception
    {
    }
}
