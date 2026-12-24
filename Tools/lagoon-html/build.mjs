import { fileURLToPath } from 'node:url';
import { readFile } from 'node:fs/promises';
import { build } from 'esbuild';

const notice = await readFile(new URL('THIRD_PARTY_LICENSES.txt', import.meta.url), 'utf8');
await build({
  banner: { js: '/*\n' + notice + '*/' },
  absWorkingDir: fileURLToPath(new URL('.', import.meta.url)),
  entryPoints: { 'guest-worker': 'worker.mjs', 'guest-runtime': 'runtime.mjs' },
  outdir: '../../Resources/Camera',
  bundle: true,
  minify: true,
  legalComments: 'eof',
  format: 'iife',
  define: { 'import.meta.url': 'self.location.href' },
  platform: 'browser',
  target: 'chrome120',
  loader: { '.wasm': 'binary' },
});


