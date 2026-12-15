// @ts-check
import { defineConfig } from 'astro/config';

export default defineConfig({
  // Emit docs.html, faq.html, ... (not docs/index.html) so existing URLs and the
  // relative links between pages keep working unchanged.
  build: { format: 'file' },
  // Keep the output readable and diffable; the pages are small.
  compressHTML: false,
  devToolbar: { enabled: false },
});
