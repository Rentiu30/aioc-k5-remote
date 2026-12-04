# aioc-k5-remote

**Operate a Quansheng UV-K5 from your web browser, through an AIOC USB interface.**

> aioc-k5-remote is an independent project. It is not affiliated with, endorsed by or connected to Quansheng, QuanshengDock / nicsure, or the AIOC project. Their names are used only to describe compatible hardware and firmware.

## What it is

aioc-k5-remote is a small server that sits next to your radio and turns it into a remote station you use from a web page. You see the radio's display live, press its keys, listen to it, talk through it with your PC's microphone, and edit its settings and memory channels, from any browser on your network.

It needs two things on the radio side:

- **[AIOC](https://github.com/skuep/AIOC)** (All-In-One-Cable): a small USB adapter that plugs into the UV-K5's Kenwood-style mic/speaker jack. To the computer it is a sound card (radio audio in and out), a serial port (to the radio's programming port) and a settings interface.
- **[QuanshengDock firmware 0.32.21q](https://github.com/nicsure/quansheng-dock-fw)** on the radio. This firmware streams the radio's screen over its programming port and accepts remote key presses, which is what makes remote operation possible.

aioc-k5-remote runs on a Linux machine with the AIOC plugged into USB: a Raspberry Pi, a mini PC, or a container on Proxmox. You reach it at `https://<host>:8443/`. On the host it runs as the `aioc-k5-remote` service.

```
 UV-K5 (QuanshengDock fw) ──jack── AIOC ──USB── Linux host (aioc-k5-remote) ──HTTPS── browser
          display, keys, PTT, memory ◄── serial ──┘   └── sound card ──► RX / TX audio
```

## Screenshots



- **Operate**: slot cards A and B, actions, transmit panel, the Audio and Arm TX toggles.
<img width="1360" height="715" alt="image" src="https://github.com/user-attachments/assets/eb375007-38af-4a44-9a2c-5ec33f99d7e7" />
- **Radio menu**: the mirrored display and keypad.
<img width="803" height="623" alt="image" src="https://github.com/user-attachments/assets/b394d42a-a830-4a91-891d-721c8e11f969" />
<img width="800" height="630" alt="image" src="https://github.com/user-attachments/assets/acc5ea68-3d65-4a58-acc6-866ac6547d1d" />
<img width="1343" height="766" alt="image" src="https://github.com/user-attachments/assets/aaa7a079-1db3-4aa5-a5e2-063afe307a1e" />
- **Radio memory**: backup, restore and delete.
<img width="1336" height="336" alt="image" src="https://github.com/user-attachments/assets/05f48231-e149-46fc-aae1-dc53efead217" />
- **Memory**: the channel table and the scan lists.
<img width="1342" height="752" alt="image" src="https://github.com/user-attachments/assets/16699636-2b7d-4673-b656-3e3f890a0fde" />
<img width="1338" height="410" alt="image" src="https://github.com/user-attachments/assets/71d544ac-2ec1-463c-ba14-c4eb47305ea7" />
- **Scan activity**: what the radio received while scanning.
<img width="1342" height="422" alt="image" src="https://github.com/user-attachments/assets/ddd59751-6484-49ed-b4c2-c45a9aa20f5a" />
- **AIOC**: the AIOC's own settings.
<img width="1324" height="750" alt="image" src="https://github.com/user-attachments/assets/cdf394a4-a60d-45fc-88b7-3f9e9766750a" />



## The console

One page, with a top bar and five tabs.

### Top bar

Always visible on a desktop (on a phone it scrolls away with the page). The first row has the menus and the status, the second row the tabs:

- **Tabs**: Operate, Radio settings, Memory, AIOC, Log.
- **RX audio menu**: start audio, volume, mute, and *Mute when nothing is received* (on by default: silences the AIOC input hiss while the radio's squelch is closed). Audio starts on its own, at the latest on the first click or key press; the top-bar *Audio* toggle stops and starts it.
- **Mic menu**: enable the microphone, choose the PC's input device, gain, and switches for echo cancellation, noise suppression and automatic gain control (off by default).
- **Arm TX toggle**: arms or disarms in one click and shows the TX state (ON AIR while keyed, TX BUSY while another page transmits); arming also enables the microphone. The read-only transmit safeguards are in the transmit panel.
- **Radio menu**: radio name and profile, firmware version and link state.
- **Status**: connection badge, small RX and microphone level meters (not on a phone), and the *Audio* and *Arm TX* toggles.
- **Fullscreen** and **Log out**.

A press of PTT that is not allowed shows why in a notice just below the top bar, on every tab. The status bar at the bottom shows the battery voltage and the audio state.

### Operate

You operate the radio from controls on the page instead of its keypad. Every control sends the radio's own key presses and then checks the result on the radio's display; while a control is on its way it is marked *Pending…*, and if the radio does not show the expected result after a few tries the control gives up and says what the radio shows instead.

- **Slot cards A and B**: the radio's two slots. Click a card (or *Use for TX*) to make it the transmit slot. Each card shows the channel name or VFO band, the frequency in large digits, the TX frequency and offset, and chips for modulation, bandwidth, tones, reverse and scan-list membership, plus the slot's S-meter. *RX only* marks a slot this firmware cannot transmit on (it transmits only in FM).
  - **VFO / MR** switch.
  - **Channel picker** (MR): the memory channels by number and name, once the radio memory has been read; ▲ and ▼ step through the channels.
  - **Frequency** (VFO): type `145.5` or `145500` and press Enter (Esc reverts); the arrow keys or the mouse wheel change the digit under the caret or the pointer; ▲ and ▼ step by the VFO step. On a touch screen a numeric pad opens. The radio rounds to its step like it does for keypad entry.
  - **Band**: *2 m*, *70 cm* and *Other ▾* (the radio's other bands).
  - **H / M / L** power and **REV** (reverse).
- **Actions**: *Scan channels* (in MR; *Scan frequencies* in VFO), with *Next list* and *Stop scan* while it runs; *Code scan* (CTCSS/DCS scanner); *FC* (frequency counter); *FM radio*; *Call channel*; *Lock*; *Radio menu*.
- **Radio screen**: the radio's menu, scanner and FM radio screens are shown as a live copy of the display with the radio keypad beside it. *Radio menu* opens it; it also opens by itself when the radio leaves its main screen and closes when it returns (or with *Done*).
- **Transmit**: the TX frequency, arm state, the PTT button, on-air lamp, microphone summary and level. On a phone it comes first, above the slot cards.

All controls are locked while the radio transmits, while PTT is held, while the radio memory is read or written, and while another control is running. Keyboard, while the page has focus (not in a field): digits, arrows, Enter = MENU, Esc or Backspace = EXIT, `*`, `#` = F. **Hold Space to transmit**, also while the frequency field has focus.

### Radio settings

The radio's own menu options, grouped like the radio menu: Receive, Transmit, Keys, Display, DTMF, Battery and the hidden menu, one setting per row with its menu code, help and the control on the right. On/off settings are switches; settings aioc-k5-remote does not change show a lock, their value and why. Only options that this firmware build actually has are shown. You change values (each is marked *changed*), see a preview of exactly what will be written, and confirm. The radio's TX time-out is editable too.

### Memory

- The 200 memory channels in a table: name, RX/TX frequency, tones, power, bandwidth, step and options.
- Edit one channel or several at once, copy and paste, delete.
- Scan lists: membership per channel (SL1, SL2 in the table); the scan list choice (SList) and a table with List 1 and List 2: enabled, priority channels 1 and 2, and how many channels each list has. Start the scan with *Scan channels* on the Operate tab.
- Import and export as CSV or as a QuanshengDock `.chan` file.
- **Scan activity log**: while the radio scans, every stop is recorded with time, duration, frequency, channel name and peak S-level. Filter it and export it as CSV.

Settings and Memory share a bar with **Back up** (download the radio's whole memory as a `.bin` file), **Restore**, write progress and a reminder to switch the radio off and on, because the radio loads new settings at power-up.

### AIOC

The AIOC's own settings (AIOC firmware 1.3 or later): PTT and button sources, virtual PTT/COS levels and timing, USB ids and the fox hunt beacon. Every write asks for confirmation; *Store to flash* and *Load defaults* are separate actions.

### Log

Every transmission, refused transmission, AIOC setting change and memory write, newest first, with a text and event filter and CSV export.

## Safety

aioc-k5-remote is built so it cannot transmit by accident.

- **Transmitting is off by default.** It needs `Tx.Enabled = true` in the server configuration *and* *Arm TX* on the page. A page arms itself when it connects unless you turned arming off with the *Arm TX* toggle (remembered per browser).
- **PTT only on purpose**: hold the on-screen button or Space while the page has focus. A tap shorter than 150 ms does not key.
- **Automatic release**: releasing PTT, switching window, hiding or closing the page, losing the network, logging out or stopping the server all end the transmission. A 750 ms dead-man catches a frozen browser.
- **Limits**: one transmitter at a time, a hard 120 s time-out with a 10 s cool-down, and transmission only on 144–146 and 430–440 MHz, checked against the frequency on the radio's display.
- **Microphone audio reaches the radio only while you hold PTT.**
- **Memory writes are guarded**: a backup of this exact radio must be downloaded first; calibration, the TX band unlocks, the AES key and the DTMF kill codes are never written; every written block is read back and compared. Settings that would let the radio transmit by itself (VOX, cross band, DTMF auto-reply, remote kill, roger/MDC tails) are read-only or can only be switched off.
- **AIOC settings that could key the radio** behind aioc-k5-remote's back are refused or need TX enabled and armed.
- **Everything is logged** and visible in the Log tab.

What you still have to take care of:

- Keep **VOX switched off** in the radio's menu; the radio's own VOX can key it without aioc-k5-remote. The page warns while VOX is on.
- Transmitting needs an **amateur radio licence**. Test on a dummy load first.
- Run it on a **trusted network**. It has a login and HTTPS, but use a VPN rather than exposing it to the internet.

aioc-k5-remote comes with **no warranty** (see the licence). Writing a radio's memory always carries a risk; keep the backup file it asks you to download.

## Requirements

- Quansheng UV-K5 (also K6 / 5R) with the QuanshengDock firmware **0.32.21q**.
- AIOC; firmware 1.3 or later for the AIOC tab.
- A Linux host, x64 or arm64, for example Debian 13, Ubuntu 24.04, Raspberry Pi OS (64-bit), or a Debian 13 container on Proxmox VE.
- A current browser (Chrome, Edge, Firefox) on the PC you operate from.

## Installation

On a Debian or Ubuntu host. For a Proxmox container, first pass the AIOC through to it; [docs/deploy.md](docs/deploy.md) shows how.

1. Get the program, either:
   - download `aioc-k5-remote-<version>-linux-x64.tar.gz` (or `linux-arm64` for a Raspberry Pi) from the [releases](https://github.com/Rentiu30/aioc-k5-remote/releases), check it against the `.sha256` file next to it, and unpack it; or
   - build it yourself on any PC with the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

     ```sh
     git clone https://github.com/Rentiu30/aioc-k5-remote.git aioc-k5-remote
     cd aioc-k5-remote
     sh deploy/publish.sh linux-x64        # output in artifacts/publish/linux-x64
     ```

   Either way you need two folders on the host: the program (`linux-x64` or `linux-arm64`) and `deploy`.

2. As root, from the directory that holds both folders:

   ```sh
   apt install --no-install-recommends libicu76 libasound2t64 ca-certificates
   adduser --system --group --no-create-home --home /var/lib/aioc-k5-remote aioc-k5-remote
   usermod -aG dialout,audio aioc-k5-remote
   install -d -m 0755 /opt/aioc-k5-remote && cp -r linux-x64/. /opt/aioc-k5-remote/ && chmod 0755 /opt/aioc-k5-remote/AiocK5Remote.Server
   install -d -m 0750 -o root -g aioc-k5-remote /etc/aioc-k5-remote
   install -m 0640 -o root -g aioc-k5-remote deploy/config/aioc-k5-remote.json /etc/aioc-k5-remote/aioc-k5-remote.json
   install -d -m 0700 -o aioc-k5-remote -g aioc-k5-remote /var/lib/aioc-k5-remote
   install -m 0644 deploy/systemd/aioc-k5-remote.service /etc/systemd/system/
   systemctl daemon-reload
   ```

3. Set the password and start it:

   ```sh
   runuser -u aioc-k5-remote -- env AIOCK5REMOTE_CONFIG=/etc/aioc-k5-remote/aioc-k5-remote.json /opt/aioc-k5-remote/AiocK5Remote.Server set-password
   systemctl enable --now aioc-k5-remote
   ```

4. Open `https://<host>:8443/`, accept the self-signed certificate and log in as `operator`.

[docs/deploy.md](docs/deploy.md) has the details: Proxmox device pass-through, every configuration option, certificate trust, a receive checklist, the first supervised transmit test, the first use of the memory editor, updating and troubleshooting.

### Try it without a radio

The development mode uses a built-in radio simulator and a test tone:

```sh
dotnet run --project src/AiocK5Remote.Server -- set-password
dotnet run --project src/AiocK5Remote.Server
```

Then open `https://localhost:5443/`.

## Building from source

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0); `dotnet build` builds everything (warnings are errors).
- No Node.js needed: the TypeScript UI in `src/AiocK5Remote.Server/ClientApp` is compiled during `dotnet build`. The first build downloads the pinned TypeScript 7.0.2 compiler from registry.npmjs.org and checks its SHA-512; for offline builds pass `-p:TscPath=<path to tsc>`.
- `sh deploy/publish.sh` (or `pwsh deploy/publish.ps1`) produces the self-contained Linux packages.

## Feedback

Bug reports and suggestions are welcome as issues.

## Licence

aioc-k5-remote is free software, licensed under the **GNU General Public License, version 2 only** (GPL-2.0-only); the full text is in [LICENSE](LICENSE). This repository contains the complete source code of aioc-k5-remote, including the build and installation scripts, so you can study, change, rebuild and redistribute it under the same licence. There is no warranty.

## Author

Laurentiu Nitu, **YO8CZO**. 73!

## Credits

aioc-k5-remote stands on the work of others. None of them is affiliated with aioc-k5-remote.

- [QuanshengDock](https://github.com/nicsure/QuanshengDock) and the [QuanshengDock firmware](https://github.com/nicsure/quansheng-dock-fw) by nicsure
- [AIOC](https://github.com/skuep/AIOC) by Simon Kueppers and [aioc-util](https://github.com/hrafnkelle/aioc-util) by Hrafnkell Eiríksson

Licences and notices are in [NOTICE](NOTICE). "Quansheng" and "UV-K5" are used only to identify compatible hardware.
