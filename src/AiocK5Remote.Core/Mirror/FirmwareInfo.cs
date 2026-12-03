// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Mirror;

/// <summary>Firmware identification reported by a mirrored radio.</summary>
/// <param name="Version">The version string as reported by the radio.</param>
/// <param name="Supported">Whether the driver supports this firmware.</param>
public sealed record FirmwareInfo(string Version, bool Supported);
