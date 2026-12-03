// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>One BK4819 register write.</summary>
/// <param name="Register">Register address (0x00..0x7F).</param>
/// <param name="Value">Value to write.</param>
public readonly record struct RegisterWrite(ushort Register, ushort Value);
