// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from QuanshengDock by nicsure ("code by -nicsure- 2024"),
// https://github.com/nicsure/QuanshengDock, commit 103acd3, files QuanshengDock/UI/LCD.cs and QuanshengDock/Serial/Comms.cs, GPL-2.0.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-01: WPF drawing replaced by a primitive list per 64-px row; clear-pending publication; status bar items generated from decoded flags.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-02: active VFO frequency tracking (ActiveFrequencyHz) for the TX band check; active VFO label tracking (ActiveLabel) for the scan activity log.
using System.Globalization;
using System.Text.RegularExpressions;
using System.Text;
using AiocK5Remote.Core.Mirror;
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

    // TX frequency tracking: the last Frequency element per row, the small texts per row (by X) and the row of the
    // main VFO marker. A cleared row forgets its entries at once, so an unknown frequency is never stale.
    private readonly (int X, string Text)?[] _frequencies = new (int X, string Text)?[RowCount];
    private readonly Dictionary<int, string>[] _smallTexts = CreateSmallTextRows();
    private readonly string?[] _labels = new string?[RowCount];
    private int? _mainMarkerRow;

    private static readonly Regex FrequencyPattern = new(@"^\s*(\d{1,4})\.(\d{3})\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex TwoDigitsPattern = new(@"^\d{2}$", RegexOptions.CultureInvariant);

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
    public long? ActiveFrequencyHz
    {
        get
        {
            if (_mainMarkerRow is not { } row || _frequencies[row] is not { } frequency)
            {
                return null;
            }

            var match = FrequencyPattern.Match(frequency.Text);
            if (!match.Success)
            {
                return null;
            }

            long hz = (long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * 1_000_000)
                + (long.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) * 1_000);
            if (row + 1 < RowCount)
            {
                foreach (var (x, text) in _smallTexts[row + 1])
                {
                    if (x > frequency.X && TwoDigitsPattern.IsMatch(text))
                    {
                        return hz + (int.Parse(text, CultureInfo.InvariantCulture) * 10);
                    }
                }
            }

            return hz + 990;
        }
    }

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
        int v1 = element.V1;
        int v2 = element.V2;
        int v3 = element.V3;
        switch (element.Type)
        {
            case QuanshengUiElementType.BigText:
                Wrap(ref v1, ref v2);
                TrackLabel(v2 + 1, Ascii(element));
                return DrawText(v1, v2 + 1, 1.5, Ascii(element), bold: false, stretch: false);
            case QuanshengUiElementType.SmallText:
                Wrap(ref v1, ref v2);
                TrackSmallText(v1, v2 + 1, Ascii(element));
                return DrawText(v1, v2 + 1, v3 / 6.0, Ascii(element), bold: false, stretch: false);
            case QuanshengUiElementType.SmallBoldText:
                Wrap(ref v1, ref v2);
                TrackLabel(v2 + 1, Ascii(element));
                return DrawText(v1, v2 + 1, v3 / 6.0, Ascii(element), bold: true, stretch: true);
            case QuanshengUiElementType.Frequency:
                Wrap(ref v1, ref v2);
                TrackFrequency(v1, v2 + 1, Ascii(element));
                return DrawText(v1, v2 + 1, 2, Ascii(element), bold: false, stretch: true);
            case QuanshengUiElementType.ClearLines:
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
        Status = null;
        Signal = null;
        Array.Clear(_frequencies);
        Array.Clear(_labels);
        foreach (var texts in _smallTexts)
        {
            texts.Clear();
        }

        _mainMarkerRow = null;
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

    private void TrackSmallText(int x, int row, string text)
    {
        if (row is >= 0 and < RowCount)
        {
            _smallTexts[row][x] = text;
        }
    }

    private void TrackVfoMarker(int row, bool isMain)
    {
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

        Status = new RadioStatus(bar.Tx, bar.Rx, bar.BatteryVolts, Indicators(bar).AsReadOnly());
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
        Signal = new SignalReading(level, over);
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
