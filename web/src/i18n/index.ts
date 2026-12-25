import i18n from 'i18next'
import { initReactI18next } from 'react-i18next'
import en from './en.json'

// English only for now. Adding a language = one JSON file here, plus a user setting to pick it.
void i18n.use(initReactI18next).init({
  resources: { en: { translation: en } },
  lng: 'en',
  fallbackLng: 'en',
  interpolation: { escapeValue: false },
})

export default i18n

// Day first and a 24-hour clock, whatever the interface language: 09/11/2026, 21:05.
const dateFormat = new Intl.DateTimeFormat('en-GB', { day: '2-digit', month: '2-digit', year: 'numeric' })
const dateTimeFormat = new Intl.DateTimeFormat('en-GB', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
const timeFormat = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })

/** 09/11/2026 */
export function formatDate(iso: string | null | undefined): string {
  if (!iso) return ''
  return dateFormat.format(new Date(iso))
}

/** 09/11/2026, 21:05 */
export function formatDateTime(iso: string | null | undefined): string {
  if (!iso) return ''
  return dateTimeFormat.format(new Date(iso))
}

/** 21:05 */
export function formatTime(value: string | number | Date): string {
  return timeFormat.format(new Date(value))
}

const numberFormats = new Map<string, Intl.NumberFormat>()

/** A number format in the UI language, built once per language: building one costs far more than using it. */
function numberFormat(digits: number, style: 'decimal' | 'percent' = 'decimal'): Intl.NumberFormat {
  const key = `${i18n.language} ${style} ${digits}`
  let format = numberFormats.get(key)
  if (!format) {
    format = new Intl.NumberFormat(i18n.language, { style, maximumFractionDigits: digits })
    numberFormats.set(key, format)
  }
  return format
}

const byteUnits = ['B', 'KB', 'MB', 'GB', 'TB']

function scaleBytes(bytes: number) {
  let value = bytes
  let unit = 0
  while (value >= 1024 && unit < byteUnits.length - 1) {
    value /= 1024
    unit++
  }
  return { value, unit: byteUnits[unit], decimals: unit >= 3 ? 2 : 0 }
}

export function formatBytes(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined) return '—'
  const { value, unit, decimals } = scaleBytes(bytes)
  return `${numberFormat(decimals).format(value)} ${unit}`
}

/** A shorter size for tight places: whole units from 10 up, one decimal below ("39 GB", "4.1 GB", "1.2 TB"). */
export function formatBytesShort(bytes: number): string {
  const { value, unit } = scaleBytes(bytes)
  return `${numberFormat(value >= 10 ? 0 : 1).format(value)} ${unit}`
}

/**
 * A share as a percentage in the UI language: whole numbers from 1 % up, one decimal below ("0.4%"), "<0.1%" for a
 * share too small to show and "0%" for none. `total` 0 has no share to say.
 */
export function formatShare(part: number, total: number): string {
  const percent = (digits: number) => numberFormat(digits, 'percent')
  if (total <= 0 || part <= 0) return percent(0).format(0)
  const share = (part / total) * 100
  if (share >= 1) return percent(0).format(share / 100)
  return share < 0.05 ? `<${percent(1).format(0.001)}` : percent(1).format(share / 100)
}

/**
 * Shares of a whole, as whole percentages that add up to exactly 100 % (largest remainder: each share is floored,
 * then the points left go to the largest remainders). Rounding each share on its own can show 99 % or 101 % in total.
 * A non-zero part left at 0 shows "<1%"; a zero part "0%". All zero gives "0%" each.
 */
export function formatShares(parts: readonly number[]): string[] {
  const percent = numberFormat(0, 'percent')
  const total = parts.reduce((sum, part) => sum + Math.max(part, 0), 0)
  if (total <= 0) return parts.map(() => percent.format(0))
  const exact = parts.map((part) => (Math.max(part, 0) / total) * 100)
  const points = exact.map(Math.floor)
  let left = 100 - points.reduce((sum, p) => sum + p, 0)
  const byRemainder = exact.map((value, i) => ({ i, remainder: value - points[i] })).sort((a, b) => b.remainder - a.remainder || a.i - b.i)
  for (const { i } of byRemainder) {
    if (left <= 0) break
    points[i] += 1
    left -= 1
  }
  return points.map((p, i) => (p === 0 && parts[i] > 0 ? `<${percent.format(0.01)}` : percent.format(p / 100)))
}

/** "en" → "English" in the UI language; the code itself when the browser does not know it. */
export function formatLanguage(code: string): string {
  try {
    return new Intl.DisplayNames([i18n.language], { type: 'language' }).of(code) ?? code
  } catch {
    return code
  }
}

/** "3d", "5h", "2y": the age column of a release list. */
export function formatAge(iso: string | null | undefined, now: number = Date.now()): string {
  if (!iso) return ''
  const seconds = Math.max(0, Math.round((now - new Date(iso).getTime()) / 1000))
  const units: [Intl.RelativeTimeFormatUnit, number][] = [
    ['year', 31_536_000],
    ['month', 2_592_000],
    ['day', 86_400],
    ['hour', 3_600],
    ['minute', 60],
  ]
  const format = new Intl.RelativeTimeFormat(i18n.language, { numeric: 'always', style: 'narrow' })
  for (const [unit, size] of units) {
    if (seconds >= size) {
      return format.format(-Math.floor(seconds / size), unit)
    }
  }
  // Under a minute "0m" would read as a future date once rounded; seconds keep the "ago".
  return format.format(-Math.max(1, seconds), 'second')
}
