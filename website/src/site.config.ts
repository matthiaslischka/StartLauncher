// Every value that differs between "draft" and "live" lives here. Change it once and
// every page picks it up. See the placeholder checklist in README.md.

export const site = {
  name: 'Start Launcher',

  // Published URL, no trailing slash (Open Graph needs absolute URLs). GitHub Pages, deployed by
  // .github/workflows/pages.yml. All page links are relative, so the /startlauncher/ subpath
  // needs no base setting. With a custom domain, put it here and add public/CNAME.
  domain: 'https://matthiaslischka.github.io/startlauncher',

  // Source code, releases and issues. Keep installer/startlauncher.iss and the winget manifests
  // pointing at the same repository.
  github: 'https://github.com/matthiaslischka/startlauncher',

  // winget PackageIdentifier (app/packaging/winget). Works once the first version is accepted.
  wingetId: 'MatthiasLischka.StartLauncher',

  // "Buy license" opens a pre-filled purchase e-mail (invoice by mail, no checkout yet).
  // Generated: subject and body percent-encoded, line breaks as %0D%0A. Keep it consistent
  // with the app's configurable Buy URL.
  buyUrl: 'mailto:mail@matthiaslischka.at?subject=Purchase%20of%20Commercial%20Licenses%20for%20StartLauncher&body=Hello%2C%0D%0A%0D%0AI%20would%20like%20to%20purchase%20commercial%20licenses%20for%20StartLauncher.%0D%0A%0D%0A%2A%2AOrder%20Details%2A%2A%0D%0A%0D%0ANumber%20of%20licenses%3A%20%5BQuantity%5D%0D%0A%0D%0A%2A%2ACompany%20Information%2A%2A%0D%0A%0D%0ACompany%3A%20%5BFull%20legal%20company%20name%5D%0D%0ABilling%20address%3A%20%5BStreet%2C%20postal%20code%2C%20city%2C%20country%5D%0D%0AVAT%20ID%3A%20%5BIf%20applicable%5D%0D%0A%0D%0A%2A%2AContact%20Information%2A%2A%0D%0A%0D%0AContact%20person%3A%20%5BFull%20name%5D%0D%0ATelephone%3A%20%5BPhone%20number%20including%20country%20code%5D%0D%0A%0D%0APlease%20send%20me%20the%20invoice%20and%20payment%20instructions.%0D%0A%0D%0ABest%20regards%2C%0D%0A%5BYour%20name%5D',

  // Commercial license price per seat. VAT is added on the invoice where applicable.
  price: '€19',

  // Publisher / copyright holder (see legal.html for the legal notice)
  copyrightHolder: 'Matthias Lischka',
  copyrightYear: 2026,

  // Version used in example commands (checksum, installer file name)
  exampleVersion: '2.2.1',

  // Search engine ownership tokens (only the content value of the verification meta tag).
  // Google Search Console: URL-prefix property for `domain` + '/', method "HTML tag".
  // Bing Webmaster Tools: method "HTML Meta Tag". Empty = no tag is rendered.
  googleSiteVerification: '',
  bingSiteVerification: '',

  // Author: shown under the hero quote and in the footer, linked to the author's website
  author: 'Matthias Lischka',
  authorUrl: 'https://matthiaslischka.at',
} as const;
