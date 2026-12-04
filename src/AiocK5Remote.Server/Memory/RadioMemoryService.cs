// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Globalization;
using AiocK5Remote.Core.Safety;
using AiocK5Remote.Radios.Quansheng.Eeprom;
using AiocK5Remote.Server.Radio;
using AiocK5Remote.Server.Realtime;
using AiocK5Remote.Server.Tx;

namespace AiocK5Remote.Server.Memory;

/// <summary>What a write changes.</summary>
internal enum MemoryWriteKind
{
    /// <summary>Radio settings (<see cref="QuanshengSettingsCodec"/>).</summary>
    Settings,

    /// <summary>Memory channels.</summary>
    Channels,

    /// <summary>A whole backup or uploaded image, overlaid by the write policy.</summary>
    Restore,
}

/// <summary>The changes of a preview or write.</summary>
/// <param name="Settings">Setting id -> value (settings).</param>
/// <param name="Channels">The changed channels (channels).</param>
/// <param name="BackupId">The backup to restore (restore).</param>
/// <param name="Image">An uploaded image to restore (restore).</param>
internal sealed record MemoryChanges(
    IReadOnlyDictionary<string, string>? Settings = null,
    IReadOnlyList<MemoryChannelDto>? Channels = null,
    string? BackupId = null,
    byte[]? Image = null);

/// <summary>A refused or failed memory operation, mapped to an HTTP error by the endpoints.</summary>
internal sealed class MemoryException : Exception
{
    /// <summary>Create the exception.</summary>
    /// <param name="status">The HTTP status.</param>
    /// <param name="code">The kebab-case error code.</param>
    /// <param name="message">The message.</param>
    /// <param name="problems">The refused changes or violations.</param>
    /// <param name="write">The failed write.</param>
    public MemoryException(int status, string code, string message, IReadOnlyList<MemoryProblemDto>? problems = null, MemoryWriteResultDto? write = null)
        : base(message)
    {
        Status = status;
        Code = code;
        Problems = problems;
        Write = write;
    }

    /// <summary>Gets the HTTP status.</summary>
    public int Status { get; }

    /// <summary>Gets the error code.</summary>
    public string Code { get; }

    /// <summary>Gets the refused changes or violations, or <see langword="null"/>.</summary>
    public IReadOnlyList<MemoryProblemDto>? Problems { get; }

    /// <summary>Gets the failed write, or <see langword="null"/>.</summary>
    public MemoryWriteResultDto? Write { get; }
}

/// <summary>
/// The radio memory (EEPROM) service: full backups, and preview/confirm writes of settings, channels and restores. Each
/// operation is one <see cref="QuanshengEepromEngine"/> session.
/// </summary>
/// <remarks>
/// <para>
/// No write reaches the radio unless: the server holds a full image read from the radio (the "current image"); a
/// downloaded backup of the same radio exists (same fingerprint, see <see cref="EepromBackupStore"/>); the change passes
/// <see cref="QuanshengWritePolicy"/>; no page transmits. Inside the write session the calibration region is re-read and
/// must give the same fingerprint, and every target block is re-read and must still equal the current image (the radio
/// saves its own RAM settings after menu changes). A restore re-reads every writable range and is overlaid against
/// that. Every chunk is verified by read-back; the first mismatch stops the write, the image is marked uncertain and a
/// restore from the backup is offered.
/// </para>
/// <para>
/// Every backup, write, failure and restore, and every write refusal, is audited (<see cref="TxAuditKind.MemoryBackup"/>
/// .. <see cref="TxAuditKind.MemoryRestored"/>). After every write (verified or not) the radio must be power cycled: the
/// firmware only loads settings and channels at boot, and a menu change on the radio before that would make it write its
/// old RAM settings back.
/// </para>
/// </remarks>
internal sealed class RadioMemoryService
{
    /// <summary>The audit transmit path id of memory operations.</summary>
    public const string AuditPathId = "radio.memory";

    /// <summary>The power-cycle instruction.</summary>
    public const string PowerCycleMessage =
        "Switch the radio off and on to load the new values. Until then do not change settings on the radio itself or with the keypad and function buttons on the Operate tab: the radio would write its old values back.";

    private static readonly IReadOnlyList<FrequencyRange> TxRanges = new TxGuardOptions().AllowedTxRanges;

    private readonly RadioHost _radio;
    private readonly TxCoordinator _tx;
    private readonly EepromBackupStore _store;
    private readonly ITxAuditSink _audit;
    private readonly TimeProvider _time;
    private readonly ILogger<RadioMemoryService> _logger;
    private readonly Lock _gate = new();

    // Guarded by _gate.
    private byte[]? _image;
    private string? _fingerprint;
    private string? _firmware;
    private DateTimeOffset _readUtc;
    private bool _uncertain;
    private IReadOnlyList<QuanshengChannel>? _channels;
    private readonly RadioMemoryChannels _published;
    private MemoryProgressDto? _progress;
    private MemoryWriteResultDto? _lastWrite;
    private MemoryPowerCycleDto? _powerCycle;

    /// <summary>Create the service.</summary>
    /// <param name="radio">The radio host.</param>
    /// <param name="tx">The TX coordinator (memory operations are refused while a page transmits).</param>
    /// <param name="store">The backup store.</param>
    /// <param name="audit">The audit sink.</param>
    /// <param name="time">Clock.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="channels">Where the decoded channels of each read or write are published for the TX path.</param>
    public RadioMemoryService(RadioHost radio, TxCoordinator tx, EepromBackupStore store, ITxAuditSink audit, TimeProvider time, ILogger<RadioMemoryService> logger, RadioMemoryChannels channels)
    {
        ArgumentNullException.ThrowIfNull(radio);
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(channels);
        _radio = radio;
        _tx = tx;
        _store = store;
        _audit = audit;
        _time = time;
        _logger = logger;
        _published = channels;
    }

    /// <summary>
    /// Publish the current channels for the TX path and keep the image on disk for the next start; called under
    /// <c>_gate</c> right after they change.
    /// </summary>
    private void PublishChannels(bool persist = true)
    {
        if (_channels is not null && _fingerprint is not null)
        {
            var vfos = _image is { Length: QuanshengEepromMap.Size } image ? MemoryChannelRead.DecodeVfos(image) : null;
            _published.Publish(new MemoryChannelRead(_channels, _readUtc, _fingerprint, _uncertain, vfos));
            if (persist && _image is not null)
            {
                _store.SaveCurrent(new StoredCurrentImage((byte[])_image.Clone(), _fingerprint, _readUtc, _firmware, _uncertain));
            }
        }
    }

    /// <summary>
    /// Take the image kept by the last run as the current image, so a restart or an update does not need a new read of
    /// the radio. It stays safe when the radio changed in between: PTT on a memory channel compares the display with it
    /// (<c>memory-mismatch</c>), and a write re-reads the fingerprint and every target block first.
    /// </summary>
    /// <returns>Whether an image was restored.</returns>
    public bool RestoreKeptImage()
    {
        // Without a kept image (an install from before it was kept): the newest backup.
        var kept = _store.LoadCurrent() ?? _store.LatestBackupImage();
        if (kept is null)
        {
            return false;
        }

        lock (_gate)
        {
            if (_image is not null)
            {
                return false;
            }

            _image = kept.Image;
            _fingerprint = kept.Fingerprint;
            _firmware = kept.Firmware;
            _readUtc = kept.ReadUtc;
            _uncertain = kept.Uncertain;
            _channels = QuanshengChannelCodec.DecodeAll(kept.Image);
            PublishChannels(persist: false);
        }

        _logger.LogInformation("Radio memory of radio {Fingerprint} as read at {ReadUtc:u} restored from the last run.", kept.Fingerprint[..8], kept.ReadUtc);
        return true;
    }

    /// <summary>Gets the TX band allow-list in the API shape.</summary>
    public static IReadOnlyList<MemoryBandDto> TxBands { get; } = [.. TxRanges.Select(r => new MemoryBandDto(r.LowHz, r.HighHz))];

    /// <summary>Gets the channels of the current image, or <see langword="null"/> before the first backup.</summary>
    public IReadOnlyList<QuanshengChannel>? CurrentChannels
    {
        get
        {
            lock (_gate)
            {
                return _channels;
            }
        }
    }

    /// <summary>Map an engine refusal to the API error.</summary>
    /// <param name="refusal">The refusal.</param>
    /// <returns>The HTTP status and the error code.</returns>
    public static (int Status, string Code) ErrorOf(QuanshengEepromRefusal refusal) => refusal switch
    {
        QuanshengEepromRefusal.NotConnected => (StatusCodes.Status409Conflict, "not-connected"),
        QuanshengEepromRefusal.Busy => (StatusCodes.Status409Conflict, "busy"),
        QuanshengEepromRefusal.Transmitting => (StatusCodes.Status409Conflict, "transmitting"),
        QuanshengEepromRefusal.NoVersionReply => (StatusCodes.Status409Conflict, "no-version-reply"),
        QuanshengEepromRefusal.Locked => (StatusCodes.Status409Conflict, "locked-aes"),
        QuanshengEepromRefusal.UnsupportedFirmware => (StatusCodes.Status409Conflict, "unsupported-firmware"),
        QuanshengEepromRefusal.NoReply => (StatusCodes.Status504GatewayTimeout, "no-reply"),
        QuanshengEepromRefusal.LinkLost => (StatusCodes.Status502BadGateway, "link-lost"),
        QuanshengEepromRefusal.KeypadActive => (StatusCodes.Status409Conflict, "keypad-active"),
        _ => (StatusCodes.Status500InternalServerError, "forbidden-region"),
    };

    /// <summary>Get the status.</summary>
    /// <returns>The status DTO.</returns>
    public MemoryStatusDto Status()
    {
        var driver = _radio.QuanshengDriver;
        var engine = driver?.Eeprom;
        var version = driver?.VersionInfo;
        var now = _time.GetUtcNow();
        var holdOff = engine?.HoldOffUntil is { } until && until > now ? until : (DateTimeOffset?)null;
        MemoryImageDto? image;
        MemoryProgressDto? progress;
        MemoryWriteResultDto? lastWrite;
        MemoryPowerCycleDto? powerCycle;
        string? fingerprint;
        bool uncertain;
        lock (_gate)
        {
            image = _image is null || _fingerprint is null
                ? null
                : new MemoryImageDto(_fingerprint, _fingerprint[..8], _readUtc, _firmware, EepromBackupStore.IsBlankCalibration(_image), _uncertain);
            progress = _progress;
            lastWrite = _lastWrite;
            powerCycle = _powerCycle;
            fingerprint = _fingerprint;
            uncertain = _uncertain;
        }

        var backups = fingerprint is null ? [] : _store.List(fingerprint);
        return new MemoryStatusDto(
            engine is not null,
            driver is null ? "none" : StateDiff.StateName(driver.State),
            version?.Version,
            version?.IsSupportedFirmware ?? false,
            version?.HasCustomAesKey ?? false,
            version?.IsInLockScreen ?? false,
            progress is not null || engine?.IsBusy == true,
            progress,
            engine?.BlocksPtt ?? false,
            holdOff,
            image,
            [.. backups.Select(ToDto)],
            lastWrite,
            powerCycle,
            TxBands,
            EepromBackupStore.SameRadioDefinition,
            uncertain && fingerprint is not null ? LatestDownloadedBackup(fingerprint)?.Id : null);
    }

    /// <summary>Convert a stored backup.</summary>
    /// <param name="info">The backup.</param>
    /// <returns>The DTO.</returns>
    public static MemoryBackupDto ToDto(EepromBackupInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return new(info.Id, info.CreatedUtc, info.Firmware, info.Sha256, info.Size, info.Downloaded, EepromBackupStore.DownloadName(info));
    }

    /// <summary>List the backups of the radio of the current image.</summary>
    /// <returns>The backups, newest first; empty before the first backup.</returns>
    public IReadOnlyList<EepromBackupInfo> Backups()
    {
        string? fingerprint;
        lock (_gate)
        {
            fingerprint = _fingerprint;
        }

        return fingerprint is null ? [] : _store.List(fingerprint);
    }

    /// <summary>Delete a stored backup (the newest downloaded backup of a radio is kept: a write needs it).</summary>
    /// <param name="id">The backup id.</param>
    /// <param name="user">The operator.</param>
    /// <param name="holder">The audit holder id.</param>
    /// <exception cref="MemoryException"><c>unknown-backup</c> or <c>backup-protected</c>.</exception>
    public void DeleteBackup(string id, string user, string holder)
    {
        var info = _store.Find(id) ?? throw new MemoryException(StatusCodes.Status404NotFound, "unknown-backup", $"The backup '{id}' does not exist.");
        if (_store.IsProtected(info))
        {
            throw new MemoryException(StatusCodes.Status409Conflict, "backup-protected",
                "This is the newest downloaded backup of the radio; a memory write needs it, so it is kept. Download a newer backup first.");
        }

        _store.Delete(id);
        Record(TxAuditKind.MemoryBackupDeleted, holder, $"backup {info.Id} of radio {info.Fingerprint[..8]} deleted by {user}");
        _logger.LogInformation("Radio memory backup {Id} deleted by '{User}'.", info.Id, user);
    }

    /// <summary>Read a backup for download and mark it downloaded.</summary>
    /// <param name="id">The backup id.</param>
    /// <returns>The backup and its image, or <see langword="null"/> when unknown or unreadable.</returns>
    public (EepromBackupInfo Info, byte[] Image)? Download(string id)
    {
        var bytes = _store.Read(id);
        var info = bytes is null ? null : _store.MarkDownloaded(id);
        return info is null ? null : (info, bytes!);
    }

    /// <summary>Clear the power-cycle reminder.</summary>
    public void AcknowledgePowerCycle()
    {
        lock (_gate)
        {
            _powerCycle = null;
        }
    }

    /// <summary>Decode the settings of the current image.</summary>
    /// <returns>The settings.</returns>
    /// <exception cref="MemoryException"><c>read-first</c>.</exception>
    public MemorySettingsDto Settings()
    {
        var (image, _, _, readUtc) = Current();
        return new MemorySettingsDto(QuanshengSettingsSchema.Groups(image), readUtc);
    }

    /// <summary>Decode the channels of the current image.</summary>
    /// <returns>The channels with option tables and warnings.</returns>
    /// <exception cref="MemoryException"><c>read-first</c>.</exception>
    public MemoryChannelsDto Channels()
    {
        var (image, _, _, readUtc) = Current();
        return new MemoryChannelsDto(
            [.. QuanshengChannelCodec.DecodeAll(image).Select(c => MemoryChannelMapper.ToDto(c, TxRanges))],
            MemoryChannelMapper.Options,
            TxBands,
            readUtc);
    }

    /// <summary>Get the current image with optional channel changes applied (for an export).</summary>
    /// <param name="changes">Channel changes, or <see langword="null"/>.</param>
    /// <returns>The image.</returns>
    /// <exception cref="MemoryException"><c>read-first</c> or <c>invalid-change</c>.</exception>
    public byte[] ImageWithChannels(IReadOnlyList<MemoryChannelDto>? changes)
    {
        var (image, _, _, _) = Current();
        var problems = new List<MemoryProblemDto>();
        ApplyChannels(image, changes ?? [], problems);
        if (problems.Count > 0)
        {
            throw new MemoryException(StatusCodes.Status400BadRequest, "invalid-change", "Some channel changes are invalid.", problems);
        }

        return image;
    }

    /// <summary>Find the memory channel shown on the display.</summary>
    /// <param name="frequencyHz">The displayed frequency (10 Hz resolution, or the kHz upper bound +990 Hz).</param>
    /// <param name="label">The label on the active VFO row.</param>
    /// <returns>The 0-based channel, or <see langword="null"/> when none matches.</returns>
    public QuanshengChannel? MatchChannel(long? frequencyHz, string? label)
    {
        var channels = CurrentChannels;
        if (channels is null)
        {
            return null;
        }

        var used = channels.Where(c => !c.IsEmpty).ToList();
        if (label is not null)
        {
            var named = used.FirstOrDefault(c => c.Name.Length > 0 && string.Equals(c.Name, label, StringComparison.Ordinal));
            if (named is not null)
            {
                return named;
            }
        }

        if (frequencyHz is not { } hz)
        {
            return null;
        }

        return used.FirstOrDefault(c => c.RxFrequency10Hz * 10L == hz)
            ?? used.FirstOrDefault(c => c.RxFrequency10Hz * 10L / 1000 == hz / 1000);
    }

    /// <summary>Read the whole EEPROM, store it as a backup and keep it as the current image.</summary>
    /// <param name="user">The operator.</param>
    /// <param name="holder">The audit holder id (<c>{sessionId}/{connectionId}</c>).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The stored backup.</returns>
    /// <exception cref="MemoryException">The backup was refused or failed.</exception>
    public async Task<EepromBackupInfo> BackupAsync(string user, string holder, CancellationToken cancellationToken)
    {
        Begin("backup", "reading", QuanshengEepromMap.Size);
        try
        {
            var engine = _radio.Memory ?? throw new MemoryException(StatusCodes.Status409Conflict, "not-connected", "No radio is configured.");
            if (_tx.IsTransmitting)
            {
                throw new MemoryException(StatusCodes.Status409Conflict, "transmitting", "A page is transmitting; the radio memory cannot be read now.");
            }

            byte[] image;
            try
            {
                image = await engine.RunSessionAsync(
                    (session, ct) => session.ReadAsync(0, QuanshengEepromMap.Size, new ProgressSink(SetDone), ct),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (QuanshengEepromException ex)
            {
                var (status, code) = ErrorOf(ex.Refusal);
                throw new MemoryException(status, code, ex.Message);
            }

            var now = _time.GetUtcNow();
            var firmware = _radio.QuanshengDriver?.VersionInfo?.Version;
            var info = _store.Save(image, firmware, now);
            lock (_gate)
            {
                _image = image;
                _fingerprint = info.Fingerprint;
                _firmware = firmware;
                _readUtc = now;
                _uncertain = false;
                _channels = QuanshengChannelCodec.DecodeAll(image);
                PublishChannels();
            }

            Record(TxAuditKind.MemoryBackup, holder, $"backup {info.Id} of radio {info.Fingerprint[..8]} by {user}");
            _logger.LogInformation("Radio memory backup {Id} of radio {Fingerprint} by '{User}'.", info.Id, info.Fingerprint[..8], user);
            return info;
        }
        finally
        {
            End();
        }
    }

    /// <summary>Preview a write without any I/O.</summary>
    /// <param name="kind">What is written.</param>
    /// <param name="changes">The changes.</param>
    /// <returns>The change list, runs, problems and violations.</returns>
    /// <exception cref="MemoryException"><c>read-first</c>, <c>unknown-backup</c> or <c>invalid-image</c>.</exception>
    public MemoryPreviewDto Preview(MemoryWriteKind kind, MemoryChanges changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (kind == MemoryWriteKind.Restore)
        {
            return PreviewRestore(changes);
        }

        var (image, fingerprint, _, _) = Current();
        var plan = BuildPlan(kind, changes, image, source: null);
        return new MemoryPreviewDto(
            KindName(kind),
            SettingChanges(image, plan.Proposed),
            ChannelChanges(image, plan.Proposed),
            [.. plan.Runs.Select(r => new MemoryRunDto(r.Offset, r.Data.Length))],
            plan.Runs.Sum(r => r.Data.Length),
            Regions(image, plan.Proposed, plan.Runs),
            plan.Problems,
            plan.Violations,
            plan.Kept,
            LatestDownloadedBackup(fingerprint)?.Id);
    }

    /// <summary>Write settings, channels or a restore, verified by read-back.</summary>
    /// <param name="kind">What is written.</param>
    /// <param name="changes">The changes.</param>
    /// <param name="user">The operator.</param>
    /// <param name="holder">The audit holder id.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The verified write.</returns>
    /// <exception cref="MemoryException">Refused (audited as <see cref="TxAuditKind.MemoryWriteRefused"/>) or failed (<c>write-failed</c>, audited as <see cref="TxAuditKind.MemoryWriteFailed"/>).</exception>
    public async Task<MemoryWriteResultDto> WriteAsync(MemoryWriteKind kind, MemoryChanges changes, string user, string holder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(changes);
        string kindName = KindName(kind);
        MemoryException Refuse(int status, string code, string message, IReadOnlyList<MemoryProblemDto>? problems = null)
        {
            string detail = problems is { Count: > 0 }
                ? $"{kindName} write by {user} refused ({code}): {message} {string.Join("; ", problems.Select(p => p.Message))}"
                : $"{kindName} write by {user} refused ({code}): {message}";
            Record(TxAuditKind.MemoryWriteRefused, holder, detail);
            return new MemoryException(status, code, message, problems);
        }

        try
        {
            Begin(kind == MemoryWriteKind.Restore ? "restore" : "write", "checking", 0);
        }
        catch (MemoryException ex)
        {
            throw Refuse(ex.Status, ex.Code, ex.Message);
        }

        try
        {
            if (_radio.QuanshengDriver?.VersionInfo is { } version && (version.HasCustomAesKey || version.IsInLockScreen))
            {
                var (status, code) = ErrorOf(QuanshengEepromRefusal.Locked);
                throw Refuse(status, code, "The radio is locked (custom AES key or lock screen); it would answer reads with zeros and skip writes.");
            }

            byte[] current;
            string fingerprint;
            bool uncertain;
            try
            {
                (current, fingerprint, uncertain, _) = Current();
            }
            catch (MemoryException)
            {
                throw Refuse(StatusCodes.Status409Conflict, "backup-required", "Read and back up this radio, and download the backup file, before writing.");
            }

            byte[]? source = null;
            if (kind == MemoryWriteKind.Restore)
            {
                try
                {
                    source = RestoreSource(changes);
                }
                catch (MemoryException ex)
                {
                    throw Refuse(ex.Status, ex.Code, ex.Message);
                }
            }

            var plan = BuildPlan(kind, changes, current, source);
            if (plan.Problems.Count > 0)
            {
                throw Refuse(StatusCodes.Status400BadRequest, "invalid-change", "Some changes are invalid or read-only.", plan.Problems);
            }

            if (plan.Violations.Count > 0)
            {
                throw Refuse(StatusCodes.Status409Conflict, "policy-refused", "The write policy refuses some changes.", plan.Violations);
            }

            if (kind != MemoryWriteKind.Restore && plan.Runs.Count == 0)
            {
                throw new MemoryException(StatusCodes.Status400BadRequest, "no-changes", "Nothing to write: the changes equal the radio's values.");
            }

            if (uncertain && kind != MemoryWriteKind.Restore)
            {
                throw Refuse(StatusCodes.Status409Conflict, "image-uncertain", "The last write failed, so the radio content is not known exactly: restore from the backup or read the radio again first.");
            }

            if (EepromBackupStore.IsBlankCalibration(current))
            {
                throw Refuse(StatusCodes.Status409Conflict, "calibration-blank", "The radio's calibration is blank, so the radio cannot be identified; writes are refused.");
            }

            if (LatestDownloadedBackup(fingerprint) is null)
            {
                throw Refuse(StatusCodes.Status409Conflict, "backup-required", "Back up this radio and download the backup file before writing.");
            }

            if (_tx.IsTransmitting)
            {
                throw Refuse(StatusCodes.Status409Conflict, "transmitting", "A page is transmitting; the radio memory cannot be written now.");
            }

            var engine = _radio.Memory;
            if (engine is null)
            {
                throw Refuse(StatusCodes.Status409Conflict, "not-connected", "No radio is configured.");
            }

            SessionOutcome outcome;
            try
            {
                outcome = await engine.RunSessionAsync(
                    (session, ct) => WriteSessionAsync(session, kind, plan, current, fingerprint, source, Refuse, ct),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (QuanshengEepromException ex)
            {
                var (status, code) = ErrorOf(ex.Refusal);
                throw Refuse(status, code, ex.Message);
            }

            return Finish(kind, outcome, fingerprint, user, holder, changes.BackupId);
        }
        finally
        {
            End();
        }
    }

    private static string KindName(MemoryWriteKind kind) => kind switch
    {
        MemoryWriteKind.Settings => "settings",
        MemoryWriteKind.Channels => "channels",
        _ => "restore",
    };

    private static string Hex(byte[]? bytes) => bytes is null ? string.Empty : Convert.ToHexString(bytes);

    private static List<MemoryProblemDto> ToProblems(IEnumerable<QuanshengPolicyViolation> violations) =>
        [.. violations.Select(v => new MemoryProblemDto(v.FieldId, v.Message, v.Channel is int ch ? ch + 1 : null))];

    private static void ApplyChannels(byte[] image, IReadOnlyList<MemoryChannelDto> changes, List<MemoryProblemDto> problems)
    {
        var seen = new HashSet<int>();
        foreach (var dto in changes)
        {
            if (dto is null)
            {
                problems.Add(new("channel", "a channel change is empty"));
                continue;
            }

            if (!seen.Add(dto.Number))
            {
                problems.Add(new("number", $"channel {dto.Number} appears more than once", dto.Number));
                continue;
            }

            var channel = MemoryChannelMapper.FromDto(dto, problems);
            if (channel is not null)
            {
                QuanshengChannelCodec.Write(image, channel);
            }
        }
    }

    private static string ChannelList(IEnumerable<int> numbers)
    {
        var parts = new List<string>();
        int? start = null;
        int previous = 0;
        foreach (int n in numbers.Order())
        {
            if (start is null)
            {
                start = n;
            }
            else if (n != previous + 1)
            {
                parts.Add(start == previous ? $"{start}" : $"{start}-{previous}");
                start = n;
            }

            previous = n;
        }

        if (start is not null)
        {
            parts.Add(start == previous ? $"{start}" : $"{start}-{previous}");
        }

        return string.Join(", ", parts);
    }

    private static string Regions(byte[] current, byte[] proposed, IReadOnlyList<QuanshengEepromWrite> runs)
    {
        if (runs.Count == 0)
        {
            return "nothing to change";
        }

        var parts = new List<string>();
        var channels = Enumerable.Range(0, QuanshengEepromMap.ChannelCount)
            .Where(ch => QuanshengChannelCodec.ChannelBytesDiffer(current, proposed, ch))
            .Select(ch => ch + 1)
            .ToList();
        if (channels.Count > 0)
        {
            parts.Add($"channels {ChannelList(channels)}");
        }

        var settings = runs.Where(r => r.Offset is >= QuanshengEepromMap.SettingsStart and < QuanshengEepromMap.SettingsEnd).ToList();
        if (settings.Count > 0)
        {
            parts.Add("settings " + string.Join(", ", settings.Select(r => $"0x{r.Offset:X4}-0x{r.Offset + r.Data.Length - 1:X4}")));
        }

        parts.Add($"{runs.Count} runs, {runs.Sum(r => r.Data.Length)} bytes");
        return string.Join("; ", parts);
    }

    private static IReadOnlyList<MemorySettingChangeDto> SettingChanges(byte[] current, byte[] proposed)
    {
        var before = QuanshengSettingsSchema.Groups(current).SelectMany(g => g.Fields).ToDictionary(f => f.Id, StringComparer.Ordinal);
        var after = QuanshengSettingsSchema.Groups(proposed).SelectMany(g => g.Fields);
        var changes = new List<MemorySettingChangeDto>();
        foreach (var field in after)
        {
            var old = before[field.Id];
            if (!string.Equals(old.Value, field.Value, StringComparison.Ordinal) || old.Invalid != field.Invalid)
            {
                changes.Add(new(field.Id, field.Label, field.Menu, Display(old), Display(field)));
            }
        }

        return changes;
    }

    private static string Display(QuanshengSettingField field)
    {
        var option = field.Options.FirstOrDefault(o => o.Value == field.Value);
        string text = option is not null ? option.Label
            : field.Kind == QuanshengSettingKind.Toggle ? (field.Value == "true" ? "ON" : "OFF")
            : field.Unit is null ? field.Value
            : string.Create(CultureInfo.InvariantCulture, $"{field.Value} {field.Unit}");
        return field.Invalid ? $"{text} (invalid in EEPROM)" : text;
    }

    private static IReadOnlyList<MemoryChannelChangeDto> ChannelChanges(byte[] current, byte[] proposed)
    {
        var changes = new List<MemoryChannelChangeDto>();
        for (int ch = 0; ch < QuanshengEepromMap.ChannelCount; ch++)
        {
            if (!QuanshengChannelCodec.ChannelBytesDiffer(current, proposed, ch))
            {
                continue;
            }

            var before = MemoryChannelMapper.ToDto(QuanshengChannelCodec.Decode(current, ch));
            var after = MemoryChannelMapper.ToDto(QuanshengChannelCodec.Decode(proposed, ch));
            string action = before.Empty && !after.Empty ? "add" : !before.Empty && after.Empty ? "delete" : "edit";
            var fields = MemoryChannelMapper.Diff(before, after);
            if (fields.Count == 0 && before.Empty && after.Empty)
            {
                // Only the bytes of an empty slot changed (for example its stale data under a restore).
                continue;
            }

            changes.Add(new(ch + 1, after.Empty ? before.Name : after.Name, action, fields));
        }

        return changes;
    }

    private static Plan BuildPlan(MemoryWriteKind kind, MemoryChanges changes, byte[] current, byte[]? source)
    {
        var problems = new List<MemoryProblemDto>();
        List<MemoryProblemDto> violations = [];
        List<MemoryProblemDto> kept = [];
        byte[] proposed;
        switch (kind)
        {
            case MemoryWriteKind.Settings:
                var applied = QuanshengSettingsCodec.Apply(current, changes.Settings ?? new Dictionary<string, string>());
                problems.AddRange(applied.Problems.Select(p => new MemoryProblemDto(p.FieldId, p.Message)));
                proposed = applied.Image;
                violations = ToProblems(QuanshengWritePolicy.Check(current, proposed, TxRanges));
                break;
            case MemoryWriteKind.Channels:
                proposed = (byte[])current.Clone();
                ApplyChannels(proposed, changes.Channels ?? [], problems);
                violations = ToProblems(QuanshengWritePolicy.Check(current, proposed, TxRanges));
                break;
            default:
                var overlay = QuanshengWritePolicy.Overlay(current, source ?? throw new InvalidOperationException("No restore source."), TxRanges);
                proposed = overlay.Image;
                kept = ToProblems(overlay.Kept);
                break;
        }

        IReadOnlyList<QuanshengEepromWrite> runs = problems.Count == 0 && violations.Count == 0 ? QuanshengImageDiff.Runs(current, proposed) : [];
        return new Plan(proposed, runs, problems, violations, kept);
    }

    private (byte[] Image, string Fingerprint, bool Uncertain, DateTimeOffset ReadUtc) Current()
    {
        lock (_gate)
        {
            if (_image is null || _fingerprint is null)
            {
                throw new MemoryException(StatusCodes.Status409Conflict, "read-first", "Read the radio (back up) first.");
            }

            return ((byte[])_image.Clone(), _fingerprint, _uncertain, _readUtc);
        }
    }

    /// <summary>Resolve the restore source of a preview (no audit).</summary>
    /// <param name="changes">The changes.</param>
    /// <returns>The image to restore.</returns>
    /// <exception cref="MemoryException"><c>unknown-backup</c> or <c>invalid-image</c>.</exception>
    internal byte[] RestoreSource(MemoryChanges changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (changes.BackupId is { Length: > 0 } id)
        {
            return _store.Read(id) ?? throw new MemoryException(StatusCodes.Status404NotFound, "unknown-backup", $"The backup '{id}' does not exist or cannot be read.");
        }

        if (changes.Image is { } image)
        {
            return image.Length == QuanshengEepromMap.Size
                ? (byte[])image.Clone()
                : throw new MemoryException(StatusCodes.Status400BadRequest, "invalid-image", $"An uploaded image must be exactly {QuanshengEepromMap.Size} bytes, not {image.Length}.");
        }

        throw new MemoryException(StatusCodes.Status400BadRequest, "invalid-image", "Name a backup (backupId) or upload an image (imageBase64).");
    }

    /// <summary>Preview a restore: resolves the source, then overlays it.</summary>
    /// <param name="changes">The changes (backup id or image).</param>
    /// <returns>The preview.</returns>
    public MemoryPreviewDto PreviewRestore(MemoryChanges changes)
    {
        var (image, fingerprint, _, _) = Current();
        var source = RestoreSource(changes);
        var plan = BuildPlan(MemoryWriteKind.Restore, changes, image, source);
        return new MemoryPreviewDto(
            "restore",
            SettingChanges(image, plan.Proposed),
            ChannelChanges(image, plan.Proposed),
            [.. plan.Runs.Select(r => new MemoryRunDto(r.Offset, r.Data.Length))],
            plan.Runs.Sum(r => r.Data.Length),
            Regions(image, plan.Proposed, plan.Runs),
            plan.Problems,
            plan.Violations,
            plan.Kept,
            LatestDownloadedBackup(fingerprint)?.Id);
    }

    private async Task<SessionOutcome> WriteSessionAsync(
        QuanshengEepromSession session,
        MemoryWriteKind kind,
        Plan plan,
        byte[] current,
        string fingerprint,
        byte[]? source,
        Func<int, string, string, IReadOnlyList<MemoryProblemDto>?, MemoryException> refuse,
        CancellationToken cancellationToken)
    {
        // 1. Same radio: the calibration read inside this session must give the current image's fingerprint.
        var range = QuanshengEepromMap.FingerprintRange;
        SetPhase("checking", 0, range.Length);
        var calibration = await session.ReadAsync(range.Start, range.Length, null, cancellationToken).ConfigureAwait(false);
        if (EepromBackupStore.FingerprintOfCalibration(calibration) != fingerprint)
        {
            throw refuse(StatusCodes.Status409Conflict, "other-radio", "The connected radio is not the radio that was read (different calibration): read and back up this radio first.", null);
        }

        if (LatestDownloadedBackup(fingerprint) is null)
        {
            throw refuse(StatusCodes.Status409Conflict, "backup-required", "Back up this radio and download the backup file before writing.", null);
        }

        byte[] baseImage;
        byte[] proposed;
        IReadOnlyList<QuanshengEepromWrite> runs;
        IReadOnlyList<MemoryProblemDto> kept = plan.Kept;
        if (kind == MemoryWriteKind.Restore)
        {
            // 2a. A restore is judged against what the radio holds now in every writable range.
            baseImage = (byte[])current.Clone();
            int total = QuanshengEepromMap.WritableRanges.Sum(r => r.Length);
            int done = 0;
            SetPhase("checking", 0, total);
            foreach (var writable in QuanshengEepromMap.WritableRanges)
            {
                var bytes = await session.ReadAsync(writable.Start, writable.Length, null, cancellationToken).ConfigureAwait(false);
                bytes.CopyTo(baseImage, writable.Start);
                done += writable.Length;
                SetDone(done);
            }

            var overlay = QuanshengWritePolicy.Overlay(baseImage, source!, TxRanges);
            proposed = overlay.Image;
            kept = ToProblems(overlay.Kept);
            runs = QuanshengImageDiff.Runs(baseImage, proposed);
        }
        else
        {
            // 2b. Staleness: every target block must still hold what the current image says.
            baseImage = current;
            proposed = plan.Proposed;
            runs = plan.Runs;
            int total = runs.Sum(r => r.Data.Length);
            int done = 0;
            SetPhase("checking", 0, total);
            foreach (var run in runs)
            {
                var actual = await session.ReadAsync(run.Offset, run.Data.Length, null, cancellationToken).ConfigureAwait(false);
                if (!actual.AsSpan().SequenceEqual(current.AsSpan(run.Offset, run.Data.Length)))
                {
                    throw refuse(
                        StatusCodes.Status409Conflict,
                        "radio-changed",
                        $"The radio memory at 0x{run.Offset:X4} changed since it was read (the radio saves its own settings after menu changes): read the radio again.",
                        null);
                }

                done += run.Data.Length;
                SetDone(done);
            }
        }

        if (runs.Count == 0)
        {
            return new SessionOutcome(baseImage, proposed, runs, kept, null);
        }

        SetPhase("writing", 0, runs.Sum(r => r.Data.Length));
        var result = await session.WriteAsync(runs, new ProgressSink(SetDone), cancellationToken).ConfigureAwait(false);
        return new SessionOutcome(baseImage, proposed, runs, kept, result);
    }

    private MemoryWriteResultDto Finish(MemoryWriteKind kind, SessionOutcome outcome, string fingerprint, string user, string holder, string? backupId)
    {
        var now = _time.GetUtcNow();
        string kindName = KindName(kind);
        string regions = Regions(outcome.Base, outcome.Proposed, outcome.Runs);
        var runs = outcome.Runs.Select(r => new MemoryRunDto(r.Offset, r.Data.Length)).ToList();
        int bytes = outcome.Runs.Sum(r => r.Data.Length);
        string source = kind == MemoryWriteKind.Restore ? (backupId is { Length: > 0 } ? $" from backup {backupId}" : " from an uploaded image") : string.Empty;
        string keptText = outcome.Kept.Count > 0 ? $"; kept {outcome.Kept.Count} protected/refused change(s)" : string.Empty;

        if (outcome.Result is null || outcome.Result.Verified)
        {
            var written = new MemoryWriteResultDto(kindName, true, regions, runs, bytes, now, null, null, null, null, null, outcome.Kept);
            lock (_gate)
            {
                _image = outcome.Proposed;
                _uncertain = false;
                _channels = QuanshengChannelCodec.DecodeAll(outcome.Proposed);
                PublishChannels();
                _lastWrite = written;
                if (outcome.Runs.Count > 0)
                {
                    _powerCycle = new MemoryPowerCycleDto(now, regions, PowerCycleMessage);
                }
            }

            Record(
                kind == MemoryWriteKind.Restore ? TxAuditKind.MemoryRestored : TxAuditKind.MemoryWritten,
                holder,
                $"{kindName}{source} by {user} on radio {fingerprint[..8]}: {regions}{keptText}; verified");
            _logger.LogInformation("Radio memory {Kind}{Source} by '{User}': {Regions}; verified.", kindName, source, user, regions);
            return written;
        }

        var result = outcome.Result;
        var patched = (byte[])outcome.Base.Clone();
        foreach (var chunk in result.VerifiedChunks)
        {
            outcome.Proposed.AsSpan(chunk.Start, chunk.Length).CopyTo(patched.AsSpan(chunk.Start));
        }

        string? restoreId = LatestDownloadedBackup(fingerprint)?.Id;
        var failed = new MemoryWriteResultDto(
            kindName, false, regions, runs, bytes, now, result.FailedOffset, Hex(result.Expected), result.Actual is null ? null : Hex(result.Actual), result.Error, restoreId, outcome.Kept);
        lock (_gate)
        {
            _image = patched;
            _uncertain = true;
            _channels = QuanshengChannelCodec.DecodeAll(patched);
            PublishChannels();
            _lastWrite = failed;
            _powerCycle = new MemoryPowerCycleDto(now, $"{regions} (failed)", PowerCycleMessage);
        }

        string offset = result.FailedOffset is int o ? $"0x{o:X4}" : "unknown offset";
        Record(
            TxAuditKind.MemoryWriteFailed,
            holder,
            $"{kindName}{source} by {user} on radio {fingerprint[..8]}: {regions}; failed at {offset}: expected {Hex(result.Expected)}, actual {(result.Actual is null ? "unreadable" : Hex(result.Actual))}: {result.Error}"
            + (restoreId is null ? string.Empty : $"; restore from backup {restoreId}"));
        _logger.LogWarning("Radio memory {Kind} by '{User}' failed at {Offset}: {Error}", kindName, user, offset, result.Error);
        throw new MemoryException(
            StatusCodes.Status502BadGateway,
            "write-failed",
            $"The write failed at {offset}: {result.Error} The radio content is uncertain"
            + (restoreId is null ? "." : $"; restore from backup {restoreId}."),
            write: failed);
    }

    private EepromBackupInfo? LatestDownloadedBackup(string fingerprint) => _store.List(fingerprint).FirstOrDefault(b => b.Downloaded);

    private void Begin(string kind, string phase, int total)
    {
        lock (_gate)
        {
            if (_progress is not null)
            {
                throw new MemoryException(StatusCodes.Status409Conflict, "busy", "Another radio memory operation is running.");
            }

            _progress = new MemoryProgressDto(kind, phase, 0, total);
        }

        if (_radio.Memory?.IsBusy == true)
        {
            End();
            throw new MemoryException(StatusCodes.Status409Conflict, "busy", "Another radio memory operation is running.");
        }
    }

    private void End()
    {
        lock (_gate)
        {
            _progress = null;
        }
    }

    private void SetPhase(string phase, int done, int total)
    {
        lock (_gate)
        {
            if (_progress is not null)
            {
                _progress = _progress with { Phase = phase, Done = done, Total = total };
            }
        }
    }

    private void SetDone(int done)
    {
        lock (_gate)
        {
            if (_progress is not null)
            {
                _progress = _progress with { Done = done };
            }
        }
    }

    private void Record(TxAuditKind kind, string holder, string detail)
    {
        try
        {
            _audit.Record(new TxAuditEvent(_time.GetUtcNow(), kind, holder, AuditPathId, null, TxRefusalReason.None, null, null, detail));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The radio memory audit event could not be recorded.");
        }
    }

    private sealed record Plan(
        byte[] Proposed,
        IReadOnlyList<QuanshengEepromWrite> Runs,
        List<MemoryProblemDto> Problems,
        List<MemoryProblemDto> Violations,
        List<MemoryProblemDto> Kept);

    private sealed record SessionOutcome(
        byte[] Base,
        byte[] Proposed,
        IReadOnlyList<QuanshengEepromWrite> Runs,
        IReadOnlyList<MemoryProblemDto> Kept,
        QuanshengEepromWriteResult? Result);

    private sealed class ProgressSink(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }
}
