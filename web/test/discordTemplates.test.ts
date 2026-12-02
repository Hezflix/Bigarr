import { describe, expect, test } from 'bun:test'
import type { DiscordTemplate } from '../src/api/client'
import {
  addField,
  applyPreset,
  blankField,
  colorToHex,
  editTemplate,
  hexToColor,
  hiddenFields,
  insertToken,
  isBlankField,
  maxTemplateFields,
  moveField,
  removeField,
  resetTemplate,
  sameTemplate,
  samePart,
  templateOf,
  tokensOf,
  updateField,
} from '../src/features/settings/discordTemplates'

const fields = [
  { name: 'Quality', value: '{quality}', inline: true },
  { name: 'Size', value: '{size}', inline: true },
  { name: 'Release', value: '```{release}```', inline: false },
]

const standard: DiscordTemplate = {
  kind: 'movieGrab',
  title: '{subject}',
  description: 'Movie Grabbed',
  author: '{author}',
  color: null,
  thumbnail: 'poster',
  image: 'fanart',
  fields,
}

describe('editTemplate', () => {
  test('the first edit of a kind starts from its default and leaves the default untouched', () => {
    const next = editTemplate([], 'movieGrab', standard, (t) => ({ ...t, title: '{title}' }))
    expect(next).toEqual([{ ...standard, title: '{title}' }])
    expect(standard.title).toBe('{subject}')
    next[0].fields?.push({ name: 'x', value: 'y', inline: false })
    expect(standard.fields).toHaveLength(3)
  })

  test('a later edit changes the kind own template only', () => {
    const issue: DiscordTemplate = { ...standard, kind: 'issue', title: 'issue' }
    const once = editTemplate([issue], 'movieGrab', standard, (t) => ({ ...t, color: 1 }))
    const twice = editTemplate(once, 'movieGrab', standard, (t) => ({ ...t, description: 'Got it' }))
    expect(twice).toEqual([issue, { ...standard, color: 1, description: 'Got it' }])
    expect(templateOf(twice, 'movieGrab')?.description).toBe('Got it')
    expect(templateOf(twice, 'request')).toBeUndefined()
  })

  test('reset gives the kind back its default message', () => {
    const edited = editTemplate([], 'movieGrab', standard, (t) => ({ ...t, title: 'x' }))
    expect(resetTemplate(edited, 'movieGrab')).toEqual([])
  })

  test('a preset replaces the kind template, edited or not', () => {
    const compact: DiscordTemplate = { ...standard, image: 'none', fields: [fields[0]] }
    const edited = editTemplate([], 'movieGrab', standard, (t) => ({ ...t, title: 'x' }))
    expect(applyPreset(edited, 'movieGrab', compact)).toEqual([compact])
    expect(applyPreset([], 'movieGrab', compact)).toEqual([compact])
  })
})

describe('fields', () => {
  test('move up and down, and not past either end', () => {
    expect(moveField(standard, 2, -1).fields?.map((f) => f.name)).toEqual(['Quality', 'Release', 'Size'])
    expect(moveField(standard, 0, 1).fields?.map((f) => f.name)).toEqual(['Size', 'Quality', 'Release'])
    expect(moveField(standard, 0, -1)).toBe(standard)
    expect(moveField(standard, 2, 1)).toBe(standard)
  })

  test('update, remove and add', () => {
    expect(updateField(standard, 1, { inline: false }).fields?.[1]).toEqual({ name: 'Size', value: '{size}', inline: false })
    expect(removeField(standard, 0).fields?.map((f) => f.name)).toEqual(['Size', 'Release'])
    expect(addField(standard, { name: 'Indexer', value: '{indexer}', inline: true }).fields).toHaveLength(4)
  })

  test('no field past Discord 25', () => {
    const full: DiscordTemplate = { ...standard, fields: Array.from({ length: maxTemplateFields }, (_, i) => ({ name: `F${i}`, value: 'v', inline: false })) }
    expect(addField(full, { name: 'one more', value: 'v', inline: false })).toBe(full)
  })

  test('the fields the sample leaves empty are the ones the message does not show', () => {
    expect(hiddenFields(standard, [0, 2])).toEqual([1])
    expect(hiddenFields(standard, null)).toEqual([0, 1, 2])
  })
})

describe('placeholders', () => {
  test('a token goes at the caret, replacing the selection', () => {
    expect(insertToken('Got  today', 'title', 4)).toEqual({ text: 'Got {title} today', caret: 11 })
    expect(insertToken('Got it', 'quality', 4, 6)).toEqual({ text: 'Got {quality}', caret: 13 })
    expect(insertToken('', 'size')).toEqual({ text: '{size}', caret: 6 })
    expect(insertToken('ab', 'size', 99)).toEqual({ text: 'ab{size}', caret: 8 })
  })

  test('the tokens a text uses, formats dropped', () => {
    expect(tokensOf('{series} S{season:00}E{episode:00} {nope} {not a token}')).toEqual(['series', 'season', 'episode', 'nope'])
    expect(tokensOf(null)).toEqual([])
  })
})

describe('colors and parts', () => {
  test('a color round-trips through the color input', () => {
    expect(colorToHex(2605644)).toBe('#27c24c')
    expect(colorToHex(0)).toBe('#000000')
    expect(colorToHex(null)).toBe('#4e5058')
    expect(hexToColor('#27c24c')).toBe(2605644)
    expect(hexToColor('red')).toBeNull()
  })

  test('parts are the same by type, and fields by index', () => {
    expect(samePart({ type: 'title' }, { type: 'title' })).toBe(true)
    expect(samePart({ type: 'field', index: 1 }, { type: 'field', index: 1 })).toBe(true)
    expect(samePart({ type: 'field', index: 1 }, { type: 'field', index: 2 })).toBe(false)
    expect(samePart(null, { type: 'title' })).toBe(false)
  })

  test('a preset in force is told from an edited one', () => {
    expect(sameTemplate(standard, { ...standard, fields: [...fields] })).toBe(true)
    expect(sameTemplate(standard, updateField(standard, 0, { inline: false }))).toBe(false)
    expect(sameTemplate(standard, undefined)).toBe(false)
  })
})

describe('blank boxes', () => {
  test('a blank box has no label and no value and sits on the line, a field with either is not one', () => {
    expect(blankField()).toEqual({ name: '', value: '', inline: true })
    expect(isBlankField(blankField())).toBe(true)
    expect(isBlankField({ name: ' ', value: '', inline: false })).toBe(true)
    expect(isBlankField({ name: 'Size', value: '', inline: true })).toBe(false)
    expect(isBlankField({ name: '', value: '{size}', inline: true })).toBe(false)
    expect(isBlankField(undefined)).toBe(false)
  })
})
