import { textWidth } from '@/features/mediaChecks/checkRowsModel'

/** The lines a text of this width (`textWidth`) takes in a column that wraps, `column` digits wide. */
export const linesOf = (width: number, column: number) => Math.max(1, Math.ceil(width / column))

/** How wide a size reads, without its unit. Called for every row of a list: `formatBytes` would build a number format each time. */
export function bytesWidth(bytes: number): number {
  let value = bytes
  let unit = 0
  while (value >= 1024 && unit < 4) {
    value /= 1024
    unit++
  }
  return textWidth(String(unit >= 3 ? Math.round(value * 100) / 100 : Math.round(value)))
}

const AGES: [string, number][] = [['y', 31_536_000], ['mo', 2_592_000], ['d', 86_400], ['h', 3_600], ['m', 60]]

/** How wide an age reads, without "ago". For the same reason: `formatAge` builds a format each time. */
export function ageWidth(iso: string, now: number = Date.now()): number {
  const seconds = Math.max(1, (now - Date.parse(iso)) / 1000)
  const [unit, size] = AGES.find(([, size]) => seconds >= size) ?? ['s', 1]
  return textWidth(`${Math.floor(seconds / size)}${unit}`)
}
