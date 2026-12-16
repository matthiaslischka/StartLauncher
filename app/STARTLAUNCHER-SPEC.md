# STARTLAUNCHER — Implementation Specification

Version 1.1 of the SRS · Windows desktop application · 2026-11-16

This document replaces the original SRS v1.0. It records every product and technical decision made during the design review, so an implementer can start without any other context. Where this document and the original SRS disagree, **this document wins**. Section 13 lists every decision together with its reasoning. Read it before changing anything that looks odd.

---

## 1. Product in one paragraph

STARTLAUNCHER is a small Windows desktop app (WPF, .NET 10) for defining named shortcuts: URLs, applications, files, folders, and CMD or PowerShell scripts. For each enabled shortcut it generates a `.lnk` file in the current user's Start Menu. The user presses <kbd>Win</kbd>, types a name such as `taskboard`, presses <kbd>Enter</kbd>, and Windows runs the action. STARTLAUNCHER is **never running in the background**. The generated files work by themselves. All shortcut definitions are kept in one JSON file, `startlauncher.json` (the **library**), which the user may move into a synced folder (Dropbox, OneDrive, …) so several PCs share the same shortcuts.

**Target user:** developers and power users who want a launcher without a resident process. Simple URL, folder and app shortcuts must still be usable without any scripting knowledge.

## 2. Glossary

| Term | Meaning |
|---|---|
| **Library** | The file `startlauncher.json`. It is the single source of truth for all shortcut definitions, icons included. Its location is configurable. |
| **Shortcut** | One entry in the library. It has a stable `id` (GUID) that does not depend on its display `name`. |
| **Generated artifacts** | Everything derived from the library on this machine: `.lnk` files, script files and `.ico` files. They are never edited by hand and are always reproducible from the library. |
| **Owned folders** | The three folders that hold generated artifacts (§5.2). STARTLAUNCHER owns them completely and deletes anything in them it did not generate. |
| **Regenerate** | The idempotent operation that makes the owned folders match the library exactly (§7). |
| **Local data** | Per-machine files that are never synced: `settings.json`, `backups\`, `license.json` and the owned folders. |

## 3. Scope of version 1.0

### In scope
- Create, view, edit, duplicate, delete, enable/disable, search/filter, test-run shortcuts.
- Shortcut types: `url`, `application`, `file`, `folder`, `script` (with `shell` = `cmd` or `powershell`).
- Custom icons (`.ico`, `.png`, or extracted from an `.exe`/`.dll`).
- Generation of Start Menu `.lnk` files and script files, plus cleanup.
- A configurable library location (for syncing), with a file watcher while the GUI is open.
- Import and export (the same file format as the library).
- A settings page with only: library location, theme, license, about/version, and a "Regenerate now" button.
- Honor-system licensing: display a license file and link to a purchase page.
- Per-user installer (Inno Setup), GitHub Releases, winget.

### Explicitly out of scope for 1.0
- **Execution logging of any kind.** Original FR-09 is dropped entirely: no execution logs, no regeneration logs.
- **Hidden** window mode. Only *normal* and *minimized* are supported.
- Storing secrets or credentials.
- Global default settings such as default shell, default working directory or default browser. Every shortcut stores all of its own values.
- A review or quarantine step for imported shortcuts. Imports are enabled like any other shortcut.
- Any background process, service, tray icon, logon task or autostart entry.
- Microsoft Store / MSIX packaging.
- Per-device overrides of paths or enabled state.
- Asking for input at launch time (arguments are fixed per shortcut).
- Cloud sync built into the app (the user's own sync tool handles it), user accounts, telemetry, AI features, a custom launcher UI, a marketplace, enterprise policy.

### Deferred to 1.1
Templates (FR-08), the Bash shell (Git Bash / WSL). The update check shipped in 2.1 (§10.6).

### Deferred to P2
Workflows (several actions per entry), secrets via Windows Credential Manager, volume licensing.

## 4. Technology

| Concern | Choice |
|---|---|
| Language / runtime | C#, .NET 10 (LTS) |
| UI | WPF, MVVM (CommunityToolkit.Mvvm recommended) |
| JSON | System.Text.Json |
| `.lnk` creation and reading | Shell COM interop: `IShellLinkW`, `IPersistFile`, `IShellLinkDataList` |
| Process start (Test) | `System.Diagnostics.Process` |
| Tests | xUnit |
| CI | GitHub Actions (build, test, publish, installer, SHA-256 checksums) |
| Packaging | **Self-contained, single-file, win-x64** publish, wrapped by Inno Setup |
| Distribution | GitHub Releases + winget. **No Microsoft Store, no MSIX** (§13, D3). |
| OS | Windows 10 and 11, x64 |

### Suggested solution layout (NFR-10: modular)

```
src/
  StartLauncher.Core/        net10.0, no Windows/WPF deps
    Model/                   Library, Shortcut types, enums
    Serialization/           JSON read/write, schema version handling, unknown-field round-trip
    Validation/              name rules, per-type field rules
    Library/                 LibraryStore (load, save with merge, backups), Import/Export
    Generation/              pure "plan" builder: Library -> desired set of artifacts
  StartLauncher.Windows/     net10.0-windows
    ShellLink/               COM interop: write/read .lnk, RunAs flag
    Icons/                   PNG <-> ICO, extract icon from exe/dll
    AppsFolder/              enumerate shell:AppsFolder display names
    Regenerator/             applies a plan to disk (diff, write changed, delete extras)
    Launching/               Test-run logic, pwsh detection
  StartLauncher.App/         WPF exe (net10.0-windows), MVVM, single-instance, watcher
tests/
  StartLauncher.Core.Tests/
  StartLauncher.Windows.Tests/   integration tests against temp directories
installer/
  startlauncher.iss
```

All filesystem roots (Start Menu folder, local data folder) must be injectable so integration tests can run against temp directories.

## 5. Files and folders

### 5.1 Local data folder (per machine, never synced)

```
%LOCALAPPDATA%\STARTLAUNCHER\
├── settings.json          local settings (library path, theme)
├── startlauncher.json     the library, at this DEFAULT location only (may be moved, see §8)
├── license.json           optional, imported commercial license file
├── backups\               rolling copies of the library before each save (last 20)
├── scripts\               OWNED: generated <id>.cmd / <id>.ps1
└── icons\                 OWNED: generated <id>.ico, plus bundled defaults such as _url.ico
```

### 5.2 Owned folders

1. `%APPDATA%\Microsoft\Windows\Start Menu\Programs\STARTLAUNCHER\` (generated `.lnk` files)
2. `%LOCALAPPDATA%\STARTLAUNCHER\scripts\`
3. `%LOCALAPPDATA%\STARTLAUNCHER\icons\`

Anything in these folders that the current library does not produce is **deleted** during regeneration, subfolders and unknown files included. Document this to users: "Do not put your own files in these folders."

The app's own Start Menu entry is created by the installer as `...\Start Menu\Programs\STARTLAUNCHER.lnk`, a file *next to* the owned folder and not inside it, so regeneration never deletes it.

### 5.3 Install folder

`%LOCALAPPDATA%\Programs\STARTLAUNCHER\` holds binaries only. Generated artifacts never reference the install folder, so upgrades cannot break shortcuts. The one exception is that the uninstaller removes them on purpose (§11).

### 5.4 `settings.json`

```json
{
  "schemaVersion": 1,
  "libraryPath": "C:\\Users\\me\\Dropbox\\STARTLAUNCHER\\startlauncher.json",
  "theme": "system"
}
```
- `libraryPath`: absolute path to the library file. If it is missing or null, use the default `%LOCALAPPDATA%\STARTLAUNCHER\startlauncher.json`.
- `theme`: `system` | `light` | `dark`.
- `checkForUpdates` (§10.6) and `collapsedGroups`: ids of the groups collapsed in the main list on this machine (§6.7). Collapsing is a view preference and is never synced.
- Nothing else. There are deliberately **no default values for shortcuts** (§13, D14).

## 6. The library: `startlauncher.json`

### 6.1 Format

- One UTF-8 JSON file, without BOM, indented and human-readable. The file name is always `startlauncher.json`.
- Icons are **embedded as base64 PNG**, so the single file is self-contained and syncs as one unit.
- The library contains no machine-specific state.
- **Every shortcut stores every field explicitly.** The UI fills in sensible initial values when a shortcut is created, but they are written out, never inherited.

### 6.2 Schema (version 2)

Version 2 adds the root `layout` array (§6.7); the shortcut fields are unchanged from version 1. The example omits the layout (on load, shortcuts the layout does not mention are listed in `shortcuts` order).

```json
{
  "schemaVersion": 2,
  "shortcuts": [
    {
      "id": "6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21",
      "name": "Taskboard",
      "type": "url",
      "enabled": true,
      "icon": null,
      "url": "https://example.com/board",
      "browserPath": null,
      "browserArguments": ""
    },
    {
      "id": "b2d0...",
      "name": "Code Repo",
      "type": "application",
      "enabled": true,
      "icon": { "png": "iVBORw0KGgo..." },
      "path": "%LOCALAPPDATA%\\Programs\\Microsoft VS Code\\Code.exe",
      "arguments": "\"%USERPROFILE%\\src\\repo\"",
      "workingDirectory": "%USERPROFILE%\\src\\repo",
      "windowStyle": "normal",
      "runAsAdmin": false
    },
    {
      "id": "c3e1...",
      "name": "Budget",
      "type": "file",
      "enabled": true,
      "icon": null,
      "path": "%USERPROFILE%\\Documents\\budget.xlsx"
    },
    {
      "id": "d4f2...",
      "name": "Downloads",
      "type": "folder",
      "enabled": true,
      "icon": null,
      "path": "%USERPROFILE%\\Downloads"
    },
    {
      "id": "e5a3...",
      "name": "pull repo",
      "type": "script",
      "enabled": true,
      "icon": null,
      "shell": "cmd",
      "powershellEdition": null,
      "content": "git pull\r\ngit status",
      "arguments": "",
      "workingDirectory": "%USERPROFILE%\\src\\repo",
      "environment": { "GIT_TERMINAL_PROMPT": "0" },
      "windowStyle": "normal",
      "keepOpen": true,
      "runAsAdmin": false,
      "loadProfile": false
    }
  ]
}
```

### 6.3 Field reference

Common fields (all types):

| Field | Type | Rules |
|---|---|---|
| `id` | string (GUID, `D` format, lowercase) | Immutable, unique. Used for every generated file name except the `.lnk`. |
| `name` | string | See §6.4. It becomes the `.lnk` file name and is what Windows Search matches. |
| `type` | `url` \| `application` \| `file` \| `folder` \| `script` | Discriminator. |
| `enabled` | bool | Disabled shortcuts generate **nothing**. |
| `icon` | `null` \| `{ "png": "<base64>" }` | `null` means the default icon (§7.5). Stored PNG is normalized to 256×256. |

Type-specific fields:

| Type | Fields |
|---|---|
| `url` | `url` (absolute URI; any scheme allowed: `https:`, `mailto:`, `vscode:` …), `browserPath` (`null` means default browser, otherwise the path to a browser exe), `browserArguments` (string, used only when `browserPath` is set, inserted before the URL) |
| `application` | `path` (exe), `arguments` (string, fixed), `workingDirectory` (string or null), `windowStyle` (`normal` \| `minimized`), `runAsAdmin` (bool) |
| `file` | `path` |
| `folder` | `path` |
| `script` | `shell` (`cmd` \| `powershell`), `powershellEdition` (`auto` \| `pwsh` \| `windows`; `null` when `shell` = `cmd`), `content` (multi-line string, written verbatim), `arguments` (fixed string passed to the script), `workingDirectory` (string or null), `environment` (object string→string), `windowStyle` (`normal` \| `minimized`), `keepOpen` (bool), `runAsAdmin` (bool), `loadProfile` (bool, PowerShell only; `false` for cmd) |

Paths and working directories may contain `%ENV%` variables. They are **expanded at generation time on each machine**, using `Environment.ExpandEnvironmentVariables`. The editor shows a hint encouraging `%USERPROFILE%`-style paths so a synced library works on several PCs. Script `content` is **never** expanded by STARTLAUNCHER; the shell does that.

### 6.4 Name rules (validation errors block saving)

- Trimmed, 1–64 characters, Unicode allowed.
- Must be a valid Windows file name: none of `\ / : * ? " < > |` or control characters, must not end with `.` or space, and must not be a reserved device name (`CON`, `PRN`, `AUX`, `NUL`, `COM1`–`COM9`, `LPT1`–`LPT9`, with or without an extension).
- Must not be `STARTLAUNCHER` (case-insensitive), because that name collides with the app's own entry.
- **Unique among all shortcuts in the library, disabled ones included, case-insensitive** (`StringComparer.OrdinalIgnoreCase` after Unicode normalization to NFC). On a conflict, show a validation error and do not overwrite.
- **Warning only (saving still allowed):** the name equals an existing Windows Start entry, or one starts with the other, case-insensitive. Text: "Windows Search may pick another result." The source list is the display names from `shell:AppsFolder` (Shell COM `Shell.Application` → `NameSpace("shell:AppsFolder")`), excluding STARTLAUNCHER's own items. It is enumerated once in the background at app start and cached for the session.

### 6.5 Other validation

- `url`: must parse as an absolute URI.
- `path` fields: non-empty. A path that does **not exist** is not an error. The shortcut is still saved and generated (so it fails visibly when launched), and the list shows a ⚠ "path not found on this device" marker. Check after env-var expansion.
- `script.content`: may be empty (warning).
- `environment` keys: non-empty, no `=`, unique case-insensitive.

### 6.6 Schema versioning and forward compatibility

- `schemaVersion` is an integer; 1.0 writes `1`.
- **Older library opened by newer app:** migrate in memory step by step (`v1→v2→…`). On the next save, write the new version after taking a backup.
- **Newer library opened by older app** (common with sync: device A has a newer version than device B):
  - Open the library **read-only**. Editing is disabled and a banner says "This library was created by a newer STARTLAUNCHER. Update to edit."
  - Still regenerate every shortcut whose type and fields the app understands. Skip the ones it doesn't understand.
  - Never write the file.
- **Unknown data is always preserved:**
  - Unknown properties on the root and on each shortcut are captured with `[JsonExtensionData]` and written back unchanged.
  - Shortcuts with an unknown `type` are kept as raw `JsonElement`, written back unchanged, skipped for generation, and shown in the list as "unsupported type".
  - Implementation hint: deserialize `shortcuts` as `JsonElement[]` and map each one manually by `type`, rather than using built-in polymorphism that throws on unknown discriminators.

### 6.7 Layout: manual order and groups (since 2.2, schema version 2)

The root property `layout` defines the order of the main list and the groups:

```json
"layout": [
  { "shortcut": "6f1c2a0e-4b7d-4a52-9d4e-0c1f9a7b3e21" },
  { "group": "0b9e…", "name": "oebb", "shortcuts": ["a1…", "b2…"] },
  { "shortcut": "c3…" }
]
```

- Top-level entries are ungrouped shortcuts and groups, mixed freely. Groups are **one level** deep.
- The order is manual only; there is no "sorted by name" view. **Sort A–Z** (whole list, or one group from its header) rewrites the order once, after a confirmation.
- **Start Menu name:** a grouped shortcut's `.lnk` is named `<name> <group>` (one space, both as typed): `taskboard` in group `oebb` appears as `taskboard oebb`. Ungrouped shortcuts keep their plain name. The group name is always added; to avoid it, keep the shortcut ungrouped. Windows Search matches the start of each word, so `taskboard` finds every group's taskboard and `oebb` finds the whole group.
- **Group names:** the same character rules as shortcut names (§6.4), 1–32 characters, unique among groups case-insensitive. Empty groups are allowed.
- **Uniqueness** (§6.4) is checked on the Start Menu name: `taskboard` may exist in both `oebb` and `acme`, but an ungrouped `taskboard oebb` clashes with `taskboard` in `oebb`. The reserved names and the Windows-entry warning apply to the full name. A drag, "Move to group", group rename or import that would create a clash is refused, and the message names both shortcuts.
- Moving a shortcut into or out of a group, or renaming a group, renames the affected Start Menu entries on the next save, without a confirmation.
- **Consistency on load:** references to missing shortcuts and repeated references are dropped; shortcuts the layout does not mention are appended to the end of the top level in `shortcuts` order. `shortcuts` itself stays a flat array.
- **Migration v1 → v2:** the layout is created with every shortcut ungrouped, sorted A–Z by name the way 2.1 listed them. No Start Menu name changes on upgrade.
- **Older apps:** a 2.1 app opens a version 2 library read-only (§6.6) and keeps generating the plain names (no group suffix; of two equal plain names only one) until that PC is updated. This is accepted.
- **Edits from two devices:** order and grouping are one unit and the last save wins, with the notice "The order or groups were also changed on another device; your order was kept." Shortcut contents are still merged per shortcut (§8.2).
- **Placement:** **New** and templates add to the end of the top level. **Duplicate** places the copy directly after the original, in the same group.

## 7. Generation ("regenerate")

### 7.1 When it runs

1. When the GUI starts, after the library is loaded successfully.
2. After every successful save.
3. When the file watcher detects an external change to the library (§8.3).
4. When the user clicks "Regenerate now" in settings.
5. Headless through `STARTLAUNCHER.exe --regenerate` (no window, exit code 0 or 1). It is used **only by the installer** after an install or upgrade, never on a schedule.

There is **no** logon task, Run key or tray process. Changes synced from another device reach this machine's Start Menu only when STARTLAUNCHER is next opened here. This is a known and accepted limitation; document it in the user docs.

### 7.2 Safety rule

**Never regenerate from a library that is missing, unreadable or unparseable.** In that case nothing in the owned folders is touched (§8.4). A library that loads fine but has zero shortcuts *is* valid and empties the owned folders.

### 7.3 Algorithm

Regeneration must be idempotent, fast (well under a second for hundreds of shortcuts) and keep no state between runs, so there is no manifest file. It works like this:

1. **Plan, pure code in Core:** from the enabled, supported shortcuts, build the desired set of artifacts in memory:
   - `Programs\STARTLAUNCHER\<name>.lnk` with a *link descriptor* (target, arguments, working directory, icon location + index, show command, run-as-admin flag).
   - `scripts\<id>.cmd` or `scripts\<id>.ps1` with exact bytes.
   - `icons\<id>.ico` with exact bytes, for shortcuts with a custom icon, plus `icons\_url.ico` if any URL shortcut uses the default icon.
2. **Apply, in the Windows layer:**
   - Scripts and icons: if the file exists and its bytes are equal, skip it. Otherwise write it to a temp file in the same folder and move it over the existing file.
   - `.lnk` files: if the file exists, **read it through `IShellLinkW` and compare the descriptor fields**, not the bytes, because `.lnk` binaries contain target timestamps that change without our involvement. Equal means skip, different means rewrite.
   - **Case-only renames** (`taskboard` → `Taskboard`): NTFS lookups ignore case, so explicitly compare the on-disk file name case and rename when it differs.
   - Delete every file and subfolder in the three owned folders that is not in the desired set.
   - Write scripts and icons **before** the `.lnk` files that reference them.
3. Skipping unchanged files is required. It keeps Start and taskbar **pins** and Windows Search's index stable for shortcuts that did not change. Renaming a shortcut necessarily creates a new `.lnk` file, so a pin on that shortcut is lost; this is acceptable.
4. If an individual artifact fails (file locked, for example), continue with the rest, then report "Regenerated with N errors" plus the details in the UI. Headless mode returns exit code 1. Do not write to any log file.

### 7.4 `.lnk` mapping per type

`ShowCmd`: `normal` → `SW_SHOWNORMAL (1)`, `minimized` → `SW_SHOWMINNOACTIVE (7)`.
Run as admin: set `SLDF_RUNAS_USER (0x00002000)` through `IShellLinkDataList`. Windows shows a UAC prompt on every launch. STARTLAUNCHER itself never runs elevated and never elevates anything automatically.

| Type | Target | Arguments | Working dir | Default icon |
|---|---|---|---|---|
| `url`, default browser | `%SystemRoot%\explorer.exe` (expanded) | `"<url>"` | — | `icons\_url.ico` (bundled globe, written by regen) |
| `url`, chosen browser | `<browserPath>` | `<browserArguments> "<url>"` | — | browser's exe icon |
| `application` | `<path>` | `<arguments>` | `<workingDirectory>` | target's own icon (leave IconLocation empty) |
| `file` | `<path>` | — | parent folder | shell default for the file type |
| `folder` | `<path>` (Explorer opens it) | — | — | shell folder icon |
| `script` / `cmd` | `%SystemRoot%\System32\cmd.exe` | `/d /c ""<scripts>\<id>.cmd" <arguments>"` (or `/k` if `keepOpen`) | `<workingDirectory>` or the user profile | cmd.exe icon |
| `script` / `powershell` | resolved PowerShell exe (§7.6) | `-NoLogo [-NoProfile] -ExecutionPolicy Bypass [-NoExit] -File "<scripts>\<id>.ps1" <arguments>` | same | pwsh/powershell icon |

`-NoProfile` is added unless `loadProfile` is true. `-NoExit` is added if `keepOpen` is true. A custom `icon` always overrides the default and is referenced as `icons\<id>.ico,0`.

A console window flashing up for script shortcuts is **accepted**. Do not add a VBS, `wscript` or `conhost --headless` shim.

`-ExecutionPolicy Bypass` affects only that process. Never change the machine or user execution policy.

### 7.5 Icons

- Accepted inputs in the editor: `.ico` (use its largest image), `.png`, or **extract from `.exe`/`.dll`** (let the user pick an icon index if there are several).
- Every input is normalized to a **256×256 PNG** and stored base64 in the library.
- Generation converts the PNG to a multi-resolution `.ico` (16, 24, 32, 48, 256; PNG-compressed entries are fine on Windows 10+) at `icons\<id>.ico`. Conversion must be deterministic (same input → same bytes) so the byte comparison in §7.3 works.

### 7.6 PowerShell resolution (generation time, per machine)

- `pwsh`: look for `pwsh.exe` in `%ProgramFiles%\PowerShell\7\` first, then on `PATH`. If it isn't found, the shortcut is still generated using Windows PowerShell and gets a ⚠ "pwsh not found, using Windows PowerShell".
- `windows`: `%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe`.
- `auto` (the initial value for new PowerShell shortcuts): pwsh if found, otherwise Windows PowerShell.

### 7.7 Generated script files

Scripts are written **verbatim**. STARTLAUNCHER does not escape or rewrite the user's content. The editor shows a hint: "This is the content of a .cmd batch file (use %%i in FOR loops)" or "…a .ps1 file".

**CMD (`scripts\<id>.cmd`)**: UTF-8 **without BOM**, **CRLF** line endings everywhere (normalize the user content's line endings to CRLF; LF-only batch files break labels).

```bat
@echo off
chcp 65001 >nul
cd /d "<expanded workingDirectory>"
set "KEY=VALUE"
<user content verbatim>
```
- The `cd` line is present only if `workingDirectory` is set.
- Environment values: escape `%` as `%%` (in the header only; user content is never touched).
- `chcp 65001` must come before any non-ASCII line.

**PowerShell (`scripts\<id>.ps1`)**: UTF-8 **with BOM** (required for Windows PowerShell 5.1 to read Unicode), CRLF line endings.

```powershell
Set-Location -LiteralPath '<expanded workingDirectory>'
$env:KEY = 'VALUE'
<user content verbatim>
```
- Single-quoted strings, with `'` escaped as `''`.
- The `Set-Location` line is present only if `workingDirectory` is set.

The script exit code is whatever the shell returns. Paths with spaces and Unicode must work everywhere (always quote).

## 8. Library location and synchronization

### 8.1 Changing the location (Settings → Library location → Change…)

The user picks a **folder**; the file name is always `startlauncher.json`.
- **The target has no `startlauncher.json`:** move the library there. Write it atomically to the target, re-read and verify the hash, update `settings.json`, then delete the old file. Regenerate.
- **The target already has a `startlauncher.json`** (typically when setting up a second device), so ask:
  - **"Use the library found there"** (the default): back up the current local library to `backups\`, switch `settings.json` to the target, regenerate.
  - **"Merge this device's shortcuts into it"**: switch to the target, then run the import flow (§9.2) with the previous library as the import source.
- The settings page also offers "Open folder" and shows the current path.

### 8.2 Saving (atomic, with merge)

Each user action is one *edit*: create, update, delete, enable/disable or duplicate one shortcut, or apply an import batch.

1. When loading, keep `baseHash` (SHA-256 of the file bytes) and the parsed `base` snapshot.
2. On save:
   1. Re-read the file. If its hash equals `baseHash`, apply the edit to the in-memory library.
   2. If the hash differs (another device or a manual edit changed it), parse the disk version and **re-apply only this edit by shortcut `id`** onto it:
      - create: add it. If its name now conflicts, show a validation error and do not save.
      - update: replace the shortcut with that id. **Local wins.** If the disk copy of that shortcut differed from `base`, show a one-line notice: "'X' was also changed on another device; your version was kept."
      - delete: remove it if it is present.
   3. **Back up** the current file to `backups\startlauncher-yyyyMMdd-HHmmss-fff.json` (local data folder, never next to the synced library). Keep the newest 20.
   4. Serialize, write to `startlauncher.json.tmp` in the **same folder** as the library, flush to disk, then `File.Replace(tmp, target, null)` (or `File.Move` if the target doesn't exist).
   5. Update `baseHash` and `base`, refresh the UI, regenerate.
3. Ignore Dropbox/OneDrive conflict files (`startlauncher (… conflicted copy …).json`, `startlauncher-<PC>.json` and similar). Only the exact file name `startlauncher.json` is the library.
4. A failed write must never corrupt the existing file (NFR-07). The temp-and-replace pattern guarantees that.

### 8.3 File watcher (only while the GUI is open)

- A `FileSystemWatcher` on the library's directory, filtered to `startlauncher.json`, catching changes, creations and renames *to* that name.
- Debounce 500 ms after the last event.
- Read with retry: 3 attempts, 200 ms apart, on sharing violations.
- Hash the content. If it equals `baseHash` (which includes our own saves), do nothing.
- Otherwise reload, refresh the list and regenerate. If an edit form is open, keep the user's unsaved input; the merge in §8.2 handles it on save.
- If reading still fails after retries, or the content doesn't parse, keep the current state and show a non-blocking banner. Do not regenerate.

### 8.4 Library unreachable or invalid

This covers a missing file or path (sync client not running, drive not mounted), a file locked for too long, invalid JSON, and a failed schema validation.

- **Do not regenerate. Do not touch the owned folders.** Existing Start Menu entries keep working.
- The GUI shows a blocking state: "Library not found / invalid at `<path>`" with **Retry**, **Choose another location…**, **Restore from backup…** (lists `backups\`), and **Create a new empty library here** (explicit only, never automatic).
- `--regenerate` exits with code 1 and does nothing.
- **First run** (no `settings.json` and no default library file): create an empty library at the default location silently. This is the only case where a library is created automatically.

## 9. Import and export

The library file *is* the exchange format. There is no separate export format.

### 9.1 Export
- "Export…" writes a `startlauncher.json`-format file (any file name the user picks) containing all shortcuts or the selected ones, icons included, at the current `schemaVersion`.
- The layout (§6.7) is exported too. Exporting a selection keeps the groups its shortcuts are in and drops empty groups. With a group header selected, Export offers "The group '<name>'": that group with all its shortcuts.

### 9.2 Import
- The user picks a file. It is validated like a library (schema version handling as in §6.6; a newer schema is rejected with "Update STARTLAUNCHER to import this file").
- For each incoming shortcut:
  - If its `id` already exists in the library but with a different name, give it a **new id**.
  - **Name conflict** (case-insensitive, on the Start Menu name, §6.7): ask **Skip**, **Rename** (`Name (2)`, `Name (3)`, … the first free one), or **Replace** (overwrite the existing shortcut's content, keeping the *existing* id). Offer "Apply to all remaining conflicts".
  - Invalid entries are listed and skipped, and the rest are still imported.
- **Groups:** an imported shortcut keeps its group. A group with a name that already exists (case-insensitive) merges into the existing group, appending to its end. Groups with new names and ungrouped shortcuts are added at the end of the top level. A **replaced** shortcut keeps its current name, position and group. A version 1 file (no groups) is appended in A–Z order.
- Imported shortcuts keep their `enabled` value and are **active immediately**. There is no review or quarantine step (§13, D11).
- Paths missing on this device are imported unchanged and flagged ⚠ (§6.5). There is no path remapping UI.
- The whole import is one edit (§8.2) and is saved atomically.

## 10. User interface (WPF)

Single instance: a named mutex. A second launch activates the first window and exits.

### 10.1 Main window
- A list of all shortcuts in the manual order with group headers (§6.7). A group header shows a chevron, the name, the count (e.g. `7 (2 disabled)`) and the hint `Start Menu: ‹name› <group>`; each group is drawn as one tinted box: the header is its top edge (slightly stronger tint), the members are indented inside it, and a gap follows the box. A collapsed group is a closed box with just the header; an expanded empty group shows a dashed "Drag shortcuts here" drop area. All groups use the same neutral tint, following the theme. While dragging, a drop line inside a group is indented into its box; a top-level drop line is full width. Each shortcut row shows the icon, name, type, a target summary (URL, path, or the first line of the script), an enabled toggle, and markers (⚠ path not found, ⚠ pwsh missing, "unsupported type", "disabled").
- A search box that filters by name, Start Menu name and target (<kbd>Ctrl</kbd>+<kbd>F</kbd>). Only groups with matches are shown, expanded; a group whose name matches shows all its shortcuts.
- **Order and groups:**
  - Drag and drop: dropping between rows inserts there; dropping onto a group header (below its top quarter) adds to the end of the group; groups can be dragged to reorder them; one item at a time. Dragging is off while a search is active.
  - Keyboard: <kbd>Alt</kbd>+<kbd>↑</kbd>/<kbd>↓</kbd> move the selected row. A shortcut enters an expanded group next to it and leaves a group at its edges; it skips over a collapsed group.
  - Context menu of a shortcut: Edit, Duplicate, Test, **Move to group ▸** (every group and "(none)"), Move up/down, Delete.
  - **New group** (toolbar) creates a group at the end. Rename with <kbd>F2</kbd>, a double-click on the header or the context menu. **Delete group** keeps its shortcuts in place at the top level and asks for no confirmation. Groups collapse/expand with the chevron, <kbd>Space</kbd>/<kbd>Enter</kbd> or <kbd>←</kbd>/<kbd>→</kbd>; the collapsed state is stored per machine.
  - **Sort A–Z** (toolbar): the top level by name (groups and shortcuts mixed) and inside every group; asks first. "Sort this group A–Z" on a group header.
- Actions: **New** (<kbd>Ctrl</kbd>+<kbd>N</kbd>), **Edit** (<kbd>Enter</kbd> / double-click), **Duplicate** (creates `"<Name> (copy)"`, `"<Name> (copy 2)"`, … with a new id), **Delete** (<kbd>Del</kbd>, with a confirmation dialog), **Test** (<kbd>F5</kbd>), **Enable/Disable**.
- A non-blocking status area / toasts showing the results of save, regenerate, test and import (success or error with details).
- Read-only mode banner (§6.6) and unreachable-library state (§8.4).

### 10.2 Editor (dialog or side panel)
- Name, with live validation (errors in red; the external-conflict warning in amber). The header shows the Start Menu name, for grouped shortcuts with the group name appended.
- A type selector (URL, Application, File, Folder, Script). Switching type shows that type's fields.
- File and folder pickers for paths, an exe picker for application and browser.
- Icon: preview, "Choose file…", "Extract from exe…", "Reset to default".
- Script: shell selector (CMD / PowerShell), PowerShell edition (Auto / pwsh / Windows PowerShell), a **multi-line monospace editor** (tabs allowed; AvalonEdit with basic syntax highlighting is optional), the verbatim-semantics hint, arguments, working directory, environment variables (a key/value grid), window style (Normal / Minimized), "Keep window open after finish", "Run as administrator", "Load PowerShell profile".
- Application: arguments, working directory, window style, run as admin.
- URL: URL, browser (Default / choose exe) and browser arguments.
- Save / Cancel. Save is disabled while there are validation errors.

### 10.3 Test run
- `script`: start the same executable and arguments that the `.lnk` uses, through `Process` with `UseShellExecute = true` (so it opens its own console, visible), and `Verb = "runas"` if `runAsAdmin`. Wait asynchronously and show "Finished (exit code 0)" or "Failed (exit code N)". If the shell exe is missing or the start fails, show the error message.
- Other types: `ShellExecute` the target the same way the `.lnk` would. Show an error if it fails, for example when the path is not found.
- If the shortcut has unsaved changes, Test uses the saved version and says so. Simplest correct option: require saving before testing.

### 10.4 Settings page
- Library location: current path, **Change…** (§8.1), **Open folder**.
- Theme: System / Light / Dark.
- **Regenerate now** button, with the result shown.
- License (§12): status, "Load license file…", "Buy commercial license" link.
- About: version, "Check for updates at startup" (§10.6, on by default), links to the website/docs and release notes.

### 10.5 Accessibility (NFR-11)
Full keyboard navigation, a logical tab order, access keys on buttons, automation names on controls, and correct behavior at 100–200 % display scaling.

### 10.6 Update check
- At startup, unless turned off in the settings, the app makes **one** HTTPS request to the GitHub
  "latest release" API (`api.github.com/repos/matthiaslischka/startlauncher/releases/latest`). It sends
  only a `User-Agent` with the app version; nothing about the user or the library.
- If that release is newer, the main window shows a banner "STARTLAUNCHER x.y.z is available" with
  **Download** (opens the release page in the browser) and a dismiss button. Nothing is downloaded or
  installed by the app itself.
- Drafts and pre-releases are ignored. Offline, rate limits or any error show nothing; the check never
  delays or blocks the app.

## 11. Installation, upgrade, uninstall (Inno Setup)

- Per-user install, `PrivilegesRequired=lowest`, into `%LOCALAPPDATA%\Programs\STARTLAUNCHER\`. No admin needed.
- Creates `...\Start Menu\Programs\STARTLAUNCHER.lnk` for the app itself (outside the owned folder).
- Creates the local data folder if it doesn't exist. Never overwrites `settings.json`, the library or backups.
- **"How will you use STARTLAUNCHER?" page** (§12, honor system): the user must pick personal or commercial use.
  Commercial shows a link to the license page on the website; setup continues either way. The answer is kept
  (Inno "previous data"), so upgrades skip the page. Silent installs (winget) never show it.
- **After install and upgrade:** run `STARTLAUNCHER.exe --regenerate` so artifacts match the new generator version. An unreachable library means it does nothing (§8.4).
- **Uninstall:**
  - **Always** delete the owned folders: `Programs\STARTLAUNCHER\`, `scripts\`, `icons\`. **No STARTLAUNCHER shortcut survives an uninstall.**
  - Also delete the app's own Start Menu entry and the install folder.
  - Ask: **"Keep your shortcut library and settings?"** with the default **Keep**. If the user chooses to remove: delete `settings.json`, `backups\`, `license.json`, and the library **only if it is at the default location inside `%LOCALAPPDATA%\STARTLAUNCHER\`**. **Never delete a library stored elsewhere** (for example in Dropbox, where other devices may use it).
- A reinstall with the data kept regenerates everything from the library.
- x64 only.
- Release artifacts: the installer `.exe`, SHA-256 checksums, and release notes. Sign the code when feasible. Submit a winget manifest.

## 12. Licensing (honor system)

- All features are available to everyone. Personal (private, non-commercial) use is free with no key. Commercial use requires a €19 (proposed) one-time perpetual license.
- **No activation, no online check, no feature gating, no nag screens.**
- The purchase goes through a merchant of record (Paddle or Lemon Squeezy, not yet chosen), which handles invoices and EU VAT. The app only opens a configurable "Buy" URL.
- The buyer receives a signed **license file**:
  ```json
  { "licensee": "ACME GmbH", "type": "commercial", "seats": 1, "orderId": "…", "issued": "2026-11-16", "signature": "<base64>" }
  ```
  The signature is ECDSA P-256 over the canonical JSON without `signature`. The public key is embedded in the app. "Load license file…" verifies it and copies it to `%LOCALAPPDATA%\STARTLAUNCHER\license.json`. The settings/about page shows "Personal use" or "Commercial license — licensed to ACME GmbH (1 seat)". An invalid signature shows "License file invalid", and nothing else changes.
- The EULA text (definition of commercial use, seats/devices, updates, transfer, org deployment) is a **legal to-do outside this implementation**. The working definition of commercial use is "any use in connection with paid work".

## 13. Decision log (with reasoning)

| # | Decision | Why |
|---|---|---|
| D1 | The target is developers and power users | They buy the commercial license, and "no resident process" is the differentiator against PowerToys, Flow Launcher and similar tools. |
| D2 | `.lnk` → generated script files for scripts. No runner exe, no shim. A console flash is accepted. | Simplest design. Shortcuts work with no STARTLAUNCHER binary involved. |
| D3 | No MSIX / Store | MSIX virtualizes `%APPDATA%` writes, so the generated Start Menu entries wouldn't be visible. |
| D4 | Honor-system licensing with a signed license file | Fits "no mandatory online verification". Don't build activation before there are sales. |
| D5 | Owned folders are fully managed: no manifest, no logs; extras are deleted and the rest regenerated | Fastest and simplest design, with no state to drift. |
| D6 | Skip writing unchanged artifacts (compare `.lnk` descriptors, compare script/icon bytes) | Keeps pins and the Search index stable while staying "regenerate from scratch" in logic. |
| D7 | No secrets in v1. Env vars are stored as plain text, and the UI says so. | Avoids an unspecified DPAPI/Credential Manager feature. |
| D8 | PowerShell: `auto` prefers pwsh. Always `-ExecutionPolicy Bypass` per process. `-NoProfile` by default. | The default `Restricted` policy would block `.ps1` files. |
| D9 | No hidden window mode | Not possible cleanly without a shim (D2). |
| D10 | No execution logging at all (FR-09 dropped) | Not wanted. A wrapper would complicate the generated scripts. |
| D11 | Imports are enabled immediately; NFR-09 is reduced to "no automatic elevation" | Explicit product decision: imports are treated like any other shortcut. |
| D12 | Names must be valid file names, ≤ 64 chars; the **Start Menu name** (name + group, §6.7) must be unique case-insensitive | The `.lnk` file name *is* the searchable name. |
| D13 | `url` uses `explorer.exe "<url>"` or a browser exe instead of `.url` files | A real `.lnk` is indexed by Start Search like all other entries, with no console flash. |
| D14 | No global default settings. Every shortcut stores every value explicitly. | Predictable. Shortcuts are self-contained for export and sync. |
| D15 | Fixed arguments only | A Start Menu launch can't take arguments. |
| D16 | Run as admin through the `.lnk` RunAs flag, opt-in per shortcut | UAC on every launch, no automatic elevation. |
| D17 | Test runs scripts through `Process` and reports the exit code | FR-03 requires exit codes during manual testing. |
| D18 | Single instance, atomic temp+replace writes, last 20 backups kept locally | NFR-07. Backups are local so they don't create sync noise. |
| D19 | The library is **one** JSON file, `startlauncher.json`, with base64 PNG icons | One file to sync, back up and point to. It stays human-readable and diffable (git-friendly). A zip was considered and rejected as opaque and all-or-nothing when corrupted. |
| D20 | The library location is configurable, for syncing through Dropbox/OneDrive | The user's main multi-device use case. |
| D21 | Changes synced from other devices are applied only when the GUI starts, plus a watcher while it is open. No logon task. | The no-background-process principle. The limitation is accepted and documented. |
| D22 | `%ENV%` expansion in paths, flagged ⚠ when missing; no per-device overrides | Cheap support for multiple devices. |
| D23 | Hash check before save, re-apply the edit by id, local wins, with a notice | Prevents silent loss of edits from other devices. |
| D24 | Never regenerate from a missing or invalid library | Prevents wiping the Start Menu while Dropbox is offline. |
| D25 | A newer schema opens read-only; unknown fields and types round-trip | Mixed app versions across synced devices must not lose data. |
| D26 | Self-contained single-file x64 build | No runtime dependency for per-user and winget installs. |
| D27 | Uninstall always removes generated artifacts and asks about the library (default keep). It never deletes a library outside the local data folder. | "Shortcuts must not survive an uninstall", while protecting synced data. |
| D29 | Groups exist only in the app's list; the Start Menu folder stays flat | Windows Search finds entries regardless of folders; subfolders would only add nesting under "All apps". |
| D30 | A grouped shortcut's Start Menu name is `<name> <group>`, always | Lets several groups have a "taskboard", and typing the group name finds the whole group. A per-group switch was not wanted. |
| D31 | Manual order only, one level of groups, mixed with ungrouped shortcuts; A–Z sort as an explicit command | What the user arranges is what they see. Existing lists are sorted A–Z once on upgrade so nothing looks shuffled. |
| D32 | Layout stored as a root `layout` array, `shortcuts` stays flat; schema version 2 | Keeps shortcut entries unchanged. Version 2 makes 2.1 read-only, because 2.1 would generate names without the group suffix. |
| D33 | Order and groups are one unit; last save wins, with a notice | Merging two reorders has no meaningful result; shortcut contents are still merged per shortcut. |
| D34 | Collapsed groups are stored per machine in `settings.json` | A view preference, not data worth syncing. |
| D28 | 1.0 = P0 + import/export + minimal settings + license display. Templates, Bash and update check → 1.1. | Ship small, then prioritize by feedback. |

## 14. Non-functional requirements (revised)

| ID | Requirement | Target |
|---|---|---|
| NFR-01 | OS | Windows 10 and 11, x64 |
| NFR-02 | Startup | GUI usable in ≤ 2 s on a typical modern PC. Regeneration of 200 shortcuts with no changes takes ≤ 300 ms. |
| NFR-03 | Background activity | None: no service, tray process, scheduled task or Run key |
| NFR-04 | Resources | Minimal while idle (the watcher only while the GUI is open) |
| NFR-05 | Offline | Everything works offline |
| NFR-06 | Privacy | No telemetry. Network: opening user-chosen URLs and the Buy link, plus the optional startup update check (§10.6) |
| NFR-07 | Data integrity | Failed writes never corrupt the library. A missing or invalid library never causes deletion of artifacts. |
| NFR-08 | Compatibility | Unicode and spaces in names, paths, script content and env values |
| NFR-09 | Security | No automatic elevation. Elevation only through the per-shortcut opt-in UAC flag. |
| NFR-10 | Maintainability | Core (pure) / Windows integration / WPF UI separated, as in §4 |
| NFR-11 | Accessibility | Keyboard navigation, automation names, 100–200 % scaling |
| NFR-12 | Reliability | Missing files, shells or paths are handled gracefully, with ⚠ markers and clear Test errors |

## 15. Acceptance criteria for 1.0

1. Create **Taskboard** → URL. Find it with <kbd>Win</kbd> + "taskboard" + <kbd>Enter</kbd>, and it opens in the default browser.
2. Create a CMD script `git pull` with a working directory. Launching it from Start runs it in that directory, and the window stays open when "keep open" is set.
3. Create an application shortcut with arguments, and it launches correctly.
4. Create a folder shortcut, and Explorer opens it.
5. Create and run a PowerShell script shortcut with Unicode content, paths with spaces, and an env var.
6. Test from the app shows the exit code (0 and non-zero cases).
7. Editing a shortcut changes its behavior from Start.
8. Renaming leaves **no** orphaned `.lnk` file. A case-only rename also changes the file name.
9. Deleting or disabling removes only that shortcut's artifacts.
10. A duplicate name (case-insensitive) is rejected and existing data is unchanged.
11. Close STARTLAUNCHER: shortcuts still work. No STARTLAUNCHER process is running.
12. Restart Windows: shortcuts still work.
13. Reopen STARTLAUNCHER: the configuration persists.
14. A manually deleted `.lnk` is restored on the next GUI start, a manually edited script is reset, and a foreign file in an owned folder is removed.
15. An unchanged shortcut that is pinned to Start stays pinned after another shortcut is edited.
16. Move the library to a synced folder. Device B "uses the library found there" and gets all shortcuts. An edit on A shows up on B when STARTLAUNCHER is opened on B, or right away while it is open.
17. With the library made unreachable (folder renamed), the app opens: the Start Menu entries are untouched and the recovery options are shown.
18. Concurrent edit: change shortcut X on disk externally, then save shortcut Y in the GUI. Both changes are present afterward.
19. An older app version opening a library with a higher `schemaVersion` is read-only, still generates the shortcuts it knows, and doesn't modify the file.
20. Import a file with name conflicts: skip, rename and replace each behave as specified, and imported shortcuts are immediately launchable.
21. Export and then import on a clean install reproduces the shortcuts, icons included.
22. Upgrading the app keeps the library and settings, and the artifacts are regenerated.
23. Uninstall with "Keep" removes all generated Start Menu entries, scripts and icons, and keeps the library and settings. Reinstalling restores everything.
24. Uninstall with "Remove" also removes local data but **not** a library stored outside `%LOCALAPPDATA%\STARTLAUNCHER\`.
25. Loading a valid license file shows "licensed to …". An invalid one is rejected and the app keeps working.
26. (2.2) Create group `oebb`, drag `taskboard` onto it: the Start Menu entry is renamed to `taskboard oebb`. Dragging it out renames it back. A drag that would duplicate a Start Menu name is refused with a message naming both shortcuts.
27. (2.2) Reorder by drag and drop and with <kbd>Alt</kbd>+<kbd>↑</kbd>/<kbd>↓</kbd>; the order persists and syncs. New shortcuts appear at the end; duplicates right after the original.
28. (2.2) A 2.1 library opens with its shortcuts in A–Z order and unchanged Start Menu names.

## 16. Spikes to do first (verify assumptions early)

1. Start Search finds a `.lnk` → `explorer.exe "https://…"` by its file name soon after creation, on Windows 10 and 11.
2. Pins on Start (Windows 11) and on the taskbar survive when the `.lnk` file is left untouched, and when the same path is rewritten.
3. `chcp 65001` + a UTF-8 `.cmd` file runs non-ASCII paths and echo output correctly.
4. Reading `.lnk` descriptors through `IShellLinkW` for 200 files fits the NFR-02 budget.
5. Enumerating `shell:AppsFolder` from .NET 10 (COM `Shell.Application`) is fast enough to run in the background at startup.

If a spike fails, adjust the affected mechanism and record the change in §13. Don't silently diverge from it.
