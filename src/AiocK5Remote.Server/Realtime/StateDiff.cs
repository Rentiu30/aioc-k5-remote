// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Core.Mirror;
using AiocK5Remote.Core.Radios;
using AiocK5Remote.Server.Radio;
using AiocK5Remote.Server.Tx;

namespace AiocK5Remote.Server.Realtime;

/// <summary>What a control socket shows: the radio mirror, the TX safety alert and the page's TX state.</summary>
/// <param name="Mirror">The mirror state.</param>
/// <param name="TxAlert">The TX safety alert, or <see langword="null"/>.</param>
/// <param name="Tx">The page's TX state, or <see langword="null"/> to omit the section.</param>
/// <param name="Screen">The screen section (both slots), or <see langword="null"/> when the radio has none.</param>
internal sealed record MirrorView(MirrorState Mirror, string? TxAlert, TxView? Tx = null, ScreenDto? Screen = null);

/// <summary>Builds snapshots and computes deltas between two views (pure functions).</summary>
internal static class StateDiff
{
    /// <summary>Build a full snapshot.</summary>
    /// <param name="current">The view.</param>
    /// <returns>A snapshot with every section.</returns>
    public static StateMessage Snapshot(MirrorView current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var state = current.Mirror;
        return new StateMessage(StateMessage.Snapshot, state.Sequence)
        {
            HasConnection = true,
            Connection = ToDto(state),
            HasDisplay = true,
            Display = ToDto(state.Display, state.Display.Rows),
            HasStatus = true,
            Status = ToDto(state.Status),
            HasSignal = true,
            Signal = ToDto(state.Signal),
            HasTxAlert = true,
            TxAlert = current.TxAlert,
            HasTx = current.Tx is not null,
            Tx = current.Tx,
            HasScreen = true,
            Screen = current.Screen,
        };
    }

    /// <summary>Compute the delta from <paramref name="previous"/> to <paramref name="current"/>.</summary>
    /// <param name="previous">The view last sent, or <see langword="null"/> for none (everything changed).</param>
    /// <param name="current">The current view.</param>
    /// <returns>A delta with only the changed sections and rows, or <see langword="null"/> when nothing changed.</returns>
    public static StateMessage? Compute(MirrorView? previous, MirrorView current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (previous is null)
        {
            return Snapshot(current) with { Type = StateMessage.Delta };
        }

        var before = previous.Mirror;
        var after = current.Mirror;
        var connectionChanged = before.Connection != after.Connection
            || before.Firmware != after.Firmware
            || !string.Equals(before.Warning, after.Warning, StringComparison.Ordinal)
            || before.UiStreamActive != after.UiStreamActive
            || before.DisplayReady != after.DisplayReady;
        var changedRows = ChangedRows(before.Display, after.Display);
        var statusChanged = !StatusEquals(before.Status, after.Status);
        var signalChanged = before.Signal != after.Signal;
        var alertChanged = !string.Equals(previous.TxAlert, current.TxAlert, StringComparison.Ordinal);
        var txChanged = current.Tx is not null && current.Tx != previous.Tx;
        var screenChanged = !RadioScreenView.Same(previous.Screen, current.Screen);
        if (!connectionChanged && changedRows is null && !statusChanged && !signalChanged && !alertChanged && !txChanged && !screenChanged)
        {
            return null;
        }

        return new StateMessage(StateMessage.Delta, after.Sequence)
        {
            HasConnection = connectionChanged,
            Connection = connectionChanged ? ToDto(after) : null,
            HasDisplay = changedRows is not null,
            Display = changedRows is null ? null : ToDto(after.Display, changedRows),
            HasStatus = statusChanged,
            Status = statusChanged ? ToDto(after.Status) : null,
            HasSignal = signalChanged,
            Signal = signalChanged ? ToDto(after.Signal) : null,
            HasTxAlert = alertChanged,
            TxAlert = alertChanged ? current.TxAlert : null,
            HasTx = txChanged,
            Tx = txChanged ? current.Tx : null,
            HasScreen = screenChanged,
            Screen = screenChanged ? current.Screen : null,
        };
    }

    /// <summary>Compare two rows by value (the records hold lists, which compare by reference).</summary>
    /// <param name="a">First row.</param>
    /// <param name="b">Second row.</param>
    /// <returns><see langword="true"/> when both have the same index and primitives in the same order.</returns>
    internal static bool RowEquals(DisplayRow a, DisplayRow b) =>
        a.Index == b.Index && a.Items.SequenceEqual(b.Items);

    /// <summary>Map the connection state to its protocol name.</summary>
    /// <param name="state">The state.</param>
    /// <returns><c>disconnected</c>, <c>connecting</c>, <c>connected</c> or <c>faulted</c>.</returns>
    internal static string StateName(RadioConnectionState state) => state switch
    {
        RadioConnectionState.Connecting => "connecting",
        RadioConnectionState.Connected => "connected",
        RadioConnectionState.Faulted => "faulted",
        _ => "disconnected",
    };

    private static List<DisplayRow>? ChangedRows(DisplaySnapshot before, DisplaySnapshot after)
    {
        if (before.Width != after.Width || before.Height != after.Height)
        {
            return [.. after.Rows];
        }

        var previous = before.Rows.ToDictionary(r => r.Index);
        var changed = new List<DisplayRow>();
        foreach (var row in after.Rows)
        {
            if (!previous.Remove(row.Index, out var old) || !RowEquals(old, row))
            {
                changed.Add(row);
            }
        }

        // A row that disappeared is sent empty, so the browser clears it.
        changed.AddRange(previous.Values.Where(r => r.Items.Count > 0).Select(r => new DisplayRow(r.Index, [])));
        return changed.Count == 0 ? null : changed;
    }

    private static bool StatusEquals(RadioStatus? a, RadioStatus? b) =>
        a is null || b is null
            ? a is null && b is null
            : a.Transmitting == b.Transmitting
              && a.Receiving == b.Receiving
              && Nullable.Equals(a.BatteryVolts, b.BatteryVolts)
              && a.Indicators.SequenceEqual(b.Indicators, StringComparer.Ordinal);

    private static ConnectionDto ToDto(MirrorState state) => new(
        StateName(state.Connection),
        state.Firmware is { } firmware ? new FirmwareDto(firmware.Version, firmware.Supported) : null,
        state.Warning,
        state.UiStreamActive,
        state.DisplayReady);

    private static DisplayDto ToDto(DisplaySnapshot display, IEnumerable<DisplayRow> rows) =>
        new(display.Width, display.Height, [.. rows.Select(r => new RowDto(r.Index, [.. r.Items.Select(ToDto)]))]);

    private static ItemDto ToDto(DisplayPrimitive primitive) => primitive switch
    {
        DisplayText text => new TextItemDto(text.X, text.Y, text.FontSize, text.ScaleX, text.ScaleY, text.Bold, text.Text),
        DisplayRect rect => new RectItemDto(rect.X, rect.Y, rect.Width, rect.Height),
        _ => throw new ArgumentOutOfRangeException(nameof(primitive), primitive, "Unknown display primitive."),
    };

    private static StatusDto? ToDto(RadioStatus? status) =>
        status is null ? null : new StatusDto(status.Transmitting, status.Receiving, status.BatteryVolts, [.. status.Indicators]);

    private static SignalDto? ToDto(SignalReading? signal) =>
        signal is null ? null : new SignalDto(signal.Level, signal.OverS9, signal.Dbm);
}
