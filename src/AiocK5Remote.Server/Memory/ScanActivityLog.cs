// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Mirror;
using AiocK5Remote.Core.Radios;
using AiocK5Remote.Radios.Quansheng.Eeprom;
using AiocK5Remote.Server.Radio;

namespace AiocK5Remote.Server.Memory;

/// <summary>
/// Records receive activity from the mirrored display: an entry opens when the status bar's RX flag rises and closes
/// when it falls, when a different frequency or label is shown while receiving (a scan moved on; a value that is only
/// missing while the screen is redrawn is not a change), or when the link is lost. Each
/// entry has the start time, the frequency, the label on the active VFO row, the matching memory channel, whether the
/// radio showed a scan indicator, and the peak S-level. The newest <see cref="Capacity"/> entries are kept in memory.
/// </summary>
/// <remarks>Built only from what the radio displays; it sends nothing to the radio.</remarks>
internal sealed class ScanActivityLog : IDisposable
{
    /// <summary>The number of entries kept.</summary>
    public const int Capacity = 2000;

    private readonly IDisplayMirror? _mirror;
    private readonly Func<long?> _frequency;
    private readonly Func<string?> _label;
    private readonly Func<long?, string?, QuanshengChannel?> _match;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly LinkedList<Entry> _entries = new();
    private Entry? _open;

    /// <summary>Create the log for the server's radio.</summary>
    /// <param name="radio">The radio host (display mirror, frequency, label).</param>
    /// <param name="memory">The memory service (channel names).</param>
    /// <param name="time">Clock.</param>
    public ScanActivityLog(RadioHost radio, RadioMemoryService memory, TimeProvider time)
        : this(
            radio?.Mirror,
            () => radio!.QuanshengDriver?.ActiveVfo?.FrequencyHz,
            () => radio!.QuanshengDriver?.ActiveDisplayLabel,
            (hz, label) => memory!.MatchChannel(hz, label),
            time)
    {
        ArgumentNullException.ThrowIfNull(radio);
        ArgumentNullException.ThrowIfNull(memory);
    }

    /// <summary>Create the log from explicit sources (tests).</summary>
    /// <param name="mirror">The display mirror, or <see langword="null"/> without a radio.</param>
    /// <param name="frequency">The displayed frequency of the active VFO.</param>
    /// <param name="label">The label on the active VFO row.</param>
    /// <param name="match">Finds the memory channel for a frequency and label.</param>
    /// <param name="time">Clock.</param>
    internal ScanActivityLog(IDisplayMirror? mirror, Func<long?> frequency, Func<string?> label, Func<long?, string?, QuanshengChannel?> match, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(frequency);
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(time);
        _mirror = mirror;
        _frequency = frequency;
        _label = label;
        _match = match;
        _time = time;
        if (_mirror is not null)
        {
            _mirror.StateChanged += OnStateChanged;
        }
    }

    /// <summary>List the entries, newest first (an entry still receiving has no end).</summary>
    /// <returns>The entries.</returns>
    public IReadOnlyList<ScanLogEntryDto> Entries()
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            return [.. _entries.Reverse().Select(e => e.ToDto(now))];
        }
    }

    /// <summary>Forget every entry (an entry still receiving continues as a new one).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            if (_open is not null)
            {
                _open.Start = _time.GetUtcNow();
                _entries.AddLast(_open);
            }
        }
    }

    /// <summary>Read the mirror state now (also called on every state change).</summary>
    internal void Observe()
    {
        if (_mirror is null)
        {
            return;
        }

        var state = _mirror.CurrentState;
        var now = _time.GetUtcNow();
        bool linked = state.Connection == RadioConnectionState.Connected && state.UiStreamActive;
        bool receiving = linked && state.Status?.Receiving == true;
        long? frequency = receiving ? _frequency() : null;
        string? label = receiving ? _label() : null;
        bool scanning = state.Status?.Indicators.Any(i => i.StartsWith("scan:", StringComparison.Ordinal)) == true;
        var signal = state.Signal;
        lock (_gate)
        {
            if (_open is not null && (!receiving || MovedOn(_open, frequency, label)))
            {
                _open.End = now;
                _open = null;
            }

            if (!receiving)
            {
                return;
            }

            if (_open is not null)
            {
                Complete(_open, frequency, label);
            }
            else
            {
                var channel = _match(frequency, label);
                _open = new Entry(now, frequency, label, channel);
                _entries.AddLast(_open);
                while (_entries.Count > Capacity)
                {
                    _entries.RemoveFirst();
                }
            }

            _open.Scanning |= scanning;
            if (signal is not null && (signal.Level > _open.PeakLevel || (signal.Level == _open.PeakLevel && signal.OverS9 > _open.PeakOverS9)))
            {
                _open.PeakLevel = signal.Level;
                _open.PeakOverS9 = signal.OverS9;
            }
        }
    }

    /// <summary>Stop observing the mirror.</summary>
    public void Dispose()
    {
        if (_mirror is not null)
        {
            _mirror.StateChanged -= OnStateChanged;
        }
    }

    /// <summary>
    /// Whether the display shows a different signal than the open entry. Every redraw of the main screen starts by clearing
    /// the VFO rows and then draws the marker, frequency and label one element at a time (<c>ui/helper.c:268-271</c>), so
    /// while the RX flag stays set the frequency and label are briefly missing. A missing value is therefore not a change:
    /// only a different non-null frequency or label is, or a reading that shares no shown value with the entry.
    /// </summary>
    private static bool MovedOn(Entry open, long? frequency, string? label)
    {
        if (frequency is null && label is null)
        {
            return false;
        }

        if (open.FrequencyHz is null && open.Label is null)
        {
            return false;
        }

        bool frequencyDiffers = frequency is not null && open.FrequencyHz is not null && frequency != open.FrequencyHz;
        bool labelDiffers = label is not null && open.Label is not null && !string.Equals(label, open.Label, StringComparison.Ordinal);
        if (frequencyDiffers || labelDiffers)
        {
            return true;
        }

        bool frequencyAgrees = frequency is not null && frequency == open.FrequencyHz;
        bool labelAgrees = label is not null && string.Equals(label, open.Label, StringComparison.Ordinal);
        return !frequencyAgrees && !labelAgrees;
    }

    /// <summary>
    /// Fill in a frequency or label the open entry did not have yet (it opened while the screen was redrawn), and find its
    /// memory channel when none matched so far.
    /// </summary>
    private void Complete(Entry open, long? frequency, string? label)
    {
        bool completed = false;
        if (open.FrequencyHz is null && frequency is not null)
        {
            open.FrequencyHz = frequency;
            completed = true;
        }

        if (open.Label is null && label is not null)
        {
            open.Label = label;
            completed = true;
        }

        // Also match again while no channel matched: the memory may be read while the entry is still receiving.
        if ((completed || open.Channel is null) && (open.FrequencyHz is not null || open.Label is not null))
        {
            open.Channel = _match(open.FrequencyHz, open.Label);
        }
    }

    private void OnStateChanged(object? sender, EventArgs e) => Observe();

    private sealed class Entry(DateTimeOffset start, long? frequencyHz, string? label, QuanshengChannel? channel)
    {
        public DateTimeOffset Start { get; set; } = start;

        public DateTimeOffset? End { get; set; }

        public long? FrequencyHz { get; set; } = frequencyHz;

        public string? Label { get; set; } = label;

        public QuanshengChannel? Channel { get; set; } = channel;

        public bool Scanning { get; set; }

        public int PeakLevel { get; set; }

        public int PeakOverS9 { get; set; }

        public ScanLogEntryDto ToDto(DateTimeOffset now) => new(
            Start,
            End,
            Math.Max(0, ((End ?? now) - Start).TotalSeconds),
            FrequencyHz ?? (Channel is { } ch ? ch.RxFrequency10Hz * 10L : null),
            Label,
            Channel is { } c ? c.Number + 1 : null,
            Channel?.Name is { Length: > 0 } name ? name : null,
            Scanning,
            PeakLevel,
            PeakOverS9);
    }
}
