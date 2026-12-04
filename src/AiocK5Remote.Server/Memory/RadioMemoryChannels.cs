// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Radios.Quansheng.Eeprom;

namespace AiocK5Remote.Server.Memory;

/// <summary>The decoded channels of the last radio memory read (or of the image after the last write).</summary>
/// <param name="Channels">The 200 memory channels.</param>
/// <param name="ReadUtc">When the memory was read.</param>
/// <param name="Fingerprint">The radio fingerprint of the image.</param>
/// <param name="Uncertain">Whether a failed write left the radio memory uncertain.</param>
/// <param name="Vfos">
/// The VFO records of the image (<see cref="QuanshengChannelCodec.DecodeVfo"/>), index <c>slot * 7 + band</c> (slot 0 = A,
/// 1 = B; band 0..6), or <see langword="null"/> when not decoded.
/// </param>
internal sealed record MemoryChannelRead(
    IReadOnlyList<QuanshengChannel> Channels,
    DateTimeOffset ReadUtc,
    string Fingerprint,
    bool Uncertain,
    IReadOnlyList<QuanshengChannel>? Vfos = null)
{
    /// <summary>Get the VFO record of a slot and band.</summary>
    /// <param name="slot">0 = A, 1 = B.</param>
    /// <param name="band">Band index 0..6.</param>
    /// <returns>The record, or <see langword="null"/> when the VFO records were not decoded or the indices are out of range.</returns>
    public QuanshengChannel? Vfo(int slot, int band) =>
        Vfos is { Count: 2 * QuanshengBands.Count } vfos && slot is 0 or 1 && band is >= 0 and < QuanshengBands.Count
            ? vfos[(slot * QuanshengBands.Count) + band]
            : null;

    /// <summary>Decode the 14 VFO records of an image.</summary>
    /// <param name="image">The 8 KiB image.</param>
    /// <returns>The records, index <c>slot * 7 + band</c>.</returns>
    public static IReadOnlyList<QuanshengChannel> DecodeVfos(ReadOnlySpan<byte> image)
    {
        var vfos = new QuanshengChannel[2 * QuanshengBands.Count];
        for (int slot = 0; slot < 2; slot++)
        {
            for (int band = 0; band < QuanshengBands.Count; band++)
            {
                vfos[(slot * QuanshengBands.Count) + band] = QuanshengChannelCodec.DecodeVfo(image, band, slot);
            }
        }

        return vfos;
    }
}

/// <summary>
/// Holds the channels of the last memory read for the TX path (<see cref="Tx.TxFrequencyResolver"/>) and the screen
/// section (<see cref="Radio.RadioScreenView"/>). <see cref="RadioMemoryService"/> publishes into it; a separate singleton
/// because the memory service already depends on the TX coordinator.
/// </summary>
internal sealed class RadioMemoryChannels
{
    private MemoryChannelRead? _current;

    /// <summary>Raised after a new read was published; handlers must be short.</summary>
    public event EventHandler? Changed;

    /// <summary>Gets the last published read, or <see langword="null"/> before the first memory read.</summary>
    public MemoryChannelRead? Current => Volatile.Read(ref _current);

    /// <summary>Publish a new read.</summary>
    /// <param name="read">The read.</param>
    /// <exception cref="ArgumentNullException"><paramref name="read"/> is <see langword="null"/>.</exception>
    internal void Publish(MemoryChannelRead read)
    {
        ArgumentNullException.ThrowIfNull(read);
        Volatile.Write(ref _current, read);
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception)
        {
            // A subscriber must not break the memory service.
        }
    }
}
