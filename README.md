# Source-only preview

No prebuilt executable is included. The source has not been independently audited or benchmarked. Review and test before running; some actions cannot be undone.

<p align="center">
  <img src="docs/banner.svg" alt="Taktwerk: Windows settings for gaming. Preview first, then apply." width="100%">
</p>

Taktwerk is a small Windows app that bundles gaming-related Windows settings in one place. You see what a tweak would change before anything happens, and the app saves old values so you can put them back.

> **About FPS:** nothing in this project has been benchmarked, so no FPS gain is promised. Some tweaks aim at stutter, latency or distractions, several make little or no measurable difference, and the app says so next to them.

<!-- SCREENSHOTS -->

## How it works

1. **Test mode is on at start.** Buttons only show a preview. Nothing is changed.
2. **Live mode** has to be switched on by you. From then on, buttons change your PC.
3. **Old values are saved first**, to `%LOCALAPPDATA%\Taktwerk\journal.json`. Keep this file while changes are active.
4. **Revert** a single tweak, or everything, from the History page.

### What cannot be undone

One-time actions have no revert button. In particular:

- deleting temporary files older than two days
- resetting the Windows network catalog (VPN software may need to be set up again)
- removing preinstalled apps (you can reinstall them from the Microsoft Store)

## What is inside

| Page | Examples |
| --- | --- |
| Windows | Game Mode, background recording off, fewer animations, power plan, USB and PCI Express power saving, system file check |
| Network | DNS provider with a speed comparison, send small packets at once, stop sharing Windows updates, flush DNS cache |
| Cleanup | Suggestions and ads off, rarely used services off, startup entries, preinstalled apps |
| Graphics | Hardware-accelerated GPU scheduling, windowed-game optimisations, variable refresh rate |
| Input | Mouse acceleration off, faster key repeat, no Sticky Keys prompt, higher priority for single games |

Some of these switch off things you may need, such as Remote Desktop, printing, Bluetooth or Wi-Fi. Read the note next to each tweak before you apply it.

## Install

Requirements: 64-bit Windows 10 or 11. Nothing else to install: the build uses the C# compiler that ships with Windows.

```powershell
.\install.cmd
```

This builds the app, copies it to `%LOCALAPPDATA%\Programs\Taktwerk` and creates desktop and Start menu shortcuts that **run it as administrator**. Use `.\build.cmd` if you only want `bin\Taktwerk.exe`.

To remove it, use *Settings > Apps*. Changes you applied stay in place, so revert them first if you want them gone.

## Antivirus and trust

<!-- SCAN: DO NOT PUBLISH until this block holds the real result for the released file -->
**Not scanned yet.** The result for the released file will be listed here, including any detection.

Things you should know before you run it:

- The file is **not code-signed**, so Windows shows *Unknown publisher*.
- The app changes registry values, services, power plans and DNS settings. Security software may treat that kind of program with suspicion.
- It runs elevated from a folder your user account can write to. Other software running under your account could replace the file.
- The app only uses the network when you ask for a measurement: a ping to `1.1.1.1`, or DNS queries for `example.com`.

Read the source in [`src`](src) before you run anything, and build it yourself if you prefer.

## Tests

```powershell
.\test.cmd
```

The tests do not change Windows settings. They work against an in-memory fake of Windows, their own registry key (`HKCU\Software\TaktwerkTest`, deleted afterwards) and their own temp folders, and only read from the real PC. The UI test opens the window off screen and sends DNS queries for the comparison.

## Source layout

| File | Purpose |
| --- | --- |
| `src/Catalog.cs` | all tweaks with text, risk and target values |
| `src/Actions.cs` | one-time actions such as cleanup |
| `src/Engine.cs` | preview, apply, revert, journal |
| `src/Operations.cs` | registry value, service, power plan, startup entry, DNS |
| `src/DnsProbe.cs` | measures the response time of a DNS server |
| `src/SystemAccess.cs` | the layer that reads and writes Windows |

## Disclaimer

This is a personal project, provided as is, without warranty. Create a restore point before your first change.

