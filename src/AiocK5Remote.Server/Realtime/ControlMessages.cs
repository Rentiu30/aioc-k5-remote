// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AiocK5Remote.Server.Realtime;

/// <summary>
/// The <c>/ws/control</c> protocol (version 2). Server to client: <c>hello</c>, <c>snapshot</c>, <c>delta</c>,
/// <c>ack</c>. Client to server, each answered by an <c>ack</c>:
/// <c>{ type:"key", id, action:"hold"|"press"|"release", key }</c>,
/// <c>{ type:"tx", id, action:"arm"|"disarm" }</c>,
/// <c>{ type:"ptt", id, action:"down"|"heartbeat"|"up"|"blocked" }</c> (<c>blocked</c>: a press the page refused
/// itself, audited and never keyed) and
/// <c>{ type:"function", id, function }</c> and
/// <c>{ type:"control", id, control, slot, value }</c> (a direct control verified on the display; its ack carries a
/// <c>detail</c> text). The state carries a <c>screen</c> section (both slots, the screen kind, scan, FM, lock and busy flags).
/// </summary>
internal static class ControlProtocol
{
    /// <summary>The protocol version sent in <c>hello</c>.</summary>
    public const int Version = 2;

    /// <summary>The maximum size of a client message.</summary>
    public const int MaxMessageBytes = 4096;

    /// <summary>The maximum client messages per second; more closes the socket with 1008.</summary>
    public const int MaxMessagesPerSecond = 30;

    /// <summary>The ack error for an unknown message type or action.</summary>
    public const string UnknownCommand = "unknown-command";

    /// <summary>The ack error for a key id the radio does not have (including <c>ptt</c>).</summary>
    public const string UnknownKey = "unknown-key";

    /// <summary>The ack error when the radio is not connected.</summary>
    public const string NotConnected = "not-connected";

    /// <summary>The ack error for a message that is not a JSON object.</summary>
    public const string InvalidMessage = "invalid-message";

    /// <summary>The ack error when the radio write failed.</summary>
    public const string Failed = "failed";

    /// <summary>The ack error when <c>AiocK5Remote:Tx:Enabled</c> is false.</summary>
    public const string TxDisabled = "tx-disabled";

    /// <summary>The ack error when this page has not armed TX.</summary>
    public const string NotArmed = "not-armed";

    /// <summary>The ack error when the TX frequency is outside the band allow-list.</summary>
    public const string OutsideBand = "outside-band";

    /// <summary>The ack error for a heartbeat or PTT up without an active transmission.</summary>
    public const string NotKeyed = "not-keyed";

    /// <summary>The ack error for a function id the radio does not have (there is never a VOX function).</summary>
    public const string UnknownFunction = "unknown-function";

    /// <summary>
    /// The ack error for PTT while the radio memory (EEPROM) is read or written, or the radio is still in its serial
    /// configuration window afterwards; and for a keypad key or function button while the radio memory is read or
    /// written.
    /// </summary>
    public const string MemoryBusy = "memory-busy";

    /// <summary>The ack error when the TX frequency of the radio is not known (the main screen is not shown).</summary>
    public const string FrequencyUnknown = "frequency-unknown";

    /// <summary>The ack error when the active VFO or memory channel is not FM (the firmware transmits only in FM).</summary>
    public const string NotFm = "not-fm";

    /// <summary>The ack error when the memory channel number cannot be read from the radio display.</summary>
    public const string ChannelUnknown = "channel-unknown";

    /// <summary>The ack error when a memory channel is shown by name or number only, so its frequency cannot be checked.</summary>
    public const string ChannelFrequencyHidden = "channel-frequency-hidden";

    /// <summary>The ack error when a memory channel is shown but the radio memory has not been read.</summary>
    public const string MemoryNotRead = "memory-not-read";

    /// <summary>The ack error when the memory channel on the radio does not match the last memory read.</summary>
    public const string MemoryMismatch = "memory-mismatch";

    /// <summary>The <c>tx.lastEnd.reason</c> when the radio refused to transmit after the PTT key.</summary>
    public const string RadioRefused = "radio-refused";

    /// <summary>The ack error for a direct control while a page transmits (or a PTT key request is in flight).</summary>
    public const string Transmitting = "transmitting";

    /// <summary>The ack error for a direct control while another control or a function macro runs.</summary>
    public const string Busy = "busy";

    /// <summary>The ack error for a direct control the radio's current screen does not allow (menu, scanner, lock, scan).</summary>
    public const string NotMainScreen = "not-main-screen";

    /// <summary>The ack error for a direct control with a value the radio cannot take (nothing was sent).</summary>
    public const string InvalidValue = "invalid-value";

    /// <summary>The ack error for a direct control that needs the slot in VFO mode.</summary>
    public const string VfoOnly = "vfo-only";

    /// <summary>The ack error for a direct control that needs the slot in memory (MR) mode.</summary>
    public const string MrOnly = "mr-only";

    /// <summary>The ack error when the display did not show the goal of a direct control after its bounded retries.</summary>
    public const string GaveUp = "gave-up";

    /// <summary>The ack error for a control id the radio does not have (there is never a PTT or VOX control).</summary>
    public const string UnknownControl = "unknown-control";

    /// <summary>The ack error for PTT while a direct control or a function macro presses keys on the radio.</summary>
    public const string RadioBusy = "radio-busy";
}

/// <summary>The first server message.</summary>
internal sealed record HelloMessage(
    string Type,
    int Protocol,
    string ConnectionId,
    IReadOnlyList<string> Keys,
    HelloCapabilities Capabilities,
    HelloRadio Radio,
    HelloTx Tx);

/// <summary>What the radio offers to the browser.</summary>
internal sealed record HelloCapabilities(bool DisplayMirror, bool Spectrum, string Xvfo);

/// <summary>The radio profile and the panels the browser shows for it.</summary>
internal sealed record HelloRadio(string Profile, string Name, IReadOnlyList<string> Panels, IReadOnlyList<HelloFunction> Functions);

/// <summary>A one-click function button.</summary>
internal sealed record HelloFunction(string Id, string Label, string Description);

/// <summary>The first TX enable stage (server configuration) and the transmit path.</summary>
internal sealed record HelloTx(bool Enabled, string Reason, string Path);

/// <summary>The radio link section; <paramref name="DisplayReady"/> is false until the radio has drawn display content.</summary>
internal sealed record ConnectionDto(string State, FirmwareDto? Firmware, string? Warning, bool UiStreamActive, bool DisplayReady);

/// <summary>The radio firmware.</summary>
internal sealed record FirmwareDto(string Version, bool Supported);

/// <summary>The display section (in a delta, <see cref="Rows"/> holds only the changed rows).</summary>
internal sealed record DisplayDto(int Width, int Height, IReadOnlyList<RowDto> Rows);

/// <summary>One display row and its primitives.</summary>
internal sealed record RowDto(int Index, IReadOnlyList<ItemDto> Items);

/// <summary>A display primitive, tagged by <c>t</c>.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "t")]
[JsonDerivedType(typeof(TextItemDto), "text")]
[JsonDerivedType(typeof(RectItemDto), "rect")]
internal abstract record ItemDto;

/// <summary>Text at a virtual-canvas position, font size in pixels, horizontal and vertical scale.</summary>
internal sealed record TextItemDto(double X, double Y, double Size, double Sx, double Sy, bool Bold, string Text) : ItemDto;

/// <summary>A filled rectangle.</summary>
internal sealed record RectItemDto(double X, double Y, double W, double H) : ItemDto;

/// <summary>The status-bar section.</summary>
internal sealed record StatusDto(bool Tx, bool Rx, double? Battery, IReadOnlyList<string> Indicators);

/// <summary>The S-meter section.</summary>
internal sealed record SignalDto(int Level, int Over, int? Dbm);

/// <summary>The reply to a client command; <paramref name="Detail"/> is the result text of a direct control.</summary>
internal sealed record AckMessage(
    string Type,
    JsonElement? Id,
    bool Ok,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Error,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail = null);

/// <summary>A client message as received; every field is optional.</summary>
internal sealed class ClientMessage
{
    /// <summary>Gets or sets the message type.</summary>
    public string? Type { get; set; }

    /// <summary>Gets or sets the client's correlation id, echoed in the ack.</summary>
    public JsonElement? Id { get; set; }

    /// <summary>Gets or sets the key action.</summary>
    public string? Action { get; set; }

    /// <summary>Gets or sets the key id.</summary>
    public string? Key { get; set; }

    /// <summary>Gets or sets the function id of a <c>function</c> message.</summary>
    public string? Function { get; set; }

    /// <summary>Gets or sets the control id of a <c>control</c> message (for example <c>set-power</c>).</summary>
    public string? Control { get; set; }

    /// <summary>
    /// Gets or sets the slot of a <c>control</c> message: 0 = A, 1 = B, absent or null for the main slot. Kept as JSON so a
    /// message of another type with an unrelated field of that name still parses.
    /// </summary>
    public JsonElement? Slot { get; set; }

    /// <summary>
    /// Gets or sets the value of a <c>control</c> message (for example <c>H</c> or a frequency in Hz; a JSON number is taken
    /// as its text). Kept as JSON for the same reason as <see cref="Slot"/>.
    /// </summary>
    public JsonElement? Value { get; set; }

    /// <summary>Read <see cref="Slot"/>.</summary>
    /// <param name="slot">The slot, or <see langword="null"/> when absent.</param>
    /// <returns><see langword="false"/> when the slot is present but not an integer.</returns>
    public bool TryGetSlot(out int? slot)
    {
        slot = null;
        if (Slot is not { } element || element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out int value))
        {
            slot = value;
            return true;
        }

        return false;
    }

    /// <summary>Read <see cref="Value"/> as text.</summary>
    /// <returns>The string, the raw text of a number, or <see langword="null"/> when absent or of another kind.</returns>
    public string? ValueText() => Value switch
    {
        { ValueKind: JsonValueKind.String } s => s.GetString(),
        { ValueKind: JsonValueKind.Number } n => n.GetRawText(),
        _ => null,
    };
}

/// <summary>
/// A <c>snapshot</c> or <c>delta</c>. A section is written only when its <c>Has…</c> flag is set; a set flag with a
/// <see langword="null"/> value writes an explicit <c>null</c> (for example the status bar disappeared).
/// </summary>
internal sealed record StateMessage(string Type, long Seq)
{
    /// <summary>The snapshot type.</summary>
    public const string Snapshot = "snapshot";

    /// <summary>The delta type.</summary>
    public const string Delta = "delta";

    /// <summary>Gets a value indicating whether the connection section is present.</summary>
    public bool HasConnection { get; init; }

    /// <summary>Gets the connection section.</summary>
    public ConnectionDto? Connection { get; init; }

    /// <summary>Gets a value indicating whether the display section is present.</summary>
    public bool HasDisplay { get; init; }

    /// <summary>Gets the display section.</summary>
    public DisplayDto? Display { get; init; }

    /// <summary>Gets a value indicating whether the status section is present.</summary>
    public bool HasStatus { get; init; }

    /// <summary>Gets the status section.</summary>
    public StatusDto? Status { get; init; }

    /// <summary>Gets a value indicating whether the signal section is present.</summary>
    public bool HasSignal { get; init; }

    /// <summary>Gets the signal section.</summary>
    public SignalDto? Signal { get; init; }

    /// <summary>Gets a value indicating whether the TX alert is present.</summary>
    public bool HasTxAlert { get; init; }

    /// <summary>Gets the TX safety alert text.</summary>
    public string? TxAlert { get; init; }

    /// <summary>Gets a value indicating whether the TX section is present.</summary>
    public bool HasTx { get; init; }

    /// <summary>Gets the TX section of this page.</summary>
    public AiocK5Remote.Server.Tx.TxView? Tx { get; init; }

    /// <summary>Gets a value indicating whether the screen section is present.</summary>
    public bool HasScreen { get; init; }

    /// <summary>Gets the screen section (both slots of the radio display joined with the last memory read).</summary>
    public AiocK5Remote.Server.Radio.ScreenDto? Screen { get; init; }
}

/// <summary>Serialises control messages with the source-generated <see cref="ControlJsonContext"/>.</summary>
internal static class ControlSerializer
{
    /// <summary>Serialise the hello message.</summary>
    /// <param name="message">The message.</param>
    /// <returns>UTF-8 JSON.</returns>
    public static byte[] Serialize(HelloMessage message) =>
        JsonSerializer.SerializeToUtf8Bytes(message, ControlJsonContext.Default.HelloMessage);

    /// <summary>Serialise an ack.</summary>
    /// <param name="message">The message.</param>
    /// <returns>UTF-8 JSON.</returns>
    public static byte[] Serialize(AckMessage message) =>
        JsonSerializer.SerializeToUtf8Bytes(message, ControlJsonContext.Default.AckMessage);

    /// <summary>Serialise a snapshot or delta, writing only the present sections.</summary>
    /// <param name="message">The message.</param>
    /// <returns>UTF-8 JSON.</returns>
    public static byte[] Serialize(StateMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var context = ControlJsonContext.Default;
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", message.Type);
            writer.WriteNumber("seq", message.Seq);
            if (message.HasConnection)
            {
                writer.WritePropertyName("connection");
                JsonSerializer.Serialize(writer, message.Connection, context.ConnectionDto);
            }

            if (message.HasDisplay)
            {
                writer.WritePropertyName("display");
                JsonSerializer.Serialize(writer, message.Display, context.DisplayDto);
            }

            if (message.HasStatus)
            {
                writer.WritePropertyName("status");
                JsonSerializer.Serialize(writer, message.Status, context.StatusDto);
            }

            if (message.HasSignal)
            {
                writer.WritePropertyName("signal");
                JsonSerializer.Serialize(writer, message.Signal, context.SignalDto);
            }

            if (message.HasTxAlert)
            {
                writer.WritePropertyName("txAlert");
                if (message.TxAlert is null)
                {
                    writer.WriteNullValue();
                }
                else
                {
                    writer.WriteStringValue(message.TxAlert);
                }
            }

            if (message.HasTx)
            {
                writer.WritePropertyName("tx");
                JsonSerializer.Serialize(writer, message.Tx, context.TxView);
            }

            if (message.HasScreen)
            {
                writer.WritePropertyName("screen");
                JsonSerializer.Serialize(writer, message.Screen, context.ScreenDto);
            }

            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Parse a client message.</summary>
    /// <param name="utf8">The UTF-8 text.</param>
    /// <returns>The message, or <see langword="null"/> when it is not a JSON object with string fields.</returns>
    public static ClientMessage? TryParseClient(ReadOnlySpan<byte> utf8)
    {
        try
        {
            return JsonSerializer.Deserialize(utf8, ControlJsonContext.Default.ClientMessage);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Source-generated JSON metadata for the control protocol (camelCase).</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(HelloMessage))]
[JsonSerializable(typeof(AckMessage))]
[JsonSerializable(typeof(ClientMessage))]
[JsonSerializable(typeof(ConnectionDto))]
[JsonSerializable(typeof(DisplayDto))]
[JsonSerializable(typeof(StatusDto))]
[JsonSerializable(typeof(SignalDto))]
[JsonSerializable(typeof(AiocK5Remote.Server.Tx.TxView))]
[JsonSerializable(typeof(AiocK5Remote.Server.Radio.ScreenDto))]
internal sealed partial class ControlJsonContext : JsonSerializerContext;
