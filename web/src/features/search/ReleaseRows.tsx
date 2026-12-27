import { Fragment, memo, type ReactNode, type RefObject, useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { defaultRangeExtractor, type Range, useVirtualizer } from '@tanstack/react-virtual'
import { TableBody } from '@/components/ui/table'
import { ALL_MOUNTED, mountedRows, rowHeight, rowKeys, widestRows } from './releaseRowsModel'

type AnyRelease = Parameters<typeof rowHeight>[0]

type Props<R> = {
  /** Every release, in order. */
  items: readonly R[]
  /** How wide a release's texts are, column by column. The same function on every render. */
  widths: (item: R) => readonly number[]
  /** The row to light: mounted wherever it is, so that it can be scrolled to. */
  flash: string | null
  columns: number
  children: (item: R) => ReactNode
}

/**
 * The body of a search's results. A list that has been long stays virtualized: its rows keep their state if it gets short.
 * One that grows long on screen is virtualized once nobody can notice, for its rows are mounted anew.
 */
export function ReleaseRows<R extends AnyRelease>(props: Props<R>) {
  const { items, children } = props
  const bodyRef = useRef<HTMLTableSectionElement>(null)
  const [long, setLong] = useState(items.length > ALL_MOUNTED)
  if (!long && items.length > ALL_MOUNTED && isIdle(bodyRef.current)) setLong(true)
  if (long) return <LongRows {...props} />
  const keys = rowKeys(items)
  return (
    <TableBody ref={bodyRef}>
      {items.map((item, index) => (
        <Fragment key={keys[index]}>{children(item)}</Fragment>
      ))}
    </TableBody>
  )
}

/** The box that scrolls: the one around the table's own. */
const frameOf = (body: HTMLElement | null) => body?.closest('[data-slot=table-container]')?.parentElement ?? null

/** Whether the rows can be mounted anew unnoticed: none scrolled past or focused, no menu or reasons open, no dialog over them. */
function isIdle(body: HTMLElement | null): boolean {
  if (!body) return true
  if (frameOf(body)?.scrollTop || body.contains(document.activeElement)) return false
  return !body.querySelector('[aria-expanded="true"]') && !body.closest('[aria-hidden="true"]')
}

/** The browser keeps what is on screen in place when a row above it changes height; the virtualizer does it where it cannot. */
const browserAnchors = globalThis.CSS?.supports('overflow-anchor', 'auto') ?? false

/**
 * The body of a long table: only the rows near the visible part of its scrolling frame are mounted, and empty rows hold
 * the place of the others. The columns still size themselves on their content: the row with the widest text of each
 * column stays mounted. So does the last row clicked or focused, for what it holds: its focus, its open menu or reasons.
 */
function LongRows<R extends AnyRelease>({ items, widths, flash, columns, children }: Props<R>) {
  const topRef = useRef<HTMLTableSectionElement>(null)
  const [used, setUsed] = useState<string | null>(null)
  const keys = useMemo(() => rowKeys(items), [items])
  const widest = useMemo(() => widestRows(items, widths), [items, widths])
  const lit = flash === null ? -1 : keys.indexOf(flash)
  const usedRow = used === null ? -1 : keys.indexOf(used)

  const virtualizer = useVirtualizer({
    count: items.length,
    getScrollElement: () => frameOf(topRef.current),
    getItemKey: useCallback((index: number) => keys[index], [keys]),
    estimateSize: (index) => rowHeight(items[index]),
    rangeExtractor: useCallback((range: Range) => mountedRows(defaultRangeExtractor(range), range.count, [...widest, lit], usedRow), [widest, lit, usedRow]),
    overscan: 8,
  })
  virtualizer.shouldAdjustScrollPositionOnItemSizeChange = browserAnchors ? () => false : undefined

  useArrival(topRef, flash)

  const rows = virtualizer.getVirtualItems()
  return (
    <>
      <tbody ref={topRef} />
      {rows.map((row, i) => {
        const key = keys[row.index]
        return (
          <Fragment key={key}>
            <Gap height={row.start - (i === 0 ? 0 : rows[i - 1].end)} columns={columns} />
            <tbody
              data-index={row.index}
              ref={virtualizer.measureElement}
              className={row.index === items.length - 1 ? '[&_tr:last-child]:border-0' : undefined}
              onFocusCapture={() => setUsed(key)}
              onClickCapture={() => setUsed(key)}
            >
              <Row item={items[row.index]} render={children as (item: unknown) => ReactNode} />
            </tbody>
          </Fragment>
        )
      })}
      <Gap height={virtualizer.getTotalSize() - (rows.at(-1)?.end ?? 0)} columns={columns} />
    </>
  )
}

/**
 * The End key and the scroll to the row to light aim at where the bottom or the row was guessed to be, and the rows
 * passed on the way can be higher: each time the scroll stops, go on until there, unless the user did something else.
 */
function useArrival(body: RefObject<HTMLElement | null>, flash: string | null) {
  const goal = useRef<{ row: string } | 'end' | null>(null)
  useEffect(() => {
    if (flash !== null) goal.current = { row: flash }
  }, [flash])
  useEffect(() => {
    const frame = frameOf(body.current)
    if (!frame) return
    const onKey = (event: KeyboardEvent) => {
      goal.current = event.key === 'End' ? 'end' : null
    }
    const forget = () => {
      goal.current = null
    }
    const goOn = () => {
      if (goal.current === 'end') frame.scrollTo(0, frame.scrollHeight)
      else if (goal.current) frame.querySelector(`[data-release-key="${CSS.escape(goal.current.row)}"]`)?.scrollIntoView({ block: 'nearest' })
    }
    // Two frames later: the rows that just came on screen have their real heights by then.
    const onScrollEnd = () => requestAnimationFrame(() => requestAnimationFrame(goOn))
    const others = ['wheel', 'touchstart', 'pointerdown'] as const
    window.addEventListener('keydown', onKey)
    for (const type of others) window.addEventListener(type, forget, { passive: true })
    frame.addEventListener('scrollend', onScrollEnd)
    return () => {
      window.removeEventListener('keydown', onKey)
      for (const type of others) window.removeEventListener(type, forget)
      frame.removeEventListener('scrollend', onScrollEnd)
    }
  }, [body])
}

/** Scrolling renders the table again, not the rows already there. */
const Row = memo(function Row({ item, render }: { item: unknown; render: (item: unknown) => ReactNode }) {
  return render(item)
})

/** The place of the rows not mounted. Its border is a row's: the table shares it with the next one, which would else be lower. */
function Gap({ height, columns }: { height: number; columns: number }) {
  if (height < 1) return null
  return (
    <tbody aria-hidden="true">
      <tr className="border-b border-transparent" style={{ height }}>
        <td colSpan={columns} />
      </tr>
    </tbody>
  )
}
