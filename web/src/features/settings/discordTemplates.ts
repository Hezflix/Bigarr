import type { DiscordMessageKind, DiscordTemplate, DiscordTemplateField } from '@/api/client'

/** Discord shows 25 fields at most; the server refuses more. */
export const maxTemplateFields = 25

/** The part of a message the editor has open. */
export type TemplatePart =
  | { type: 'author' }
  | { type: 'title' }
  | { type: 'description' }
  | { type: 'thumbnail' }
  | { type: 'image' }
  | { type: 'field'; index: number }

export const samePart = (a: TemplatePart | null, b: TemplatePart | null) =>
  a !== null && b !== null && a.type === b.type && (a.type !== 'field' || (b.type === 'field' && a.index === b.index))

/** The user's template for that kind, or undefined when it posts today's message. */
export const templateOf = (templates: DiscordTemplate[], kind: DiscordMessageKind) => templates.find((t) => t.kind === kind)

/**
 * The templates with one kind's changed: an untouched kind starts from its default (today's message), so the first
 * edit keeps everything else as it was.
 */
export function editTemplate(templates: DiscordTemplate[], kind: DiscordMessageKind, fallback: DiscordTemplate, change: (template: DiscordTemplate) => DiscordTemplate): DiscordTemplate[] {
  const current = templateOf(templates, kind) ?? { ...fallback, kind, fields: [...(fallback.fields ?? [])] }
  const next = change(current)
  return templates.some((t) => t.kind === kind) ? templates.map((t) => (t.kind === kind ? next : t)) : [...templates, next]
}

/** Back to today's message: the kind's template goes. */
export const resetTemplate = (templates: DiscordTemplate[], kind: DiscordMessageKind) => templates.filter((t) => t.kind !== kind)

/** A preset's template in place of the kind's own. */
export const applyPreset = (templates: DiscordTemplate[], kind: DiscordMessageKind, preset: DiscordTemplate) =>
  editTemplate(templates, kind, preset, () => ({ ...preset, kind, fields: [...(preset.fields ?? [])] }))

export const updateField = (template: DiscordTemplate, index: number, patch: Partial<DiscordTemplateField>): DiscordTemplate => ({
  ...template,
  fields: (template.fields ?? []).map((f, i) => (i === index ? { ...f, ...patch } : f)),
})

/** The field one place up (-1) or down (1); unchanged at either end. */
export function moveField(template: DiscordTemplate, index: number, delta: -1 | 1): DiscordTemplate {
  const fields = [...(template.fields ?? [])]
  const target = index + delta
  if (index < 0 || index >= fields.length || target < 0 || target >= fields.length) return template
  ;[fields[index], fields[target]] = [fields[target], fields[index]]
  return { ...template, fields }
}

export const removeField = (template: DiscordTemplate, index: number): DiscordTemplate => ({ ...template, fields: (template.fields ?? []).filter((_, i) => i !== index) })

/** A new field at the end; none past Discord's 25. */
export function addField(template: DiscordTemplate, field: DiscordTemplateField): DiscordTemplate {
  const fields = template.fields ?? []
  return fields.length >= maxTemplateFields ? template : { ...template, fields: [...fields, field] }
}

/** A field with neither label nor value: a blank box that keeps its place, so the next inline field starts lower. */
export const blankField = (): DiscordTemplateField => ({ name: '', value: '', inline: true })

export const isBlankField = (field: DiscordTemplateField | undefined) => field !== undefined && !field.name.trim() && !field.value.trim()

/** What the server sends for a blank box, label and value: a zero-width space, as Discord refuses an empty field. */
export const blankText = '\u200b'

/** A `{placeholder}` token put where the caret is (replacing the selection), and where the caret goes after it. */
export function insertToken(text: string, name: string, start = text.length, end = start): { text: string; caret: number } {
  const token = `{${name}}`
  const from = Math.max(0, Math.min(start, text.length))
  const to = Math.max(from, Math.min(end, text.length))
  return { text: text.slice(0, from) + token + text.slice(to), caret: from + token.length }
}

/** The placeholders a text uses, unknown ones included, without their format: `{episode:00}` is `episode`. */
export const tokensOf = (text: string | null | undefined) => [...(text ?? '').matchAll(/\{([A-Za-z]+)(?::[^{}\r\n]{1,16})?\}/g)].map((m) => m[1])

/** `#rrggbb` for a color input; Discord's grey when none. */
export const colorToHex = (color: number | null | undefined) => `#${(color ?? 0x4e5058).toString(16).padStart(6, '0')}`

/** A color input's `#rrggbb` as Discord's number; null when it is not a color. */
export const hexToColor = (hex: string) => (/^#[0-9a-f]{6}$/i.test(hex) ? Number.parseInt(hex.slice(1), 16) : null)

/** The template fields the message does not show: nothing to fill them in this sample. */
export const hiddenFields = (template: DiscordTemplate, sources: number[] | null | undefined) =>
  (template.fields ?? []).map((_, i) => i).filter((i) => !(sources ?? []).includes(i))

/** Whether two templates would post the same message: what tells a preset in force from an edited one. */
export const sameTemplate = (a: DiscordTemplate | undefined, b: DiscordTemplate | undefined) =>
  a !== undefined &&
  b !== undefined &&
  a.title === b.title &&
  a.description === b.description &&
  a.author === b.author &&
  a.color === b.color &&
  a.thumbnail === b.thumbnail &&
  a.image === b.image &&
  JSON.stringify(a.fields ?? []) === JSON.stringify(b.fields ?? [])
