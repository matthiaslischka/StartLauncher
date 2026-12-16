// llms.txt (https://llmstxt.org): a plain-text summary of Start Launcher for AI assistants and
// agents, with the facts people ask about (what it does, requirements, price, license) and links
// to the pages that hold the details. Every fact here must match the pages it links to; values
// that change (price, version, URLs) come from site.config.ts. Not in sitemap.xml (not a page).
import { site } from '../site.config';

export function GET() {
  const d = site.domain;
  const txt = `# ${site.name}

> ${site.name} (also written StartLauncher) is a free, open-source app for Windows 10 and 11 that turns named URLs, applications, files, folders and CMD or PowerShell scripts into real Start Menu entries. You press Win, type the name and press Enter. Nothing runs in the background.

Key facts (version ${site.exampleVersion}):

- Each enabled shortcut is written as an ordinary .lnk file into %APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\STARTLAUNCHER\\, so Windows Search finds it like an installed app.
- No background process: no service, tray icon, scheduled task or autostart entry. Shortcuts keep working after the app is closed and after a restart.
- Shortcut types: URL, Application, File, Folder, Script (CMD or PowerShell, typed into the editor). Nine built-in script templates (Git, dev server, Docker Compose, workday launcher, zip backup, DNS flush, restart Explorer).
- Shortcuts can be ordered and grouped; the group name is added to the Start Menu name.
- All shortcuts, icons included, live in one JSON file (startlauncher.json) that can be kept in Dropbox or OneDrive to share them between PCs. A synced change reaches a PC when the app is next opened there.
- Requirements: Windows 10 or 11, 64-bit (x64). Per-user install, no administrator rights, no separate .NET install (self-contained build).
- Works offline, no telemetry, no account. The only automatic network call is an update check on GitHub, which can be turned off.
- Not in the Microsoft Store (MSIX would hide the generated Start Menu entries). Download from GitHub Releases; a winget package (${site.wingetId}) is coming soon.

## Pricing and license

- Source code and releases: MIT License.
- Personal, non-commercial use: free. All features, no key, no registration.
- Commercial use (any use in connection with paid work): ${site.price} per seat, one-time and perpetual, plus VAT where applicable. One seat covers one person on all of that person's PCs. Later versions included.
- Honor system: every feature works without a license; there is no activation, online check or reminder dialog. Buyers receive a signed license file that the app verifies offline.

## Pages

- [Home](${d}/): what it does, how it works, features
- [Documentation](${d}/docs.html): installation, shortcut types, script shortcuts, templates, paths and variables, groups, syncing between PCs, recovery, settings, troubleshooting
- [FAQ](${d}/faq.html): adding websites and scripts to the Start Menu, comparison with keystroke launchers, background processes, console windows, Bash, execution policy, UAC, syncing, admin rights, telemetry, uninstalling, licensing
- [Download](${d}/download.html): GitHub Releases, system requirements, SHA-256 verification, upgrade, uninstall
- [License](${d}/license.html): MIT license text, commercial license, third-party components

## Optional

- [Privacy](${d}/privacy.html): what the app and the website collect (no telemetry or analytics; an optional update check on GitHub)
- [Source code and releases](${site.github}): GitHub repository, issues, release notes
- [Author](${site.authorUrl}): ${site.author}, Austria
`;
  return new Response(txt, { headers: { 'Content-Type': 'text/plain; charset=utf-8' } });
}
