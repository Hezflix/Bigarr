import { describe, expect, test } from 'bun:test'
import { otherTitles } from '../src/components/otherTitles'

const alt = (...names: string[]) => names.map((title) => ({ title }))

describe('other titles', () => {
  test('keeps the alternative titles in the provider order', () => {
    expect(otherTitles('Big Windup!', null, alt('Oofuri', 'Ookiku Furikabutte'))).toEqual(['Oofuri', 'Ookiku Furikabutte'])
  })

  test('leaves out the main and the original title', () => {
    expect(otherTitles('Big Windup!', 'おおきく振りかぶって', alt('big windup!', 'おおきく振りかぶって', 'Oofuri'))).toEqual(['Oofuri'])
  })

  test('counts names that differ only in case or spacing once', () => {
    expect(otherTitles('Amélie', null, alt('Le Fabuleux Destin', 'le  fabuleux destin ', 'LE FABULEUX DESTIN'))).toEqual(['Le Fabuleux Destin'])
  })

  test('drops blank names', () => {
    expect(otherTitles('Heat', null, alt('', '   '))).toEqual([])
  })
})
