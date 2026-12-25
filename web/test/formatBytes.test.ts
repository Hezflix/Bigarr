import { afterEach, describe, expect, test } from 'bun:test'
import i18n, { formatBytes, formatBytesShort, formatShare } from '@/i18n'

const GB = 1024 ** 3

afterEach(async () => {
  await i18n.changeLanguage('en')
})

describe('sizes', () => {
  test('two decimals from GB up, none below', () => {
    expect(formatBytes(1.234 * GB)).toBe('1.23 GB')
    expect(formatBytes(1536)).toBe('2 KB')
    expect(formatBytes(0)).toBe('0 B')
    expect(formatBytes(null)).toBe('—')
  })

  test('the short size', () => {
    expect(formatBytesShort(39.4 * GB)).toBe('39 GB')
    expect(formatBytesShort(4.12 * GB)).toBe('4.1 GB')
  })

  test('follow a change of language, both ways', async () => {
    expect(formatBytes(1.5 * GB)).toBe('1.5 GB')
    expect(formatShare(4, 1000)).toBe('0.4%')
    await i18n.changeLanguage('de')
    expect(formatBytes(1.5 * GB)).toBe('1,5 GB')
    expect(formatBytesShort(1.5 * GB)).toBe('1,5 GB')
    expect(formatShare(4, 1000)).toBe('0,4\u00a0%')
    await i18n.changeLanguage('en')
    expect(formatBytes(1.5 * GB)).toBe('1.5 GB')
  })
})
