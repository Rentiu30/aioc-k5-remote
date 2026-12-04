// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from QuanshengDock by nicsure ("code by -nicsure- 2024"),
// https://github.com/nicsure/QuanshengDock, commit 103acd3, files QuanshengDock/UI/LCD.cs and QuanshengDock/Serial/Comms.cs, GPL-2.0.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-01: WPF drawing replaced by a primitive list per 64-px row; clear-pending publication; status bar items generated from decoded flags.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-02: active VFO frequency tracking (ActiveFrequencyHz) for the TX band check; active VFO label tracking (ActiveLabel) for the scan activity log.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-03: structured main VFO readout (ActiveVfo) for memory-channel display modes, modulation and offset; TX indication marks (ElementCount, TxIndicationSince) for the radio TX confirmation.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-04: readout of both VFO slots (Slot, MainSlot) with power, narrow, scan-list, compander and RX marks; screen kind (Screen).
using System.Globalization;
using System.Text.RegularExpressions;
using System.Text;
using AiocK5Remote.Core.Mirror;
using AiocK5Remote.Radios.Quansheng.Eeprom;
using AiocK5Remote.Radios.Quansheng.Protocol;

namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>
/// Turns the UI elements streamed by the QuanshengDock firmware into ready-to-draw primitives on a
/// 1024×512 virtual canvas (8 rows of 64 px), using the coordinate maths of QuanshengDock's LCD.
/// </summary>
/// <remarks>
/// <para>
/// Every primitive belongs to one row. Text is anchored at its X/Y (top-left) and its glyphs are scaled by
/// ScaleX/ScaleY; the S-meter bars are rectangles on row 4. A new primitive at the same row, X and Y as an
/// existing one replaces it, and each row keeps at most <see cref="MaxItemsPerRow"/> items (the oldest is dropped).
/// </para>
/// <para>
/// Clear-pending publication: after a ClearLines element, <see cref="Apply"/> reports no change and
/// <see cref="Snapshot"/> keeps returning the display as it was before the clear, until the next drawing element.
/// A viewer therefore never sees the blank intermediate frame.
/// </para>
/// <para>Not thread-safe.</para>
/// </remarks>
public sealed class QuanshengLcdModel
{
    /// <summary>Width of the virtual canvas in pixels.</summary>
    public const int CanvasWidth = 1024;

    /// <summary>Height of the virtual canvas in pixels.</summary>
    public const int CanvasHeight = 512;

    /// <summary>Number of display rows.</summary>
    public const int RowCount = 8;

    /// <summary>Height of one display row in pixels.</summary>
    public const int RowHeight = 64;

    /// <summary>Maximum number of primitives kept per row.</summary>
    public const int MaxItemsPerRow = 64;

    /// <summary>Horizontal offset in 8-px units (QuanshengDock default).</summary>
    public const double HOffset = 0.0;

    /// <summary>Vertical offset in 8-px units (QuanshengDock default).</summary>
    public const double VOffset = 0.0;

    /// <summary>Horizontal glyph scale (QuanshengDock default).</summary>
    public const double HSize = 1.0;

    /// <summary>Vertical glyph scale (QuanshengDock default).</summary>
    public const double VSize = 1.0;

    /// <summary>Extra horizontal scale for stretched text (QuanshengDock default).</summary>
    public const double FStretch = 0.23;

    /// <summary>Row that holds the S-meter bars.</summary>
    public const int SMeterRow = 4;

    private readonly List<DisplayPrimitive>[] _rows;
    private DisplaySnapshot _published = DisplaySnapshot.Empty;
    private bool _dirty;
    private bool _clearPending;
    // Full redraw in progress: the last complete frame, kept for FrameScreen and FrameSnapshot until CloseFrame.
    private bool _frameOpen;
    private QuanshengMainScreen? _frameScreen;
    private DisplaySnapshot _frameSnapshot = DisplaySnapshot.Empty;

    // TX frequency tracking: the last Frequency element per row, the small texts per row (by X) and the row of the
    // main VFO marker. A cleared row forgets its entries at once, so an unknown frequency is never stale.
    private readonly (int X, string Text)?[] _frequencies = new (int X, string Text)?[RowCount];
    private readonly Dictionary<int, string>[] _smallTexts = CreateSmallTextRows();
    private readonly string?[] _labels = new string?[RowCount];
    private readonly Dictionary<int, string>[] _smallBoldTexts = CreateSmallTextRows();
    private readonly Dictionary<int, string>[] _bigTexts = CreateSmallTextRows();
    private int? _mainMarkerRow;

    // The VFO marker drawn on each row: null = none, true = the main VFO, false = the other VFO (ui/main.c:416-431).
    private readonly bool?[] _markers = new bool?[RowCount];
    private QuanshengStatusBar? _statusBar;

    // TX indication marks: the element count at which a TX indicator or a refusal text was last seen.
    private long _txIndicatedAt;
    private long _refusalAt;
    private string? _refusalText;

    private static readonly Regex FrequencyPattern = new(@"^\s*(\d{1,4})\.(\d{3})\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex TwoDigitsPattern = new(@"^\d{2}$", RegexOptions.CultureInvariant);
    private static readonly Regex SmallFrequencyPattern = new(@"^(\d{3,4})\.(\d{5})$", RegexOptions.CultureInvariant);
    private static readonly Regex ChannelLabelPattern = new(@"^M(\d{1,3})$", RegexOptions.CultureInvariant);
    private static readonly Regex ChannelNumberPattern = new(@"^CH-(\d{3})$", RegexOptions.CultureInvariant);
    private static readonly Regex VfoLabelPattern = new(@"^F([1-7])\+?$", RegexOptions.CultureInvariant);
    private static readonly Regex RssiPattern = new(@"^\s*(-?\d{1,3})\s", RegexOptions.CultureInvariant);
    private const int RssiTextX = 2;
    private static readonly Regex MenuCursorPattern = new(@"^\s?\d{1,2}\.\d{1,3}$", RegexOptions.CultureInvariant);

    // Positions on the main VFO rows (r = row of the main VFO marker = firmware line + 1), ui/main.c:446-718.
    private const int TxRxLabelX = 14;
    private const int ChannelLabelX = 2;
    private const int StateTextX = 31;
    private const int BigTextX = 32;
    private const int NameFrequencyX = 36;
    private const int ModulationX = 24;
    private const int OffsetX = 54;
    private const int ReverseX = 62;
    private const int PowerX = 46;
    private const int NarrowX = 70;
    private const int ScanList1X = 113;
    private const int ScanList2X = 117;
    private const int CompanderX = 123;

    // Rows of the two slots (firmware line 0 and 4, plus 1 for the status bar row) and of the other screens' texts.
    private const int SlotARow = 1;
    private const int SlotBRow = 5;
    private const int ScannerRow = 2; // ui/scanner.c:46, line 1
    private const int ScannerX = 2;
    private const int MenuCursorRow = 7; // ui/menu.c:472, line 6
    private const int MenuCursorX = 2;
    private const int LockHintRow = 2; // ui/main.c:339, line 1
    private const string LockHintText = "Long press #";

    // The VFO state texts drawn instead of the frequency (VfoStateStr, ui/main.c:55-63).
    private static readonly HashSet<string> VfoStates = new(StringComparer.Ordinal)
    {
        "BUSY", "BAT LOW", "TX DISABLE", "TIMEOUT", "ALARM", "VOLT HIGH",
    };

    /// <summary>
    /// Gets the VFO state texts with which <c>RADIO_PrepareTX</c> refuses a PTT key (<c>radio.c:963-987</c>,
    /// texts <c>ui/main.c:55-63</c>).
    /// </summary>
    public static IReadOnlySet<string> RefusalStates { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "BUSY", "BAT LOW", "TX DISABLE", "VOLT HIGH",
    };

    /// <summary>Create an empty display.</summary>
    public QuanshengLcdModel()
    {
        _rows = new List<DisplayPrimitive>[RowCount];
        for (int i = 0; i < RowCount; i++)
        {
            _rows[i] = [];
        }
    }

    /// <summary>Gets the last decoded status bar, or <see langword="null"/> before the first one.</summary>
    public RadioStatus? Status { get; private set; }

    /// <summary>Gets the last S-meter reading, or <see langword="null"/> before the first one.</summary>
    public SignalReading? Signal { get; private set; }

    /// <summary>Gets a value indicating whether rows were cleared and no drawing element has followed yet.</summary>
    public bool IsClearPending => _clearPending;

    /// <summary>
    /// Gets a value indicating whether a full redraw is in progress: a ClearLines of rows 1-7 (<c>UI_DisplayClear</c>,
    /// <c>ui/helper.c:268-271</c>) arrived and <see cref="CloseFrame"/> has not been called since.
    /// </summary>
    /// <remarks>
    /// The firmware sends no end-of-frame element, and it draws slot B 10-16 ms after slot A, so a readout taken in
    /// between shows one slot only (the real capture of 2026-12-01). While a redraw is in progress,
    /// <see cref="FrameScreen"/> and <see cref="FrameSnapshot"/> keep the last complete frame. A frame is complete at
    /// the next full clear (during a scan the radio redraws continuously) or when the owner calls
    /// <see cref="CloseFrame"/> because the stream went quiet.
    /// </remarks>
    public bool FrameOpen => _frameOpen;

    /// <summary>
    /// Gets the display readout as of the last complete frame while <see cref="FrameOpen"/>, otherwise
    /// <see cref="Screen"/>. The status-bar flags (scan indicator, FM radio, key lock, TX) are always the current ones:
    /// the status bar is drawn on its own, outside the redraw.
    /// </summary>
    public QuanshengMainScreen FrameScreen
    {
        get
        {
            if (!_frameOpen || _frameScreen is not { } held)
            {
                return Screen;
            }

            var bar = _statusBar;
            return held with
            {
                ScanIndicator = bar?.ScanIndicator,
                FmRadio = bar?.FmRadio == true,
                KeyLock = bar?.KeyLock == true,
                Transmitting = bar?.Tx == true,
            };
        }
    }

    /// <summary>Get the display as of the last complete frame while <see cref="FrameOpen"/>, otherwise <see cref="Snapshot"/>.</summary>
    /// <returns>An immutable snapshot.</returns>
    public DisplaySnapshot FrameSnapshot() => _frameOpen ? _frameSnapshot : Snapshot();

    /// <summary>End the redraw in progress (the stream went quiet): <see cref="FrameScreen"/> and <see cref="FrameSnapshot"/> show the display as drawn.</summary>
    public void CloseFrame()
    {
        _frameOpen = false;
        _frameScreen = null;
        _frameSnapshot = DisplaySnapshot.Empty;
    }

    /// <summary>
    /// Gets the frequency of the main (active) VFO in Hz, read from the Frequency element on the row of the main VFO
    /// marker, or <see langword="null"/> when there is no main marker or its row does not show a frequency
    /// (a memory channel name, a menu, or a row cleared and not yet redrawn).
    /// </summary>
    /// <remarks>
    /// The display shows MHz with three decimals (<c>145.637</c>); the two small digits drawn to its right on the next
    /// row give the 10 Hz resolution (<c>50</c> = 145.637 50 MHz). Without them the value is the upper bound of the
    /// displayed kHz (+990 Hz): the allowed bands start and end on kHz boundaries, so a band check can only refuse,
    /// never wrongly accept.
    /// </remarks>
    public long? ActiveFrequencyHz =>
        _mainMarkerRow is { } row && TryReadFrequencyElement(row, out long hz, out _) ? hz : null;

    /// <summary>Gets the number of elements applied so far; it is not reset by <see cref="Reset"/>.</summary>
    /// <remarks>Used as a mark: <see cref="TxIndicationSince"/> reports only what arrived after a given count.</remarks>
    public long ElementCount { get; private set; }

    /// <summary>
    /// Gets a structured readout of the main (active) VFO, or <see langword="null"/> when there is no main VFO marker.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Positions (r = row of the main VFO marker): the channel label <c>M22</c> or <c>F3</c> is SmallText at x 2 on
    /// r + 1 (<c>ui/main.c:458-475</c>); a VFO state text is BigText at x 31 on r (<c>ui/main.c:504-507</c>); a VFO or
    /// a FREQ-mode channel draws a Frequency element at x 32 on r with two small digits at x 113 on r + 1
    /// (<c>ui/main.c:568-583, 611-631</c>); CHANNEL mode draws BigText <c>CH-nnn</c> and NAME mode the name as BigText,
    /// both at x 32 on r (<c>ui/main.c:587-602</c>); NAME + FREQ mode draws the name as SmallBold at x 36 on r and the
    /// frequency as SmallText <c>145.63750</c> at x 36 on r + 1 (<c>ui/main.c:604-608</c>). The modulation text is at
    /// x 24 on r + 2, the offset sign at x 54 and the reverse symbol at x 62 (<c>ui/main.c:680-714</c>).
    /// </para>
    /// <para>Without a channel label, a Frequency element is read as a VFO.</para>
    /// </remarks>
    public QuanshengVfoReadout? ActiveVfo => _mainMarkerRow is { } r ? ReadSlot(r) : null;

    /// <summary>
    /// Gets the main (transmit) slot: 0 when the main VFO marker is on row 1 (slot A), 1 when it is on row 5 (slot B), or
    /// <see langword="null"/> when no main marker is drawn on either row.
    /// </summary>
    public int? MainSlot => _mainMarkerRow switch
    {
        SlotARow => 0,
        SlotBRow => 1,
        _ => null,
    };

    /// <summary>
    /// Gets a structured readout of the whole display: the screen kind, both slots and the status-bar flags.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The kind is decided in this order: <see cref="QuanshengScreenKind.Main"/> when rows 1 and 5 both carry a VFO
    /// marker (<c>ui/main.c:416-431</c>); <see cref="QuanshengScreenKind.Locked"/> when the BigText <c>Long press #</c> is
    /// drawn on row 2 (<c>ui/main.c:337-343</c>); <see cref="QuanshengScreenKind.Scanner"/> when the BigText at x 2 on
    /// row 2 starts with <c>FREQ:</c> (<c>ui/scanner.c:39-46</c>); <see cref="QuanshengScreenKind.Menu"/> when the SmallText
    /// at x 2 on row 7 is a menu cursor such as <c> 1.61</c> (<c>ui/menu.c:470-472</c>);
    /// <see cref="QuanshengScreenKind.FmRadio"/> when the status bar has the FM flag; <see cref="QuanshengScreenKind.Other"/>
    /// when rows 1-7 show anything; otherwise <see cref="QuanshengScreenKind.Unknown"/>.
    /// </para>
    /// <para>After a ClearLines of rows 1-7 the markers are gone, so the kind is not Main until the slots are redrawn.</para>
    /// </remarks>
    public QuanshengMainScreen Screen
    {
        get
        {
            var bar = _statusBar;
            var kind = QuanshengScreenKind.Unknown;
            if (_markers[SlotARow] is not null && _markers[SlotBRow] is not null)
            {
                kind = QuanshengScreenKind.Main;
            }
            else if (_bigTexts[LockHintRow].Values.Any(text => text.Trim() == LockHintText))
            {
                kind = QuanshengScreenKind.Locked;
            }
            else if (TextAt(_bigTexts, ScannerRow, ScannerX) is { } scanner && scanner.TrimStart().StartsWith("FREQ:", StringComparison.Ordinal))
            {
                kind = QuanshengScreenKind.Scanner;
            }
            else if (SmallTextAt(MenuCursorRow, MenuCursorX) is { } cursor && MenuCursorPattern.IsMatch(cursor))
            {
                kind = QuanshengScreenKind.Menu;
            }
            else if (bar?.FmRadio == true)
            {
                kind = QuanshengScreenKind.FmRadio;
            }
            else if (HasContent())
            {
                kind = QuanshengScreenKind.Other;
            }

            return new QuanshengMainScreen(
                kind,
                MainSlot,
                Slot(0),
                Slot(1),
                bar?.ScanIndicator,
                bar?.FmRadio == true,
                bar?.KeyLock == true,
                bar?.Tx == true);
        }
    }

    /// <summary>Get a structured readout of one VFO slot of the main screen.</summary>
    /// <param name="index">0 for slot A (firmware line 0, row 1), 1 for slot B (firmware line 4, row 5).</param>
    /// <returns>The readout, or <see langword="null"/> when no VFO marker is drawn on the row of the slot.</returns>
    /// <remarks>
    /// The slot rows follow <see cref="ActiveVfo"/>; for the slot that is not the main one, <c>Transmitting</c> is set
    /// only by a <c>TX</c> label on its own row (the status-bar TX flag belongs to the main slot).
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not 0 or 1.</exception>
    public QuanshengVfoReadout? Slot(int index)
    {
        int row = index switch
        {
            0 => SlotARow,
            1 => SlotBRow,
            _ => throw new ArgumentOutOfRangeException(nameof(index), index, "The slot index must be 0 (A) or 1 (B)."),
        };
        return _markers[row] is null ? null : ReadSlot(row);
    }

    private bool HasContent()
    {
        for (int row = 1; row < RowCount; row++)
        {
            if (_rows[row].Count > 0)
            {
                return true;
            }
        }

        return false;
    }

    private QuanshengVfoReadout ReadSlot(int r)
    {
        string? label = SmallTextAt(r + 1, ChannelLabelX)?.Trim();
        bool isMemory = false;
        bool isVfoLabel = false;
        int? channel = null;
        if (label is { Length: > 0 })
        {
            var labelMatch = ChannelLabelPattern.Match(label);
            if (labelMatch.Success)
            {
                isMemory = true;
                int n = int.Parse(labelMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                channel = n is >= 1 and <= 200 ? n : null;
            }
            else if (label[0] == 'M')
            {
                // A channel number being typed ("M2-"): a memory channel whose number is not known yet.
                isMemory = true;
            }
            else if (label[0] == 'F')
            {
                isVfoLabel = true;
            }
        }

        QuanshengVfoDisplay display = QuanshengVfoDisplay.Unknown;
        long? hz = null;
        bool exact = false;
        string? name = null;
        string? state = null;
        string? bigText = TextAt(_bigTexts, r, StateTextX)?.Trim();
        string? bigMain = TextAt(_bigTexts, r, BigTextX)?.Trim();
        string? boldName = TextAt(_smallBoldTexts, r, NameFrequencyX);
        string? smallFrequency = SmallTextAt(r + 1, NameFrequencyX)?.Trim();
        if (bigText is not null && VfoStates.Contains(bigText))
        {
            display = QuanshengVfoDisplay.State;
            state = bigText;
        }
        else if (TryReadFrequencyElement(r, out long frequencyHz, out bool frequencyExact))
        {
            display = isMemory ? QuanshengVfoDisplay.ChannelFrequency : QuanshengVfoDisplay.Frequency;
            hz = frequencyHz;
            exact = frequencyExact;
        }
        else if (boldName is not null && smallFrequency is not null
            && SmallFrequencyPattern.Match(smallFrequency) is { Success: true } small)
        {
            display = QuanshengVfoDisplay.ChannelNameFrequency;
            isMemory = true;
            hz = (long.Parse(small.Groups[1].Value, CultureInfo.InvariantCulture) * 1_000_000)
                + (long.Parse(small.Groups[2].Value, CultureInfo.InvariantCulture) * 10);
            exact = true;
            name = boldName.Trim();
        }
        else if (bigMain is { Length: > 0 })
        {
            if (isVfoLabel)
            {
                // A VFO of 1 GHz or more in the main font (ui/main.c:626-631): not a band the server allows.
                display = QuanshengVfoDisplay.Frequency;
            }
            else if (ChannelNumberPattern.Match(bigMain) is { Success: true } number)
            {
                display = QuanshengVfoDisplay.ChannelNumber;
                isMemory = true;
                if (label is null)
                {
                    channel = int.Parse(number.Groups[1].Value, CultureInfo.InvariantCulture);
                }
            }
            else
            {
                display = QuanshengVfoDisplay.ChannelName;
                isMemory = true;
                name = bigMain;
            }
        }

        string? modulationText = SmallTextAt(r + 2, ModulationX)?.Trim();
        QuanshengModulation? modulation = modulationText switch
        {
            "" or "CT" or "DCS" or "DCR" => QuanshengModulation.Fm,
            "AM" => QuanshengModulation.Am,
            "USB" => QuanshengModulation.Usb,
            "BYP" => QuanshengModulation.Byp,
            "RAW" => QuanshengModulation.Raw,
            _ => null,
        };
        char? offsetSign = SmallTextAt(r + 2, OffsetX)?.Trim() switch
        {
            "+" => '+',
            "-" => '-',
            _ => null,
        };
        bool reverse = SmallTextAt(r + 2, ReverseX)?.Trim() == "R";
        string? txRxLabel = TextAt(_smallBoldTexts, r, TxRxLabelX)?.Trim();
        bool transmitting = (r == _mainMarkerRow && Status?.Transmitting == true) || txRxLabel == "TX";
        char? power = SmallTextAt(r + 2, PowerX)?.Trim() switch
        {
            "L" => 'L',
            "M" => 'M',
            "H" => 'H',
            _ => null,
        };
        bool narrow = SmallTextAt(r + 2, NarrowX)?.Trim() == "N";
        bool scanList1 = SmallTextAt(r, ScanList1X)?.Trim() == "I";
        bool scanList2 = SmallTextAt(r, ScanList2X)?.Trim() == "II";
        bool compander = SmallTextAt(r, CompanderX)?.Trim() == "C";
        return new QuanshengVfoReadout(
            display,
            isMemory,
            channel,
            hz,
            exact,
            name,
            modulation,
            modulationText,
            offsetSign,
            reverse,
            state,
            transmitting,
            power,
            narrow,
            scanList1,
            scanList2,
            compander,
            txRxLabel == "RX",
            isVfoLabel && VfoLabelPattern.Match(label!) is { Success: true } band && !isMemory
                ? int.Parse(band.Groups[1].Value, CultureInfo.InvariantCulture) - 1
                : null);
    }

    /// <summary>Report what the display showed after <paramref name="mark"/> (a value of <see cref="ElementCount"/>).</summary>
    /// <param name="mark">The element count taken before the PTT key was sent.</param>
    /// <returns>
    /// Whether a status bar with the TX flag or a <c>TX</c> label on the main VFO arrived after the mark, and the last
    /// refusal state text (<see cref="RefusalStates"/>) drawn on the main VFO after the mark.
    /// </returns>
    public QuanshengTxIndication TxIndicationSince(long mark) =>
        new(_txIndicatedAt > mark, _refusalAt > mark ? _refusalText : null);

    /// <summary>
    /// Gets the text label on the row of the main VFO marker (the last BigText or SmallBoldText drawn there, for example a
    /// memory channel name), trimmed, or <see langword="null"/> when there is no main marker or no label on its row.
    /// </summary>
    public string? ActiveLabel
    {
        get
        {
            if (_mainMarkerRow is not { } row || _labels[row] is not { } text)
            {
                return null;
            }

            string trimmed = text.Trim();
            return trimmed.Length == 0 ? null : trimmed;
        }
    }

    /// <summary>Apply one UI element.</summary>
    /// <param name="element">The element decoded by <see cref="QuanshengStreamParser"/>.</param>
    /// <returns>
    /// <see langword="true"/> when the element drew something, so the display (and possibly
    /// <see cref="Status"/> or <see cref="Signal"/>) should be published; <see langword="false"/> for ClearLines,
    /// for ignored types (Line, FSK FIFO, DTMF) and for text outside the eight rows.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is <see langword="null"/>.</exception>
    public bool Apply(QuanshengUiElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        ElementCount++;
        int v1 = element.V1;
        int v2 = element.V2;
        int v3 = element.V3;
        switch (element.Type)
        {
            case QuanshengUiElementType.BigText:
                Wrap(ref v1, ref v2);
                TrackLabel(v2 + 1, Ascii(element));
                TrackText(_bigTexts, v1, v2 + 1, Ascii(element));
                TrackRefusal(v1, v2 + 1, Ascii(element));
                return DrawText(v1, v2 + 1, 1.5, Ascii(element), bold: false, stretch: false);
            case QuanshengUiElementType.SmallText:
                Wrap(ref v1, ref v2);
                TrackSmallText(v1, v2 + 1, Ascii(element));
                return DrawText(v1, v2 + 1, v3 / 6.0, Ascii(element), bold: false, stretch: false);
            case QuanshengUiElementType.SmallBoldText:
                Wrap(ref v1, ref v2);
                TrackLabel(v2 + 1, Ascii(element));
                TrackText(_smallBoldTexts, v1, v2 + 1, Ascii(element));
                TrackTxLabel(v1, v2 + 1, Ascii(element));
                return DrawText(v1, v2 + 1, v3 / 6.0, Ascii(element), bold: true, stretch: true);
            case QuanshengUiElementType.Frequency:
                Wrap(ref v1, ref v2);
                TrackFrequency(v1, v2 + 1, Ascii(element));
                return DrawText(v1, v2 + 1, 2, Ascii(element), bold: false, stretch: true);
            case QuanshengUiElementType.ClearLines:
                if (v1 <= SlotARow && v2 >= RowCount - 1)
                {
                    BeginFrame();
                }

                ClearLines(v1, v2);
                return false;
            case QuanshengUiElementType.StatusBar:
                return ApplyStatusBar(element);
            case QuanshengUiElementType.VfoMarker:
                TrackVfoMarker(v1, isMain: v2 != 0);
                return DrawText(0, v1, 1, v2 == 0 ? "▻" : "➤", bold: false, stretch: true);
            case QuanshengUiElementType.SMeter:
                return ApplySignal(v1, v2);
            default:
                // Line (4), FSK FIFO (9) and DTMF digit (10) do not draw on the mirror.
                return false;
        }
    }

    /// <summary>Get the current display.</summary>
    /// <returns>An immutable snapshot; while a clear is pending, the display as it was before the clear.</returns>
    public DisplaySnapshot Snapshot()
    {
        if (!_clearPending && _dirty)
        {
            _published = Build();
            _dirty = false;
        }

        return _published;
    }

    /// <summary>Forget everything (used when the link to the radio is lost).</summary>
    public void Reset()
    {
        foreach (var row in _rows)
        {
            row.Clear();
        }

        _published = DisplaySnapshot.Empty;
        _dirty = false;
        _clearPending = false;
        CloseFrame();
        Status = null;
        Signal = null;
        Array.Clear(_frequencies);
        Array.Clear(_labels);
        foreach (var texts in _smallTexts)
        {
            texts.Clear();
        }

        foreach (var texts in _smallBoldTexts)
        {
            texts.Clear();
        }

        foreach (var texts in _bigTexts)
        {
            texts.Clear();
        }

        _mainMarkerRow = null;
        Array.Clear(_markers);
        _statusBar = null;
        _txIndicatedAt = 0;
        _refusalAt = 0;
        _refusalText = null;
    }

    private static Dictionary<int, string>[] CreateSmallTextRows()
    {
        var rows = new Dictionary<int, string>[RowCount];
        for (int i = 0; i < RowCount; i++)
        {
            rows[i] = [];
        }

        return rows;
    }

    private void TrackFrequency(int x, int row, string text)
    {
        if (row is >= 0 and < RowCount)
        {
            _frequencies[row] = (x, text);
        }
    }

    private void TrackLabel(int row, string text)
    {
        if (row is >= 0 and < RowCount)
        {
            _labels[row] = text;
        }
    }

    /// <summary>
    /// The dBm of the RSSI text drawn just before the S-meter element (<c>"% 4d S%d"</c> or <c>"% 4d  %2d"</c> at x 2 on
    /// line 3, <c>ui/main.c:216-224</c>), or <see langword="null"/> when it is not shown.
    /// </summary>
    private int? RssiDbm() =>
        _smallTexts[SMeterRow].TryGetValue(RssiTextX, out var text) && RssiPattern.Match(text) is { Success: true } m
            ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)
            : null;

    private void TrackSmallText(int x, int row, string text)
    {
        if (row is >= 0 and < RowCount)
        {
            _smallTexts[row][x] = text;
        }
    }

    private static void TrackText(Dictionary<int, string>[] rows, int x, int row, string text)
    {
        if (row is >= 0 and < RowCount)
        {
            rows[row][x] = text;
        }
    }

    private void TrackTxLabel(int x, int row, string text)
    {
        // "TX" at x 14 on the main VFO line while transmitting (ui/main.c:443-447).
        if (x == TxRxLabelX && row == _mainMarkerRow && text.Trim() == "TX")
        {
            _txIndicatedAt = ElementCount;
        }
    }

    private void TrackRefusal(int x, int row, string text)
    {
        // A refused PTT sets a VFO state, drawn at x 31 on the VFO line (radio.c:990-992, ui/main.c:504-507).
        string trimmed = text.Trim();
        if (x == StateTextX && row == _mainMarkerRow && RefusalStates.Contains(trimmed))
        {
            _refusalAt = ElementCount;
            _refusalText = trimmed;
        }
    }

    private static string? TextAt(Dictionary<int, string>[] rows, int row, int x) =>
        row is >= 0 and < RowCount && rows[row].TryGetValue(x, out string? text) ? text : null;

    private string? SmallTextAt(int row, int x) => TextAt(_smallTexts, row, x);

    private bool TryReadFrequencyElement(int row, out long hz, out bool exact)
    {
        hz = 0;
        exact = false;
        if (row is < 0 or >= RowCount || _frequencies[row] is not { } frequency)
        {
            return false;
        }

        var match = FrequencyPattern.Match(frequency.Text);
        if (!match.Success)
        {
            return false;
        }

        hz = (long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * 1_000_000)
            + (long.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) * 1_000);
        if (row + 1 < RowCount)
        {
            foreach (var (x, text) in _smallTexts[row + 1])
            {
                if (x > frequency.X && TwoDigitsPattern.IsMatch(text))
                {
                    hz += int.Parse(text, CultureInfo.InvariantCulture) * 10;
                    exact = true;
                    return true;
                }
            }
        }

        hz += 990;
        return true;
    }

    private void TrackVfoMarker(int row, bool isMain)
    {
        if (row is >= 0 and < RowCount)
        {
            _markers[row] = isMain;
        }

        if (isMain)
        {
            _mainMarkerRow = row is >= 0 and < RowCount ? row : null;
        }
        else if (_mainMarkerRow == row)
        {
            _mainMarkerRow = null;
        }
    }

    private static void Wrap(ref int x, ref int line)
    {
        while (x > 128)
        {
            line++;
            x -= 128;
        }
    }

    private static string Ascii(QuanshengUiElement element) => Encoding.ASCII.GetString(element.Data.Span);

    private static (double X, double Y) PositionOf(DisplayPrimitive primitive) => primitive switch
    {
        DisplayText text => (text.X, text.Y),
        DisplayRect rect => (rect.X, rect.Y),
        _ => throw new ArgumentOutOfRangeException(nameof(primitive), primitive, "Unknown primitive."),
    };

    private static List<string> Indicators(QuanshengStatusBar bar)
    {
        var indicators = new List<string>();
        if (bar.PowerSave)
        {
            indicators.Add("power-save");
        }

        if (bar.Noaa)
        {
            indicators.Add("noaa");
        }

        if (bar.Dtmf)
        {
            indicators.Add("dtmf-killed");
        }

        if (bar.FmRadio)
        {
            indicators.Add("fm-radio");
        }

        if (bar.VoicePrompt)
        {
            indicators.Add("voice");
        }

        if (bar.DualWatch1)
        {
            indicators.Add("dual-watch");
        }

        if (bar.DualWatch2)
        {
            indicators.Add("dual-watch-standby");
        }

        if (bar.CrossBand)
        {
            indicators.Add("cross-band");
        }

        if (bar.Vox)
        {
            indicators.Add("vox");
        }

        if (bar.KeyLock)
        {
            indicators.Add("key-lock");
        }

        if (bar.FKey)
        {
            indicators.Add("f-key");
        }

        if (bar.UsbCharging)
        {
            indicators.Add("charging");
        }

        if (bar.ScanIndicator is char scan)
        {
            indicators.Add(string.Create(CultureInfo.InvariantCulture, $"scan:{scan}"));
        }

        return indicators;
    }

    private bool DrawText(double x, int line, double height, string text, bool bold, bool stretch)
    {
        if (line is < 0 or >= RowCount)
        {
            // Off the canvas: nothing becomes visible.
            return false;
        }

        var primitive = new DisplayText(
            X: (x * 8) + (HOffset * 8),
            Y: (line * RowHeight) + (VOffset * 8),
            FontSize: RowHeight * height,
            ScaleX: HSize + (stretch ? FStretch : 0),
            ScaleY: VSize,
            Bold: bold,
            Text: text);
        Add(line, primitive);
        return MarkDrawn();
    }

    private void Add(int row, DisplayPrimitive primitive)
    {
        var items = _rows[row];
        var position = PositionOf(primitive);
        items.RemoveAll(existing => PositionOf(existing) == position);
        items.Add(primitive);
        if (items.Count > MaxItemsPerRow)
        {
            items.RemoveAt(0);
        }
    }

    private bool MarkDrawn()
    {
        _clearPending = false;
        _dirty = true;
        return true;
    }

    /// <summary>A full clear starts a redraw: what is drawn now is the last complete frame.</summary>
    private void BeginFrame()
    {
        // Two full clears with nothing drawn in between (rows 1-7 still empty): keep the frame held before them.
        if (!_frameOpen || HasContent())
        {
            _frameScreen = Screen;
            _frameSnapshot = Snapshot();
        }

        _frameOpen = true;
    }

    private void ClearLines(int from, int to)
    {
        if (!_clearPending && _dirty)
        {
            // Freeze what viewers see until the next drawing element.
            _published = Build();
            _dirty = false;
        }

        for (int row = Math.Max(from, 0); row <= Math.Min(to, RowCount - 1); row++)
        {
            if (_rows[row].Count > 0)
            {
                _rows[row].Clear();
                _dirty = true;
            }

            _frequencies[row] = null;
            _labels[row] = null;
            _smallTexts[row].Clear();
            _smallBoldTexts[row].Clear();
            _bigTexts[row].Clear();
            _markers[row] = null;
            if (_mainMarkerRow == row)
            {
                _mainMarkerRow = null;
            }
        }

        _clearPending = true;
    }

    private bool ApplyStatusBar(QuanshengUiElement element)
    {
        if (!QuanshengStatusBar.TryDecode(element, out var bar))
        {
            return false;
        }

        _statusBar = bar;
        Status = new RadioStatus(bar.Tx, bar.Rx, bar.BatteryVolts, Indicators(bar).AsReadOnly());
        if (bar.Tx)
        {
            // The status bar TX flag (ui/status.c:52-58) follows a granted TX within one 10 ms slice.
            _txIndicatedAt = ElementCount;
        }

        int v1 = element.V1;
        int v2 = element.V2;
        string ps = (v1 & 7) switch
        {
            1 => "T",
            2 => "R",
            4 => "PS",
            _ => string.Empty,
        };
        DrawText(0, 0, 0.5, ps, bold: false, stretch: false);
        if ((v1 & 8) != 0)
        {
            DrawText(8, 0, 0.5, "NOA", bold: false, stretch: false);
        }

        if ((v1 & 16) != 0)
        {
            DrawText(19, 0, 0.5, "DTMF", bold: false, stretch: false);
        }

        if ((v1 & 32) != 0)
        {
            DrawText(33, 0, 0.5, "FM", bold: false, stretch: false);
        }

        if (element.V3 != 0)
        {
            DrawText(42, 0, 0.5, ((char)element.V3).ToString(), bold: false, stretch: false);
        }

        if ((v1 & 64) != 0)
        {
            DrawText(48, 0, 0.5, "🢀", bold: false, stretch: false);
        }

        if ((v1 & 128) != 0)
        {
            DrawText(56, 0, 0.5, "DWR", bold: false, stretch: false);
        }

        if ((v2 & 1) != 0)
        {
            DrawText(56, 0, 0.5, "><", bold: false, stretch: false);
        }

        if ((v2 & 2) != 0)
        {
            DrawText(56, 0, 0.5, "XB", bold: false, stretch: false);
        }

        if ((v2 & 4) != 0)
        {
            DrawText(68, 0, 0.5, "VOX", bold: false, stretch: false);
        }

        if ((v2 & 8) != 0)
        {
            DrawText(80, 0, 0.5, "🔒", bold: false, stretch: false);
        }

        if ((v2 & 16) != 0)
        {
            DrawText(80, 0, 0.6, "🄵", bold: false, stretch: false);
        }

        if ((v2 & 32) != 0)
        {
            DrawText(85, 0, 0.5, "⚡", bold: false, stretch: false);
        }

        // QuanshengDock's MONITOR branch is omitted: aioc-k5-remote has no monitor mode.
        DrawText(93, 0, 0.5, "🔋", bold: false, stretch: false);
        int length = element.Length;
        double battery = Math.Min(length * 0.04, 8.4);
        DrawText(99, 0, 0.5, string.Create(CultureInfo.InvariantCulture, $"{battery:F2}V {length / 2.1:F0}%"), bold: false, stretch: false);
        return MarkDrawn();
    }

    private bool ApplySignal(int level, int over)
    {
        Signal = new SignalReading(level, over, RssiDbm());
        var row = _rows[SMeterRow];
        row.RemoveAll(item => item is DisplayRect);
        double x = 0, y = 1, s = 1;
        for (; x < 86; x += 2, y += 0.154, s += 0.28)
        {
            if (s > level + over)
            {
                break;
            }

            Add(SMeterRow, new DisplayRect((x + 39.5) * 8, (39.5 - y) * 8, 8, y * 8));
        }

        return MarkDrawn();
    }

    private DisplaySnapshot Build()
    {
        var rows = new DisplayRow[RowCount];
        for (int i = 0; i < RowCount; i++)
        {
            rows[i] = new DisplayRow(i, _rows[i].ToArray().AsReadOnly());
        }

        return new DisplaySnapshot(CanvasWidth, CanvasHeight, rows.AsReadOnly());
    }
}
