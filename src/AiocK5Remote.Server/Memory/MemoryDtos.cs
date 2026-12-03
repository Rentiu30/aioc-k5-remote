// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Text.Json;
using System.Text.Json.Serialization;
using AiocK5Remote.Radios.Quansheng.Eeprom;

namespace AiocK5Remote.Server.Memory;

/// <summary>An error response of the memory API.</summary>
/// <param name="Code">The kebab-case error code.</param>
/// <param name="Message">A human-readable message.</param>
/// <param name="Problems">The refused changes or policy violations, when the error is about them.</param>
/// <param name="Write">The outcome of a write that failed its read-back, when there is one.</param>
internal sealed record MemoryErrorDto(
    string Code,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<MemoryProblemDto>? Problems = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MemoryWriteResultDto? Write = null);

/// <summary>A refused change or a policy violation.</summary>
/// <param name="Field">The setting id, a channel rule (<c>txBand</c>, <c>dtmfDecode</c>), a channel field or <c>eeprom</c>.</param>
/// <param name="Message">Why it is refused.</param>
/// <param name="Channel">The 1-based channel number for channel problems.</param>
internal sealed record MemoryProblemDto(
    string Field,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Channel = null);

/// <summary>A TX band of the allow-list, inclusive, in Hz.</summary>
/// <param name="LowHz">Lowest frequency.</param>
/// <param name="HighHz">Highest frequency.</param>
internal sealed record MemoryBandDto(long LowHz, long HighHz);

/// <summary>The progress of the running memory operation.</summary>
/// <param name="Kind"><c>backup</c>, <c>write</c> or <c>restore</c>.</param>
/// <param name="Phase"><c>reading</c>, <c>checking</c>, <c>writing</c>.</param>
/// <param name="Done">Bytes done in this phase.</param>
/// <param name="Total">Bytes of this phase.</param>
internal sealed record MemoryProgressDto(string Kind, string Phase, int Done, int Total);

/// <summary>A stored backup as listed to the browser.</summary>
/// <param name="Id">The backup id.</param>
/// <param name="CreatedUtc">When it was read.</param>
/// <param name="Firmware">The firmware version.</param>
/// <param name="Sha256">SHA-256 of the image.</param>
/// <param name="Size">Image size in bytes.</param>
/// <param name="Downloaded">Whether it was downloaded.</param>
/// <param name="FileName">The download file name.</param>
internal sealed record MemoryBackupDto(string Id, DateTimeOffset CreatedUtc, string? Firmware, string Sha256, int Size, bool Downloaded, string FileName);

/// <summary>The image the server holds (the last full read, patched by verified writes).</summary>
/// <param name="Fingerprint">The radio fingerprint (lowercase hex SHA-256 of the calibration region).</param>
/// <param name="FingerprintShort">Its first 8 hex digits.</param>
/// <param name="ReadUtc">When the radio was read.</param>
/// <param name="Firmware">The firmware version at that read.</param>
/// <param name="CalibrationBlank">The calibration is blank: the radio cannot be identified and writes are refused.</param>
/// <param name="Uncertain">The last write failed: the radio content is not known exactly.</param>
internal sealed record MemoryImageDto(string Fingerprint, string FingerprintShort, DateTimeOffset ReadUtc, string? Firmware, bool CalibrationBlank, bool Uncertain);

/// <summary>The written regions of a write.</summary>
/// <param name="Offset">First byte.</param>
/// <param name="Length">Number of bytes.</param>
internal sealed record MemoryRunDto(int Offset, int Length);

/// <summary>The outcome of a write or restore.</summary>
/// <param name="Kind"><c>settings</c>, <c>channels</c> or <c>restore</c>.</param>
/// <param name="Verified">Every chunk was read back and matched.</param>
/// <param name="Regions">What was written, for example <c>channels 1, 3-5; settings 0x0E70-0x0E7F; 6 runs, 96 bytes</c>.</param>
/// <param name="Runs">The write runs.</param>
/// <param name="Bytes">The total bytes of the runs.</param>
/// <param name="TimeUtc">When the write ended.</param>
/// <param name="FailedOffset">The start of the chunk that failed, when not verified.</param>
/// <param name="Expected">The bytes written to that chunk (hex), when not verified.</param>
/// <param name="Actual">The bytes read back (hex), when not verified and readable.</param>
/// <param name="Error">The failure, when not verified.</param>
/// <param name="RestoreBackupId">The backup to restore from after a failure.</param>
/// <param name="Kept">For a restore: the protected or refused changes that were kept at the radio's value.</param>
internal sealed record MemoryWriteResultDto(
    string Kind,
    bool Verified,
    string Regions,
    IReadOnlyList<MemoryRunDto> Runs,
    int Bytes,
    DateTimeOffset TimeUtc,
    int? FailedOffset,
    string? Expected,
    string? Actual,
    string? Error,
    string? RestoreBackupId,
    IReadOnlyList<MemoryProblemDto> Kept);

/// <summary>The power-cycle reminder after a write.</summary>
/// <param name="SinceUtc">When the write ended.</param>
/// <param name="What">What was written.</param>
/// <param name="Message">The instruction.</param>
internal sealed record MemoryPowerCycleDto(DateTimeOffset SinceUtc, string What, string Message);

/// <summary>The response of <c>GET /api/memory/status</c>.</summary>
/// <param name="Available">The radio driver has an EEPROM engine.</param>
/// <param name="Connection">The radio connection state.</param>
/// <param name="Firmware">The firmware version of the current link, when the version reply arrived.</param>
/// <param name="FirmwareSupported">The firmware is QuanshengDock 0.32.21q.</param>
/// <param name="HasCustomAesKey">The radio has a custom AES key (every EEPROM operation is refused).</param>
/// <param name="IsInLockScreen">The radio shows its lock screen (every EEPROM operation is refused).</param>
/// <param name="Busy">A memory operation runs.</param>
/// <param name="Progress">Its progress.</param>
/// <param name="BlocksPtt">PTT is refused right now (session or hold-off).</param>
/// <param name="HoldOffUntil">When the PTT hold-off after the last session ends, while it lasts.</param>
/// <param name="Image">The image the server holds, or <see langword="null"/> before the first backup.</param>
/// <param name="Backups">The backups of that radio, newest first.</param>
/// <param name="LastWrite">The last write or restore.</param>
/// <param name="PendingPowerCycle">The power-cycle reminder, while not acknowledged.</param>
/// <param name="TxBands">The TX band allow-list.</param>
/// <param name="SameRadio">What "same radio" means.</param>
/// <param name="RestoreBackupId">The backup offered for a restore after a failed write.</param>
internal sealed record MemoryStatusDto(
    bool Available,
    string Connection,
    string? Firmware,
    bool FirmwareSupported,
    bool HasCustomAesKey,
    bool IsInLockScreen,
    bool Busy,
    MemoryProgressDto? Progress,
    bool BlocksPtt,
    DateTimeOffset? HoldOffUntil,
    MemoryImageDto? Image,
    IReadOnlyList<MemoryBackupDto> Backups,
    MemoryWriteResultDto? LastWrite,
    MemoryPowerCycleDto? PendingPowerCycle,
    IReadOnlyList<MemoryBandDto> TxBands,
    string SameRadio,
    string? RestoreBackupId);

/// <summary>The response of <c>POST /api/memory/backup</c>.</summary>
/// <param name="Backup">The stored backup.</param>
/// <param name="Status">The status after the backup.</param>
internal sealed record MemoryBackupResultDto(MemoryBackupDto Backup, MemoryStatusDto Status);

/// <summary>A memory channel in the API shape (values are enum names; numbers are 1-based; frequencies in Hz).</summary>
internal sealed record MemoryChannelDto
{
    /// <summary>Gets the channel number 1..200.</summary>
    public int Number { get; init; }

    /// <summary>Gets a value indicating whether the slot is empty (writing an empty channel deletes it).</summary>
    public bool Empty { get; init; }

    /// <summary>Gets the name (up to 10 printable ASCII characters).</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the RX frequency in Hz (a multiple of 10).</summary>
    public long RxHz { get; init; }

    /// <summary>Gets the duplex: empty, <c>+</c> or <c>-</c>.</summary>
    public string Duplex { get; init; } = string.Empty;

    /// <summary>Gets the offset in Hz (a multiple of 10).</summary>
    public long OffsetHz { get; init; }

    /// <summary>Gets the resulting TX frequency in Hz (output only; with reverse the radio transmits on RX).</summary>
    public long TxHz { get; init; }

    /// <summary>Gets the RX tone: empty, <c>88.5</c>, <c>D023N</c> or <c>D023I</c>.</summary>
    public string RxTone { get; init; } = string.Empty;

    /// <summary>Gets the TX tone.</summary>
    public string TxTone { get; init; } = string.Empty;

    /// <summary>Gets the modulation (<see cref="QuanshengModulation"/> name).</summary>
    public string Modulation { get; init; } = nameof(QuanshengModulation.Fm);

    /// <summary>Gets the bandwidth (<see cref="QuanshengBandwidth"/> name).</summary>
    public string Bandwidth { get; init; } = nameof(QuanshengBandwidth.Wide);

    /// <summary>Gets the power (<see cref="QuanshengPower"/> name).</summary>
    public string Power { get; init; } = nameof(QuanshengPower.Low);

    /// <summary>Gets the step index into the firmware step table.</summary>
    public int StepIndex { get; init; } = QuanshengChannelOptions.DefaultStepIndex;

    /// <summary>Gets the scrambler 0..10.</summary>
    public int Scrambler { get; init; }

    /// <summary>Gets the compander (<see cref="QuanshengCompander"/> name).</summary>
    public string Compander { get; init; } = nameof(QuanshengCompander.Off);

    /// <summary>Gets the PTT ID (<see cref="QuanshengPttId"/> name).</summary>
    public string PttId { get; init; } = nameof(QuanshengPttId.Off);

    /// <summary>Gets a value indicating whether busy channel lock-out is on.</summary>
    public bool BusyLock { get; init; }

    /// <summary>Gets a value indicating whether RX and TX are swapped.</summary>
    public bool Reverse { get; init; }

    /// <summary>Gets a value indicating whether DTMF decoding is on.</summary>
    public bool DtmfDecode { get; init; }

    /// <summary>Gets a value indicating whether the channel is in scan list 1.</summary>
    public bool ScanList1 { get; init; }

    /// <summary>Gets a value indicating whether the channel is in scan list 2.</summary>
    public bool ScanList2 { get; init; }

    /// <summary>Gets warnings about the stored channel (output only), for example a TX band straddle.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Warnings { get; init; }
}

/// <summary>A choice of a channel field.</summary>
/// <param name="Value">The value.</param>
/// <param name="Label">The label.</param>
internal sealed record MemoryOptionDto(string Value, string Label);

/// <summary>The option tables of the channel fields.</summary>
/// <param name="Modulations">Modulations.</param>
/// <param name="Bandwidths">Bandwidths.</param>
/// <param name="Powers">Powers.</param>
/// <param name="Companders">Compander modes.</param>
/// <param name="PttIds">PTT ID modes.</param>
/// <param name="Duplex">Duplex choices.</param>
/// <param name="Steps">Steps (value = step index).</param>
/// <param name="Scramblers">Scrambler choices (value = 0..10).</param>
/// <param name="Ctcss">CTCSS tones (value = tone text).</param>
/// <param name="Dcs">DCS codes (value = <c>D023N</c>; the inverted form ends with <c>I</c>).</param>
internal sealed record MemoryChannelOptionsDto(
    IReadOnlyList<MemoryOptionDto> Modulations,
    IReadOnlyList<MemoryOptionDto> Bandwidths,
    IReadOnlyList<MemoryOptionDto> Powers,
    IReadOnlyList<MemoryOptionDto> Companders,
    IReadOnlyList<MemoryOptionDto> PttIds,
    IReadOnlyList<MemoryOptionDto> Duplex,
    IReadOnlyList<MemoryOptionDto> Steps,
    IReadOnlyList<MemoryOptionDto> Scramblers,
    IReadOnlyList<MemoryOptionDto> Ctcss,
    IReadOnlyList<MemoryOptionDto> Dcs);

/// <summary>The response of <c>GET /api/memory/channels</c>.</summary>
/// <param name="Channels">The 200 channels.</param>
/// <param name="Options">The option tables.</param>
/// <param name="TxBands">The TX band allow-list.</param>
/// <param name="ReadUtc">When the image was read.</param>
internal sealed record MemoryChannelsDto(IReadOnlyList<MemoryChannelDto> Channels, MemoryChannelOptionsDto Options, IReadOnlyList<MemoryBandDto> TxBands, DateTimeOffset ReadUtc);

/// <summary>The response of <c>GET /api/memory/settings</c>.</summary>
/// <param name="Groups">The setting groups in radio menu order.</param>
/// <param name="ReadUtc">When the image was read.</param>
internal sealed record MemorySettingsDto(IReadOnlyList<QuanshengSettingGroup> Groups, DateTimeOffset ReadUtc);

/// <summary>A changed setting in a preview.</summary>
/// <param name="Id">The setting id.</param>
/// <param name="Label">The label.</param>
/// <param name="Menu">The radio menu name.</param>
/// <param name="From">The current value (display text).</param>
/// <param name="To">The new value (display text).</param>
internal sealed record MemorySettingChangeDto(string Id, string Label, string? Menu, string From, string To);

/// <summary>A changed channel field in a preview.</summary>
/// <param name="Field">The field name.</param>
/// <param name="From">The current value.</param>
/// <param name="To">The new value.</param>
internal sealed record MemoryFieldChangeDto(string Field, string From, string To);

/// <summary>A changed channel in a preview.</summary>
/// <param name="Number">1-based channel number.</param>
/// <param name="Name">The new name (or the old one when deleted).</param>
/// <param name="Action"><c>add</c>, <c>edit</c> or <c>delete</c>.</param>
/// <param name="Fields">The changed fields.</param>
internal sealed record MemoryChannelChangeDto(int Number, string Name, string Action, IReadOnlyList<MemoryFieldChangeDto> Fields);

/// <summary>The response of the preview endpoints (no I/O).</summary>
/// <param name="Kind"><c>settings</c>, <c>channels</c> or <c>restore</c>.</param>
/// <param name="Settings">The changed settings.</param>
/// <param name="Channels">The changed channels.</param>
/// <param name="Runs">The write runs.</param>
/// <param name="Bytes">The total bytes.</param>
/// <param name="Regions">The regions summary.</param>
/// <param name="Problems">Refused changes (invalid or read-only values).</param>
/// <param name="Violations">Write policy violations (settings, channels); a write with violations is refused.</param>
/// <param name="Kept">For a restore: protected or refused changes kept at the radio's value.</param>
/// <param name="BackupId">The downloaded backup that protects the write, or <see langword="null"/> when none (the write would be refused).</param>
internal sealed record MemoryPreviewDto(
    string Kind,
    IReadOnlyList<MemorySettingChangeDto> Settings,
    IReadOnlyList<MemoryChannelChangeDto> Channels,
    IReadOnlyList<MemoryRunDto> Runs,
    int Bytes,
    string Regions,
    IReadOnlyList<MemoryProblemDto> Problems,
    IReadOnlyList<MemoryProblemDto> Violations,
    IReadOnlyList<MemoryProblemDto> Kept,
    string? BackupId);

/// <summary>The response of a successful write or restore.</summary>
/// <param name="Write">The outcome.</param>
/// <param name="Status">The status after the write.</param>
internal sealed record MemoryWriteResponseDto(MemoryWriteResultDto Write, MemoryStatusDto Status);

/// <summary>The response of <c>POST /api/memory/channels/import</c>.</summary>
/// <param name="Channels">The decoded channels.</param>
/// <param name="Problems">The refused rows.</param>
internal sealed record MemoryImportDto(IReadOnlyList<MemoryChannelDto> Channels, IReadOnlyList<MemoryImportProblemDto> Problems);

/// <summary>A refused import row.</summary>
/// <param name="Row">The 1-based CSV line (0 for the whole file).</param>
/// <param name="Message">Why it was refused.</param>
internal sealed record MemoryImportProblemDto(int Row, string Message);

/// <summary>The body of <c>POST /api/memory/backup</c>.</summary>
/// <param name="ConnectionId">The caller's page.</param>
internal sealed record MemoryBackupRequest(string? ConnectionId);

/// <summary>The body of the settings preview and write.</summary>
/// <param name="ConnectionId">The caller's page.</param>
/// <param name="Confirm">Must be <see langword="true"/> to write.</param>
/// <param name="Changes">Setting id -> new value.</param>
internal sealed record MemorySettingsRequest(string? ConnectionId, bool Confirm, Dictionary<string, string>? Changes);

/// <summary>The body of the channels preview and write.</summary>
/// <param name="ConnectionId">The caller's page.</param>
/// <param name="Confirm">Must be <see langword="true"/> to write.</param>
/// <param name="Changes">The changed channels (each replaces its slot; an empty one deletes it).</param>
internal sealed record MemoryChannelsRequest(string? ConnectionId, bool Confirm, List<MemoryChannelDto>? Changes);

/// <summary>The body of the restore preview and restore.</summary>
/// <param name="ConnectionId">The caller's page.</param>
/// <param name="Confirm">Must be <see langword="true"/> to write.</param>
/// <param name="BackupId">A stored backup, or <see langword="null"/>.</param>
/// <param name="ImageBase64">An uploaded 8192-byte image (base64), or <see langword="null"/>.</param>
internal sealed record MemoryRestoreRequest(string? ConnectionId, bool Confirm, string? BackupId, string? ImageBase64);

/// <summary>The body of the channel import.</summary>
/// <param name="Format"><c>csv</c> or <c>chan</c>.</param>
/// <param name="ContentBase64">The file content (base64).</param>
internal sealed record MemoryImportRequest(string? Format, string? ContentBase64);

/// <summary>The body of the channel export.</summary>
/// <param name="Format"><c>csv</c> or <c>chan</c>.</param>
/// <param name="Changes">Pending channel changes to include, or <see langword="null"/>.</param>
internal sealed record MemoryExportRequest(string? Format, List<MemoryChannelDto>? Changes);

/// <summary>The body of the power-cycle acknowledgement and the scan log clear (both empty).</summary>
/// <param name="ConnectionId">The caller's page.</param>
internal sealed record MemoryAckRequest(string? ConnectionId);

/// <summary>One scan activity entry.</summary>
/// <param name="StartUtc">When the radio started receiving.</param>
/// <param name="EndUtc">When it stopped, or <see langword="null"/> while it still receives.</param>
/// <param name="DurationSeconds">The duration so far.</param>
/// <param name="FrequencyHz">The displayed frequency, or the matched channel's RX frequency.</param>
/// <param name="Label">The label on the active VFO row (for example a channel name).</param>
/// <param name="Channel">The matched 1-based memory channel.</param>
/// <param name="ChannelName">Its name.</param>
/// <param name="Scanning">The radio showed a scan indicator.</param>
/// <param name="PeakLevel">The highest S-level.</param>
/// <param name="PeakOverS9">The dB over S9 at the peak.</param>
internal sealed record ScanLogEntryDto(
    DateTimeOffset StartUtc,
    DateTimeOffset? EndUtc,
    double DurationSeconds,
    long? FrequencyHz,
    string? Label,
    int? Channel,
    string? ChannelName,
    bool Scanning,
    int PeakLevel,
    int PeakOverS9);

/// <summary>The response of <c>GET /api/scan-log</c>.</summary>
/// <param name="Entries">The entries, newest first.</param>
/// <param name="Capacity">The ring size.</param>
internal sealed record ScanLogDto(IReadOnlyList<ScanLogEntryDto> Entries, int Capacity);

/// <summary>Source-generated JSON metadata of the memory and scan log API (camelCase, enums as strings).</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(MemoryErrorDto))]
[JsonSerializable(typeof(MemoryStatusDto))]
[JsonSerializable(typeof(MemoryBackupResultDto))]
[JsonSerializable(typeof(List<MemoryBackupDto>))]
[JsonSerializable(typeof(MemoryChannelsDto))]
[JsonSerializable(typeof(MemorySettingsDto))]
[JsonSerializable(typeof(MemoryPreviewDto))]
[JsonSerializable(typeof(MemoryWriteResponseDto))]
[JsonSerializable(typeof(MemoryImportDto))]
[JsonSerializable(typeof(MemoryBackupRequest))]
[JsonSerializable(typeof(MemorySettingsRequest))]
[JsonSerializable(typeof(MemoryChannelsRequest))]
[JsonSerializable(typeof(MemoryRestoreRequest))]
[JsonSerializable(typeof(MemoryImportRequest))]
[JsonSerializable(typeof(MemoryExportRequest))]
[JsonSerializable(typeof(MemoryAckRequest))]
[JsonSerializable(typeof(ScanLogDto))]
internal sealed partial class MemoryJsonContext : JsonSerializerContext;
