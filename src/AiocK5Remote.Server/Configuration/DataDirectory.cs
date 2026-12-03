// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Server.Configuration;

/// <summary>
/// The server's private data directory and its layout: <c>tls/</c> (generated certificate), <c>keys/</c>
/// (data-protection keys), <c>audit/</c> (TX audit log), <c>eeprom/</c> (radio memory backups), <c>users.json</c>
/// and <c>sessions.json</c>. On Unix every directory is mode 0700.
/// </summary>
internal sealed class DataDirectory
{
    /// <summary>The Linux default location.</summary>
    public const string LinuxDefault = "/var/lib/aioc-k5-remote";

    private const UnixFileMode DirectoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Use <paramref name="root"/> as the data directory.</summary>
    /// <param name="root">Absolute or relative directory path.</param>
    public DataDirectory(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    /// <summary>Gets the absolute data directory.</summary>
    public string Root { get; }

    /// <summary>Gets the directory of the generated TLS certificate.</summary>
    public string TlsDirectory => Path.Combine(Root, "tls");

    /// <summary>Gets the directory of the data-protection key ring.</summary>
    public string KeysDirectory => Path.Combine(Root, "keys");

    /// <summary>Gets the directory of the TX audit log.</summary>
    public string AuditDirectory => Path.Combine(Root, "audit");

    /// <summary>Gets the directory of the radio memory (EEPROM) backups.</summary>
    public string EepromDirectory => Path.Combine(Root, "eeprom");

    /// <summary>Gets the operator account file.</summary>
    public string UsersFile => Path.Combine(Root, "users.json");

    /// <summary>Gets the persisted session store.</summary>
    public string SessionsFile => Path.Combine(Root, "sessions.json");

    /// <summary>Resolve the configured directory, or the OS default.</summary>
    /// <param name="configured"><c>AiocK5Remote:DataDirectory</c>; empty for the default.</param>
    /// <param name="contentRoot">Base for a relative <paramref name="configured"/> path.</param>
    /// <returns>The data directory (not yet created).</returns>
    public static DataDirectory Resolve(string? configured, string contentRoot)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return new DataDirectory(Path.IsPathRooted(configured) ? configured : Path.Combine(contentRoot, configured));
        }

        return new DataDirectory(OperatingSystem.IsLinux()
            ? LinuxDefault
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "aioc-k5-remote"));
    }

    /// <summary>Create the directory tree (mode 0700 on Unix).</summary>
    /// <returns>This instance.</returns>
    public DataDirectory EnsureCreated()
    {
        foreach (var directory in new[] { Root, TlsDirectory, KeysDirectory, AuditDirectory, EepromDirectory })
        {
            CreatePrivateDirectory(directory);
        }

        return this;
    }

    /// <summary>Restrict a file to its owner (mode 0600) on Unix; does nothing on Windows.</summary>
    /// <param name="path">The file.</param>
    public static void RestrictFile(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    /// <summary>Write a file atomically (temporary file, then move) with mode 0600 on Unix.</summary>
    /// <param name="path">Target file.</param>
    /// <param name="contents">File contents.</param>
    public static void WriteFileAtomically(string path, ReadOnlySpan<byte> contents)
    {
        var temporary = path + ".tmp";
        using (var stream = CreatePrivateFile(temporary))
        {
            stream.Write(contents);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Create (or truncate) a file that only its owner can read (mode 0600 on Unix).</summary>
    /// <param name="path">The file.</param>
    /// <returns>A writable stream.</returns>
    public static FileStream CreatePrivateFile(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        var stream = new FileStream(path, options);
        // UnixCreateMode only applies to new files; an existing file keeps its mode otherwise.
        RestrictFile(path);
        return stream;
    }

    /// <summary>Create a directory that only its owner can enter (mode 0700 on Unix).</summary>
    /// <param name="directory">The directory.</param>
    internal static void CreatePrivateDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
            return;
        }

        Directory.CreateDirectory(directory, DirectoryMode);
        File.SetUnixFileMode(directory, DirectoryMode);
    }
}
