// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Core.Transport;
using AiocK5Remote.Radios.Quansheng.Protocol;

namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>One open transport to the radio, from the connect sequence until it is lost or closed.</summary>
internal sealed class MirrorLink
{
    private readonly CancellationTokenSource _cancellation;
    private volatile bool _lost;

    public MirrorLink(long id, IByteTransport transport, CancellationToken stop)
    {
        Id = id;
        Transport = transport;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Token = _cancellation.Token;
    }

    /// <summary>Gets the sequence number of the link (1 for the first transport the driver opened).</summary>
    public long Id { get; }

    public IByteTransport Transport { get; }

    /// <summary>Gets a token cancelled when the link is lost or the driver stops.</summary>
    public CancellationToken Token { get; }

    /// <summary>Gets a value indicating whether the link failed (read end, read or write error, missed write deadline).</summary>
    public bool IsLost => _lost;

    /// <summary>Gets or sets a value indicating whether a UI element arrived on this link. Guarded by the driver lock.</summary>
    public bool UiSeen { get; set; }

    /// <summary>Gets or sets a value indicating whether a version reply arrived on this link. Guarded by the driver lock.</summary>
    public bool VersionSeen { get; set; }

    /// <summary>Gets or sets when the connect sequence sent its Hello. Guarded by the driver lock.</summary>
    public DateTimeOffset? HelloSentAt { get; set; }

    /// <summary>Gets or sets a value indicating whether the driver reached Connected on this link. Guarded by the driver lock.</summary>
    public bool ReachedConnected { get; set; }

    /// <summary>Gets or sets the bytes received on this link. Guarded by the driver lock.</summary>
    public long BytesReceived { get; set; }

    /// <summary>Gets or sets the framed replies received on this link. Guarded by the driver lock.</summary>
    public int FramesReceived { get; set; }

    /// <summary>Gets or sets the bytes the parser discarded on this link. Guarded by the driver lock.</summary>
    public long DiscardedBytes { get; set; }

    /// <summary>Gets the UI elements received on this link, per type. Guarded by the driver lock.</summary>
    public Dictionary<QuanshengUiElementType, int> ElementCounts { get; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether display content (frequency, VFO marker, big or small bold text) arrived
    /// on this link. Guarded by the driver lock.
    /// </summary>
    public bool ContentSeen { get; set; }

    /// <summary>Gets or sets a value indicating whether the connect summary was reported. Guarded by the driver lock.</summary>
    public bool SummaryReported { get; set; }

    /// <summary>Gets or sets the redraw recovery attempts made (sent or skipped). Guarded by the driver lock.</summary>
    public int RedrawAttempts { get; set; }

    /// <summary>Gets or sets when the last redraw recovery attempt started. Guarded by the driver lock.</summary>
    public DateTimeOffset? LastRedrawAt { get; set; }

    /// <summary>Gets or sets a value indicating whether the redraw recovery gave up. Guarded by the driver lock.</summary>
    public bool GaveUpReported { get; set; }

    /// <summary>Mark the link as lost and stop its reader.</summary>
    /// <returns><see langword="true"/> for the first call.</returns>
    public bool MarkLost()
    {
        bool first = !_lost;
        _lost = true;
        Cancel();
        return first;
    }

    /// <summary>Stop the reader and pending writes without marking the link as lost.</summary>
    public void Cancel()
    {
        try
        {
            _cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already torn down.
        }
    }

    public void Dispose() => _cancellation.Dispose();
}
