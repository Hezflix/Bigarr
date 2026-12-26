import { Fragment, memo, type ReactNode, useCallback, useMemo, useRef, useState } from 'react'
import { defaultRangeExtractor, measureElement, type Range, useWindowVirtualizer } from '@tanstack/react-virtual'
import { useDocumentOffset } from '@/features/library/layout'
import { TableBody } from '@/components/ui/table'
import { ALL_MOUNTED, mountedRows, type RowSize, widestRows } from './checkRowsModel'

/**
 * The height each row had when it was last on screen. Back from a series, the browser scrolls to the same distance from
 * the top: the rows above must take the same height again, though they are not mounted.
 */
const lastHeights = new WeakMap<object, number>()

type Props<T> = {
  /** Every row, in order. */
  items: readonly T[]
  rowKey: (item: T) => string
  size: (item: T) => RowSize
  columns: number
  /** The row's `<tr>`, or several. */
  children: (item: T) => ReactNode
}

/** The body of a check's table. A list that has been long stays virtualized: its rows keep their state if it gets short. */
export function CheckRows<T extends object>(props: Props<T>) {
  const { items, rowKey, children } = props
  const [long, setLong] = useState(items.length > ALL_MOUNTED)
  if (!long && items.length > ALL_MOUNTED) setLong(true)
  if (long) return <LongRows {...props} />
  return (
    <TableBody>
      {items.map((item) => (
        <Fragment key={rowKey(item)}>{children(item)}</Fragment>
      ))}
    </TableBody>
  )
}

/**
 * The body of a long table: only the rows near the viewport are mounted, like in the library, and empty rows hold
 * the place of the others. The columns still size themselves on their content: the row with the widest text of each
 * column stays mounted. So does a row once it is clicked or focused, for what it holds: its focus, its unfolded
 * episodes, its dialog.
 */
function LongRows<T extends object>({ items, rowKey, size, columns, children }: Props<T>) {
  const topRef = useRef<HTMLTableSectionElement>(null)
  const offset = useDocumentOffset(topRef)
  const [used, setUsed] = useState<ReadonlySet<string>>(new Set())
  const keys = useMemo(() => items.map(rowKey), [items, rowKey])
  const sizes = useMemo(() => items.map(size), [items, size])
  // The last row too: Shift+Tab from below the table lands on it.
  const always = useMemo(() => [...widestRows(sizes), sizes.length - 1], [sizes])
  const usedRows = useMemo(() => (used.size === 0 ? [] : keys.flatMap((key, index) => (used.has(key) ? [index] : []))), [keys, used])

  const virtualizer = useWindowVirtualizer({
    count: items.length,
    getItemKey: useCallback((index: number) => keys[index], [keys]),
    estimateSize: (index) => lastHeights.get(items[index]) ?? sizes[index].height,
    measureElement: (element, entry, instance) => {
      const height = measureElement(element, entry, instance)
      const item = items[instance.indexFromElement(element)]
      if (item && height > 0) lastHeights.set(item, height)
      return height
    },
    rangeExtractor: useCallback((range: Range) => mountedRows(defaultRangeExtractor(range), range.count, always, usedRows), [always, usedRows]),
    overscan: 10,
    scrollMargin: offset,
  })
  // A row can be higher than guessed. Above the top of the window, the page scrolls by the difference, so what is on
  // screen stays put.
  virtualizer.shouldAdjustScrollPositionOnItemSizeChange = (row, _delta, instance) => {
    const top = instance.scrollOffset ?? 0
    return instance.itemSizeCache.has(row.key) ? row.end <= top : row.start < top
  }
  const use = (key: string) => setUsed((before) => (before.has(key) ? before : new Set(before).add(key)))

  const rows = virtualizer.getVirtualItems()
  const end = virtualizer.getTotalSize() + offset
  return (
    <>
      <tbody ref={topRef} />
      {rows.map((row, i) => {
        const key = keys[row.index]
        return (
          <Fragment key={key}>
            <Gap height={row.start - (i === 0 ? offset : rows[i - 1].end)} columns={columns} />
            {/* A body per item: an unfolded row is two table rows, measured together. */}
            <tbody
              data-index={row.index}
              ref={virtualizer.measureElement}
              className={row.index === items.length - 1 ? '[&_tr:last-child]:border-0' : undefined}
              onFocusCapture={() => use(key)}
              onClickCapture={() => use(key)}
            >
              <Row item={items[row.index]} render={children as (item: unknown) => ReactNode} />
            </tbody>
          </Fragment>
        )
      })}
      {rows.length > 0 && <Gap height={end - rows[rows.length - 1].end} columns={columns} />}
    </>
  )
}

/** Scrolling renders the table again, not the rows already there. */
const Row = memo(function Row({ item, render }: { item: unknown; render: (item: unknown) => ReactNode }) {
  return render(item)
})

/** The place of the rows not mounted. */
function Gap({ height, columns }: { height: number; columns: number }) {
  if (height < 1) return null
  return (
    <tbody aria-hidden="true">
      <tr style={{ height }}>
        <td colSpan={columns} />
      </tr>
    </tbody>
  )
}
