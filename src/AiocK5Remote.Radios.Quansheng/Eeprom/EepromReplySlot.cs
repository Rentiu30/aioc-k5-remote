// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Radios.Quansheng.Protocol.Replies;

namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>The kind of reply an EEPROM frame expects.</summary>
internal enum EepromReplyKind
{
    /// <summary>EEPROM data (0x051C) answering a read (0x051B).</summary>
    Data,

    /// <summary>Write acknowledgement (0x051E) answering a write (0x051D).</summary>
    Written,
}

/// <summary>
/// The one pending EEPROM request of a session: completed by the driver's reader with the matching reply, faulted
/// when the link is lost. Only one EEPROM frame is in flight at a time (the firmware has a 256-byte receive ring and
/// one bad frame flushes it).
/// </summary>
internal sealed class EepromReplySlot
{
    private readonly TaskCompletionSource<object> _reply = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Create a slot.</summary>
    /// <param name="kind">The reply kind expected.</param>
    /// <param name="offset">EEPROM offset of the request.</param>
    /// <param name="size">Bytes requested (reads) or sent (writes).</param>
    public EepromReplySlot(EepromReplyKind kind, ushort offset, byte size)
    {
        Kind = kind;
        Offset = offset;
        Size = size;
    }

    /// <summary>Gets the reply kind expected.</summary>
    public EepromReplyKind Kind { get; }

    /// <summary>Gets the EEPROM offset of the request.</summary>
    public ushort Offset { get; }

    /// <summary>Gets the bytes requested (reads) or sent (writes).</summary>
    public byte Size { get; }

    /// <summary>Gets a task that completes with the matching <see cref="EepromDataReply"/> or <see cref="EepromWriteReply"/>.</summary>
    public Task<object> Reply => _reply.Task;

    /// <summary>
    /// Check whether a reply answers this request: a data reply with the same offset and size for a read, a write
    /// acknowledgement with the same offset for a write.
    /// </summary>
    /// <param name="reply">A parsed <see cref="EepromDataReply"/> or <see cref="EepromWriteReply"/>.</param>
    /// <returns><see langword="true"/> when the reply matches.</returns>
    public bool Matches(object reply) => reply switch
    {
        EepromDataReply data => Kind == EepromReplyKind.Data && data.Offset == Offset && data.Size == Size,
        EepromWriteReply written => Kind == EepromReplyKind.Written && written.Offset == Offset,
        _ => false,
    };

    /// <summary>Complete the request with its reply.</summary>
    /// <param name="reply">The matching reply.</param>
    public void Complete(object reply) => _reply.TrySetResult(reply);

    /// <summary>Fail the request.</summary>
    /// <param name="error">The error the waiting session sees.</param>
    public void Fault(Exception error) => _reply.TrySetException(error);
}
