// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// aioc-k5-remote server: HTTPS on AiocK5Remote:Http:Port, single-operator login with persistent sessions, the radio display
// mirror, keypad, function buttons and PTT over /ws/control, receive and TX audio over /ws/audio, the AIOC settings API.
// TX needs AiocK5Remote:Tx:Enabled=true (default false) and Arm TX on the page.
using AiocK5Remote.Server;
using AiocK5Remote.Server.Auth;

if (args.Length > 0 && args[0] == SetPasswordCommand.Name)
{
    return SetPasswordCommand.Run(args[1..]);
}

var builder = WebApplication.CreateBuilder(args);
AiocK5RemoteHost.Configure(builder, args);
var app = builder.Build();
AiocK5RemoteHost.ConfigurePipeline(app);
await app.RunAsync().ConfigureAwait(false);
return 0;

/// <summary>
/// Entry point of the aioc-k5-remote server. Declared partial and public so integration
/// tests can host the application with <c>WebApplicationFactory&lt;Program&gt;</c>.
/// </summary>
public partial class Program;
