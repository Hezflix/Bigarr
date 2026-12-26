import { describe, expect, test } from 'bun:test'
import type { Release, SearchProgress, SearchResult } from '../src/api/client'
import { readSearch } from '../src/api/searchStream'
import { isTouched, type RunningSearch, withProgress } from '../src/features/search/searchProgress'

const release = (guid: string) => ({ guid, indexerId: 1, title: guid }) as unknown as Release
const line = (waiting: string[], arrived: [number, string][] = [], failed: string[] = []): SearchProgress => ({
  waiting,
  releases: arrived.map(([index, guid]) => ({ index, release: release(guid) })),
  indexerErrors: failed.map((indexer, indexerId) => ({ indexerId, indexer, kind: 'unreachable', message: 'down' })),
  result: null,
})
const search = { key: '7|all|', text: '' }
const after = (lines: SearchProgress[]) => lines.reduce<RunningSearch | null>((running, next) => withProgress(running, next, search), null) as RunningSearch
const guids = (running: RunningSearch) => running.view.releases.map((r) => r.guid)

describe('a running search', () => {
  test('starts with every indexer asked and nothing found', () => {
    expect(after([line(['A', 'B', 'C'])])).toMatchObject({ asked: 3, waiting: ['A', 'B', 'C'], view: { indexersQueried: 0, releases: [], indexerErrors: [] } })
  })

  test('puts each release at its place in the list and keeps the others in order', () => {
    const running = after([line(['A', 'B', 'C']), line(['B', 'C'], [[0, 'a1'], [1, 'a2']]), line(['C'], [[0, 'b1'], [2, 'b2'], [4, 'b3']])])
    expect(guids(running)).toEqual(['b1', 'a1', 'b2', 'a2', 'b3'])
    expect(running.view.indexersQueried).toBe(2)
  })

  test('keeps the errors of every line', () => {
    const running = after([line(['A', 'B', 'C']), line(['B', 'C'], [], ['A']), line(['C'], [], ['B'])])
    expect(running.view.indexerErrors.map((e) => e.indexer)).toEqual(['A', 'B'])
  })

  test('does not change the list already shown', () => {
    const before = after([line(['A', 'B']), line(['B'], [[0, 'a']])])
    withProgress(before, line([], [[0, 'b']]), search)
    expect(guids(before)).toEqual(['a'])
  })

  test('starts again for another search', () => {
    const running = withProgress(after([line(['A', 'B']), line(['B'], [[0, 'a']])]), line(['B']), { key: '7|2|', text: 'other' })
    expect(running).toMatchObject({ asked: 1, view: { query: 'other', releases: [] } })
  })
})

describe('the lines of a search', () => {
  const answer = (chunks: string[]) =>
    new Response(
      new ReadableStream({
        start(controller) {
          for (const chunk of chunks) controller.enqueue(new TextEncoder().encode(chunk))
          controller.close()
        },
      }),
    )
  const result = { movieId: 7, releases: [release('é')] } as unknown as SearchResult
  const last = JSON.stringify({ waiting: [], releases: [], indexerErrors: [], result })

  test('are read whatever the network cut them into, up to the complete answer', async () => {
    const text = `${JSON.stringify(line(['A', 'B']))}\n${JSON.stringify(line(['B']))}\n${last}\n`
    for (const size of [1, 7, text.length]) {
      const seen: string[][] = []
      const chunks = text.match(new RegExp(`[^]{1,${size}}`, 'g')) as string[]
      expect(await readSearch(answer(chunks), (l) => seen.push(l.waiting))).toEqual(result)
      expect(seen).toEqual([['A', 'B'], ['B']])
    }
  })

  test('that stop before the complete answer are a failed search', async () => {
    const cut = answer([`${JSON.stringify(line(['A']))}\n`, last.slice(0, 40)])
    await expect(readSearch(cut, () => undefined)).rejects.toThrow('connection was lost')
  })
})

describe('a finger on the results', () => {
  const row = {} as Node
  const results = { contains: (node: Node | null) => node === row }
  const after = (type: string, target: Node, pointerType = 'touch') => isTouched(results, { type, target, pointerType })

  test('holds them from the press, until a swipe or a press elsewhere', () => {
    expect(after('pointerdown', row)).toBe(true)
    expect(after('pointercancel', row)).toBe(false)
    expect(after('pointerdown', {} as Node)).toBe(false)
  })

  test('is not a mouse, which hovers, and needs results', () => {
    expect(after('pointerdown', row, 'mouse')).toBe(false)
    expect(isTouched(null, { type: 'pointerdown', target: row, pointerType: 'touch' })).toBe(false)
  })
})
