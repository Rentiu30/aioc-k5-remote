// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Ptt;

/// <summary>Mechanism a <see cref="IPttController"/> uses to key the transmitter.</summary>
public enum PttKind
{
    /// <summary>AIOC CM108-compatible HID GPIO PTT.</summary>
    AiocCm108Hid,

    /// <summary>AIOC virtual serial port PTT (asserted on DTR=1/RTS=0).</summary>
    AiocSerialDtrRts,

    /// <summary>PTT through a command sent to the radio software (CAT).</summary>
    RadioSoftware,
}
