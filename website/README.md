# Start Launcher website

Static marketing and documentation site for Start Launcher, built with [Astro](https://astro.build)
as plain static HTML. The output ships no framework JavaScript and makes no third-party requests
(no CDNs, web fonts or analytics); the only script is `public/site.js`.

Facts on these pages come from the app (`app/`): `STARTLAUNCHER-SPEC.md`, `docs/USER-GUIDE.md`,
`src/StartLauncher.Core/Templates/ScriptTemplates.cs`, `packaging/winget/*.yaml` and
`installer/startlauncher.iss`. Update the site when those change.

## Files

```
src/site.config.ts      launch values: domain, GitHub repo, winget id, buy URL, price, copyright holder
src/layouts/Base.astro  <head>, Open Graph tags, header/nav, footer (shared by every page)
src/pages/index.astro   landing: hero, scroll story (5 steps, sticky app stage) + demo video, types, features, statement, pricing teaser, CTA
src/components/         Shot (themed screenshot), TypeIcon (type glyphs), StartMenuScene (.lnk folder mock for story step 5)
src/pages/docs.astro    documentation (install, types, scripts, templates, sync, recovery, settings, troubleshooting, ...)
src/pages/faq.astro     20 questions in <details> accordions
src/pages/download.astro GitHub Releases + winget, requirements, SHA-256 check, install/upgrade/uninstall, pricing
src/pages/license.astro license summary (DRAFT) + EULA placeholder + third-party notices placeholder
src/pages/privacy.astro app and website privacy
src/pages/legal.astro   legal notice (Impressum, § 5 ECG / § 25 MedienG), from matthiaslischka.at
public/styles.css       shared styles; light/dark tokens on :root
public/site.js          theme toggle (localStorage, try/catch), mobile menu, scroll story + reveal-on-scroll, screenshot and video lightboxes
public/assets/          logo.png, favicon.ico, demo.mp4, demo-poster.jpg, og-image.jpg (social preview, source: tools/og/og-image.html), screenshots/*-light.png / *-dark.png
tools/check_site.py     link, asset and HTML well-formedness checker (runs on dist/)
```

The build writes `dist/docs.html`, `dist/faq.html`, ... (`build.format: 'file'`), so URLs and the
relative links between pages are the same as before the move to Astro. Deploy the `dist/` folder.

Header, navigation and footer live only in `src/layouts/Base.astro`. The nav marks the current page
with `aria-current="page"` automatically. A new page is a new file in `src/pages/` wrapped in
`<Base page="name.html" ...>`.

Writing pages: `.astro` files are HTML, but `{` and `}` start an expression. To show a literal
brace in text or code samples, write `{'{'}`. Inline scripts need `is:inline` so Astro leaves them
alone.

Behaviour notes:
- Theme follows `prefers-color-scheme`; the header button overrides it and is remembered in
  `localStorage` (`sl-theme`). Choosing the system theme again clears the stored value.
- Screenshots use `<picture>` with a `prefers-color-scheme: dark` source. `site.js` rewrites
  the `media` of `source[data-theme-source]` when the visitor forces a theme.
- The demo video is a poster tile with a play button in "Setup in Seconds". It links to
  `assets/demo.mp4` (no-JS fallback); with JS, `site.js` opens it in a `<dialog>` lightbox with
  native controls and stops it on close. On touch devices it opens straight into fullscreen,
  locked to landscape where supported (Android); leaving fullscreen closes it. The video (30 s, edited from a 68 s screen recording: sped up, with zoom and pan) has no audio track.
- The mobile menu collapses below 820 px only when JS is running (`html.js`).

## Develop

Needs Node.js 22 or newer.

```
npm install
npm run dev       # http://localhost:4321/
npm run build     # writes dist/
npm run preview   # serves dist/
```

## Deploy (GitHub Pages)

`.github/workflows/pages.yml` (at the repository root) builds the site, runs `npm run check` and
deploys `dist/` to https://matthiaslischka.github.io/startlauncher/ on every push to `master` that
touches `website/`. It can also be started by hand (Actions → Pages → Run workflow).
One-time setup: repository **Settings → Pages → Source: GitHub Actions**.

## Check before publishing

```
npm run check
```

It builds the site, then checks tag balance and duplicate ids in `dist/`. It verifies that every
`href`/`src`/`srcset`/`poster` target and every `#fragment` exists. It fails on any external URL
other than the `github`, `domain` and `buyUrl` (an https URL or its `mailto:` link) values in
`src/site.config.ts`, on `<img>` without `alt`, on a missing `<title>` or meta description, and on
any external reference in `styles.css` or `site.js`.

## Placeholder / TODO checklist

Items 1, 3, 6, 7 and 14 are single values in `src/site.config.ts`. Find the rest with
`grep -rn "TODO" src`.

| # | What | Where | Replace with |
|---|------|-------|--------------|
| 1 | **Buy URL** pre-filled `mailto:` purchase e-mail | `site.config.ts` → `buyUrl` | Replace with a checkout URL if a merchant of record (Paddle, Lemon Squeezy) is added later. Keep it consistent with the app's configurable Buy URL. |
| 2 | **GitHub owner/repo** | `site.config.ts` → `github` | Done: https://github.com/matthiaslischka/startlauncher. The installer and the winget manifests use it too. |
| 3 | **Final price** €19 (proposed) | `site.config.ts` → `price` | Final price. Also decide whether to show prices incl./excl. VAT. |
| 4 | **EULA** | license.html `#eula` | The final license agreement (definition of commercial use, seats/devices, updates, transfer, organizational deployment). Legal to-do; also review the "License summary" wording against it and remove the "Draft" banner. |
| 5 | **Rocket icon license** | `assets/logo.png`, `assets/favicon.ico`; comments next to every use | Verify the license; add attribution to license.html `#third-party` if required, or replace the icon. |
| 6 | **winget identifier** `MatthiasLischka.StartLauncher` | `site.config.ts` → `wingetId` | Set. The `winget install` command works once the first submission is accepted. |
| 7 | **Site domain** `https://matthiaslischka.github.io/startlauncher` | `site.config.ts` → `domain` | Set to the GitHub Pages URL. For a custom domain, change it and add `public/CNAME`. |
| 8 | **Third-party notices** | license.html `#third-party` | Notices for bundled components (.NET runtime in the self-contained build, CommunityToolkit.Mvvm) and artwork. |
| 9 | **Publisher / copyright holder** | `site.config.ts` → `copyrightHolder` | Done: Matthias Lischka. |
| 10 | **Imprint / contact** | `src/pages/legal.astro` | Done: English version of the legal notice on matthiaslischka.at. Keep the two in sync when the address or trade details change. |
| 11 | **Payment provider privacy** | privacy.html `#purchase` | Name the provider and link its privacy policy. |
| 12 | **Hosting / server logs** | privacy.html `#website` | Describe the host's logging (if any). |
| 13 | **SmartScreen callout** | download.html `#verify` | Remove or adjust once releases are code-signed. |
| 14 | **Version in examples** `1.0.0` | `site.config.ts` → `exampleVersion` | Current version, or leave as an example. |
| 15 | **"Report an issue" link** | footer, docs.html troubleshooting | Point it elsewhere if issues aren't public on GitHub. |
