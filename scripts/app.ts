#!/usr/bin/env bun
/**
 * The app of this checkout, for checks and screenshots. No key and no other checkout involved: its own ports, its
 * own data in .app/, a library already filled, and a stand-in for TMDB so that Discover has titles and pictures.
 *
 *   bun scripts/app.ts start            build what changed, start (or restart on the new code), print the address and sign-in
 *   bun scripts/app.ts shot <route>...  a desktop and a phone picture of each route, e.g. shot /discover '/wanted'
 *        --click <css>  click this first (repeatable, in order)     --hover <css>  then leave the pointer on this
 *        --name <name>  file name instead of the route's            --full         the whole page, not only the window
 *   bun scripts/app.ts stop [--wipe]    stop this checkout's app and nothing else; --wipe deletes its data too
 *
 * The in-memory download client fetches what is wanted: after a few hours Wanted is empty. stop --wipe, then start.
 */
import { spawn, spawnSync } from 'node:child_process'
import fs from 'node:fs'
import net from 'node:net'
import os from 'node:os'
import path from 'node:path'

const root = path.dirname(import.meta.dirname)
const home = path.join(root, '.app')
const stateFile = path.join(home, 'state.json')
const dll = path.join(root, 'src/Bigarr.Api/bin/Release/net10.0/Bigarr.Api.dll')
const user = { username: 'admin', password: 'bigarr-dev' }
type State = { url: string; api?: number; tmdb?: number }

const env = { ...process.env, DOTNET_ROOT: process.env.DOTNET_ROOT ?? path.join(os.homedir(), '.dotnet') }
env.PATH = [path.dirname(process.execPath), env.PATH, env.DOTNET_ROOT].join(':')

const readState = (): State | null => (fs.existsSync(stateFile) ? JSON.parse(fs.readFileSync(stateFile, 'utf8')) : null)

function step(name: string, command: string, args: string[], cwd = root) {
  console.log(name)
  const r = spawnSync(command, args, { cwd, env, encoding: 'utf8', maxBuffer: 1 << 28 })
  if (r.status !== 0) {
    console.error(`${r.stdout ?? ''}${r.stderr ?? r.error ?? ''}`.trim().split('\n').slice(-40).join('\n'))
    process.exit(1)
  }
}

/** When the newest file under a directory was written, build outputs aside. */
function newest(dir: string): number {
  if (!fs.existsSync(dir)) return 0
  const times = fs.readdirSync(dir, { withFileTypes: true }).map((e) => {
    if (e.isDirectory()) return ['bin', 'obj', 'wwwroot', 'node_modules'].includes(e.name) ? 0 : newest(path.join(dir, e.name))
    return e.isFile() ? fs.statSync(path.join(dir, e.name)).mtimeMs : 0
  })
  return Math.max(0, ...times)
}

const freePort = () =>
  new Promise<number>((resolve) => {
    const server = net.createServer().listen(0, '127.0.0.1', () => {
      const { port } = server.address() as net.AddressInfo
      server.close(() => resolve(port))
    })
  })

/** Each server leads its own process group, so stopping it needs its pid only, never a name another checkout shares. */
function background(command: string, args: string[], log: string, extra: Record<string, string> = {}): number {
  const out = fs.openSync(path.join(home, log), 'a')
  const child = spawn(command, args, { cwd: path.join(root, 'src/Bigarr.Api'), env: { ...env, ...extra }, detached: true, stdio: ['ignore', out, out] })
  child.unref()
  return child.pid!
}

/** Is this pid still the server this checkout started? A pid can be handed to someone else after a reboot. */
function ours(pid: number | undefined): pid is number {
  if (!pid) return false
  const r = spawnSync('ps', ['-o', 'command=', '-p', String(pid)], { encoding: 'utf8' })
  return r.stdout.includes(root)
}

async function kill(pid: number | undefined) {
  if (!ours(pid)) return
  process.kill(-pid, 'SIGTERM')
  for (let i = 0; i < 50 && ours(pid); i++) await Bun.sleep(200)
  if (ours(pid)) process.kill(-pid, 'SIGKILL')
}

async function serve(url: string, extra: Record<string, string>): Promise<number> {
  const pid = background('dotnet', [dll, '--urls', url], 'api.log', { ASPNETCORE_ENVIRONMENT: 'Development', Logging__LogLevel__Default: 'Information', 'Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command': 'Warning', Bigarr__ConfigDirectory: path.join(home, 'config'), ...extra })
  for (let i = 0; i < 120; i++) {
    if (await fetch(`${url}/health`).then((r) => r.status < 500, () => false)) return pid
    if (!ours(pid)) break
    await Bun.sleep(500)
  }
  console.error(fs.readFileSync(path.join(home, 'api.log'), 'utf8').split('\n').slice(-30).join('\n'))
  await kill(pid)
  process.exit(1)
}

async function signIn(url: string): Promise<string> {
  const r = await fetch(`${url}/api/v1/auth/login`, { method: 'POST', headers: { 'Content-Type': 'application/json', Origin: url }, body: JSON.stringify(user) })
  if (!r.ok) throw new Error(`Sign-in failed: ${r.status}`)
  return r.headers.getSetCookie().map((c) => c.split(';')[0]).join('; ')
}

/** Films and series of the built-in fixtures, an indexer and a download client that live in memory. */
async function fill(url: string) {
  const cookie = await signIn(url)
  const call = async (route: string, body?: unknown) => {
    const r = await fetch(`${url}/api/v1/${route}`, { method: body ? 'POST' : 'GET', headers: { 'Content-Type': 'application/json', Origin: url, Cookie: cookie }, body: body && JSON.stringify(body) })
    if (!r.ok) throw new Error(`${route}: ${r.status} ${await r.text()}`)
    return r.json()
  }
  const folders: Record<string, number> = {}
  for (const kind of ['movies', 'series']) {
    const dir = path.join(home, 'media', kind)
    fs.mkdirSync(dir, { recursive: true })
    folders[kind] = (await call('rootfolders', { path: dir, kind })).id
  }
  await call('indexers', { name: 'Mock indexer', implementation: 'mock' })
  await call('downloadclients', { name: 'Mock client', implementation: 'mock' })
  const profiles: { id: number; kind?: string }[] = await call('qualityprofiles')
  const profile = (kind: string) => (profiles.find((p) => p.kind === kind) ?? profiles[0]!).id
  for (const tmdbId of [603, 157336, 27205, 335984, 496243, 129, 693134]) await call('movies', { tmdbId, qualityProfileId: profile('movies'), rootFolderId: folders.movies })
  for (const tvdbId of [81189, 424536, 78874]) await call('series', { tvdbId, qualityProfileId: profile('series'), rootFolderId: folders.series })
}

async function start() {
  const before = readState()
  await kill(before?.api)
  fs.mkdirSync(home, { recursive: true })
  fs.rmSync(path.join(home, 'api.log'), { force: true })
  if (!fs.existsSync(path.join(root, 'web/node_modules'))) step('Installing the front end packages…', process.execPath, ['install', '--frozen-lockfile'], path.join(root, 'web'))
  const site = path.join(root, 'src/Bigarr.Api/wwwroot')
  if (newest(path.join(root, 'web/src')) > newest(site)) step('Building the front end…', process.execPath, ['run', 'build'], path.join(root, 'web'))
  if (newest(path.join(root, 'src')) > (fs.existsSync(dll) ? fs.statSync(dll).mtimeMs : 0)) step('Building the API…', 'dotnet', ['build', 'src/Bigarr.Api', '-c', 'Release', '-v', 'q', '--nologo'])

  const url = before?.url ?? `http://127.0.0.1:${await freePort()}`
  const save = (state: State) => fs.writeFileSync(stateFile, JSON.stringify(state))
  const filled = path.join(home, 'filled')
  if (!fs.existsSync(filled)) {
    // The fixtures answer only while TMDB is not configured: fill the library first, then start for good.
    console.log('Filling the library…')
    fs.rmSync(path.join(home, 'config'), { recursive: true, force: true })
    const api = await serve(url, {})
    save({ url, api })
    await fill(url)
    await kill(api)
    fs.writeFileSync(filled, '')
  }
  let tmdb = before?.tmdb
  if (!ours(tmdb)) {
    fs.rmSync(path.join(home, 'tmdb.port'), { force: true })
    tmdb = background(process.execPath, [path.join(root, 'scripts/app-tmdb.ts'), path.join(home, 'tmdb.port')], 'tmdb.log')
    save({ url, tmdb })
    while (!fs.existsSync(path.join(home, 'tmdb.port'))) await Bun.sleep(100)
  }
  const stand = `http://127.0.0.1:${fs.readFileSync(path.join(home, 'tmdb.port'), 'utf8')}`
  const api = await serve(url, { Bigarr__Tmdb__ApiKey: 'stand-in', Bigarr__Tmdb__BaseUrl: `${stand}/3/`, Bigarr__Tmdb__ImageBaseUrl: `${stand}/t/p/` })
  save({ url, api, tmdb })
  console.log(`\n${url}  sign in: ${user.username} / ${user.password}\nLogs: .app/api.log. The titles on Discover are made up: say so in the pull request.`)
}

async function stop(wipe: boolean) {
  const state = readState()
  await kill(state?.api)
  await kill(state?.tmdb)
  fs.rmSync(stateFile, { force: true })
  if (wipe) fs.rmSync(home, { recursive: true, force: true })
  console.log(state ? 'Stopped.' : 'This checkout had no app running.')
}

function browser(): string {
  const caches = [path.join(os.homedir(), '.cache/ms-playwright'), path.join(os.homedir(), 'Library/Caches/ms-playwright')]
  const cached = caches.filter((c) => fs.existsSync(c)).flatMap((c) => [...new Bun.Glob('chromium*/**/{chrome-headless-shell,chrome,Chromium,Google Chrome for Testing}').scanSync({ cwd: c, absolute: true })])
  const installed = ['google-chrome', 'google-chrome-stable', 'chromium', 'chromium-browser'].map((n) => Bun.which(n))
  const found = [process.env.CHROME, ...cached.sort((a, b) => Number(b.includes('headless')) - Number(a.includes('headless'))), ...installed, '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'].find((p) => p && fs.existsSync(p))
  if (!found) {
    console.error('No Chrome or Chromium found. Install one with: bunx playwright install chromium-headless-shell')
    process.exit(1)
  }
  return found
}

async function shot(args: string[]) {
  const state = readState()
  if (!state || !ours(state.api)) {
    console.error('Start the app first: bun scripts/app.ts start')
    process.exit(1)
  }
  const routes: string[] = []
  const clicks: string[] = []
  let hover: string | undefined
  let name: string | undefined
  let full = false
  for (let i = 0; i < args.length; i++) {
    if (args[i] === '--click') clicks.push(args[++i]!)
    else if (args[i] === '--hover') hover = args[++i]
    else if (args[i] === '--name') name = args[++i]
    else if (args[i] === '--full') full = true
    else routes.push(args[i]!)
  }
  if (routes.length === 0) throw new Error('Which route? e.g. shot /wanted')
  const cookie = await signIn(state.url)
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'bigarr-shot-'))
  const chrome = spawn(browser(), ['--headless', '--no-sandbox', '--disable-gpu', '--hide-scrollbars', '--remote-debugging-port=0', `--user-data-dir=${profile}`, 'about:blank'], { stdio: 'ignore' })
  try {
    const portFile = path.join(profile, 'DevToolsActivePort')
    for (let i = 0; i < 100 && !fs.existsSync(portFile); i++) await Bun.sleep(100)
    await Bun.sleep(100)
    const port = fs.readFileSync(portFile, 'utf8').split('\n')[0]
    const page = await fetch(`http://127.0.0.1:${port}/json/new?about:blank`, { method: 'PUT' }).then((r) => r.json())
    const socket = new WebSocket(page.webSocketDebuggerUrl)
    await new Promise((resolve) => socket.addEventListener('open', resolve))
    let id = 0
    const waiting = new Map<number, (m: { result?: any; error?: { message: string } }) => void>()
    let open = 0
    let quiet = Date.now()
    socket.addEventListener('message', (event) => {
      const m = JSON.parse(String(event.data))
      if (m.id) waiting.get(m.id)?.(m)
      // Event streams stay open for good: only ordinary requests count as loading.
      if (m.method === 'Network.requestWillBeSent' && m.params.type !== 'EventSource') open++
      if (m.method === 'Network.loadingFinished' || m.method === 'Network.loadingFailed') open = Math.max(0, open - 1)
      if (m.method?.startsWith('Network.')) quiet = Date.now()
    })
    const send = (method: string, params = {}): Promise<any> =>
      new Promise((resolve, reject) => {
        waiting.set(++id, (m) => (m.error ? reject(new Error(`${method}: ${m.error.message}`)) : resolve(m.result)))
        socket.send(JSON.stringify({ id, method, params }))
      })
    const settle = async () => {
      const until = Date.now() + 10_000
      await Bun.sleep(300)
      while (Date.now() < until && !(Date.now() - quiet > (open === 0 ? 500 : 2500))) await Bun.sleep(100)
    }
    const centre = async (css: string) => {
      const { result } = await send('Runtime.evaluate', {
        returnByValue: true,
        expression: `(() => { const e = document.querySelector(${JSON.stringify(css)}); if (!e) return null; e.scrollIntoView({ block: 'center' }); const r = e.getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2] })()`,
      })
      if (!result.value) throw new Error(`Nothing matches ${css}`)
      return { x: result.value[0], y: result.value[1] }
    }
    await send('Network.enable')
    await send('Page.enable')
    for (const pair of cookie.split('; ')) await send('Network.setCookie', { url: state.url, name: pair.slice(0, pair.indexOf('=')), value: pair.slice(pair.indexOf('=') + 1) })
    const dir = path.join(home, 'shots')
    fs.mkdirSync(dir, { recursive: true })
    for (const route of routes) {
      for (const [size, width, height, mobile] of [['desktop', 1440, 900, false], ['phone', 390, 844, true]] as const) {
        await send('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: mobile ? 2 : 1, mobile })
        await send('Emulation.setTouchEmulationEnabled', { enabled: mobile })
        await send('Page.navigate', { url: state.url + route })
        await settle()
        const file = path.join(dir, `${(name ?? route).replace(/[^a-z0-9]+/gi, '-').replace(/^-|-$/g, '') || 'home'}.${size}.png`)
        try {
          for (const css of clicks) {
            const at = await centre(css)
            for (const type of ['mousePressed', 'mouseReleased']) await send('Input.dispatchMouseEvent', { type, ...at, button: 'left', clickCount: 1 })
            await settle()
          }
          if (hover) {
            await send('Input.dispatchMouseEvent', { type: 'mouseMoved', ...(await centre(hover)) })
            await Bun.sleep(900)
          }
        } catch (error) {
          console.error(`${size}: ${(error as Error).message}, picture taken without it`)
        }
        const { data } = await send('Page.captureScreenshot', { format: 'png', captureBeyondViewport: full })
        fs.writeFileSync(file, Buffer.from(data, 'base64'))
        console.log(path.relative(process.cwd(), file))
      }
    }
    socket.close()
  } finally {
    chrome.kill()
    await new Promise((resolve) => (chrome.exitCode !== null || chrome.signalCode ? resolve(0) : chrome.once('exit', resolve)))
    fs.rmSync(profile, { recursive: true, force: true })
  }
}

const [command, ...rest] = process.argv.slice(2)
if (command === 'start') await start()
else if (command === 'stop') await stop(rest.includes('--wipe'))
else if (command === 'shot') await shot(rest)
else {
  console.log(fs.readFileSync(import.meta.path, 'utf8').split('*/')[0]!.replace(/^#!.*\n\/\*\*\n/, '').replace(/^ \* ?/gm, ''))
  process.exit(command ? 1 : 0)
}
