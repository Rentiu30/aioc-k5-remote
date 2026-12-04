// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AiocK5Remote.Radios.Quansheng.Eeprom;
using AiocK5Remote.Server.Configuration;

namespace AiocK5Remote.Server.Memory;

/// <summary>One stored radio memory backup.</summary>
/// <param name="Id">The backup id (<c>&lt;first 16 fingerprint hex digits&gt;-&lt;yyyyMMddTHHmmssfffZ&gt;</c>).</param>
/// <param name="Fingerprint">The radio fingerprint (<see cref="EepromBackupStore.Fingerprint"/>).</param>
/// <param name="CreatedUtc">When the backup was read.</param>
/// <param name="Firmware">The firmware version the radio reported.</param>
/// <param name="Sha256">Lowercase hex SHA-256 of the whole 8 KiB image.</param>
/// <param name="Size">The image size in bytes (8192).</param>
/// <param name="Downloaded">Whether an operator downloaded the backup file (a write needs a downloaded backup).</param>
internal sealed record EepromBackupInfo(string Id, string Fingerprint, DateTimeOffset CreatedUtc, string? Firmware, string Sha256, int Size, bool Downloaded);

/// <summary>
/// The persisted radio memory backups: <c>eeprom/&lt;fingerprint&gt;/&lt;yyyyMMddTHHmmssfffZ&gt;.bin</c> (mode 0600) plus
/// <c>eeprom/index.json</c>. The newest <see cref="KeepPerRadio"/> backups of each radio are kept; the store survives
/// server restarts.
/// </summary>
/// <remarks>
/// "Same radio" means an identical fingerprint: the lowercase hex SHA-256 of the calibration region 0x1E00-0x1FFF
/// (<see cref="QuanshengEepromMap.FingerprintRange"/>). That region is factory-unique per radio and aioc-k5-remote never writes
/// it. A blank calibration (all 0xFF or all 0x00) does not identify a radio (<see cref="IsBlankCalibration"/>), so writes
/// are refused for it.
/// </remarks>
internal sealed class EepromBackupStore
{
    /// <summary>The number of backups kept per radio.</summary>
    public const int KeepPerRadio = 10;

    /// <summary>The index file name inside <see cref="DataDirectory.EepromDirectory"/>.</summary>
    public const string IndexFileName = "index.json";

    /// <summary>The text that explains "same radio" to the operator.</summary>
    public const string SameRadioDefinition =
        "Same radio = identical fingerprint: the SHA-256 of the radio's factory calibration (EEPROM 0x1E00-0x1FFF), which is "
        + "unique per radio and never written by aioc-k5-remote. A blank calibration (all 0xFF or all 0x00) does not identify a radio, so writes are refused.";

    private const string StampFormat = "yyyyMMdd'T'HHmmssfff'Z'";

    private readonly string _directory;
    private readonly ILogger<EepromBackupStore> _logger;
    private readonly Lock _gate = new();
    private readonly List<EepromBackupInfo> _index;

    /// <summary>Open the store and load its index.</summary>
    /// <param name="data">The data directory (created).</param>
    /// <param name="logger">Logger.</param>
    public EepromBackupStore(DataDirectory data, ILogger<EepromBackupStore> logger)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(logger);
        _directory = data.EepromDirectory;
        _logger = logger;
        DataDirectory.CreatePrivateDirectory(_directory);
        _index = Load();
    }

    private string IndexPath => Path.Combine(_directory, IndexFileName);

    /// <summary>Compute the radio fingerprint of an 8 KiB image.</summary>
    /// <param name="image">The image.</param>
    /// <returns>Lowercase hex SHA-256 of the calibration region.</returns>
    /// <exception cref="ArgumentException">The image is not 8 KiB.</exception>
    public static string Fingerprint(ReadOnlySpan<byte> image)
    {
        if (image.Length != QuanshengEepromMap.Size)
        {
            throw new ArgumentException($"The image must be {QuanshengEepromMap.Size} bytes.", nameof(image));
        }

        var range = QuanshengEepromMap.FingerprintRange;
        return FingerprintOfCalibration(image.Slice(range.Start, range.Length));
    }

    /// <summary>Compute the radio fingerprint of the calibration region alone.</summary>
    /// <param name="calibration">The 512 bytes at 0x1E00.</param>
    /// <returns>Lowercase hex SHA-256.</returns>
    public static string FingerprintOfCalibration(ReadOnlySpan<byte> calibration) =>
        Convert.ToHexString(SHA256.HashData(calibration)).ToLowerInvariant();

    /// <summary>Tell whether the calibration region of an image is blank (all 0xFF or all 0x00).</summary>
    /// <param name="image">The 8 KiB image.</param>
    /// <returns><see langword="true"/> when the radio cannot be identified.</returns>
    public static bool IsBlankCalibration(ReadOnlySpan<byte> image)
    {
        var range = QuanshengEepromMap.FingerprintRange;
        var calibration = image.Slice(range.Start, range.Length);
        return !calibration.ContainsAnyExcept((byte)0xFF) || !calibration.ContainsAnyExcept((byte)0x00);
    }

    /// <summary>Store a backup.</summary>
    /// <param name="image">The 8 KiB image.</param>
    /// <param name="firmware">The firmware version.</param>
    /// <param name="createdUtc">When it was read.</param>
    /// <returns>The stored backup.</returns>
    /// <exception cref="ArgumentException">The image is not 8 KiB.</exception>
    public EepromBackupInfo Save(byte[] image, string? firmware, DateTimeOffset createdUtc)
    {
        ArgumentNullException.ThrowIfNull(image);
        string fingerprint = Fingerprint(image);
        string sha = Convert.ToHexString(SHA256.HashData(image)).ToLowerInvariant();
        lock (_gate)
        {
            var created = createdUtc.ToUniversalTime();
            string stamp;
            string id;
            while (true)
            {
                stamp = created.ToString(StampFormat, CultureInfo.InvariantCulture);
                id = $"{fingerprint[..16]}-{stamp}";
                string candidate = id;
                if (!_index.Any(b => b.Id == candidate))
                {
                    break;
                }

                created = created.AddMilliseconds(1);
            }

            var directory = Path.Combine(_directory, fingerprint);
            DataDirectory.CreatePrivateDirectory(directory);
            DataDirectory.WriteFileAtomically(Path.Combine(directory, stamp + ".bin"), image);
            var info = new EepromBackupInfo(id, fingerprint, created, firmware, sha, image.Length, false);
            _index.Add(info);
            Prune(fingerprint);
            SaveIndex();
            return info;
        }
    }

    /// <summary>The file of the current image (the last read or write), kept so a restart does not need a new read.</summary>
    private string CurrentImagePath => Path.Combine(_directory, "current.bin");

    /// <summary>The metadata of <see cref="CurrentImagePath"/>.</summary>
    private string CurrentMetaPath => Path.Combine(_directory, "current.json");

    /// <summary>Keep the current image (mode 0600, written atomically): the last read or the result of a write.</summary>
    /// <param name="current">The image and its metadata.</param>
    public void SaveCurrent(StoredCurrentImage current)
    {
        ArgumentNullException.ThrowIfNull(current);
        lock (_gate)
        {
            try
            {
                DataDirectory.WriteFileAtomically(CurrentImagePath, current.Image);
                var meta = new StoredCurrentMeta(current.Fingerprint, current.ReadUtc, current.Firmware, current.Uncertain,
                    Convert.ToHexString(SHA256.HashData(current.Image)).ToLowerInvariant());
                DataDirectory.WriteFileAtomically(CurrentMetaPath, JsonSerializer.SerializeToUtf8Bytes(meta, EepromBackupJsonContext.Default.StoredCurrentMeta));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Only a convenience for the next start: the memory operations go on without it.
                _logger.LogWarning(ex, "The current radio memory image could not be kept on disk.");
            }
        }
    }

    /// <summary>Load the image kept by <see cref="SaveCurrent"/>.</summary>
    /// <returns>The image, or <see langword="null"/> when none is kept, or it is incomplete or corrupt.</returns>
    public StoredCurrentImage? LoadCurrent()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(CurrentImagePath) || !File.Exists(CurrentMetaPath))
                {
                    return null;
                }

                var meta = JsonSerializer.Deserialize(File.ReadAllBytes(CurrentMetaPath), EepromBackupJsonContext.Default.StoredCurrentMeta);
                var image = File.ReadAllBytes(CurrentImagePath);
                if (meta is null || image.Length != QuanshengEepromMap.Size
                    || !string.Equals(Convert.ToHexString(SHA256.HashData(image)), meta.Sha256, StringComparison.OrdinalIgnoreCase)
                    || Fingerprint(image) != meta.Fingerprint)
                {
                    _logger.LogWarning("The kept radio memory image is incomplete or corrupt; read the radio again.");
                    return null;
                }

                return new StoredCurrentImage(image, meta.Fingerprint, meta.ReadUtc, meta.Firmware, meta.Uncertain);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                _logger.LogWarning(ex, "The kept radio memory image could not be read; read the radio again.");
                return null;
            }
        }
    }

    /// <summary>The newest backup of any radio as a current image, or <see langword="null"/> when there is none readable.</summary>
    /// <returns>The image.</returns>
    public StoredCurrentImage? LatestBackupImage()
    {
        EepromBackupInfo? newest;
        lock (_gate)
        {
            newest = _index.OrderByDescending(b => b.CreatedUtc).FirstOrDefault();
        }

        return newest is not null && Read(newest.Id) is { } image
            ? new StoredCurrentImage(image, newest.Fingerprint, newest.CreatedUtc, newest.Firmware, false)
            : null;
    }

    /// <summary>List the backups of a radio, newest first.</summary>
    /// <param name="fingerprint">The radio fingerprint.</param>
    /// <returns>The backups.</returns>
    public IReadOnlyList<EepromBackupInfo> List(string fingerprint)
    {
        lock (_gate)
        {
            return [.. _index.Where(b => b.Fingerprint == fingerprint).OrderByDescending(b => b.CreatedUtc)];
        }
    }

    /// <summary>Find a backup by id.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The backup, or <see langword="null"/>.</returns>
    public EepromBackupInfo? Find(string id)
    {
        lock (_gate)
        {
            return _index.FirstOrDefault(b => b.Id == id);
        }
    }

    /// <summary>Read a backup image and verify its hash.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The image, or <see langword="null"/> when unknown, missing or corrupt.</returns>
    public byte[]? Read(string id)
    {
        var info = Find(id);
        if (info is null)
        {
            return null;
        }

        try
        {
            var bytes = File.ReadAllBytes(FileOf(info));
            if (bytes.Length != QuanshengEepromMap.Size || Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() != info.Sha256)
            {
                _logger.LogWarning("The radio memory backup {Id} is corrupt.", id);
                return null;
            }

            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Reading the radio memory backup {Id} failed.", id);
            return null;
        }
    }

    /// <summary>Mark a backup as downloaded.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The updated backup, or <see langword="null"/> when unknown.</returns>
    public EepromBackupInfo? MarkDownloaded(string id)
    {
        lock (_gate)
        {
            int i = _index.FindIndex(b => b.Id == id);
            if (i < 0)
            {
                return null;
            }

            if (!_index[i].Downloaded)
            {
                _index[i] = _index[i] with { Downloaded = true };
                SaveIndex();
            }

            return _index[i];
        }
    }

    /// <summary>Format the download file name of a backup: <c>uvk5-&lt;fp8&gt;-&lt;timestamp&gt;.bin</c>.</summary>
    /// <param name="info">The backup.</param>
    /// <returns>The file name.</returns>
    public static string DownloadName(EepromBackupInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return $"uvk5-{info.Fingerprint[..8]}-{info.CreatedUtc.ToUniversalTime().ToString(StampFormat, CultureInfo.InvariantCulture)}.bin";
    }

    private string FileOf(EepromBackupInfo info) =>
        Path.Combine(_directory, info.Fingerprint, info.CreatedUtc.ToUniversalTime().ToString(StampFormat, CultureInfo.InvariantCulture) + ".bin");

    private EepromBackupInfo? NewestDownloaded(string fingerprint) =>
        _index.Where(b => b.Fingerprint == fingerprint && b.Downloaded).OrderByDescending(b => b.CreatedUtc).FirstOrDefault();

    /// <summary>Whether a backup is the newest downloaded one of its radio (kept: a write needs it).</summary>
    /// <param name="info">The backup.</param>
    /// <returns>Whether it is protected.</returns>
    public bool IsProtected(EepromBackupInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        lock (_gate)
        {
            return NewestDownloaded(info.Fingerprint)?.Id == info.Id;
        }
    }

    /// <summary>Delete a backup: its file and its index entry.</summary>
    /// <param name="id">The backup id.</param>
    /// <returns>The deleted backup, or <see langword="null"/> when unknown.</returns>
    public EepromBackupInfo? Delete(string id)
    {
        lock (_gate)
        {
            var info = _index.FirstOrDefault(b => b.Id == id);
            if (info is null)
            {
                return null;
            }

            _index.Remove(info);
            SaveIndex();
            try
            {
                File.Delete(FileOf(info));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Deleting the radio memory backup file {Id} failed.", info.Id);
            }

            return info;
        }
    }

    private void Prune(string fingerprint)
    {
        // The newest downloaded backup is never pruned: a write needs one (RadioMemoryService.LatestDownloadedBackup).
        var keep = NewestDownloaded(fingerprint);
        var old = _index.Where(b => b.Fingerprint == fingerprint).OrderByDescending(b => b.CreatedUtc).Skip(KeepPerRadio)
            .Where(b => b.Id != keep?.Id).ToList();
        foreach (var info in old)
        {
            _index.Remove(info);
            try
            {
                File.Delete(FileOf(info));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Deleting the old radio memory backup {Id} failed.", info.Id);
            }
        }
    }

    private List<EepromBackupInfo> Load()
    {
        try
        {
            if (!File.Exists(IndexPath))
            {
                return [];
            }

            var loaded = JsonSerializer.Deserialize(File.ReadAllBytes(IndexPath), EepromBackupJsonContext.Default.ListEepromBackupInfo) ?? [];

            // A backup whose file is gone cannot protect a write.
            return [.. loaded.Where(b => b is not null && File.Exists(FileOf(b)))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(ex, "The radio memory backup index {Path} could not be read; starting empty.", IndexPath);
            return [];
        }
    }

    private void SaveIndex() =>
        DataDirectory.WriteFileAtomically(IndexPath, JsonSerializer.SerializeToUtf8Bytes(_index, EepromBackupJsonContext.Default.ListEepromBackupInfo));
}

/// <summary>Source-generated JSON metadata of the backup index (camelCase).</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true)]
[JsonSerializable(typeof(List<EepromBackupInfo>))]
[JsonSerializable(typeof(StoredCurrentMeta))]
internal sealed partial class EepromBackupJsonContext : JsonSerializerContext;

/// <summary>The current image kept on disk (<see cref="EepromBackupStore.SaveCurrent"/>).</summary>
/// <param name="Image">The 8 KiB image.</param>
/// <param name="Fingerprint">The radio fingerprint.</param>
/// <param name="ReadUtc">When it was read from the radio (or last written).</param>
/// <param name="Firmware">The firmware version.</param>
/// <param name="Uncertain">Whether a failed write left the radio content uncertain.</param>
internal sealed record StoredCurrentImage(byte[] Image, string Fingerprint, DateTimeOffset ReadUtc, string? Firmware, bool Uncertain);

/// <summary>The metadata file of the kept current image.</summary>
/// <param name="Fingerprint">The radio fingerprint.</param>
/// <param name="ReadUtc">When it was read.</param>
/// <param name="Firmware">The firmware version.</param>
/// <param name="Uncertain">Whether the content is uncertain.</param>
/// <param name="Sha256">Hex SHA-256 of the image file.</param>
internal sealed record StoredCurrentMeta(string Fingerprint, DateTimeOffset ReadUtc, string? Firmware, bool Uncertain, string Sha256);
