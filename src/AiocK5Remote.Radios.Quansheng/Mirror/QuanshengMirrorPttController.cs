// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Core.Ptt;
using AiocK5Remote.Core.Safety;
using AiocK5Remote.Radios.Quansheng.Protocol;

namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>
/// Mirror-mode PTT: holds key 16 through the driver's writer and releases it with key code 19. The radio firmware
/// enforces its own TX time-out on this path.
/// </summary>
/// <remarks>
/// The key frame is encoded inside the driver's writer lock, immediately before the write, and only while the
/// permit is still valid; it is never cached. When the link is lost while keyed, <see cref="UnkeyAsync"/> fails
/// until a new link is up (every connect sequence starts with a release). Keying is refused while an EEPROM session
/// runs and during its serial-config hold-off (<see cref="Eeprom.QuanshengEepromEngine.BlocksPtt"/>); releasing is
/// never blocked.
/// </remarks>
internal sealed class QuanshengMirrorPttController : IPttController
{
    private readonly QuanshengMirrorDriver _driver;
    private readonly Lock _gate = new();
    private MirrorLink? _keyedLink;
    private int _keyRequests;

    public QuanshengMirrorPttController(QuanshengMirrorDriver driver)
    {
        ArgumentNullException.ThrowIfNull(driver);
        _driver = driver;
    }

    public PttKind Kind => PttKind.RadioSoftware;

    /// <summary>
    /// Gets a value indicating whether the radio may be keyed: a key request is in flight (from its start, before it
    /// waits for the writer lock) or a key frame was written and not yet released.
    /// </summary>
    internal bool IsKeyed
    {
        get
        {
            lock (_gate)
            {
                return _keyedLink is not null || _keyRequests > 0;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a PTT key frame was written and not yet released. The firmware lets a held key go
    /// when another key is pressed, so a direct control whose key was replaced by PTT must not send its release (the
    /// release would end the transmission behind the TX guard's back).
    /// </summary>
    internal bool HasKeyFrame
    {
        get
        {
            lock (_gate)
            {
                return _keyedLink is not null;
            }
        }
    }

    public async Task KeyAsync(TxPermit permit, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _keyRequests++;
        }

        try
        {
            await KeyCoreAsync(permit, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                _keyRequests--;
            }
        }
    }

    private async Task KeyCoreAsync(TxPermit permit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(permit);
        if (!permit.IsValid)
        {
            throw new ArgumentException("The transmit permit is no longer valid.", nameof(permit));
        }

        if (!string.Equals(permit.TxPathId, QuanshengCapabilities.MirrorPttPathId, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"The permit is for '{permit.TxPathId}', not '{QuanshengCapabilities.MirrorPttPathId}'.", nameof(permit));
        }

        await _driver.SendAsync(
            link =>
            {
                if (!permit.IsValid)
                {
                    throw new InvalidOperationException("The transmit permit was revoked before the key frame was written.");
                }

                // EEPROM exclusion. KeyAsync counted this request (IsKeyed is true) before it waited for the writer, and
                // QuanshengEepromEngine.RunSessionAsync checks IsKeyed and sets its busy flag under the driver lock that
                // BlocksPtt takes here. So either the session start ran first and this check sees it (refused), or this
                // check ran first and the session start sees IsKeyed (refused): the two can never both proceed. The
                // hold-off covers the radio's 6 s serial-config window after the last EEPROM frame (misc.h:342).
                if (_driver.Eeprom.BlocksPtt)
                {
                    throw new InvalidOperationException(
                        "The radio memory is being read or written (or the radio is still in its serial configuration window); PTT is refused.");
                }

                var frame = QuanshengCommands.PttPress(permit);
                // Only what the display shows after this mark counts as the radio's answer to the key.
                _driver.MarkPttPress();

                // Recorded before the write: if the write fails half-way, the radio may be keyed on this link.
                lock (_gate)
                {
                    _keyedLink = link;
                }

                return frame;
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task UnkeyAsync(CancellationToken cancellationToken)
    {
        if (_driver.IsLinkUp)
        {
            await _driver.SendAsync(QuanshengCommands.KeyRelease, cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                _keyedLink = null;
            }

            return;
        }

        lock (_gate)
        {
            if (_keyedLink is { IsLost: true })
            {
                throw new InvalidOperationException("Link lost while keyed; the radio's TX time-out is the backstop.");
            }

            // Never keyed, or keyed on a link that was closed cleanly after a release.
            _keyedLink = null;
        }
    }
}
