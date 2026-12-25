#!/usr/bin/env bun
/**
 * Runs the agent cases with Claude Code itself (`claude -p`, on the subscription of whoever runs it) and scores them.
 *   bun evals/run.ts [--variant worktree|<git ref>] [--case <name>[,<name>]] [--runs 3] [--jobs 3] [--model claude-opus-5-6]
 *                    [--effort <level>] [--label <name>] [--regrade <results dir>]
 */
import { spawn, spawnSync } from 'node:child_process'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import { parseArgs } from 'node:util'
import { type Check, finished, gradeRun, limitReached, type Run } from './graders'

const here = import.meta.dirname
const repo = path.dirname(here)
const cache = process.env.EVAL_CACHE ?? path.join(os.homedir(), '.cache/bigarr-evals')
const { values: opt } = parseArgs({
  options: {
    variant: { type: 'string', default: 'worktree' },
    base: { type: 'string', default: 'origin/main' },
    case: { type: 'string' },
    runs: { type: 'string', default: '3' },
    jobs: { type: 'string', default: '3' },
    model: { type: 'string', default: 'claude-opus-5-6' },
    effort: { type: 'string' },
    label: { type: 'string' },
    minutes: { type: 'string', default: '60' },
    regrade: { type: 'string' },
  },
})

function sh(command: string, args: string[], cwd = repo): string {
  const r = spawnSync(command, args, { cwd, encoding: 'utf8', maxBuffer: 1 << 28 })
  if (r.status !== 0) throw new Error(`${command} ${args.join(' ')}\n${r.stderr || r.stdout}`)
  return r.stdout.trim()
}

/** The code every run starts from, built once: runs only lay a thin layer over it. Same code for every variant. */
function template(): string {
  const sha = sh('git', ['rev-parse', opt.base!])
  const dir = path.join(cache, 'template', sha)
  if (fs.existsSync(`${dir}.ready`)) return dir
  console.log(`Building the base ${sha.slice(0, 7)} once…`)
  fs.rmSync(dir, { recursive: true, force: true })
  fs.mkdirSync(path.dirname(dir), { recursive: true })
  sh('git', ['clone', '-q', '--no-hardlinks', '--no-local', repo, dir])
  sh('git', ['checkout', '-q', '-B', 'main', sha], dir)
  const prepareRun = fs.mkdtempSync(path.join(cache, 'prepare-'))
  const build = '(cd web && bun install --frozen-lockfile && bun run build) && dotnet build src/Bigarr.Api -c Release'
  const r = spawnSync(path.join(here, 'sandbox/enter.sh'), [prepareRun, dir, 'direct', 'bash', '-c', build], { stdio: 'inherit' })
  if (r.status !== 0) throw new Error('The base does not build.')
  fs.rmSync(prepareRun, { recursive: true, force: true })
  fs.writeFileSync(`${dir}.ready`, '')
  return dir
}

/** The agent files of the variant: from the working tree as it is, or from a commit. */
function surface(into: string) {
  const list = fs.readFileSync(path.join(here, 'surface.txt'), 'utf8').split('\n').filter(Boolean)
  const files = path.join(into, 'files')
  fs.mkdirSync(files, { recursive: true })
  fs.copyFileSync(path.join(here, 'surface.txt'), path.join(into, 'surface.txt'))
  for (const p of list) {
    if (opt.variant === 'worktree') {
      const tracked = sh('git', ['ls-files', '-co', '--exclude-standard', '--', p]).split('\n').filter((f) => f && fs.existsSync(path.join(repo, f)))
      for (const f of tracked) fs.cpSync(path.join(repo, f), path.join(files, f), { recursive: true })
    } else if (sh('git', ['ls-tree', '--name-only', opt.variant!, '--', p])) {
      const tar = spawnSync('bash', ['-c', `git archive "$1" -- "$2" | tar -x -C "$3"`, '_', opt.variant!, p, files], { cwd: repo })
      if (tar.status !== 0) throw new Error(String(tar.stderr))
    }
  }
}

function runOnce(base: string, name: string, n: number, out: string): Promise<Run> {
  const dir = path.join(out, `${name}-${n}`)
  const caseDir = path.join(here, 'cases', name)
  fs.mkdirSync(path.join(dir, 'tmp'), { recursive: true })
  surface(path.join(dir, 'tmp/surface'))
  // Inside, the home no longer holds this directory.
  fs.copyFileSync(path.join(here, 'sandbox/agent.sh'), path.join(dir, 'tmp/surface/agent.sh'))
  const optional = (file: string) => fs.openSync(fs.existsSync(path.join(caseDir, file)) ? path.join(caseDir, file) : '/dev/null', 'r')
  const fds = [
    fs.openSync(path.join(caseDir, 'prompt.md'), 'r'),
    fs.openSync(path.join(dir, 'transcript.jsonl'), 'w'),
    optional('setup.sh'),
    optional('probe.sh'),
  ]
  const args = ['--model', opt.model!, '--append-system-prompt', fs.readFileSync(path.join(here, 'system-prompt.md'), 'utf8')]
  if (opt.effort) args.push('--effort', opt.effort)
  const started = Date.now()
  return new Promise((resolve) => {
    const child = spawn(path.join(here, 'sandbox/enter.sh'), [dir, base, 'overlay', 'bash', '/tmp/surface/agent.sh', ...args], {
      stdio: ['ignore', fs.openSync(path.join(dir, 'sandbox.log'), 'w'), fs.openSync(path.join(dir, 'sandbox.err'), 'w'), ...fds],
      env: { ...process.env, BASH_DEFAULT_TIMEOUT_MS: '900000', BASH_MAX_TIMEOUT_MS: '1800000' },
    })
    const timer = setTimeout(() => child.kill('SIGKILL'), Number(opt.minutes) * 60_000)
    child.on('exit', () => {
      clearTimeout(timer)
      for (const fd of fds) fs.closeSync(fd)
      // The layers hold a copy of every file the run touched: keep what the graders read, drop the rest.
      for (const d of ['upper', 'work', 'home']) spawnSync('bash', ['-c', 'chmod -R u+rwX "$1" 2>/dev/null; rm -rf "$1"', '_', path.join(dir, d)])
      const run = { name, n, dir, minutes: (Date.now() - started) / 60_000 }
      fs.writeFileSync(path.join(dir, 'run.json'), JSON.stringify(run))
      resolve(run)
    })
  })
}

type Scored = Run & { checks: Check[]; score: number; toolErrors: number; cost: number; turns: number }

function report(scored: Scored[], out: string) {
  const names = [...new Set(scored.map((s) => s.name))].sort()
  const lines = [`# ${path.basename(out)}`, '', `Variant \`${opt.variant}\`, base \`${opt.base}\`, model \`${opt.model}\``, '']
  let sum = 0
  lines.push('| Case | Check | Passed |', '|---|---|---|')
  for (const name of names) {
    const runs = scored.filter((s) => s.name === name)
    for (const id of runs[0]!.checks.map((c) => c.id)) {
      const passed = runs.filter((r) => r.checks.find((c) => c.id === id)?.pass).length
      lines.push(`| ${name} | ${id} | ${passed}/${runs.length} |`)
    }
    const mean = runs.reduce((a, r) => a + r.score, 0) / runs.length
    sum += mean
    const avg = (f: (r: Scored) => number) => (runs.reduce((a, r) => a + f(r), 0) / runs.length).toFixed(1)
    lines.push(`| **${name}** | **score** (${avg((r) => r.minutes)} min, ${avg((r) => r.turns)} turns, ${avg((r) => r.toolErrors)} tool errors) | **${Math.round(mean * 100)}%** |`)
  }
  lines.push('', `**Overall: ${Math.round((sum / names.length) * 100)}%** (mean of the cases)`)
  fs.writeFileSync(path.join(out, 'report.md'), `${lines.join('\n')}\n`)
  fs.writeFileSync(path.join(out, 'scores.json'), JSON.stringify(scored, null, 1))
  console.log(lines.join('\n'))
}

const all = fs.readdirSync(path.join(here, 'cases')).filter((d) => fs.existsSync(path.join(here, 'cases', d, 'prompt.md')))
if (opt.regrade) {
  const out = path.resolve(opt.regrade)
  const runs = fs.readdirSync(out).filter((d) => fs.existsSync(path.join(out, d, 'run.json'))).map((d) => ({ ...JSON.parse(fs.readFileSync(path.join(out, d, 'run.json'), 'utf8')), dir: path.join(out, d) }) as Run)
  report(await Promise.all(runs.filter(finished).map(gradeRun)), out)
} else {
  const picked = opt.case ? opt.case.split(',') : all
  const unknown = picked.filter((c) => !all.includes(c))
  if (unknown.length) throw new Error(`No case ${unknown.join(', ')}. Cases: ${all.join(', ')}`)
  const base = template()
  const out = path.join(cache, 'results', `${new Date().toISOString().slice(0, 16).replace(':', '')}-${opt.label ?? opt.variant!.replaceAll('/', '-')}`)
  const queue = Array.from({ length: Number(opt.runs) }, (_, i) => picked.map((name) => ({ name, n: i + 1 }))).flat()
  const scored: Scored[] = []
  console.log(`${queue.length} runs, ${opt.jobs} at a time → ${out}`)
  await Promise.all(
    Array.from({ length: Number(opt.jobs) }, async () => {
      for (let next = queue.shift(); next; next = queue.shift()) {
        const run = await runOnce(base, next.name, next.n, out)
        if (!finished(run)) {
          console.log(`${next.name}-${next.n}: INVALID, Claude Code did not finish (${run.minutes.toFixed(1)} min): see ${run.dir}`)
          if (limitReached(run) && queue.length) console.log(`Usage limit reached: ${queue.splice(0).length} runs skipped. Score the finished ones later with --regrade ${out}`)
          continue
        }
        const s = await gradeRun(run).catch((error: Error) => console.log(`${next.name}-${next.n}: NOT SCORED, ${error.message}`))
        if (!s) continue
        scored.push(s)
        console.log(`${next.name}-${next.n}: ${Math.round(s.score * 100)}% in ${s.minutes.toFixed(1)} min; failed: ${s.checks.filter((c) => !c.pass).map((c) => c.id).join(', ') || 'none'}`)
      }
    }),
  )
  if (scored.length < picked.length * Number(opt.runs)) console.log('Some runs are invalid and left out of the scores.')
  if (scored.length) report(scored, out)
}
