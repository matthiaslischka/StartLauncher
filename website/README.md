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
src/pages/index.astro   landing: hero, scroll story (5 steps, sticky app stage), full-screen demo video, features, statement + pricing teaser
src/components/         Shot (themed screenshot), TypeIcon (type glyphs), StartMenuScene (.lnk folder mock for story step 5)
src/pages/docs.astro    documentation (install, types, scripts, templates, sync, recovery, settings, troubleshooting, ...)
src/pages/faq.astro     23 questions in <details> accordions, from one data array (also emitted as FAQPage JSON-LD)
src/pages/download.astro GitHub Releases + winget, requirements, SHA-256 check, install/upgrade/uninstall, pricing
src/pages/license.astro MIT license, honor-system commercial license, third-party components
src/pages/privacy.astro app and website privacy
src/pages/legal.astro   legal notice (Impressum, § 5 ECG / § 25 MedienG), from matthiaslischka.at
src/pages/404.astro     page not found (GitHub Pages serves it for missing URLs; noindex, <base> to the site root)
src/pages/sitemap.xml.ts sitemap.xml: canonical URLs of the indexable pages (add new pages here)
src/pages/llms.txt.ts   llms.txt: plain-text facts and page links for AI assistants (keep in step with the pages)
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

Search engines: every indexable page has `<link rel="canonical">` (the same URL as `og:url` and
the sitemap), because GitHub Pages also answers on `/index.html`, `/docs` and so on. Pages with
`noindex` get no canonical and stay out of the sitemap. The home page carries
`SoftwareApplication` JSON-LD (in `index.astro`, passed to the layout's `head` slot). The
verification tokens for Google Search Console and Bing Webmaster Tools go in `site.config.ts`.

Behaviour notes:
- Theme follows `prefers-color-scheme`; the header button overrides it and is remembered in
  `localStorage` (`sl-theme`). Choosing the system theme again clears the stored value.
- Screenshots use `<picture>` with a `prefers-color-scheme: dark` source. `site.js` rewrites
  the `media` of `source[data-theme-source]` when the visitor forces a theme.
- The demo video fills the screen below the scroll story and plays muted and looped while it is
  in view (Pause button). Without JS it shows the poster. "Watch from the start" links to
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

## Launch values and open items

`src/site.config.ts` holds the values that change: `buyUrl` (pre-filled purchase e-mail; replace
with a checkout URL if a merchant of record is added later, and keep it consistent with the app's
Buy link), `price` (shown as "plus VAT where applicable"), `exampleVersion` (bump with each
release), `domain` (for a custom domain also add `public/CNAME`), `github` and `wingetId`.

Still open (`grep -rn "TODO" src`):

- **Rocket icon license** (`assets/logo.png`, `assets/favicon.ico`): verify it, then add the
  attribution to license.html `#third-party` if required, or replace the icon.
- **winget:** once the package is accepted, replace the "Coming soon" card on download.html and
  add the `winget install/upgrade/uninstall` commands back to the docs, FAQ and download pages.
- **SmartScreen callout** (download.html `#verify`): adjust once releases are code-signed.
- **Legal notice** (`legal.astro`): keep it in sync with matthiaslischka.at when the address or
  trade details change.
