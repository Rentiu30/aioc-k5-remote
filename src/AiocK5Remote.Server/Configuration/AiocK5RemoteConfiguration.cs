// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Collections;

namespace AiocK5Remote.Server.Configuration;

/// <summary>Adds the aioc-k5-remote configuration sources shared by the web host and the <c>set-password</c> command.</summary>
internal static class AiocK5RemoteConfiguration
{
    /// <summary>The environment variable that names the system configuration file.</summary>
    public const string ConfigFileVariable = "AIOCK5REMOTE_CONFIG";

    /// <summary>The prefix of environment variables mapped onto the <c>AiocK5Remote</c> section.</summary>
    public const string EnvironmentPrefix = "AIOCK5REMOTE_";

    /// <summary>The system configuration file used on Linux when <c>AIOCK5REMOTE_CONFIG</c> is not set.</summary>
    public const string DefaultLinuxConfigFile = "/etc/aioc-k5-remote/aioc-k5-remote.json";

    /// <summary>
    /// Append, in this order: the optional JSON file at <c>$AIOCK5REMOTE_CONFIG</c> (default
    /// <c>/etc/aioc-k5-remote/aioc-k5-remote.json</c> on Linux only), environment variables <c>AIOCK5REMOTE_&lt;Key&gt;</c> mapped to
    /// <c>AiocK5Remote:&lt;Key&gt;</c> (<c>__</c> separates levels), then the command line. Later sources win.
    /// </summary>
    /// <param name="builder">The configuration to extend; it already holds the defaults and appsettings files.</param>
    /// <param name="args">Command-line arguments (configuration switches only).</param>
    public static void AddAiocK5RemoteSources(IConfigurationBuilder builder, string[] args)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(args);
        var configFile = ResolveConfigFile(Environment.GetEnvironmentVariable(ConfigFileVariable));
        if (configFile is not null)
        {
            builder.AddJsonFile(configFile, optional: true, reloadOnChange: false);
        }

        builder.AddInMemoryCollection(ReadPrefixedEnvironment(Environment.GetEnvironmentVariables()));
        builder.AddCommandLine(args);
    }

    /// <summary>Resolve the system configuration file path.</summary>
    /// <param name="configured">The value of <c>AIOCK5REMOTE_CONFIG</c>, or <see langword="null"/>.</param>
    /// <returns>The file path, or <see langword="null"/> when none applies on this OS.</returns>
    internal static string? ResolveConfigFile(string? configured) =>
        !string.IsNullOrWhiteSpace(configured) ? Path.GetFullPath(configured)
        : OperatingSystem.IsLinux() ? DefaultLinuxConfigFile
        : null;

    /// <summary>Map <c>AIOCK5REMOTE_Radio__Transport=x</c> to <c>AiocK5Remote:Radio:Transport=x</c>; <c>AIOCK5REMOTE_CONFIG</c> is skipped.</summary>
    /// <param name="variables">The process environment.</param>
    /// <returns>The mapped configuration keys.</returns>
    internal static Dictionary<string, string?> ReadPrefixedEnvironment(IDictionary variables)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in variables)
        {
            if (entry.Key is not string key
                || !key.StartsWith(EnvironmentPrefix, StringComparison.OrdinalIgnoreCase)
                || key.Equals(ConfigFileVariable, StringComparison.OrdinalIgnoreCase)
                || key.Length == EnvironmentPrefix.Length)
            {
                continue;
            }

            var path = key[EnvironmentPrefix.Length..].Replace("__", ConfigurationPath.KeyDelimiter, StringComparison.Ordinal);
            result[ConfigurationPath.Combine(AiocK5RemoteOptions.SectionName, path)] = entry.Value as string;
        }

        return result;
    }
}
