// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Radios.Quansheng.Protocol;

namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>What a <see cref="QuanshengLinkReport"/> reports.</summary>
public enum QuanshengLinkReportKind
{
    /// <summary>What the radio sent in the first <see cref="QuanshengMirrorOptions.ConnectReportDelay"/> after the dock Hello (once per link).</summary>
    ConnectSummary,

    /// <summary>The link is connected but no display content arrived: one redraw recovery attempt (an EXIT click) was made or skipped.</summary>
    RedrawRetry,

    /// <summary>Every redraw recovery attempt was used and still no display content arrived (once per link).</summary>
    RedrawGaveUp,
}

/// <summary>A diagnostic report about one link to the radio, raised by <see cref="QuanshengMirrorDriver.LinkReported"/>.</summary>
/// <param name="LinkId">Sequence number of the link (1 for the first transport the driver opened).</param>
/// <param name="Kind">What is reported.</param>
/// <param name="SinceHello">Time since the connect sequence sent its dock Hello.</param>
/// <param name="BytesReceived">Bytes received on the link so far.</param>
/// <param name="Frames">Framed replies received (for example the version reply).</param>
/// <param name="VersionSeen">The version reply arrived.</param>
/// <param name="Elements">UI elements received, per type.</param>
/// <param name="DiscardedBytes">Bytes that belonged to neither a frame nor a UI element.</param>
/// <param name="ContentSeen">
/// Display content arrived (a frequency, VFO marker, big text or small bold text; status bar, S-meter, small text and
/// clear lines alone do not count).
/// </param>
/// <param name="FrequencyHz">The TX frequency the driver reads from the display, or <see langword="null"/>.</param>
/// <param name="Attempt">The redraw recovery attempts made so far on this link.</param>
/// <param name="MaxAttempts">The configured <see cref="QuanshengMirrorOptions.MaxRedrawRecoveryAttempts"/>.</param>
/// <param name="SkippedReason">
/// For <see cref="QuanshengLinkReportKind.RedrawRetry"/>: why the EXIT click was not sent (for example
/// "transmitting"), or <see langword="null"/> when it was sent.
/// </param>
public sealed record QuanshengLinkReport(
    long LinkId,
    QuanshengLinkReportKind Kind,
    TimeSpan SinceHello,
    long BytesReceived,
    int Frames,
    bool VersionSeen,
    IReadOnlyDictionary<QuanshengUiElementType, int> Elements,
    long DiscardedBytes,
    bool ContentSeen,
    long? FrequencyHz,
    int Attempt,
    int MaxAttempts,
    string? SkippedReason)
{
    /// <summary>Gets the total number of UI elements received.</summary>
    public int ElementCount => Elements.Values.Sum();
}
