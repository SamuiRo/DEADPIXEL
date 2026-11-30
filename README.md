# DEADPIXEL

[Українська](README.uk.md) · **English**

Diagnostics for crash restarts, graphics driver hangs and disk problems on Windows 10/11 — plus a security and
health audit and recipe-based PC setup that can be reverted.

## What's inside

| File | Purpose |
|---|---|
| `DeadPixel.exe` | Tray app with a panel: live GPU/CPU readings, a "black box", crashes with a timeline, dump analysis (WinDbg), patterns, driver/update change history, disks (SMART, stall detector), processes, a diagnostics bundle |
| `DeadPixel.ps1` / `DeadPixel.cmd` | One-off HTML/TXT report for the last N days (`DeadPixel.cmd -Days 60`) |
| `src/` | Tray app source code (C# 5, .NET Framework 4.5+) |
| `build.cmd` | Builds `DeadPixel.exe` and the module GUIs with the compiler that ships with Windows — no Visual Studio or SDK |
| `modules/` | On-demand modules — separate processes the tray only launches: `audit` (the audit) and `setup` (recipes, quarantine) |
| `linux/audit.sh` | A single-file security audit for Linux machines (Debian/Ubuntu, Arch, Fedora) |
| `installer/`, `tools/Package.ps1` | The Inno Setup installer and release packaging (zip, installer, checksums) |
| `CHANGELOG.md` | What changed in each version |

## How to use it

**Installing.** From the [Releases](https://github.com/SamuiRo/DEADPIXEL/releases) page take the installer (per user,
asks for no admin rights) or the portable archive — unpack it anywhere and run `DeadPixel.exe`. The program is not
code-signed yet, so SmartScreen warns on first launch: "More info" → "Run anyway". Verify the files against
`SHA256SUMS.txt`.

**First run.** A pixel icon appears in the tray: orange — all good, yellow — a warning, red — a new failure you have
not looked at yet. The icon menu: "Open dashboard", "System audit…", "PC setup (recipes)…", "Settings…". Turn on
"Start with Windows" in the settings right away: the black box is only useful when it records all the time.

**The PC freezes, the screen goes black or it restarts:**
1. Leave DEADPIXEL running in the background — every few seconds it records GPU and CPU state and watches the
   Windows logs.
2. After a failure open the dashboard → "Crashes": what was happening in the last minutes before each one. "Analysis"
   looks for patterns, "Changes" shows which drivers and updates were installed before the trouble began.
3. A blue screen or a graphics driver hang — "Analyze BSOD dump" / "Analyze TDR dump" on the "Crashes" tab
   (needs WinDbg; the app offers to install it).
4. "PC setup" → the "Stability" profile: PCIe and disk power settings and scenarios for the graphics card (clean
   driver install, power test, BIOS).
5. Need someone else's help — "Build diagnostics package" at the bottom of the dashboard: one archive with the report
   and dumps.

**Checking the PC's security:**
1. Tray → "System audit…" → "Scan". For the full picture — "Scan as administrator".
2. Go down the list (most dangerous first). Every finding says what it is, the pros and cons of fixing it, and the
   evidence.
3. "Fix…" opens the recipe in "PC setup", which shows exactly what will change and has "Revert". "Open in Windows"
   leads to the right settings window. What you leave on purpose — "Ignore".
4. Leftovers of removed programs, anti-cheat drivers, signs of compromise — "Clean up…": the selection moves to
   quarantine, from where it can be restored ("Quarantine…").
5. "Schedule…" turns on an automatic scan every few days; the tray notifies only about new serious findings.

**Setting baits for password stealers** — "PC setup" → "Bait files for password stealers" → "Apply", then
"Settings" → "Bait files" → "Test the alert". Details are in "Bait files" below.

**Setting up a new PC or hardening one** — "PC setup" → a profile ("New PC", "Security", "Stability", "Crash
diagnostics") → "Check" shows what differs from the recommendation → "Apply". Old values are saved and "Revert"
restores exactly those. Read the cons in the hints before applying: some protection (Memory Integrity, ASR rules)
can get in the way of old drivers and programs.

**Linux machines** — copy `linux/audit.sh` to the machine and run `sudo ./audit.sh`. The script only reads the system.

**Removing DEADPIXEL** — "Settings → Remove DEADPIXEL…" (details in "Uninstalling").

## Modules

Heavy or one-off work does not live in the tray app permanently: each module is a separate program/script in
`modules/<name>/`, launched from a tray menu item (`TrayApp.RunModule`) or directly.

### Audit — security and system health check

**GUI** — `modules/audit/AuditGui.exe` (tray item "System audit…"): an overall score 0–100, area cards, the list of checks
from most to least dangerous, and for the selected one — what it is, pros, cons, evidence and what to do.
"Fix…" opens the matching Setup recipe (where changes are visible and can be reverted), "Open in Windows" opens the right
settings window, "Scan with Defender" checks suspicious files (without deleting), "Ignore" is a deliberate choice that no
longer counts toward the score.

Areas: platform protection (UEFI, Secure Boot, TPM, VBS, memory integrity, LSA, the vulnerable driver blocklist,
App Control policies and Smart App Control, disk encryption, BIOS age), Windows protection (antivirus, firewall, UAC,
SmartScreen, updates), accounts, network (who accepts connections and whether the firewall lets
them through), processes and startup (suspicious processes, Startup, Task Scheduler, services whose files any program can
replace, IFEO, WMI), programs and drivers (versions with known vulnerabilities, outdated versions via winget,
unsupported programs, drivers), system health
(free space, disks, restarts, restore points), program leftovers (services, tasks, drivers, PATH, firewall, startup,
context menu, installed-program entries, folders with no program, old drivers in the driver store).

Five more areas cover what the antivirus alone does not:
- **Hardening** — attack surface reduction (ASR) rules, Defender network protection, ransomware protection for folders,
  antivirus exclusions, full scan age, Windows Script Host, bait files. Recipes: `asr-rules`, `network-protection`,
  `script-host-off`, `honeyfiles`.
- **Passwords and secrets** — what a password stealer would take from the PC: passwords and cards saved in browsers
  (Chromium and Firefox; only site addresses and counts are read, databases are opened read-only with the built-in
  `winsqlite3.dll`), browser extensions with access to all sites, tokens in plain-text files (`.aws\credentials`,
  `.npmrc`, `.git-credentials`, Docker, rclone…), SSH keys without a passphrase, secrets in environment variables, files
  named like "passwords.txt". Secret values are never read into the report — only file and variable names.
- **Development and AI agents** — the package supply chain and agents that run commands on their own: npm/pnpm install
  scripts, a cooldown for freshly published versions, no-approval modes in Claude Code and Codex, auto-run tasks in
  VS Code/Cursor, MCP servers without a pinned version, invisible characters in agent rules and skills, commands in the
  global `.gitconfig`. Recipe: `npm-hardening`. Only settings files are read; nothing is executed.
- **Games and emulators** — kernel-level anti-cheats (which drivers remain, what runs right now, how to remove them)
  and emulator leftovers: hypervisor drivers, services, startup entries, folders with virtual disks. A service or driver
  entry on the anti-cheat and emulator list can be removed through quarantine while it is not running. Services are
  read straight from the registry, so entries that neither "Services" nor `sc` show — the typical leftover of a removed
  game's driver — are visible too.
- **Signs of compromise** — indicators of known incidents (the list lives in `checks/threats.ps1` and grows with releases;
  the first entry is the 2026 NIKKE launcher compromise), per-user COM hijacking, unsigned executables in browser
  profiles, the hosts file, the system proxy, foreign root certificates. Findings are removed through quarantine, which
  has a narrow allowance for them: a per-user COM entry, a single file outside Windows and Program Files, a folder inside
  a program's AppData folder. The area also covers programs that rent the PC out as a proxy node and traffic
  forwarding through the PC.

**Bait files** (the `honeyfiles` recipe; the "Bait files for password stealers" check in the "Hardening" area).
The antivirus looks for known malware; a bait catches behavior: a program rummaging around for passwords.
- **What is placed.** A hidden `seed phrase.txt` on the Desktop, `passwords.txt` and `Backup\.env` in Documents: a
  fake but plausible seed phrase, passwords and API keys, different on every PC. Baits are not placed in projects, so
  agents and editors do not touch them. An existing file with the same name is never overwritten.
- **Who watches.** Windows itself: the baits carry an NTFS audit mark (content reads only), and every access goes to the
  Security log (event 4663) with the program name. The scheduled task `\DEADPIXEL\DEADPIXEL Honeyfiles`, running as
  you (not SYSTEM), starts `DeadPixel.exe --honey` on that event, usually within 1–2 seconds. There is no resident
  service and no load on the PC.
- **How it decides.** The antivirus, Windows Search, OneDrive, the kernel and programs on the exceptions list — silence
  (only a log line). AI agents and editors (Claude, Codex, VS Code, Cursor, Antigravity…) with their tools (rg, git,
  node, shells), Explorer, a file you opened with a double-click, and programs from system folders — a warning.
  A package install script (npm, pnpm, yarn, bun, pip — even when an agent ran it), utilities used to launch malicious
  code (mshta, wscript, rundll32…) and a program from a user folder that no agent started — freezing.
- **The alert window** shows the program, its path, signature, what started it, which bait was opened and why it was
  judged that way. Buttons: "End process", "Unfreeze", "Scan with Defender", "Block network…" (a firewall rule, UAC),
  "This is fine — add exception".
- **Settings → Bait files:** state and the number of alerts in 30 days, "Freeze suspicious programs" (turn it off to
  only warn), "Test the alert" (Notepad opens a bait — a warning should appear), "Alert log" (`data\honey\alerts.log`),
  "Exceptions…" (`data\honey\allow.txt`, full exe paths).
- **Limits.** The alert comes once the program has started reading files: it may already have taken real browser
  passwords, so change your passwords after an alert. A stealer that takes only browser and wallet databases will not
  touch the baits. If the Desktop and Documents are in OneDrive, the baits sync to the cloud. Do not open the baits
  yourself.
- **Revert** deletes the baits (only its own — matched by size from the manifest), the task, and turns off "success"
  auditing for the file system. Removing DEADPIXEL removes the baits and the task.

**Linux** — `linux/audit.sh`: the same approach as a single dependency-free file (updates, SSH, firewall, ports, accounts,
kernel parameters, autostart, tokens, npm and AI agents). Read-only: `./audit.sh`, `sudo ./audit.sh` (more complete),
`--lang uk`, `--json report.json`, `--area ssh`, `--list`.

**Leftover cleanup goes through quarantine only.** The audit deletes nothing: "Clean up…" hands the selection to the Setup
engine (`Setup.ps1 -Cleanup`, with UAC). Before each action the engine re-checks that the target is still a leftover and
lies in an allowed place, then moves it to `data\quarantine\<date>`: files and folders physically, registry keys and
services as .reg, tasks as XML, firewall rules with all their parameters. "Quarantine…" (or `Setup.ps1 -Quarantine`,
`-Restore <session>`) puts everything back; `-Purge <session>` deletes for good, but not earlier than 30 days later.
Never touched: the Windows folder, the roots of Program Files/ProgramData/AppData, Microsoft folders and folders of running
programs, registry keys outside installed-program entries and context menu handlers, tasks under `\Microsoft\`.
A driver or service entry whose file is still in place is removed only for names on the anti-cheat and emulator list,
and only while the driver is not running.

**Schedule** — "Schedule…": the scheduled task `\DEADPIXEL\DEADPIXEL Audit` runs `AuditGui.exe --background` every N days
(no windows, low priority, with standard user rights — the exe lives in a user-writable folder, so running it elevated on a
schedule would be a hole). The task is created without UAC (UAC is needed only to replace a task an old version created
elevated). Without admin rights other users' processes and WMI subscriptions are not visible, so those checks are
marked as limited. Turning the schedule off removes both the task and the `\DEADPIXEL` folder.
The tray looks at `data\audit\summary.ini` once a minute and notifies only about **new** critical and high findings;
clicking opens the audit on that check. Turn it off in the panel: "Settings → Notifications".
**"HTML report"** saves a page to `reports\` — it contains details about the PC, show it only to people you trust.
**winget** (program update check) queries the Microsoft catalog online; the rest of the audit works offline.

**The audit changes nothing** — it only reads the system. Most checks run without admin rights; without them other users'
and system processes and WMI subscriptions are not visible — then "Scan as administrator" appears.
A full scan takes about a minute. Reports are in `data\audit\` (`latest.json`, `history\`, `ignore.json`;
`sigcache.json` caches verified digital signatures so repeat scans are fast).

**Console** — `modules/audit/Audit.cmd` (elevated, saves the report) or directly:

```bat
powershell -File Audit.ps1                      :: all checks; exit code = number of critical and high findings
powershell -File Audit.ps1 -Area platform       :: one area (platform, windows, hardening, accounts, secrets, devtools, network, processes, threats, software, health, leftovers, gaming)
powershell -File Audit.ps1 -Html report.html    :: the latest report as HTML
powershell -File Audit.ps1 -Schedule 3          :: automatically every 3 days; 0 turns it off
powershell -File Audit.ps1 -Check hvci,uac      :: specific checks
powershell -File Audit.ps1 -Save                :: save as the latest report (full scan only)
powershell -File Audit.ps1 -Ignore guest        :: stop counting a finding; -Unignore brings it back
powershell -File Audit.ps1 -Lang en             :: output language (uk / en; default from settings)
```

**A new check** — an entry in `modules/audit/checks/<area>.ps1` (UTF-8 with BOM):

| Field | Meaning |
|---|---|
| `Id`, `Title` | identifier (used for ignoring) and title |
| `Test` | scriptblock; returns `Ok 'value'`, `Issue <critical\|high\|medium\|low\|info> 'value' 'explanation' @(evidence) @(files)`, `Unknown '…'` or `NotApplicable '…'`; `Limited (…)` marks a result as incomplete without admin rights. The GUI offers to scan the files from the fifth argument with Defender |
| `Explain`, `Pros`, `Cons` | what it is in plain words; pros and cons of turning it on |
| `Fix` | `@{ Recipe = 'Setup recipe'; Open = 'ms-settings:…'; Steps = @('manually…') }` |
| `Admin` | `$true` — the check does not run without admin rights |
| `Prepare` | optional scriptblock run before all `Test` blocks — to start long work in parallel (like winget) |

User-facing text is written as a pair: `(T 'українською' 'in English')`.

Score: each finding takes a percentage of what is left: critical 40% (and the score is capped at 39), high 15%
(capped at 79), medium 6%, low 2%; "info" and ignored findings do not count. This way the score does not drop just because
more checks were added.

### Setup — recipe-based PC setup

A **recipe** is a group of settings for a specific task that can be **checked**, **applied** or **reverted**.
A **profile** is a set of recipes for a broader goal plus steps that cannot be automated.

| Profile | Purpose | Recipes |
|---|---|---|
| `new-pc` | basic setup of a new PC | `pcie-aspm`, `disk-power`, `fast-startup`, `home-network` |
| `stability` | GPU and disk hangs | `pcie-aspm`, `disk-power`, `fast-startup`, `event-logs`, `gpu-stability` |
| `security` | kernel and Windows protection | `hvci`, `lsa-protection`, `driver-blocklist`, `uac-default`, `defender-pua`, `asr-rules`, `network-protection`, `npm-hardening`, `smb1-off`, `rdp-hardening`, `remote-registry-off` |
| `diagnostics` | crash diagnostics | `event-logs`, `diag-tools` |

Recipes outside profiles: `secure-boot` (a step-by-step scenario for turning it on in BIOS), `script-host-off`
(turn off Windows Script Host), `honeyfiles` (bait files, see above), `app-updates` (program updates via winget).
The full list with descriptions: `Setup.cmd -List`.

A **scenario** is a step-by-step guide in a recipe tab ("Enable ping", "ASPM in BIOS"): manual actions, commands with a ▶
button, "if the previous command succeeded / failed" conditions, parameters, restarts.

**GUI** — `modules/setup/SetupGui.exe` (tray item "PC setup…"). Profiles and recipes with a state color on the left, tabs on
the right:
- **Recommended** — current vs desired value, a hint for every setting, "Check / Apply / Revert" buttons, manual steps.
  Checking runs with user rights; UAC is requested only for "Apply" / "Revert".
- **Scenarios** — step cards with a state (○ ✓ ✕ –), command output and a "Why?" explanation; "Run all" goes step by step
  and stops at a manual action, a restart, or an error with no fallback branch. If a step needs admin rights,
  "Restart as administrator" appears at the top — one UAC for the whole session.
- Scenario **progress** (states, output, parameters) is kept in `data\setup\progress.json`. A restart step saves progress,
  adds a one-time GUI launch after sign-in (HKCU `RunOnce`) and restarts the PC (or straight into BIOS/UEFI);
  after startup the window opens on the next step. A restart is counted as done automatically once triggered.

**Console** — `modules/setup/Setup.cmd` (no arguments shows a menu):

```bat
Setup.cmd -List
Setup.cmd -Recipe disk-power            :: check only, changes nothing
Setup.cmd -Recipe disk-power -Apply     :: old values are saved in data\setup\ before the change
Setup.cmd -Recipe disk-power -Revert    :: restores exactly the values from before -Apply
Setup.cmd -ProfileName new-pc -Apply    :: all recipes of a profile
Setup.cmd -Recipe *                     :: audit the PC against all recipes
```

The check exit code = the number of deviations (0 — all as desired, 255 — launch error), so a new PC audit can be scripted.
The GUI calls the same `Setup.ps1` with `-OutFile <json>`: all logic lives in one place, the GUI only shows the result.
`-Apply` and `-Revert` always need admin rights (`Setup.cmd` asks for UAC itself).

Quarantine (for leftovers from the audit): `Setup.cmd -Quarantine` lists sessions, `-Restore <session>` puts one back,
`-Purge <session>` deletes it for good (not earlier than 30 days later).

**A new recipe** — a file `modules/setup/recipes/<name>.ps1` (UTF-8 with BOM) returning a hashtable:

| Field | Meaning |
|---|---|
| `Title`, `Description` | title and description for the list |
| `Items` | settings (types below) |
| `Steps` | steps on the "Recommended" tab (step format below) |
| `Reboot` | `$true` if a restart is needed after applying |
| `Tabs` | scenarios: `@{ Id; Title; Description; Params; Steps }` |

A step is a string (manual action) or a hashtable:

| Field | What it does |
|---|---|
| `Text`, `Hint` | what to do; the "Why?" explanation |
| `Run` | PowerShell command for the ▶ button; output is shown under the step |
| `Expect` | regex: the step succeeds only if the output matches (otherwise only the exit code / errors count) |
| `If` | `'ok'` / `'fail'` — the step applies only if the previous command succeeded / failed; otherwise it is skipped |
| `Open` | what the "Open ↗" button opens (`devmgmt.msc`, `ms-settings:…`, `control.exe /name …`) |
| `Reboot` | `'restart'` or `'firmware'` (straight into BIOS/UEFI) |
| `Admin` | `$true` — the command needs admin rights |
| `Confirm` | confirmation text before running |

Scenario parameters: `Params = @(@{ Name = 'IP'; Title = '…'; Default = '…'; Pattern = 'regex'; Hint = '…' })`.
Write `{IP}` in `Text` and `Run`: the value is substituted into the command as a quoted string, so it cannot be "executed".

Item types (`Kind`):

| Kind | Fields | Value |
|---|---|---|
| `Power` | `Sub`, `Setting` (alias or GUID), `Power` = `AC`/`DC` | index/number in the active power plan |
| `FirewallRule` | `Name` — **not** `DisplayName`, which is localized | `'True'` / `'False'` |
| `Registry` | `Path`, `Name`, `Type` (default `DWord`) | data or `'<absent>'` (revert deletes the value) |
| `Custom` | `Get = { ... }`, `Set = { param($value) ... }` | anything that serializes to JSON |

Each item has an `Id` (the backup is matched by it), `Title`, `Desired`, `Hint` (explanation in the GUI) and optionally
`Labels = @{ 0 = '…' }` for displaying values.

**A new profile** — `modules/setup/profiles/<name>.ps1`: `@{ Title; Description; Recipes = @('…'); Steps }`.
Examples are in `recipes/` and `profiles/`.

## Language

The UI, audit, Setup recipes, reports and installer are available in Ukrainian and English.
"Settings → Language": **System** (Ukrainian if Windows is in Ukrainian, otherwise English), **Українська**, **English**;
after a change the app offers to restart. The value is stored in `data\settings.ini` (`Language=system|uk|en`).
Scripts read it from there too, or take `-Lang uk|en` (`Audit.ps1 -Lang en`, `Setup.ps1 -Lang en`, `DeadPixel.ps1 -Lang en`).
New script text is written as a pair: `T 'українською' 'in English'` (`modules/common/Lang.ps1`); in C# — `L.T("…", "…")`.

## Building

```bat
build.cmd
```

The "dead pixel" icon: the source mark is `assets/deadpixel.svg`; the Windows ICO files contain sizes 16–256 px.
After changing geometry or colors in `assets/Build-Icons.ps1`, regenerate the icons with
`powershell.exe -NoProfile -ExecutionPolicy Bypass -File assets/Build-Icons.ps1` and run `build.cmd`.
In the tray, an orange pixel means normal state, yellow a warning, red a new unseen failure.
Frames 16–64 px are stored as 32-bit BMP, 128/256 as PNG: `System.Drawing.Icon` in .NET Framework renders PNG frames as noise.

**Shortcuts** — "Settings → Desktop shortcut / Start menu shortcut" or `DeadPixel.exe --shortcuts` (both at once).
A shortcut opens the panel; if DEADPIXEL is already running, a second launch just shows it in the running instance.

## Releases

Ready-made builds are on the [Releases](https://github.com/SamuiRo/DEADPIXEL/releases) page: the installer
`DEADPIXEL-X.Y.Z-setup.exe` (per user, no admin rights) or `DEADPIXEL-X.Y.Z-portable.zip`.

How to release a new version:
1. Change the number in `VERSION` and describe the changes in `CHANGELOG.md` under `## [X.Y.Z] - date`.
2. Commit, tag and push: `git tag vX.Y.Z` → `git push` → `git push --tags`.
3. GitHub Actions (`.github/workflows/build.yml`) builds the exe, installer, zip and `SHA256SUMS.txt` and publishes a release
   with the text from `CHANGELOG.md`. If the tag does not match `VERSION`, no release is created.

The same package locally: `powershell -NoProfile -File tools\Package.ps1` → `dist\`
(the installer only if [Inno Setup 6](https://jrsoftware.org/isinfo.php) is installed, otherwise just the zip).
Every commit to `master` and every GitHub PR is also built and script syntax is checked (PowerShell and
`linux/audit.sh`).

## Requirements

- Windows 10 1607+ or Windows 11 (.NET Framework 4.6+ is already part of the system).
- GPU data — NVIDIA only (via `nvidia-smi`); without it the app records CPU only.
- CPU temperature — if LibreHardwareMonitor is running.
- Dump analysis — WinDbg (`winget install Microsoft.WinDbg`); a button in the app installs it.

## Command-line switches

`--show` opens the panel, `--settings` the settings, `--page=Диски` a specific tab (the internal tab key; with the English UI the caption works too: `--page=Disks`).
`--shortcuts` creates shortcuts on the desktop and in the Start menu.
`--remove-traces` silently removes traces outside the program folder (autostart, shortcuts, audit schedule).
Internal (launched by the app itself with UAC): `--analyze <dump>`, `--smart`, `--copydumps <dir>`;
`--honey <bait> <program> <PID>` — the bait-file alert handler (started by the scheduled task).

## Uninstalling

- **Installer** — Windows "Apps" or "Settings → Remove DEADPIXEL…": the uninstaller removes the program, autostart,
  shortcuts and the audit schedule, and asks about collected data.
- **Portable** — "Settings → Remove DEADPIXEL…" (or `DeadPixel.exe --remove-traces`): removes autostart, shortcuts,
  the scheduled tasks and the bait files and asks about data; after that only the program folder is left to delete.
- Entries of another DEADPIXEL copy (in a different folder) are left alone. Changes made by Setup recipes are Windows
  settings and stay: revert them in "PC setup" before uninstalling if you want to.
- The quarantine goes with the data: if it holds something you may still need, restore it first.

## Data and privacy

Everything the app collects lives in `data/` next to the exe (or in `%LOCALAPPDATA%\DeadPixel` if that folder is not
writable), reports in `reports/`. Both folders are in `.gitignore`: they contain your program names, disk serial numbers
and PC name. Nothing is sent over the network, except downloading Microsoft symbols during dump analysis and the winget
update check in the audit. The audit reads only names and addresses (of sites, files, variables) — passwords, tokens
and keys never reach the report.
