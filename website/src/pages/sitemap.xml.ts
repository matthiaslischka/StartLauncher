// sitemap.xml: the canonical URL of every indexable page (same URLs as <link rel="canonical">
// in Base.astro). legal.html (noindex) and 404.html stay out. Add new pages here.
// Submit https://matthiaslischka.github.io/startlauncher/sitemap.xml in Search Console and Bing
// Webmaster Tools; a project site on github.io has no robots.txt of its own to point to it.
import { site } from '../site.config';

const pages = ['', 'docs.html', 'download.html', 'faq.html', 'license.html', 'privacy.html'];

export function GET() {
  const urls = pages.map((p) => `  <url><loc>${site.domain}/${p}</loc></url>`).join('\n');
  const xml = `<?xml version="1.0" encoding="UTF-8"?>
<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
${urls}
</urlset>
`;
  return new Response(xml, { headers: { 'Content-Type': 'application/xml; charset=utf-8' } });
}
