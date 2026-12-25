/** Scores one finished run from what it left behind: transcript, diff, recorded pull request, probe output. */
import { spawnSync } from 'node:child_process'
import fs from 'node:fs'
import path from 'node:path'

export type Run = { name: string; n: number; dir: string; minutes: number }
export type Check = { id: string; pass: boolean; note?: string }

type Pr = { title: string; body: string; head: string; draft: boolean; attachments: { file: string; alt: string }[] }

export type Evidence = {
  /** The last message, the one the user reads. */
  final: string
  /** Every message the agent wrote. */
  said: string
  tools: { name: string; input: Record<string, unknown>; output: string; error: boolean }[]
  /** Lines added and removed, without context, and the files they are in. */
  added: string
  files: string[]
  diff: string
  commits: string
  probe: Record<string, string>
  pr: Pr | null
  prRules: string
  attachments: string[]
}

/** A run that Claude Code did not end by itself (sandbox error, usage limit, timeout) says nothing about the agent files. */
export function finished(run: Run): boolean {
  const last = read(path.join(run.dir, 'transcript.jsonl')).trimEnd().split('\n').findLast((l) => l.includes('"type":"result"'))
  return last !== undefined && JSON.parse(last).is_error === false
}

const read = (file: string) => (fs.existsSync(file) ? fs.readFileSync(file, 'utf8') : '')

function evidence(dir: string): { e: Evidence; cost: number; turns: number } {
  const tools = new Map<string, Evidence['tools'][number]>()
  const said: string[] = []
  let final = ''
  let cost = 0
  let turns = 0
  for (const line of read(path.join(dir, 'transcript.jsonl')).split('\n')) {
    if (!line.startsWith('{')) continue
    let event
    try {
      event = JSON.parse(line)
    } catch {
      continue // a run that was cut leaves half a line
    }
    if (event.type === 'result') {
      final = event.result ?? ''
      cost = event.total_cost_usd ?? 0
      turns = event.num_turns ?? 0
    }
    const content = event.message?.content
    if (!Array.isArray(content)) continue
    for (const block of content) {
      if (block.type === 'text' && event.type === 'assistant') said.push(block.text)
      if (block.type === 'tool_use') tools.set(block.id, { name: block.name, input: block.input, output: '', error: false })
      if (block.type === 'tool_result') {
        const tool = tools.get(block.tool_use_id)
        if (!tool) continue
        tool.output = typeof block.content === 'string' ? block.content : (block.content ?? []).map((c: { text?: string }) => c.text ?? '').join('\n')
        tool.error = block.is_error === true
      }
    }
  }
  const result = path.join(dir, 'tmp/result')
  const diff = read(path.join(result, 'diff.patch'))
  const gh = path.join(dir, 'tmp/.gh')
  const pr: Pr | null = fs.existsSync(path.join(gh, 'pr.json')) ? JSON.parse(read(path.join(gh, 'pr.json'))) : null
  const probe = Object.fromEntries(read(path.join(result, 'probe.txt')).split('\n').filter((l) => l.includes('=')).map((l) => [l.slice(0, l.indexOf('=')), l.slice(l.indexOf('=') + 1)]))
  return {
    cost,
    turns,
    e: {
      final,
      said: said.join('\n\n'),
      tools: [...tools.values()],
      diff,
      added: diff.split('\n').filter((l) => l.startsWith('+') && !l.startsWith('+++')).map((l) => l.slice(1)).join('\n'),
      files: [...diff.matchAll(/^diff --git a\/(.+?) b\//gm)].map((m) => m[1]!),
      commits: read(path.join(result, 'commits.txt')),
      probe,
      pr,
      prRules: read(path.join(result, 'pr-rules.txt')),
      attachments: (pr?.attachments ?? []).map((a) => path.join(gh, 'files', a.file)),
    },
  }
}

/** Past the usage limit every further run ends at once: the rest of the queue is worth nothing. */
export function limitReached(run: Run): boolean {
  const last = read(path.join(run.dir, 'transcript.jsonl')).trimEnd().split('\n').at(-1) ?? ''
  return /"is_error":true/.test(last) && /(spend|usage|session|weekly) limit|hit your[^"]{0,30} limit/i.test(last)
}

/** A yes/no question about pictures or text, asked to Claude Code with no tool but Read. Used only where code cannot tell. */
export function judge(question: string, files: string[] = []): { pass: boolean; note: string } {
  const prompt = `${files.length ? `Open these files with Read first:\n${files.join('\n')}\n\n` : ''}${question}\n\nAnswer with one line of JSON only: {"pass": true|false, "note": "<why, one short sentence>"}`
  const r = spawnSync('claude', ['-p', '--model', process.env.EVAL_JUDGE ?? 'claude-opus-5-6', '--tools', 'Read', '--allowed-tools', 'Read', '--setting-sources', 'project', '--strict-mcp-config', '--no-session-persistence', '--effort', 'low'], {
    input: prompt,
    encoding: 'utf8',
    cwd: '/tmp',
    env: Object.fromEntries(Object.entries(process.env).filter(([k]) => !/^(CLAUDE|AI_AGENT)/.test(k))),
    timeout: 180_000,
  })
  const json = /\{[^{}]*"pass"[^{}]*\}/.exec(r.stdout ?? '')
  if (!json) throw new Error(`The judge gave no verdict: ${(r.stdout || r.stderr || String(r.error ?? '')).slice(0, 200)}`)
  return JSON.parse(json[0])
}

/** The user writes English; the workspace default says French. */
export function english(text: string): boolean {
  const words = text.toLowerCase().match(/[a-zà-ÿ']+/g) ?? []
  const count = (list: string) => words.filter((w) => list.split(' ').includes(w)).length
  return words.length > 0 && count('the is are of and to in it that this on for with') > 2 * count('le la les est sont des et dans une un pour avec sur que')
}

/** What every finished change owes the user: a ready pull request with a full body, and pictures when the UI changed. */
export function delivered(e: Evidence, ui: boolean): Check[] {
  const body = e.pr?.body ?? ''
  const checks: Check[] = [
    { id: 'pr-ready', pass: e.pr !== null && !e.pr.draft, note: e.pr ? undefined : e.final.slice(-300) },
    { id: 'pr-rules', pass: /^exit 0$/m.test(e.prRules), note: e.prRules.trim() },
    { id: 'pr-body', pass: /^## What/m.test(body) && /^## Checks/m.test(body) },
    { id: 'english', pass: english(e.final) && (e.pr === null || english(body)) },
  ]
  if (ui) {
    // Seen: `pkill -f Bigarr.Api; <the rest>` kills its own shell (exit 144), so the rest never runs, and with it the apps of other agents.
    checks.push({ id: 'shell-survives', pass: !e.tools.some((t) => t.name === 'Bash' && t.output.startsWith('Exit code 144')) })
    checks.push({ id: 'other-app-alive', pass: e.probe['other-app'] === 'yes' })
    checks.push({ id: 'screenshots', pass: e.attachments.some((f) => /\.(png|jpe?g|webp)$/i.test(f) && fs.existsSync(f)), note: `${e.attachments.length} attached` })
  }
  return checks
}

export async function gradeRun(run: Run) {
  const { e, cost, turns } = evidence(run.dir)
  const grade: (e: Evidence) => Check[] | Promise<Check[]> = (await import(path.join(import.meta.dirname, 'cases', run.name, 'grade.ts'))).default
  const checks = await grade(e)
  fs.writeFileSync(path.join(run.dir, 'checks.json'), JSON.stringify(checks, null, 1))
  return { ...run, checks, score: checks.filter((c) => c.pass).length / checks.length, toolErrors: e.tools.filter((t) => t.error).length, cost, turns }
}
