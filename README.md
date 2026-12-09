# ThinkPad Red Dot Off

A tiny Windows tool to **turn off (or control) the red LED dot** in the "i" of the
ThinkPad logo on the laptop lid — and keep it off across reboots and wake‑from‑sleep.

![screenshot](assets/screenshot.png)

Interface language: **English / Русский** — switch it in the top-right dropdown,
the choice is remembered. (Defaults to Russian on Russian Windows, English otherwise.)

![screenshot RU](assets/screenshot-ru.png)

## Why
That little red dot on the lid glows whenever the machine is on. Open your laptop
in a café, a meeting, a dark room, on a flight — and there's a bright red dot
announcing itself on the back of the screen. There's no BIOS option and no Windows
setting to turn it off. This fixes that.

## What it does
- **Turn the dot off / on / blink**, instantly.
- Optionally **keep it off automatically** at Windows startup and after
  sleep / hibernate (via a lightweight scheduled task — no background app running).
- **Bilingual UI**: English / Русский, switchable at runtime.

It's deliberately tiny: `LedDot.exe` is ~5 KB and just writes one byte to the
embedded controller, then exits. No always‑on process, no telemetry, no installer.

Prefer a ready-made build? Download the latest release:
https://github.com/69666/thinkpad-reddot/releases/latest

Used together with [OledOff](https://github.com/69666/oledoff), LedDot adds a **Red dot** section to its settings.

## How it works
The lid dot is controlled by the laptop's Embedded Controller (EC). The tool writes
one byte to EC register `0x0C`:

| State | Byte |
|-------|------|
| off   | `0x0A` |
| on    | `0x8A` |
| blink | `0xCA` |

Low‑level port access (EC ports `0x62`/`0x66`) is done through the signed
**WinRing0** driver. This is the same, well‑known method used by other ThinkPad LED
tools — it does **not** touch fan or charging control.

## Requirements
- A **ThinkPad** with the red "i" dot LED on the lid. Tested on **ThinkPad X9‑15
  Gen 1 (Aura Edition)**; it should work on most ThinkPads with that dot. If the
  **Turn off / Turn on** buttons don't visibly change your dot, your model isn't
  supported by this method — nothing bad happens.
- 64‑bit Windows 10/11. .NET Framework 4.x (already on every Windows).
- **Administrator rights** (needed to load the kernel driver). The GUI asks for
  elevation automatically.

## Use
1. Unblock/extract all files into one folder (keep the four files together:
   `LedDotGui.exe`, `LedDot.exe`, `WinRing0x64.dll`, `WinRing0x64.sys`).
2. Run **`LedDotGui.exe`** (accept the UAC prompt).
3. Click **Turn off**. To keep it off, tick **At Windows startup** and
   **After sleep / hibernate**.

Command line (headless), e.g. for your own scripts/tasks:
```
LedDot.exe off      (also: on | blink)
```

## Autostart details
Enabling the checkboxes registers a Scheduled Task named **"ThinkPad Red Dot Off"**
that runs `LedDot.exe off` as your user (S4U, highest privileges) on **boot**,
**logon**, and **resume** (Kernel‑Power 507/107 + Power‑Troubleshooter 1 — so it
also works on Modern Standby machines). Nothing stays resident.

## Heads‑up (please read before you panic)
- **Antivirus:** `WinRing0x64.sys` is a legitimate but widely‑abused driver, so some
  AVs / Microsoft's vulnerable‑driver blocklist may flag or block it. That's expected
  for any tool that talks to the EC. Source is included so you can verify + rebuild.
- **SmartScreen:** the EXEs are unsigned, so you may see "Windows protected your PC"
  → *More info* → *Run anyway*.

## Uninstall / revert
- Untick both checkboxes in the GUI (removes the scheduled task), or:
  `schtasks /Delete /TN "ThinkPad Red Dot Off" /F`
- Remove the driver service (optional): `sc delete WinRing0_1_2_0`
- Delete the folder. The dot returns to normal on the next reboot.

## Build from source
Needs only the C# compiler that ships with Windows
(`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`):
```
csc /target:winexe /platform:x64 /win32manifest:app.manifest ^
    /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
    /out:LedDotGui.exe LedDotGui.cs
csc /platform:x64 /out:LedDot.exe LedDot.cs
```

## Credits & license
- EC/LED method inspired by **valinet/ThinkPadLEDControl** and the Linux
  `thinkpad_acpi` `lid_logo_dot` interface.
- Hardware access via **WinRing0** (OpenLibSys, © Noriyuki Miyazaki), included under
  its own license.
- This tool's own code: **MIT** (see LICENSE.txt). No warranty — use at your own risk.
