/// <reference types="node" />
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { createServer, type HtmlTagDescriptor, type ResolvedConfig } from 'vite';
import { fontPreload } from './fontPreload';

const fontsDir = path.dirname(fileURLToPath(import.meta.url));
const font = 'IBMPlexSans-Regular-Latin1.woff2';
const fsPath = path.join(fontsDir, font).split(path.sep).join('/').replace(/^\//, '');

async function servedPreloads(base: string): Promise<string[]> {
  const server = await createServer({
    configFile: false,
    root: fontsDir,
    base,
    logLevel: 'silent',
    server: { middlewareMode: true, ws: false },
    optimizeDeps: { noDiscovery: true },
    plugins: [fontPreload([font])],
  });
  try {
    const html = await server.transformIndexHtml('/index.html', '<html><head></head><body></body></html>', base);
    return [...html.matchAll(/rel="preload" href="([^"]+)"/g)].map((found) => found[1]!);
  } finally {
    await server.close();
  }
}

function builtPreloads(config: Pick<ResolvedConfig, 'command' | 'base' | 'root'>): string[] {
  const plugin = fontPreload([font]);
  (plugin.configResolved as (resolved: ResolvedConfig) => void)(config as ResolvedConfig);
  const hook = plugin.transformIndexHtml as { handler: () => HtmlTagDescriptor[] };
  return hook.handler().map((tag) => String(tag.attrs?.['href']));
}

describe('The font preload points where the stylesheet fetches from', () => {
  it.each(['/', '/kiosk/'])('Carries the base %s once in the page the dev server answers with', async (base) => {
    expect(await servedPreloads(base)).toEqual([`${base}@fs/${fsPath}`]);
  });

  it.each(['/', '/kiosk/'])('Gives a build the same root-relative href under base %s', (base) => {
    const hrefs = builtPreloads({ command: 'build', base, root: path.dirname(fontsDir) });

    expect(hrefs).toEqual([`fonts/${font}`]);
  });
});
