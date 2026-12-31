// @ts-check
import { readdir, readFile, rm } from 'node:fs/promises';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import sitemap from '@astrojs/sitemap';
import { defineConfig } from 'astro/config';
import { sectionPages } from './src/data/pages.ts';

/**
 * Astro copies every source screenshot into _astro/ next to the AVIF/WebP
 * variants it generates. The originals are 1–6 MB PNGs that no page links to,
 * so drop any image the built HTML and CSS never reference.
 * @returns {import('astro').AstroIntegration}
 */
function pruneUnreferencedImages() {
  return {
    name: 'prune-unreferenced-images',
    hooks: {
      'astro:build:done': async ({ dir, logger }) => {
        const root = fileURLToPath(dir);
        const files = await readdir(root, { recursive: true });
        const text = (
          await Promise.all(files.filter((f) => /\.(html|css)$/.test(f)).map((f) => readFile(join(root, f), 'utf8')))
        ).join('\n');
        const unused = files.filter(
          (f) => f.startsWith('_astro') && /\.(png|jpe?g)$/.test(f) && !text.includes(f.split(/[\\/]/).pop() ?? f),
        );
        await Promise.all(unused.map((f) => rm(join(root, f))));
        logger.info(`Removed ${unused.length} unreferenced source images.`);
      },
    },
  };
}

/**
 * Fails the build when a link between the site's pages, or a published section
 * link in src/data/pages.ts, has no target. DocFX's pages aren't here to check.
 * @returns {import('astro').AstroIntegration}
 */
function checkLinks() {
  return {
    name: 'check-links',
    hooks: {
      'astro:build:done': async ({ dir, logger }) => {
        const root = fileURLToPath(dir);
        const prefix = base.replace(/\/?$/, '/');
        const files = (await readdir(root, { recursive: true })).filter((f) => f.endsWith('index.html'));
        /** @type {Map<string, { html: string, ids: Set<string> }>} */
        const built = new Map();
        for (const file of files) {
          const html = await readFile(join(root, file), 'utf8');
          const path = file.replaceAll('\\', '/').replace(/index\.html$/, '');
          built.set(path, { html, ids: new Set([...html.matchAll(/\sid="([^"]+)"/g)].map((m) => m[1])) });
        }

        const missing = Object.entries(sectionPages)
          .filter(([id, path]) => !built.get(path)?.ids.has(id))
          .map(([id, path]) => `/${path}#${id} (src/data/pages.ts)`);
        let count = 0;
        for (const [from, { html }] of built) {
          for (const [, href] of html.matchAll(/<a\s[^>]*?href="([^"]*)"/g)) {
            if (!href.startsWith('#') && !href.startsWith(prefix)) continue;
            const [path, id] = (href.startsWith('#') ? from + href : href.slice(prefix.length)).split('#');
            if (/^(docs|api|src)\//.test(path)) continue;
            count++;
            const target = built.get(path);
            if (!target || (id && !target.ids.has(id))) missing.push(`${href} (on /${from})`);
          }
        }
        if (missing.length > 0) throw new Error(`Links with no target:\n  ${missing.join('\n  ')}`);
        logger.info(`Checked ${count} links between ${built.size} pages.`);
      },
    },
  };
}

// The Docs workflow sets SITE_URL / SITE_BASE from actions/configure-pages, so
// the same build works on the custom domain (base "/") and on the
// philliphoff.github.io/EncDotNet.S100 project URL before the domain is live.
const site = process.env.SITE_URL || 'https://soundcharts.app';
const base = process.env.SITE_BASE || '/';

export default defineConfig({
  site,
  base,
  integrations: [
    pruneUnreferencedImages(),
    checkLinks(),
    // sitemap-index.xml lists this site's own sitemap and DocFX's
    // sitemap.xml (docfx.json), which covers docs/, api/ and src/.
    sitemap({ customSitemaps: [new URL(`${base.replace(/\/?$/, '/')}sitemap.xml`, site).href] }),
  ],
  // Stand-in screenshots are read from the repo's readme/ and docs/images/.
  vite: { server: { fs: { allow: ['..'] } } },
});
