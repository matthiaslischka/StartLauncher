<div align="center">

<img src="website/public/assets/logo.png" alt="Start Launcher logo" width="96" height="96">

# Start Launcher

**Turn your Start Menu into a powerful shortcut launcher.**

Press <kbd>Win</kbd>, type a name, press <kbd>Enter</kbd>.

[Website](https://matthiaslischka.github.io/StartLauncher/) ·
[Download](https://github.com/matthiaslischka/startlauncher/releases/latest) ·
[User guide](app/docs/USER-GUIDE.md)

</div>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="website/public/assets/screenshots/main-dark.png">
    <img src="website/public/assets/screenshots/main-light.png" alt="Start Launcher main window listing named shortcuts for files, folders, URLs, apps and scripts" width="720">
  </picture>
</p>

## What it does

Give URLs, apps, files, folders and CMD or PowerShell scripts a name you choose. Start Launcher
writes each one into the Start Menu as a real shortcut, so Windows Search finds it like any
installed app.

- **Nothing runs in the background.** No service, no tray icon, no autostart. Close the app and
  your shortcuts keep working.
- **Scripts included.** Type a script right into the editor, or start from one of nine templates
  (pull every repo, start a dev server, open your workday …).
- **One JSON file.** Keep `startlauncher.json` in Dropbox or OneDrive to share your shortcuts
  between PCs.
- **Per-user install.** Windows 10 and 11, x64, no admin rights needed.

## Repository

| Folder | What's in it |
| --- | --- |
| [`app/`](app) | The Windows app (WPF, .NET 10), installer and winget manifests. See [app/README.md](app/README.md) to build and test it. |
| [`website/`](website) | The landing page and docs site (Astro). `npm install`, then `npm run dev`. |

## License

[MIT](LICENSE). Personal use is free. If Start Launcher helps you with paid work, please buy a
commercial license. It's an honor system: every feature works either way.

<sub>Built by [Matthias Lischka](https://matthiaslischka.at). I've used it over a hundred times a day since 2016.</sub>
