# STARTLAUNCHER user guide

STARTLAUNCHER turns named shortcuts into Start Menu entries. You define a shortcut once,
for example **Taskboard** → `https://example.com/board`. Afterwards you press
<kbd>Win</kbd>, type `taskboard` and press <kbd>Enter</kbd>, and Windows opens it.

STARTLAUNCHER does not run in the background. There is no service, tray icon, scheduled task
or autostart entry. When you close the app, your shortcuts keep working because they are
ordinary Start Menu entries.

## Getting started

1. Run the installer (`STARTLAUNCHER-<version>-setup.exe`). It installs for your user
   account only and does not need administrator rights.
2. Open **STARTLAUNCHER** from the Start Menu.
3. Click **New** (<kbd>Ctrl</kbd>+<kbd>N</kbd>), choose a type, enter a name and the target,
   and click **Save**.
4. Press <kbd>Win</kbd>, type the name, and press <kbd>Enter</kbd>.

Use **Test** (<kbd>F5</kbd>) to try a saved shortcut from inside the app. For scripts, the
app shows the exit code.

### Names

The name is what you type in the Start Menu, and it becomes the file name of the Start Menu
entry. That means:

- 1 to 64 characters, and none of `\ / : * ? " < > |`. It must not end with a dot or a
  space, and Windows device names such as `CON` or `NUL` are not allowed.
- Names must be unique, ignoring upper/lower case. For a shortcut in a group, the Start
  Menu name (name + group, see [Groups and order](#groups-and-order)) must be unique.
- `STARTLAUNCHER` is reserved for the app itself.
- If a name matches or overlaps an app that is already in your Start Menu, you get a
  warning: Windows Search may pick the other result. You can still save.

## Groups and order

The list shows your shortcuts in **your** order. New shortcuts are added at the end;
**Duplicate** puts the copy right below the original.

- **Reorder:** drag a shortcut or a group to a new place, or select it and press
  <kbd>Alt</kbd>+<kbd>↑</kbd> / <kbd>Alt</kbd>+<kbd>↓</kbd>. Reordering is off while the
  search box filters the list.
- **Sort A–Z** (toolbar) sorts the whole list by name once, after asking. Right-click a group
  header for "Sort this group A–Z".
- **Groups:** click **New group**, then drag shortcuts onto the group's header. To take a
  shortcut out, drag it outside the group, or right-click it and choose **Move to group ▸
  (none)**. Groups cannot contain other groups.
- **The group name is added to the Start Menu name.** `taskboard` in the group `oebb`
  appears in the Start Menu as **`taskboard oebb`**. So several groups can each have a
  `taskboard`: type `taskboard` to see them all, or `oebb` to see the whole group. The editor
  shows the resulting Start Menu name at the top, and so does the tooltip on a shortcut's name.
- Moving a shortcut into or out of a group, or renaming a group, renames its Start Menu
  entries right away. A move that would give two shortcuts the same Start Menu name is
  refused, and the message names both.
- **Rename a group:** double-click its header, press <kbd>F2</kbd>, or right-click → Rename.
- **Delete a group:** right-click → Delete group, or <kbd>Del</kbd> on the header. Its
  shortcuts are kept and become ungrouped in the same place.
- **Collapse or expand** a group with its arrow, <kbd>Space</kbd>, or <kbd>←</kbd>/<kbd>→</kbd>.
  This is remembered on each PC separately.

When you update from 2.1, your list starts out sorted A–Z, exactly as 2.1 showed it, and no
Start Menu name changes.

## Shortcut types

| Type | What it does | Fields |
|---|---|---|
| **URL** | Opens a web address or any URI (`https:`, `mailto:`, `vscode:`, …) in your default browser, or in a browser you choose. | URL, browser (optional), browser arguments |
| **Application** | Starts a program. | Program path, arguments, working folder, window (normal/minimized), run as administrator |
| **File** | Opens a file with its default app. | Path |
| **Folder** | Opens a folder in Explorer. | Path |
| **Script** | Runs a CMD or PowerShell script that you type into the editor. | Shell (CMD/PowerShell), PowerShell edition, script text, arguments, working folder, environment variables, window, keep window open, run as administrator, load PowerShell profile |

Notes on scripts:

- The script text is saved exactly as you type it. It becomes a `.cmd` or `.ps1` file, so
  normal batch rules apply (for example `%%i` in `FOR` loops in a `.cmd` file).
- PowerShell edition **Auto** uses PowerShell 7 (`pwsh`) if it is installed and Windows
  PowerShell otherwise. Scripts run with `-ExecutionPolicy Bypass` for that one process
  only; your execution policy is not changed.
- **A console window briefly appears when a script shortcut starts. This is expected.**
  With **Minimized** it starts minimized. Hidden windows are not supported.
- **Keep window open after finish** leaves the console open so you can read the output.

You can give any shortcut a custom icon from an `.ico` or `.png` file, or extract one from
an `.exe` or `.dll`.

### Use `%USERPROFILE%` and other variables in paths

Paths and working folders can contain environment variables such as `%USERPROFILE%`,
`%LOCALAPPDATA%` or `%ProgramFiles%`. They are expanded on each PC when the Start Menu
entries are generated. If you sync your library to several PCs (see below), write
`%USERPROFILE%\src\repo` instead of `C:\Users\anna\src\repo`, and the same shortcut works
on every PC even when the user names differ.

A path that does not exist on this PC is not an error. The shortcut is still saved and shows
a ⚠ "path not found on this device" marker in the list.

### Run as administrator

When **Run as administrator** is on, Windows shows a UAC prompt **every time** you launch that
shortcut. That is intended: STARTLAUNCHER never elevates anything automatically and never
runs as administrator itself.

### Environment variables are stored in plain text

Environment variables for scripts are saved as plain text in your library file (and in
backups and exports, and in synced copies). **Do not store passwords, tokens or other
secrets in them.**

## Where things are stored

```
%LOCALAPPDATA%\STARTLAUNCHER\
  settings.json        this PC's settings (library location, theme)
  startlauncher.json   your library, unless you moved it
  license.json         your license file, if you loaded one
  backups\             the last 20 versions of the library
  scripts\             generated, do not edit
  icons\               generated, do not edit
```

The program itself is installed in `%LOCALAPPDATA%\Programs\STARTLAUNCHER\`.

### Owned folders: do not put your own files in these folders

STARTLAUNCHER fully manages these three folders:

1. `%APPDATA%\Microsoft\Windows\Start Menu\Programs\STARTLAUNCHER\`
2. `%LOCALAPPDATA%\STARTLAUNCHER\scripts\`
3. `%LOCALAPPDATA%\STARTLAUNCHER\icons\`

Every time it regenerates, it makes these folders match your library exactly. **Anything in
them that STARTLAUNCHER did not create is deleted, subfolders included. Do not put your own
files in these folders.** Files you edit there by hand are reset, and Start Menu entries you
delete there come back the next time you open STARTLAUNCHER.

The app's own Start Menu entry (`...\Start Menu\Programs\STARTLAUNCHER.lnk`) sits next to the
first folder, not inside it.

## Syncing between PCs (Dropbox, OneDrive, …)

Your shortcuts live in one file, `startlauncher.json`. To share them between PCs, keep that
file in a folder your sync tool synchronizes.

**First PC:** open **Settings → Library location → Change…** and pick a folder inside your
Dropbox or OneDrive. STARTLAUNCHER moves the library there.

**Each additional PC:** install STARTLAUNCHER, open **Settings → Library location →
Change…**, and pick the same synced folder. STARTLAUNCHER finds the existing library and asks:

- **Use the library found there** (default): this PC switches to the synced library. Its
  previous local library is kept in `backups\`.
- **Merge this device's shortcuts into it**: this PC's shortcuts are imported into the
  synced library (name conflicts are handled as in [Import](#import-and-export)).

Settings, backups, generated files and your license stay on each PC and are not synced.

If two PCs change the library at about the same time, STARTLAUNCHER merges by shortcut. When
you both changed the same shortcut, your version is kept and you see a notice. The order and
the groups are kept as one: if both PCs reordered or regrouped, the last save wins, also with a
notice.

**Mixed versions:** STARTLAUNCHER 2.2 saves the library in a newer format (because of groups).
A PC that still runs 2.1 then opens it read-only and creates Start Menu entries without the
group names until you update it. Sync tools
sometimes create "conflicted copy" files; STARTLAUNCHER ignores them, so only
`startlauncher.json` counts.

### Known limitation: synced changes appear when you open STARTLAUNCHER

Because STARTLAUNCHER never runs in the background, a change made on another PC reaches this
PC's Start Menu **only when you next open STARTLAUNCHER here**. While the app is open, it
notices synced changes right away. Until then, this PC keeps the Start Menu entries from the
last time the app ran. This is a deliberate trade-off for having no background process.

Tip: after editing shortcuts on one PC, open STARTLAUNCHER once on the others (you can close
it right away).

## If the library cannot be found or read

This happens when the sync tool is not running, a drive is not connected, the folder was
renamed, or the file is damaged. STARTLAUNCHER then **changes nothing**: your existing Start
Menu entries stay and keep working. The app shows the path and these options:

- **Retry**: try again, for example after starting Dropbox or connecting the drive.
- **Choose another location…**: point STARTLAUNCHER to where the library is now.
- **Restore from backup…**: pick one of the last 20 versions from `backups\`.
- **Create a new empty library here**: start over at that location. This is never done
  automatically, so an offline Dropbox can never wipe your shortcuts.

## Library from a newer version (read-only mode)

If another PC runs a newer STARTLAUNCHER and saved the library with a newer format, an older
version opens it **read-only** and shows "This library was created by a newer STARTLAUNCHER.
Update to edit." It still creates Start Menu entries for every shortcut it understands, never
writes the file, and lists the rest as "unsupported type". Update STARTLAUNCHER on this PC to
edit again. STARTLAUNCHER shows a banner when a new version is out; you can also get updates from the GitHub Releases page or with `winget upgrade --id MatthiasLischka.StartLauncher -e`.

## Import and export

- **Export…** saves all shortcuts, or only the selected ones, into a file with the same format
  as the library, icons included, together with their groups and order. With a group header
  selected you can export just that group. Use it to share shortcuts or to make your own backup.
- **Import…** reads such a file. Imported shortcuts keep their group: a group whose name you
  already have merges into yours, new groups and ungrouped shortcuts are added at the end.
  Shortcuts whose Start Menu name already exists ask what to do:
  **Skip**, **Rename** (adds `(2)`, `(3)`, …), or **Replace** (overwrites the existing
  shortcut, which keeps its name, place and group). Choose "Apply to all remaining conflicts" to answer once. Invalid entries are
  listed and skipped; the rest are imported.
- Imported shortcuts are active immediately. **Only import files from people you trust**: a
  script shortcut runs whatever its script says when you launch it.
- A file from a newer STARTLAUNCHER is rejected with "Update STARTLAUNCHER to import this
  file".

## Upgrading and uninstalling

**Upgrade:** run the new installer, or use `winget upgrade`. Your library and settings are
kept, and the Start Menu entries are regenerated.

**Uninstall** (Settings → Apps, or `winget uninstall`):

- All Start Menu entries created by STARTLAUNCHER, the generated scripts and icons, the app's
  own Start Menu entry and the program files are always removed.
- You are asked **"Keep your shortcut library and settings?"**. The default is **Keep**;
  reinstalling later restores all your shortcuts. In a silent uninstall the data is kept.
- If you choose to remove them, `settings.json`, `backups\`, `license.json`, and the library
  in `%LOCALAPPDATA%\STARTLAUNCHER\` are deleted. **A library stored anywhere else, such as
  in Dropbox, is never deleted**, because other PCs may still use it.

## Licensing (honor system)

- **Personal, non-commercial use is free.** No key, no registration.
- **Commercial use** (any use in connection with paid work) requires a one-time, perpetual
  license per seat.
- There is no activation, no online check, no feature limit and no reminders. Every feature
  works for everyone; we trust you to buy a license if you use STARTLAUNCHER for work.
- The installer asks once whether you use STARTLAUNCHER personally or commercially. Choosing
  commercial shows where to get a license; setup continues either way.
- After buying, you receive a license file. Load it under **Settings → License → Load
  license file…**. The settings page then shows "Commercial license — licensed to …".

STARTLAUNCHER sends no telemetry. Its only network call of its own is the update check: at
startup it asks GitHub once for the latest release and, if there is a newer version, shows a
banner with a **Download** link. It sends nothing but its version number. Turn it off under
**Settings → About → Check for updates at startup**. Apart from that it only opens URLs you
chose and the Buy link.

## Troubleshooting

| Problem | What to do |
|---|---|
| A new shortcut is not found in Start | Wait a few seconds for Windows Search to index it. Check that the shortcut is enabled. |
| Start finds a different app first | Pick a more distinctive name; the editor warns about overlapping names. |
| Shortcuts from another PC are missing | Open STARTLAUNCHER on this PC (see [known limitation](#known-limitation-synced-changes-appear-when-you-open-startlauncher)) and check that the sync tool has finished. |
| ⚠ "path not found on this device" | The path does not exist on this PC. Use `%USERPROFILE%`-style paths for synced libraries. |
| ⚠ "pwsh not found" | PowerShell 7 is not installed; the shortcut uses Windows PowerShell instead. |
| A Start Menu entry I deleted came back | STARTLAUNCHER restores everything in its owned folders. Disable or delete the shortcut in the app instead. |
| "Library not found / invalid" | See [If the library cannot be found or read](#if-the-library-cannot-be-found-or-read). |
| Editing is disabled, banner says "newer STARTLAUNCHER" | Update STARTLAUNCHER on this PC. |
| A pin disappeared after renaming | Renaming creates a new Start Menu entry, so pin it again. Pins of unchanged shortcuts are kept. |
