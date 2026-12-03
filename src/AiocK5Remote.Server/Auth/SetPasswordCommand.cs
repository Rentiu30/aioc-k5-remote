// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Text;
using AiocK5Remote.Server.Configuration;
using Microsoft.AspNetCore.Identity;

namespace AiocK5Remote.Server.Auth;

/// <summary>
/// <c>AiocK5Remote.Server set-password [--user NAME] [--password-stdin]</c>: create or replace the operator account. It
/// uses the same configuration sources and data directory as the server. Interactive mode reads the password twice
/// without echo; <c>--password-stdin</c> reads one line from standard input.
/// </summary>
internal static class SetPasswordCommand
{
    /// <summary>The command name (first command-line argument).</summary>
    public const string Name = "set-password";

    /// <summary>Run the command from <c>Program</c> with the console.</summary>
    /// <param name="args">The arguments after <c>set-password</c>.</param>
    /// <returns>The process exit code: 0 on success, 1 on a rejected password, 2 on a usage error.</returns>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var contentRoot = Directory.GetCurrentDirectory();
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
            ?? Environments.Production;
        if (!TryParse(args, out var user, out var fromStdin, out var configArgs, out var usage))
        {
            Console.Error.WriteLine(usage);
            return 2;
        }

        // Same sources and base as the web host, whose content root is the current directory.
        var builder = new ConfigurationBuilder()
            .SetBasePath(contentRoot)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile($"appsettings.{environment}.json", optional: true);
        AiocK5RemoteConfiguration.AddAiocK5RemoteSources(builder, configArgs);
        return Execute(builder.Build(), contentRoot, user, fromStdin, Console.In, Console.Out, Console.Error, ReadHidden);
    }

    /// <summary>Run the command against the given configuration and streams.</summary>
    /// <param name="configuration">The configuration (the <c>AiocK5Remote</c> section is used).</param>
    /// <param name="contentRoot">Base for a relative data directory.</param>
    /// <param name="user">User name; <see langword="null"/> for <c>AiocK5Remote:Auth:Username</c>.</param>
    /// <param name="fromStdin">Read one line from <paramref name="input"/> instead of prompting.</param>
    /// <param name="input">Standard input.</param>
    /// <param name="output">Standard output.</param>
    /// <param name="error">Standard error.</param>
    /// <param name="readHidden">Reads a line without echo after printing the prompt (interactive mode).</param>
    /// <returns>The exit code.</returns>
    internal static int Execute(
        IConfiguration configuration,
        string contentRoot,
        string? user,
        bool fromStdin,
        TextReader input,
        TextWriter output,
        TextWriter error,
        Func<string, string?> readHidden)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(readHidden);
        AiocK5RemoteOptions options;
        try
        {
            options = configuration.GetSection(AiocK5RemoteOptions.SectionName).Get<AiocK5RemoteOptions>() ?? new AiocK5RemoteOptions();
        }
        catch (InvalidOperationException ex)
        {
            error.WriteLine($"The configuration is invalid: {ex.Message}");
            return 2;
        }

        var username = string.IsNullOrWhiteSpace(user) ? options.Auth.Username : user.Trim();
        if (string.IsNullOrWhiteSpace(username))
        {
            error.WriteLine("The user name must not be empty.");
            return 2;
        }

        string? password;
        if (fromStdin)
        {
            password = input.ReadLine();
        }
        else
        {
            password = readHidden($"New password for '{username}': ");
            var repeated = readHidden("Repeat the password: ");
            if (!string.Equals(password, repeated, StringComparison.Ordinal))
            {
                error.WriteLine("The passwords do not match.");
                return 1;
            }
        }

        if (PasswordPolicy.Validate(password) is { } problem)
        {
            error.WriteLine(problem);
            return 1;
        }

        var data = DataDirectory.Resolve(options.DataDirectory, contentRoot).EnsureCreated();
        var store = new UserStore(data);
        var account = new OperatorAccount { Username = username, PasswordHash = string.Empty, SecurityStamp = OperatorAccount.NewSecurityStamp() };
        account.PasswordHash = new PasswordHasher<OperatorAccount>().HashPassword(account, password!);
        store.Save(account);
        output.WriteLine($"The password for '{username}' is stored in {store.FilePath}. Existing sessions end within a minute.");
        return 0;
    }

    /// <summary>Split the command options from the configuration switches.</summary>
    /// <param name="args">Arguments after <c>set-password</c>.</param>
    /// <param name="user">The <c>--user</c> value.</param>
    /// <param name="fromStdin">Whether <c>--password-stdin</c> was given.</param>
    /// <param name="configArgs">The remaining arguments, passed to the command-line configuration source.</param>
    /// <param name="usage">The usage text when parsing fails.</param>
    /// <returns><see langword="true"/> when the arguments are valid.</returns>
    internal static bool TryParse(string[] args, out string? user, out bool fromStdin, out string[] configArgs, out string usage)
    {
        usage = "Usage: AiocK5Remote.Server set-password [--user NAME] [--password-stdin]";
        user = null;
        fromStdin = false;
        var rest = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--user":
                    if (i + 1 >= args.Length)
                    {
                        configArgs = [];
                        return false;
                    }

                    user = args[++i];
                    break;
                case "--password-stdin":
                    fromStdin = true;
                    break;
                default:
                    rest.Add(args[i]);
                    break;
            }
        }

        configArgs = [.. rest];
        return true;
    }

    private static string? ReadHidden(string prompt)
    {
        Console.Write(prompt);
        if (Console.IsInputRedirected)
        {
            Console.WriteLine();
            Console.Error.WriteLine("Standard input is redirected; use --password-stdin.");
            return null;
        }

        var text = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return text.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (text.Length > 0)
                {
                    text.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                text.Append(key.KeyChar);
            }
        }
    }
}
