import { execFileSync } from 'node:child_process'
import { mkdtempSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

process.chdir(fileURLToPath(new URL('.', import.meta.url)))
const chrome = process.env.CHROME || (process.platform === 'darwin'
  ? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome' : 'chromium')
const profile = mkdtempSync(join(tmpdir(), 'native-aio-preview-'))
try {
  for (const state of ['before', 'after', 'filtered']) {
    execFileSync(chrome, [
      '--headless', '--disable-gpu', '--disable-background-networking', '--no-first-run',
      '--no-default-browser-check', '--user-data-dir=' + profile,
      '--window-size=1920,1080', '--force-device-scale-factor=1',
      '--screenshot=' + resolve('bin', state + '.png'),
      new URL('preview.html#' + state, import.meta.url).href
    ], { stdio: 'inherit' })
  }
} finally {
  rmSync(profile, {recursive:true, force:true})
}
