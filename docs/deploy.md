# Deploying aioc-k5-remote

This guide installs aioc-k5-remote in a **Debian 13 (trixie) LXC container on Proxmox VE** with the AIOC passed through from the host. The same steps work on a bare Debian 13 machine or a Raspberry Pi (arm64): skip the LXC section.

**Transmitting is off by default**: it needs `Tx.Enabled = true` in the configuration *and* "Arm TX" on the page. Leave `Tx.Enabled` at `false` until you run the supervised dummy-load test in section 7. Writing the radio's memory has its own first-use procedure in section 8.

Contents:

1. Build the publish output
2. Pass the AIOC through to the container
3. Install in the container
4. Set the operator password
5. Start the service
6. Receive and console checklist
7. Enabling TX: the supervised dummy-load test
8. First use of Radio settings and Memory
9. Updating
10. Troubleshooting
11. Residual risk: radio-side VOX

## 1. Build the publish output

On the build machine (Windows, Linux or macOS with the .NET 10 SDK):

```sh
pwsh deploy/publish.ps1        # or: sh deploy/publish.sh
```

Both scripts run `dotnet publish src/AiocK5Remote.Server/AiocK5Remote.Server.csproj -c Release -r <rid> --self-contained true -o artifacts/publish/<rid>` for `linux-x64` and `linux-arm64`. Pass a single RID to publish only one (`-Rids linux-x64` or `sh deploy/publish.sh linux-x64`). They fail if the output lacks `AiocK5Remote.Server`, `wwwroot/js/app.js`, `wwwroot/js/rx-worklet.js`, `wwwroot/js/tx-worklet.js` or `libSystem.IO.Ports.Native.so`.

The build compiles the TypeScript UI. **The first build on a machine needs internet access to registry.npmjs.org** to download the pinned TypeScript 7.0.2 compiler; offline builds pass `-p:TscPath=<path to tsc>`. The output is self-contained: the target needs no .NET runtime.

Use `linux-x64` for an x64 Proxmox host and `linux-arm64` for a Raspberry Pi.

## 2. Pass the AIOC through to the container (Proxmox host)

The AIOC (USB `1209:7388`) shows up on the host as:

- a serial port, `/dev/ttyACM0` (stable name: `/dev/serial/by-id/usb-…AIOC…-if00`), major 166;
- an ALSA sound card named `AllInOneCable`, with nodes `/dev/snd/controlC<n>`, `/dev/snd/pcmC<n>D0c` (capture), `/dev/snd/pcmC<n>D0p` (playback) and `/dev/snd/timer`, major 116;
- a HID device, `/dev/hidraw<m>` (the CM108-compatible interface that carries the AIOC settings registers).

Find them on the host:

```sh
ls -l /dev/serial/by-id/
cat /proc/asound/cards                                  # note the card number <n> of AllInOneCable
ls -l /dev/snd/
ls -l /dev/hidraw*
grep -l 1209 /sys/class/hidraw/hidraw*/device/uevent    # the hidraw<m> whose HID_ID contains 00001209:00007388
```

Prefer the `/dev/serial/by-id/…` path: `ttyACM<n>` numbers change when USB devices are re-plugged or the host reboots. The `hidraw<m>` number can change too; check it after re-plugging.

### Option A: `devN` entries (Proxmox VE 8.1 and later, recommended)

Add to `/etc/pve/lxc/<vmid>.conf` (or use *Resources → Add → Device Passthrough* in the web UI). The `gid` values are the container's `dialout` (20) and `audio` (29) groups on Debian; check them with `getent group dialout audio` inside the container.

```text
dev0: /dev/serial/by-id/usb-<your AIOC id>-if00,gid=20,mode=0660
dev1: /dev/snd/controlC<n>,gid=29,mode=0660
dev2: /dev/snd/pcmC<n>D0c,gid=29,mode=0660
dev3: /dev/snd/timer,gid=29,mode=0660
dev4: /dev/snd/pcmC<n>D0p,gid=29,mode=0660
dev5: /dev/hidraw<m>,gid=20,mode=0660
```

Proxmox maps the gid into an unprivileged container.

- **`pcmC<n>D0p` (playback)** is needed for TX audio. aioc-k5-remote opens it only while a transmission is keyed.
- **`/dev/hidraw<m>`** is needed for the AIOC settings page only. Without it the page says that no AIOC settings interface is available, and everything else keeps working. The `dialout` group gives the service user access.

### Option B: bind mount plus cgroup allow (older Proxmox or privileged containers)

```text
lxc.cgroup2.devices.allow: c 166:* rwm
lxc.cgroup2.devices.allow: c 116:* rwm
lxc.cgroup2.devices.allow: c <hidraw major>:* rwm
lxc.mount.entry: /dev/ttyACM0 dev/ttyACM0 none bind,optional,create=file
lxc.mount.entry: /dev/snd dev/snd none bind,optional,create=dir
lxc.mount.entry: /dev/hidraw<m> dev/hidraw<m> none bind,optional,create=file
```

The hidraw major is dynamic; read it from `ls -l /dev/hidraw<m>` on the host. In an **unprivileged** container the bind-mounted nodes keep the host's owner and group, which appear as `nobody:nogroup` inside. Either map the host `dialout`/`audio` gids into the container (`lxc.idmap` plus `/etc/subgid`), or give the nodes a group the container can use with a host udev rule. Option A avoids this.

Restart the container after changing its config. Inside the container, check:

```sh
ls -ln /dev/serial/by-id/ /dev/ttyACM0 /dev/snd/ /dev/hidraw*   # group 20 (dialout) or 29 (audio), mode crw-rw----
```

Only one process can open the AIOC capture device at a time. If something else on the host or in another container (for example an OpenWebRX audio source) uses the AIOC sound card, stop it first.

## 3. Install in the container

Copy two folders from the build machine into the container, for example with `scp -r` into `/root/`: the publish output `artifacts/publish/linux-x64` (or `linux-arm64`) and the repository's `deploy/` folder (configuration template and systemd unit). The commands below run as root from the directory that holds both, so `linux-x64/` and `deploy/` are relative to it.

```sh
apt update
# libicu76: .NET globalization (ICU), needed at start-up; libasound2t64: ALSA capture and playback
apt install --no-install-recommends libicu76 libasound2t64 ca-certificates
# optional, for troubleshooting: apt install alsa-utils

# service user, no login shell, member of dialout and audio
adduser --system --group --no-create-home --home /var/lib/aioc-k5-remote aioc-k5-remote
usermod -aG dialout,audio aioc-k5-remote

# program files
install -d -m 0755 /opt/aioc-k5-remote
cp -r linux-x64/. /opt/aioc-k5-remote/
chmod 0755 /opt/aioc-k5-remote/AiocK5Remote.Server

# configuration and data directories
install -d -m 0750 -o root -g aioc-k5-remote /etc/aioc-k5-remote
install -m 0640 -o root -g aioc-k5-remote deploy/config/aioc-k5-remote.json /etc/aioc-k5-remote/aioc-k5-remote.json
install -d -m 0700 -o aioc-k5-remote -g aioc-k5-remote /var/lib/aioc-k5-remote

# systemd unit
install -m 0644 deploy/systemd/aioc-k5-remote.service /etc/systemd/system/aioc-k5-remote.service
systemctl daemon-reload
```

Edit `/etc/aioc-k5-remote/aioc-k5-remote.json`:

- `Radio.SerialDevice`: the path you passed through, preferably `/dev/serial/by-id/usb-…-if00`.
- `Radio.Profile`: `quansheng.uvk5-dock` (the only profile; the AIOC cannot detect which radio is attached).
- `Audio.CaptureDevice` and `Audio.PlaybackDevice`: keep `plughw:CARD=AllInOneCable,DEV=0`. It selects the card by name, so the card number does not matter.
- `Aioc.Hid`: `auto` (scan `/dev/hidraw*` for the AIOC), a path such as `/dev/hidraw0`, or `none` to switch the settings page off. If you change the AIOC's USB ids on the settings page, `auto` no longer finds it: set the path.
- `Aioc.AlertCheckInterval`: how often the AIOC is read back for the alert below, default `00:00:05`; `00:00:00` checks only when the settings page reads or writes.
- **Refused AIOC PTT sources.** aioc-k5-remote holds the AIOC serial line RTS asserted and DTR off for the radio's UART, so the AIOC PTT sources `SERIALRTS` and `SERIALNDTRRTS` would key the UV-K5 at once and keep it keyed outside the TX guard, and `SERIALDTR` would key it briefly at every service start or reconnect (Linux raises DTR when the port opens, before aioc-k5-remote can clear it). The Quansheng profile refuses all three on the settings page and in the API, even with TX enabled and armed. If one is already set (for example with aioc-util, or stored in flash), the console and the AIOC page show a red **AIOC alert** and the audit log gets a `SettingAlert` entry: clear the source on the settings page and store to flash. Clearing always works; "Load defaults" is refused while TX is disabled or not armed, because the AIOC defaults contain transmit-capable sources. The same alert appears when the AIOC reports PTT1 or PTT2 active, which never happens for the Quansheng profile.
- `Auth.SessionLifetime`: the idle limit of a login, default `30.00:00:00` (30 days). Sessions survive restarts and end only on logout, a password change or this much time without use.
- `Http.Port`: default 8443. `Http.AllowedOrigins`: add `https://<name>:<port>` if the browser reaches the server under a name or port that differs from the request's own (for example through a reverse proxy).
- `Tx.Enabled`: leave `false` until the supervised dummy-load test (section 7).
- There is no default password. Do not put a password in this file; use `set-password` below.

The file layout: configuration in `/etc/aioc-k5-remote/aioc-k5-remote.json` (named by `AIOCK5REMOTE_CONFIG` in the unit), data in `/var/lib/aioc-k5-remote` (`tls/server.pfx`, `keys/`, `users.json`, `sessions.json`, `audit/tx-audit.jsonl`, and `eeprom/` with the radio backups). Every setting can also be overridden with an environment variable `AIOCK5REMOTE_<Section>__<Key>`, for example `AIOCK5REMOTE_Http__Port=9443`.

## 4. Set the operator password

Run as root (Debian LXC templates ship without `sudo`; `runuser` is part of util-linux):

```sh
cd /opt/aioc-k5-remote
runuser -u aioc-k5-remote -- env AIOCK5REMOTE_CONFIG=/etc/aioc-k5-remote/aioc-k5-remote.json /opt/aioc-k5-remote/AiocK5Remote.Server set-password
```

It prompts twice without echo and writes `/var/lib/aioc-k5-remote/users.json` (mode 0600). Options: `--user NAME` (default `operator`, from `Auth.Username`), `--password-stdin` (reads one line). Exit code 0 means success, 1 a rejected or mismatched password, 2 a usage or configuration error. Run it as `aioc-k5-remote` so the file belongs to the service user. Run it again at any time to change the password; the running server ends every existing session within a minute (no restart needed).

## 5. Start the service

```sh
systemctl enable --now aioc-k5-remote
systemctl status aioc-k5-remote
journalctl -u aioc-k5-remote -f
```

Open `https://<host>:8443/` in the browser and log in. A restart of the service does not log you out: the open page reconnects by itself.

### Certificate trust

Without `Tls.CertificatePath`, the first start generates a self-signed ECDSA certificate in `/var/lib/aioc-k5-remote/tls/server.pfx` (no password). Its subject names are the host name, its FQDN, `localhost` and the container's IP addresses at the time of generation; it is valid for 397 days. The expiry is checked only at start-up: the first start within 7 days of the expiry generates a new certificate. A service that runs without a restart keeps serving the old certificate until it expires, so restart it (`systemctl restart aioc-k5-remote`) once a year, or when the browser reports the certificate as expired.

The browser warns about it until you trust it. Either accept the warning once per browser, or export the certificate and import it into the client's trust store:

```sh
openssl pkcs12 -in /var/lib/aioc-k5-remote/tls/server.pfx -nokeys -passin pass: -out aioc-k5-remote.crt
```

(You can also export it from the browser's certificate viewer.) Re-import after a regeneration. The microphone needs a secure context, which HTTPS provides.

**After an IP address or host name change** the certificate does not match any more and is not regenerated automatically. Delete the directory and restart:

```sh
systemctl stop aioc-k5-remote
rm -r /var/lib/aioc-k5-remote/tls
systemctl start aioc-k5-remote
```

To use your own certificate instead, set `Tls.CertificatePath` (PFX/P12 or PEM) and, for PEM, `Tls.KeyPath`. If the file has a password, put it in an environment variable (for example with a systemd drop-in `Environment=` line or an `EnvironmentFile=` readable only by root) and name that variable in `Tls.CertificatePasswordEnvironmentVariable`.

## 6. Receive and console checklist (TX still disabled)

Keep the radio on a dummy load or a receive-only antenna setup while you go through this, and keep VOX off on the radio.

1. `systemctl status aioc-k5-remote` is `active (running)`; the journal shows no start-up errors.
2. `curl -k https://localhost:8443/healthz` returns `Healthy`.
3. `https://<host>:8443/` redirects to the login page; the password from step 4 logs in; a wrong password is refused, and more than 5 attempts per minute are rate-limited.
4. The connection badge in the top bar turns *connected*, the *Radio* menu shows the radio profile and the firmware, and no firmware warning is shown (supported firmware: QuanshengDock 0.32.21q).
5. The radio's TX indicator stays off while the service starts, connects and stops.
6. The two slot cards on the *Operate* tab show what the radio displays for slots A and B (frequency or channel, band, power, the S-meter of the receiving slot), the transmit slot has the *TX* tag, and the *TX frequency* in the transmit panel shows its TX frequency (for example 145.50000 MHz). *Radio menu* opens the radio screen view: the LCD copy follows the radio display, *Done* closes it. Until the radio has drawn its screen the LCD says "Waiting for the radio display…" (or why there is no link) instead of staying blank. About 5 s after every connect the journal has one line `Radio link N: first 5.0 s after Hello: … display content yes/no, frequency …`; when the radio sent no display content the service makes up to two EXIT clicks to force a redraw (`… sent EXIT click 1/2 …`, never while transmitting or while a key is held) and, if that does not help, logs `… still no display content … Press a key on the radio`.
7. The slot controls and the action row do what the radio's keys do, and each result is confirmed from the radio's display (watch the radio while you try them; a control shows *Pending…* until the display confirms it, and gives up with a message saying what the radio shows if it does not). There is no VOX button. Check one at a time, with the radio on its main screen:
   - clicking the other card (*Use for TX*) moves the *TX* tag and the radio's main slot (F+2);
   - *VFO / MR* switches the slot (F+3); MR needs a stored channel;
   - in MR, after a memory read (*Memory* tab), the channel picker selects the channel by name, and ▲/▼ step to the next stored channel;
   - in VFO, typing `145.5` + Enter tunes the slot and the radio shows 145.500 (rounded to its step like keypad entry); the arrow keys and the mouse wheel change the digit under the caret or pointer; Esc reverts an unsent value; ▲/▼ step by the VFO step;
   - *2 m*, *70 cm* and *Other ▾* change the band (F+1, repeated until the band is reached; *F5 350-400 MHz* gives up with a message when menu `350 EN` is off);
   - *H / M / L* sets the power (F+6 until the display shows it) and *REV* toggles reverse (F+8);
   - *Scan channels* (in MR; *Scan frequencies* in VFO) starts the radio's scan with a long press of `*`; while a channel scan runs, *Next list* changes the scan list and *Stop scan* stops it (EXIT);
   - *Code scan* opens the CTCSS/DCS code scanner (F+`*`) and the radio screen view; *FC* the frequency counter (F+4); *FM radio* toggles the FM broadcast radio (F+0); *Call channel* selects the call channel (F+9); *Lock* locks and unlocks the keypad (long press of F);
   - *Radio menu* opens the radio menu (MENU) with the LCD and keypad; the view also opens by itself when the radio leaves its main screen (for example a menu opened on the radio) and closes when it returns.
   Keypad buttons in the radio screen view change the radio as expected.
8. With a signal on the frequency, the receiving slot's S-meter and the RX mini meter move and, after *Start audio* in the *RX audio* menu, the RX audio plays; volume and mute work, and the audio keeps playing when you switch tabs.
9. The transmit panel says "TX is disabled in the server configuration", the TX indicator shows *TX OFF* and the arm switch in the *TX* menu is disabled. Pressing PTT (button or Space) shows "TX is disabled in the server configuration." in a notice under the top bar (on every tab) and adds a `KeyRefused` (`TxDisabled`, "PTT pressed on the page while not allowed") entry to the *Log* tab; `/var/lib/aioc-k5-remote/audit/tx-audit.jsonl` has no `Keyed` entry.
10. `systemctl restart aioc-k5-remote`: the page reconnects without the login page. The journal of the stop has no "TX audit event dropped", and the audit log has exactly one `ForcedUnkey` `ServerStopping` entry per TX path (`quansheng.mirror-ptt`, `quansheng.xvfo-ptt`) for that stop.
11. The *AIOC* tab shows the AIOC registers (or the reason why none is available) and no red AIOC alert; PTT1 is `CM108GPIO3|SERIALDTRNRTS` and PTT2 `CM108GPIO4` (the defaults). Enabling VPTT as a PTT source is refused with "can transmit on its own"; the `SERIALRTS` and `SERIALNDTRRTS` checkboxes are disabled ("refused for this radio profile").
12. Unplugging the AIOC turns the badge to *disconnected* or *faulted*; plugging it back reconnects without a service restart.
13. The *Log* tab lists the TX audit entries newest first (with TX disabled: the ForcedUnkey records written at service start and stop). The filter and event select narrow the list, and *Export CSV* downloads a file that opens cleanly in a spreadsheet.

## 7. Enabling TX: the supervised dummy-load test

Only with a licensed operator present, the radio on a **dummy load**, low power (*L* on the transmit slot's card, or F+6 on the radio), VOX off, and a frequency inside 144-146 or 430-440 MHz on the transmit slot.

1. Set `"Tx": { "Enabled": true }` in `/etc/aioc-k5-remote/aioc-k5-remote.json`, then `systemctl restart aioc-k5-remote`. The journal logs "TX is enabled by configuration".
2. On the page: *Enable microphone*, choose the input, check the level meter, then switch on *Arm TX on this page* in the *TX* menu (click it, or focus it and press Enter; Space is PTT). Make sure no red AIOC alert is shown.
3. Before arming, press PTT once: the notice "Arm TX first." with an *Arm TX…* button appears under the top bar, and the *Log* tab gets a `KeyRefused` (`NotArmed`) entry; nothing is keyed. A short tap on the armed PTT button (under 0.15 s) does not key either ("Hold PTT to transmit"). Hold PTT (button or Space) for a few seconds and give your callsign; release. Check the radio's TX indicator follows, and that the audit log has a `Keyed` and an `Unkeyed` (`Operator`) entry. While keyed, check that the transmit panel still shows the TX frequency, and that every slot control and action is locked ("Transmitting"): the band watch while keyed only acts on a frequency the radio's TX screen shows. If the display shows no frequency while keyed, the transmission continues until you release PTT, the dead-man trips or the 120 s time-out ends it.
4. Check that every release path unkeys, one at a time, with a short transmission each:
   - switch to another window (Alt+Tab) while holding Space: the radio unkeys, and coming back does not key it again;
   - close the browser tab while holding PTT: the radio unkeys within about 1 s;
   - log out in a second browser tab while the first one transmits: the radio unkeys;
   - tune the active VFO outside the allow-list (for example 147.000 MHz) and press PTT: it is refused with "outside the band allow-list" and the radio does not key;
   - optional: hold PTT for more than 120 s; the time-out unkeys and PTT is refused for the 10 s cool-down.
5. Memory channels (MR mode) and the FM-only rule. First read the radio memory: *Back up* on the *Memory* tab, and wait until it has finished (PTT is blocked for a few seconds afterwards). Set the radio's channel display (menu `ChDisp`) to NAME + FREQ or FREQ.
   - Select an FM memory channel in 144-146 or 430-440 MHz and hold PTT briefly: the radio keys, and the *Log* tab shows `Keyed` with the channel's TX frequency. The journal logs "The radio confirmed TX within N ms of the PTT key"; note N (expected well below 150 ms).
   - Select a duplex channel (an offset, for example "H -" on the radio) whose TX frequency is in the allowed bands and hold PTT: it keys on RX ± offset (the `Keyed` entry and the transmit panel's TX frequency while keyed show it). A channel whose TX frequency is outside the bands is refused with "outside the allowed bands" and the radio does not key.
   - Select a USB channel (or set a VFO to USB) and press PTT: the page says "This firmware transmits only in FM. Switch the channel to FM.", the *Log* tab has `KeyRefused` (`ModulationNotFm`) and the radio does not key or beep.
   - Change the channel's frequency on the radio without reading the memory again and press PTT: it is refused with "does not match the last memory read".
   - Radio refusal path: start a scan (*Scan channels* button), then hold PTT: the radio stops scanning and does not transmit, and within half a second the page says "The radio refused to transmit (no TX indicator)." and the *Log* tab has `RadioRefused` followed by `Unkeyed` (`RadioRefused`).
6. After the test, set `Tx.Enabled` back to `false` and restart, unless you keep TX deliberately on.

## 8. First use of Radio settings and Memory

The Radio settings and Memory tabs read and write the radio's EEPROM. Do this once, carefully, before you rely on it. Keep TX disarmed and only one browser page open. The radio must run firmware 0.32.21q, show its normal screen (not a menu), and have no lock screen or custom AES key.

1. Open the *Radio settings* tab. The memory bar must say the firmware is supported. `locked-aes`, `no-version-reply` or `unsupported-firmware` means stop.
2. **Back up.** Click *Back up*, wait for the progress bar, then download the `.bin` file (8192 bytes) and keep a copy somewhere other than the server. Writes are refused until a backup of this radio has been downloaded.
3. **Browse without changing anything.** Compare a few settings (squelch, TX time-out, beep, backlight) and a few channels with the radio's own menu. Read-only settings show why they are read-only.
4. **Write one harmless setting**, for example the key beep. The preview must list exactly that change. Confirm it; the result must say *verified*, and the *Log* tab shows `MemoryWritten`.
5. **Switch the radio off and on.** The firmware loads settings and channels only at power-up; the memory bar reminds you. Check the change on the radio itself, then acknowledge the notice.
6. If anything goes wrong (`write-failed`, `other-radio`, `radio-changed`, a link loss, the radio behaving oddly), stop. Use *Restore* in the memory bar with the backup from step 2, switch the radio off and on, and check the *Log* tab and `journalctl -u aioc-k5-remote`.

PTT is refused while the radio's memory is being read or written and for about 6.5 s afterwards, because the firmware itself refuses TX during that time.

## 9. Updating

1. Build the new publish output (section 1) and copy it to the target.
2. Stop the service, keep the old program folder as a fallback, and install the new one:

   ```sh
   systemctl stop aioc-k5-remote
   mv /opt/aioc-k5-remote /opt/aioc-k5-remote.previous
   install -d -m 0755 /opt/aioc-k5-remote
   cp -r linux-x64/. /opt/aioc-k5-remote/
   chmod 0755 /opt/aioc-k5-remote/AiocK5Remote.Server
   ```

   Archives made on Windows lose the Unix permissions; check that `/opt/aioc-k5-remote` is not group- or world-writable (`chmod -R go-w /opt/aioc-k5-remote`).
3. If `deploy/systemd/aioc-k5-remote.service` changed, install it again and run `systemctl daemon-reload`. Compare `deploy/config/aioc-k5-remote.json` with your `/etc/aioc-k5-remote/aioc-k5-remote.json` and add new keys; keep your own values, including `Tx.Enabled`.
4. `systemctl start aioc-k5-remote` and watch `journalctl -u aioc-k5-remote -f`. The data directory (account, sessions, audit log, backups and the last radio memory read, `eeprom/current.bin`) is kept; open pages reconnect without a new login, and PTT on a memory channel works without reading the radio again.
5. To roll back, stop the service, swap `/opt/aioc-k5-remote` and `/opt/aioc-k5-remote.previous`, and start it again.

### Upgrading from 1.0.0 (old names)

Version 1.0.0 installed as `aioc-web` (service, user, `/opt/aioc-web`, `/etc/aioc-web/aioc-web.json`, `/var/lib/aioc-web`). From 1.0.1 everything is named `aioc-k5-remote`. Move an existing installation once, as root, from the directory with the new `linux-x64/` (or `linux-arm64/`) and `deploy/` folders:

```sh
systemctl disable --now aioc-web
mv /opt/aioc-web /opt/aioc-web.previous
install -d -m 0755 /opt/aioc-k5-remote && cp -r linux-x64/. /opt/aioc-k5-remote/ && chmod 0755 /opt/aioc-k5-remote/AiocK5Remote.Server
mv /var/lib/aioc-web /var/lib/aioc-k5-remote
mv /etc/aioc-web /etc/aioc-k5-remote
mv /etc/aioc-k5-remote/aioc-web.json /etc/aioc-k5-remote/aioc-k5-remote.json
sed -i 's/"AiocWeb"/"AiocK5Remote"/; s#/var/lib/aioc-web#/var/lib/aioc-k5-remote#' /etc/aioc-k5-remote/aioc-k5-remote.json
usermod -l aioc-k5-remote -d /var/lib/aioc-k5-remote aioc-web
groupmod -n aioc-k5-remote aioc-web
rm /etc/systemd/system/aioc-web.service
install -m 0644 deploy/systemd/aioc-k5-remote.service /etc/systemd/system/
systemctl daemon-reload
systemctl enable --now aioc-k5-remote
```

The account, audit log, certificate and radio backups move with the data directory. Everyone has to log in once (the login cookie has a new name), and each browser asks again for its microphone and volume choices. When the new version runs, delete `/opt/aioc-web.previous`.

## 10. Troubleshooting

- **The service exits at once with "Couldn't find a valid ICU package".** `libicu76` is not installed; see section 3.
- **No serial connection.** Check the configured `Radio.SerialDevice` exists in the container and is group `dialout` with mode `rw` for the group; `id aioc-k5-remote` must list `dialout`. The journal names the open error.
- **No audio.** The card name must be `AllInOneCable`: check with `arecord -l` (optional `alsa-utils`) or `cat /proc/asound/cards`. The capture node `pcmC<n>D0c`, `controlC<n>` and `timer` must be passed through and in group `audio`. "Device or resource busy" means another process holds the AIOC capture device. A missing `libasound.so.2` means `libasound2t64` is not installed.
- **No TX audio.** The playback node `pcmC<n>D0p` must be passed through; the journal reports a failing open of `Audio.PlaybackDevice`.
- **"No AIOC settings interface".** The reason is shown on the page: no `/dev/hidraw*` in the container, no permission (group `dialout`, mode 0660), another USB id, or AIOC firmware older than 1.3.
- **PTT refused with "The radio frequency is unknown".** The radio shows a menu, a state text or nothing recognisable; return to the main screen (a VFO frequency or a memory channel).
- **PTT refused with "This firmware transmits only in FM".** The active VFO or channel is AM, USB, BYP or RAW; switch it to FM. Firmware 0.32.21q refuses TX in every other mode.
- **PTT refused with "A memory channel transmits on the frequency stored in the radio".** The memory has not been read since the service started; click *Back up* on the *Memory* tab.
- **PTT refused with "does not match the last memory read".** The channel was changed on the radio (or the radio was swapped) after the last read; click *Back up* again.
- **PTT refused with "shows this memory channel by name or number only".** Set the radio's channel display (menu `ChDisp`) to NAME + FREQ or FREQ.
- **PTT refused with "The memory channel number cannot be read".** A channel number is being typed on the radio; finish or cancel the entry.
- **"The radio refused to transmit (…)" after pressing PTT.** The radio did not key: `TX DISABLE` (TX frequency not allowed by the radio, non-FM, or the serial-config window after a memory operation), `BUSY` (busy-channel lock while receiving), `BAT LOW` / `VOLT HIGH` (battery), or `no TX indicator` (for example PTT only stopped a scan). The server unkeyed at once; fix the cause and press PTT again.
- **Browser cannot connect or the WebSocket fails with 403.** The browser origin does not match the server address; add it to `Http.AllowedOrigins`.
- **Certificate warning after moving the container.** See *Certificate trust*: delete `/var/lib/aioc-k5-remote/tls`.
- **Read-only file system errors.** The unit sets `ProtectSystem=strict`; only `/var/lib/aioc-k5-remote` is writable. Keep `DataDirectory` there.

## 11. Residual risk: radio-side VOX

TxGuard controls every transmission aioc-k5-remote itself starts, but it cannot see the radio's own **VOX**. The QuanshengDock firmware 0.32.21q has VOX compiled in. If VOX is switched on in the radio's menu (on the radio, or by pressing F then 7 on the mirrored keypad), audio or noise reaching the radio's microphone input through the AIOC can key the transmitter without any lease, time-out or audit entry.

aioc-k5-remote limits this: there is no VOX function button, the page shows a warning banner while the radio reports VOX on, and TX audio is written to the AIOC only while a PTT lease is held (the playback device is closed otherwise). Leave VOX off and keep a dummy load connected during tests.
