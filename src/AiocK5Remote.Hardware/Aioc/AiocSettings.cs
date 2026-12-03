// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from aioc-util (https://github.com/hrafnkelle/aioc-util, commit e9f50d8, aioc-util.py: foxhunt
// control and message packing, USB id packing), Copyright (c) 2025 Hrafnkell Eiríksson, and from the AIOC firmware
// (https://github.com/skuep/AIOC, commit 159895a, stm32/aioc-fw/Src/settings.h: field offsets and masks),
// Copyright (c) 2022 Simon Kueppers, both under the MIT license:
//
//   Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
//   documentation files (the "Software"), to deal in the Software without restriction, including without limitation
//   the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and
//   to permit persons to whom the Software is furnished to do so, subject to the following conditions:
//
//   The above copyright notice and this permission notice shall be included in all copies or substantial portions
//   of the Software.
//
//   THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO
//   THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
//   AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF
//   CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS
//   IN THE SOFTWARE.
//
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-02: register fields decoded into a typed view; a typed change set is
// encoded into register writes (read-modify-write of shared registers) with range checks.

using System.Buffers.Binary;
using System.Text;

namespace AiocK5Remote.Hardware.Aioc;

/// <summary>A set of AIOC setting changes; <see langword="null"/> properties stay as they are.</summary>
public sealed record AiocSettingsChange
{
    /// <summary>Gets the new PTT1 sources.</summary>
    public AiocPttSource? Ptt1Source { get; init; }

    /// <summary>Gets the new PTT2 sources.</summary>
    public AiocPttSource? Ptt2Source { get; init; }

    /// <summary>Gets the new source of CM108 button 1 (volume up).</summary>
    public AiocButtonSource? VolumeUpSource { get; init; }

    /// <summary>Gets the new source of CM108 button 2 (volume down).</summary>
    public AiocButtonSource? VolumeDownSource { get; init; }

    /// <summary>Gets the new source of CM108 button 3 (playback mute).</summary>
    public AiocButtonSource? PlaybackMuteSource { get; init; }

    /// <summary>Gets the new source of CM108 button 4 (record mute).</summary>
    public AiocButtonSource? RecordMuteSource { get; init; }

    /// <summary>Gets the new virtual PTT threshold level.</summary>
    public ushort? VpttThreshold { get; init; }

    /// <summary>Gets the new virtual PTT trailing time in milliseconds (0..4095.9375, 1/16 ms resolution).</summary>
    public double? VpttTimeoutMs { get; init; }

    /// <summary>Gets the new virtual COS threshold level.</summary>
    public ushort? VcosThreshold { get; init; }

    /// <summary>Gets the new virtual COS trailing time in milliseconds (0..4095.9375, 1/16 ms resolution).</summary>
    public double? VcosTimeoutMs { get; init; }

    /// <summary>Gets the new USB vendor id.</summary>
    public ushort? UsbVid { get; init; }

    /// <summary>Gets the new USB product id.</summary>
    public ushort? UsbPid { get; init; }

    /// <summary>Gets the new fox hunt transmit volume.</summary>
    public ushort? FoxhuntVolume { get; init; }

    /// <summary>Gets the new fox hunt Morse speed in words per minute.</summary>
    public byte? FoxhuntWpm { get; init; }

    /// <summary>Gets the new fox hunt beacon interval in seconds (0 = off).</summary>
    public byte? FoxhuntInterval { get; init; }

    /// <summary>Gets the new fox hunt message (printable ASCII, at most 16 characters).</summary>
    public string? FoxhuntMessage { get; init; }
}

/// <summary>A decoded view of the AIOC settings registers.</summary>
public sealed class AiocSettings
{
    /// <summary>Longest fox hunt message.</summary>
    public const int FoxhuntMessageLength = 16;

    /// <summary>Largest trailing time in milliseconds a 12.4 fixed-point field of 16 bits holds.</summary>
    public const double MaxTimeoutMs = 0xFFFF / 16.0;

    private static readonly AiocRegister[] MessageRegisters =
        [AiocRegister.FoxhuntMsg0, AiocRegister.FoxhuntMsg1, AiocRegister.FoxhuntMsg2, AiocRegister.FoxhuntMsg3];

    private readonly Dictionary<AiocRegister, uint> _registers;

    /// <summary>Create a view of a register set; missing registers read as 0.</summary>
    /// <param name="registers">Register values.</param>
    public AiocSettings(IReadOnlyDictionary<AiocRegister, uint> registers)
    {
        ArgumentNullException.ThrowIfNull(registers);
        _registers = new Dictionary<AiocRegister, uint>(registers);
    }

    /// <summary>Gets the raw register values.</summary>
    public IReadOnlyDictionary<AiocRegister, uint> Registers => _registers;

    /// <summary>Gets a value indicating whether the magic register holds <c>"AIOC"</c>.</summary>
    public bool MagicValid => Get(AiocRegister.Magic) == AiocRegisters.MagicValue;

    /// <summary>Gets the PTT1 sources.</summary>
    public AiocPttSource Ptt1Source => (AiocPttSource)Get(AiocRegister.AiocIomux0);

    /// <summary>Gets the PTT2 sources.</summary>
    public AiocPttSource Ptt2Source => (AiocPttSource)Get(AiocRegister.AiocIomux1);

    /// <summary>Gets the source of CM108 button 1 (volume up).</summary>
    public AiocButtonSource VolumeUpSource => (AiocButtonSource)Get(AiocRegister.Cm108Iomux0);

    /// <summary>Gets the source of CM108 button 2 (volume down).</summary>
    public AiocButtonSource VolumeDownSource => (AiocButtonSource)Get(AiocRegister.Cm108Iomux1);

    /// <summary>Gets the source of CM108 button 3 (playback mute).</summary>
    public AiocButtonSource PlaybackMuteSource => (AiocButtonSource)Get(AiocRegister.Cm108Iomux2);

    /// <summary>Gets the source of CM108 button 4 (record mute).</summary>
    public AiocButtonSource RecordMuteSource => (AiocButtonSource)Get(AiocRegister.Cm108Iomux3);

    /// <summary>Gets the virtual PTT threshold level.</summary>
    public ushort VpttThreshold => (ushort)(Get(AiocRegister.VpttLvlCtrl) & 0xFFFF);

    /// <summary>Gets the virtual PTT trailing time in milliseconds.</summary>
    public double VpttTimeoutMs => Get(AiocRegister.VpttTimCtrl) / 16.0;

    /// <summary>Gets the virtual COS threshold level.</summary>
    public ushort VcosThreshold => (ushort)(Get(AiocRegister.VcosLvlCtrl) & 0xFFFF);

    /// <summary>Gets the virtual COS trailing time in milliseconds.</summary>
    public double VcosTimeoutMs => (Get(AiocRegister.VcosTimCtrl) & 0xFFFF) / 16.0;

    /// <summary>Gets the USB vendor id the AIOC enumerates with.</summary>
    public ushort UsbVid => (ushort)(Get(AiocRegister.UsbId) & 0xFFFF);

    /// <summary>Gets the USB product id the AIOC enumerates with.</summary>
    public ushort UsbPid => (ushort)(Get(AiocRegister.UsbId) >> 16);

    /// <summary>Gets the fox hunt transmit volume.</summary>
    public ushort FoxhuntVolume => (ushort)(Get(AiocRegister.FoxhuntCtrl) >> 16);

    /// <summary>Gets the fox hunt Morse speed in words per minute (0 on firmware without fox hunt support).</summary>
    public byte FoxhuntWpm => (byte)(Get(AiocRegister.FoxhuntCtrl) >> 8);

    /// <summary>Gets the fox hunt beacon interval in seconds (0 = off).</summary>
    public byte FoxhuntInterval => (byte)Get(AiocRegister.FoxhuntCtrl);

    /// <summary>Gets the fox hunt message (up to the first NUL).</summary>
    public string FoxhuntMessage
    {
        get
        {
            var bytes = new byte[FoxhuntMessageLength];
            for (int i = 0; i < MessageRegisters.Length; i++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4, 4), Get(MessageRegisters[i]));
            }

            int end = Array.IndexOf(bytes, (byte)0);
            return Encoding.ASCII.GetString(bytes, 0, end < 0 ? bytes.Length : end);
        }
    }

    /// <summary>Gets a value indicating whether the fox hunt registers are present (firmware 1.4 or later, heuristic).</summary>
    public bool FoxhuntPresent => FoxhuntWpm != 0;

    /// <summary>Gets the audio RX gain factor (1, 2, 4, 8 or 16; shown read-only).</summary>
    public int RxGain => 1 << (int)Math.Min((Get(AiocRegister.AudioRx) >> 16) & 0xF, 4);

    /// <summary>Gets a value indicating whether the TX audio is boosted to line level (shown read-only).</summary>
    public bool TxBoost => (Get(AiocRegister.AudioTx) & 0x100) != 0;

    /// <summary>Gets a value indicating whether PTT1 is asserted right now.</summary>
    public bool Ptt1Active => (Get(AiocRegister.InfoAioc0) & 0x00010000) != 0;

    /// <summary>Gets a value indicating whether PTT2 is asserted right now.</summary>
    public bool Ptt2Active => (Get(AiocRegister.InfoAioc0) & 0x00020000) != 0;

    /// <summary>Gets a value indicating whether the virtual PTT is active right now.</summary>
    public bool VpttActive => (Get(AiocRegister.InfoAioc0) & 0x01000000) != 0;

    /// <summary>Gets a value indicating whether the virtual COS (squelch open) is active right now.</summary>
    public bool VcosActive => (Get(AiocRegister.InfoAioc0) & 0x10000000) != 0;

    /// <summary>Get a raw register value.</summary>
    /// <param name="register">The register.</param>
    /// <returns>Its value, or 0 when it was not read.</returns>
    public uint Get(AiocRegister register) => _registers.TryGetValue(register, out var value) ? value : 0;

    /// <summary>Encode a change set into the register writes it needs, in address order.</summary>
    /// <param name="change">The changes.</param>
    /// <returns>Only the registers whose value changes.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A time is out of range.</exception>
    /// <exception cref="ArgumentException">The fox hunt message is too long or not printable ASCII.</exception>
    public IReadOnlyList<(AiocRegister Register, uint Value)> Encode(AiocSettingsChange change)
    {
        var target = Merge(change);
        return [.. target
            .Where(entry => AiocRegisters.IsWritable(entry.Key) && Get(entry.Key) != entry.Value)
            .OrderBy(entry => entry.Key)
            .Select(entry => (entry.Key, entry.Value))];
    }

    /// <summary>Get the settings as they would be after a change set.</summary>
    /// <param name="change">The changes.</param>
    /// <returns>A new view.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A time is out of range.</exception>
    /// <exception cref="ArgumentException">The fox hunt message is too long or not printable ASCII.</exception>
    public AiocSettings With(AiocSettingsChange change) => new(Merge(change));

    private static uint ToFixed124(double ms, string name)
    {
        if (double.IsNaN(ms) || ms < 0 || ms > MaxTimeoutMs)
        {
            throw new ArgumentOutOfRangeException(name, ms, $"The time must be 0..{MaxTimeoutMs} ms.");
        }

        return (uint)Math.Round(ms * 16, MidpointRounding.AwayFromZero);
    }

    private static byte[] EncodeMessage(string message)
    {
        if (message.Length > FoxhuntMessageLength)
        {
            throw new ArgumentException($"The fox hunt message has at most {FoxhuntMessageLength} characters.", nameof(message));
        }

        if (message.Any(c => c is < ' ' or > '~'))
        {
            throw new ArgumentException("The fox hunt message must be printable ASCII.", nameof(message));
        }

        var bytes = new byte[FoxhuntMessageLength];
        Encoding.ASCII.GetBytes(message, bytes);
        return bytes;
    }

    private Dictionary<AiocRegister, uint> Merge(AiocSettingsChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var r = new Dictionary<AiocRegister, uint>(_registers);
        uint Read(AiocRegister register) => r.TryGetValue(register, out var value) ? value : 0;

        if (change.Ptt1Source is { } ptt1)
        {
            r[AiocRegister.AiocIomux0] = (uint)ptt1;
        }

        if (change.Ptt2Source is { } ptt2)
        {
            r[AiocRegister.AiocIomux1] = (uint)ptt2;
        }

        if (change.VolumeUpSource is { } b1)
        {
            r[AiocRegister.Cm108Iomux0] = (uint)b1;
        }

        if (change.VolumeDownSource is { } b2)
        {
            r[AiocRegister.Cm108Iomux1] = (uint)b2;
        }

        if (change.PlaybackMuteSource is { } b3)
        {
            r[AiocRegister.Cm108Iomux2] = (uint)b3;
        }

        if (change.RecordMuteSource is { } b4)
        {
            r[AiocRegister.Cm108Iomux3] = (uint)b4;
        }

        if (change.VpttThreshold is { } vpttLevel)
        {
            r[AiocRegister.VpttLvlCtrl] = (Read(AiocRegister.VpttLvlCtrl) & 0xFFFF0000) | vpttLevel;
        }

        if (change.VpttTimeoutMs is { } vpttMs)
        {
            r[AiocRegister.VpttTimCtrl] = ToFixed124(vpttMs, nameof(change.VpttTimeoutMs));
        }

        if (change.VcosThreshold is { } vcosLevel)
        {
            r[AiocRegister.VcosLvlCtrl] = (Read(AiocRegister.VcosLvlCtrl) & 0xFFFF0000) | vcosLevel;
        }

        if (change.VcosTimeoutMs is { } vcosMs)
        {
            r[AiocRegister.VcosTimCtrl] = (Read(AiocRegister.VcosTimCtrl) & 0xFFFF0000) | ToFixed124(vcosMs, nameof(change.VcosTimeoutMs));
        }

        if (change.UsbVid is not null || change.UsbPid is not null)
        {
            uint usb = Read(AiocRegister.UsbId);
            uint vid = change.UsbVid ?? (usb & 0xFFFF);
            uint pid = change.UsbPid ?? (usb >> 16);
            r[AiocRegister.UsbId] = (pid << 16) | vid;
        }

        if (change.FoxhuntVolume is not null || change.FoxhuntWpm is not null || change.FoxhuntInterval is not null)
        {
            uint ctrl = Read(AiocRegister.FoxhuntCtrl);
            uint volume = change.FoxhuntVolume ?? (ctrl >> 16);
            uint wpm = change.FoxhuntWpm ?? ((ctrl >> 8) & 0xFF);
            uint interval = change.FoxhuntInterval ?? (ctrl & 0xFF);
            r[AiocRegister.FoxhuntCtrl] = (volume << 16) | (wpm << 8) | interval;
        }

        if (change.FoxhuntMessage is { } message)
        {
            var bytes = EncodeMessage(message);
            for (int i = 0; i < MessageRegisters.Length; i++)
            {
                r[MessageRegisters[i]] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * 4, 4));
            }
        }

        return r;
    }
}
