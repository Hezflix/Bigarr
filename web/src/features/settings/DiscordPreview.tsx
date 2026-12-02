import { type FocusEvent, type ReactNode, useEffect, useMemo, useRef, useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { ArrowDownIcon, ArrowUpIcon, PlusIcon, SquareDashedIcon, RotateCcwIcon, Trash2Icon, XIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import {
  type DiscordEmbed,
  type DiscordImageSlot,
  type DiscordPayload,
  type DiscordPlaceholder,
  type DiscordPreview,
  type DiscordSettings,
  type DiscordTemplate,
  type NotificationEventType,
  notifications,
} from '@/api/client'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import { useDebounced } from '@/hooks/useDebounced'
import { cn } from 'cn'
import {
  addField,
  applyPreset,
  blankField,
  blankText,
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
  type TemplatePart,
  templateOf,
  updateField,
} from './discordTemplates'

/** Which of Radarr's field lists a message follows; null for a message with no optional field. */
export type DiscordFieldKind = 'grab' | 'import' | 'manualInteraction'

const fieldKinds: Record<string, DiscordFieldKind> = {
  grabbed: 'grab',
  downloadFailed: 'grab',
  episodeGrabbed: 'grab',
  episodeDownloadFailed: 'grab',
  imported: 'import',
  upgraded: 'import',
  episodeImported: 'import',
  importFailed: 'manualInteraction',
  episodeImportFailed: 'manualInteraction',
}

/** Added and deleted titles show the poster and fanart when the import fields have them, as in Radarr and Sonarr. */
const imagesFollowImport = new Set(['movieAdded', 'movieDeleted', 'seriesAdded', 'seriesDeleted'])

const slots: DiscordImageSlot[] = ['none', 'poster', 'fanart']

/** A preview's place in the message picker: a season pack shares its event type with the single episode import. */
const keyOf = (preview: DiscordPreview) => (preview.gathered ? `${preview.eventType}:pack` : preview.eventType)

/**
 * What the Discord channel will show: pick an event, see its message as Discord lays it out, with the form's settings,
 * and rewrite it in place: a click on a part of the message opens its editor. The server builds the message with the
 * delivery's own code, around the film and the episode last put on disk; nothing is posted.
 */
export function DiscordPreviewPanel({
  settings,
  onTemplates,
  events,
  types,
  fields,
  hears = () => true,
}: {
  settings: DiscordSettings
  /** The form's templates changed. */
  onTemplates: (templates: DiscordTemplate[]) => void
  /** The endpoint's events; empty means every event. */
  events: string[]
  /** Whether the endpoint's media lets the event type through. */
  hears?: (type: string) => boolean
  types: NotificationEventType[] | undefined
  fields: (kind: DiscordFieldKind) => ReactNode
}) {
  const { t } = useTranslation()
  const templates = settings.templates ?? []
  // A string, so a re-render with equal settings does not restart the pause.
  const key = useDebounced(JSON.stringify(settings), 300)
  const previews = useQuery({
    queryKey: ['notifications', 'discord-preview', key],
    queryFn: () => notifications.discordPreview(JSON.parse(key) as DiscordSettings),
    placeholderData: keepPreviousData,
    staleTime: 60_000,
  })
  // The defaults follow the field choices and the author only, not the templates.
  const defaultsKey = JSON.stringify({ ...settings, templates: null, username: null, avatar: null })
  const kinds = useQuery({
    queryKey: ['notifications', 'discord-templates', defaultsKey],
    queryFn: () => notifications.discordTemplates(JSON.parse(defaultsKey) as DiscordSettings),
    placeholderData: keepPreviousData,
    staleTime: Infinity,
  })
  const offered = useMemo(() => (previews.data ?? []).filter((p) => (events.length === 0 || events.includes(p.eventType)) && hears(p.eventType)), [previews.data, events, hears])
  const [chosen, setChosen] = useState('grabbed')
  const [part, setPart] = useState<TemplatePart | null>(null)
  const current = offered.find((p) => keyOf(p) === chosen) ?? offered[0]
  const fieldKind = current ? fieldKinds[current.eventType] : undefined
  const describe = (preview: DiscordPreview) => (preview.gathered ? t('notifications.discordPreviewGathered') : types?.find((candidate) => candidate.type === preview.eventType)?.description)

  const kind = current?.kind ?? null
  const info = kinds.data?.find((k) => k.kind === kind)
  const custom = kind ? templateOf(templates, kind) : undefined
  const template = custom ?? info?.default
  const edit = (change: (template: DiscordTemplate) => DiscordTemplate) => {
    if (kind && info) onTemplates(editTemplate(templates, kind, info.default, change))
  }
  const choose = (value: string) => {
    setChosen(value)
    setPart(null)
  }
  const fieldCount = template?.fields?.length ?? 0
  const openPart = part?.type === 'field' && part.index >= fieldCount ? null : part

  return (
    <section className="grid min-w-0 gap-3 sm:col-span-2" data-testid="notification-discord-preview">
      <div className="grid gap-1">
        <h3 className="text-sm font-medium">{t('notifications.discordPreview')}</h3>
        <p className="text-xs text-muted-foreground">{t('notifications.discordPreviewHint')}</p>
      </div>
      <div className="grid gap-2">
        <Label htmlFor="nt-discord-preview-event">{t('notifications.discordPreviewEvent')}</Label>
        <Select value={current ? keyOf(current) : ''} onValueChange={choose} disabled={offered.length === 0}>
          <SelectTrigger id="nt-discord-preview-event" className="w-full min-w-0" data-testid="notification-discord-preview-event">
            <SelectValue placeholder={t('notifications.discordPreviewNoEvent')} />
          </SelectTrigger>
          <SelectContent>
            {offered.map((p) => (
              <SelectItem key={keyOf(p)} value={keyOf(p)}>
                <span className="font-medium">{p.eventType}</span>
                {describe(p) && <span className="text-muted-foreground"> · {describe(p)}</span>}
                {p.kind && templateOf(templates, p.kind) && <span className="text-primary"> · {t('notifications.discordTemplate.customised')}</span>}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </div>

      {current && template && info && kind && (
        <TemplateToolbar
          customised={custom !== undefined}
          template={template}
          presets={info.presets.map((p) => ({ ...p, active: custom !== undefined && sameTemplate(custom, p.template) }))}
          onPreset={(preset) => {
            onTemplates(applyPreset(templates, kind, preset))
            setPart(null)
          }}
          onColor={(color) => edit((tpl) => ({ ...tpl, color }))}
          onReset={() => {
            onTemplates(resetTemplate(templates, kind))
            setPart(null)
          }}
          onAddField={
            fieldCount >= maxTemplateFields
              ? undefined
              : () => {
                  const value = info.placeholders.find((p) => p.name !== 'subject')?.name ?? 'title'
                  const name = t('notifications.discordTemplate.newField')
                  edit((tpl) => addField(tpl, { name, value: `{${value}}`, inline: true }))
                  setPart({ type: 'field', index: fieldCount })
                }
          }
          onAddBlank={
            fieldCount >= maxTemplateFields
              ? undefined
              : () => {
                  edit((tpl) => addField(tpl, blankField()))
                  setPart({ type: 'field', index: fieldCount })
                }
          }
        />
      )}

      {previews.isPending ? (
        <Skeleton className="h-48 w-full" />
      ) : previews.isError ? (
        <p className="text-sm text-destructive">{t('notifications.discordPreviewFailed')}</p>
      ) : current ? (
        <DiscordMessage payload={current.payload} edit={template ? { template, selected: openPart, onSelect: setPart, fieldSources: current.fieldSources ?? [] } : undefined} />
      ) : (
        <p className="text-sm text-muted-foreground">{t('notifications.discordPreviewNoEvent')}</p>
      )}

      {current && !kind && <p className="text-xs text-muted-foreground">{t('notifications.discordTemplate.fixed')}</p>}
      {current && template && info && !openPart && <p className="text-xs text-muted-foreground">{t('notifications.discordTemplate.hint')}</p>}

      {current && template && (
        <HiddenFields template={template} sources={current.fieldSources} onOpen={(index) => setPart({ type: 'field', index })} />
      )}

      {current && template && info && openPart && (
        <PartEditor
          part={openPart}
          template={template}
          placeholders={info.placeholders}
          values={current.values ?? {}}
          onChange={edit}
          onPart={setPart}
          onClose={() => setPart(null)}
        />
      )}

      {current && (
        <div className="grid gap-1" data-testid="notification-discord-fields">
          {custom && <p className="text-xs text-muted-foreground">{t('notifications.discordTemplate.fieldsNotApplied')}</p>}
          {fieldKind ? (
            <>
              <p className="text-xs text-muted-foreground">{t(`notifications.discordFieldsOf.${fieldKind}`)}</p>
              {fields(fieldKind)}
            </>
          ) : (
            <p className="text-xs text-muted-foreground">
              {imagesFollowImport.has(current.eventType) ? t('notifications.discordImagesFollowImport') : t('notifications.discordNoFields')}
            </p>
          )}
        </div>
      )}
    </section>
  )
}

/** Above the message: what it is (today's or customised), the presets, the color, a new field, reset. */
function TemplateToolbar({
  customised,
  template,
  presets,
  onPreset,
  onColor,
  onReset,
  onAddField,
  onAddBlank,
}: {
  customised: boolean
  template: DiscordTemplate
  presets: { name: string; template: DiscordTemplate; active: boolean }[]
  onPreset: (template: DiscordTemplate) => void
  onColor: (color: number | null) => void
  onReset: () => void
  onAddField?: () => void
  onAddBlank?: () => void
}) {
  const { t } = useTranslation()
  return (
    <div className="flex flex-wrap items-center gap-2" data-testid="discord-template-toolbar">
      <span className={cn('rounded-full border px-2 py-0.5 text-xs', customised ? 'border-primary/40 bg-primary/10 text-primary' : 'text-muted-foreground')}>
        {customised ? t('notifications.discordTemplate.customised') : t('notifications.discordTemplate.standardState')}
      </span>
      <span className="text-xs text-muted-foreground">{t('notifications.discordTemplate.presets')}</span>
      {presets.map((preset) => (
        <Button key={preset.name} type="button" size="xs" variant={preset.active ? 'secondary' : 'outline'} onClick={() => onPreset(preset.template)} data-testid={`discord-preset-${preset.name}`}>
          {t(`notifications.discordTemplate.preset.${preset.name}`, { defaultValue: preset.name })}
        </Button>
      ))}
      <label className="flex items-center gap-1.5 text-xs text-muted-foreground">
        <input
          type="color"
          className="size-6 cursor-pointer rounded border border-input bg-transparent p-0"
          value={colorToHex(template.color)}
          onChange={(e) => onColor(hexToColor(e.target.value))}
          aria-label={t('notifications.discordTemplate.color')}
          data-testid="discord-template-color"
        />
        {t('notifications.discordTemplate.color')}
      </label>
      {template.color != null && (
        <Button type="button" size="xs" variant="ghost" onClick={() => onColor(null)}>
          {t('notifications.discordTemplate.colorDefault')}
        </Button>
      )}
      <span className="ml-auto flex flex-wrap gap-2">
        <Button type="button" size="xs" variant="outline" onClick={onAddField} disabled={!onAddField} title={onAddField ? undefined : t('notifications.discordTemplate.maxFields')} data-testid="discord-template-add-field">
          <PlusIcon />
          {t('notifications.discordTemplate.addField')}
        </Button>
        <Button
          type="button"
          size="xs"
          variant="outline"
          onClick={onAddBlank}
          disabled={!onAddBlank}
          title={onAddBlank ? t('notifications.discordTemplate.blankHint') : t('notifications.discordTemplate.maxFields')}
          data-testid="discord-template-add-blank"
        >
          <SquareDashedIcon />
          {t('notifications.discordTemplate.addBlank')}
        </Button>
        {customised && (
          <Button type="button" size="xs" variant="outline" onClick={onReset} data-testid="discord-template-reset">
            <RotateCcwIcon />
            {t('notifications.discordTemplate.reset')}
          </Button>
        )}
      </span>
    </div>
  )
}

/** The template's fields this sample has nothing for: the message leaves them out, so they are listed to stay reachable. */
function HiddenFields({ template, sources, onOpen }: { template: DiscordTemplate; sources: number[] | null | undefined; onOpen: (index: number) => void }) {
  const { t } = useTranslation()
  const hidden = hiddenFields(template, sources)
  if (hidden.length === 0) return null
  return (
    <div className="flex flex-wrap items-center gap-1.5 text-xs text-muted-foreground" data-testid="discord-template-hidden">
      <span>{t('notifications.discordTemplate.hidden')}</span>
      {hidden.map((index) => (
        <Button key={index} type="button" size="xs" variant="outline" onClick={() => onOpen(index)}>
          {template.fields?.[index]?.name}
        </Button>
      ))}
    </div>
  )
}

type TextTarget = { element: HTMLInputElement | HTMLTextAreaElement; set: (text: string) => void }

/** The small editor of the part the user clicked: its text with placeholders, its image slot, or a field's label, value and place. */
function PartEditor({
  part,
  template,
  placeholders,
  values,
  onChange,
  onPart,
  onClose,
}: {
  part: TemplatePart
  template: DiscordTemplate
  placeholders: DiscordPlaceholder[]
  values: Record<string, string>
  onChange: (change: (template: DiscordTemplate) => DiscordTemplate) => void
  onPart: (part: TemplatePart) => void
  onClose: () => void
}) {
  const { t } = useTranslation()
  const target = useRef<TextTarget | null>(null)
  const first = useRef<TextTarget | null>(null)
  const caret = useRef<{ element: HTMLInputElement | HTMLTextAreaElement; at: number } | null>(null)

  // The caret goes back after the token once the text re-renders.
  useEffect(() => {
    if (caret.current) {
      caret.current.element.focus()
      caret.current.element.setSelectionRange(caret.current.at, caret.current.at)
      caret.current = null
    }
  })

  const register = (set: (text: string) => void, isFirst = false) => ({
    onFocus: (e: FocusEvent<HTMLInputElement | HTMLTextAreaElement>) => {
      target.current = { element: e.currentTarget, set }
    },
    ref: (element: HTMLInputElement | HTMLTextAreaElement | null) => {
      if (isFirst && element) first.current = { element, set }
    },
  })
  const insert = (name: string) => {
    const into = target.current ?? first.current
    if (!into) return
    const { element } = into
    const next = insertToken(element.value, name, element.selectionStart ?? element.value.length, element.selectionEnd ?? element.value.length)
    into.set(next.text)
    caret.current = { element, at: next.caret }
  }

  const field = part.type === 'field' ? template.fields?.[part.index] : undefined
  const count = template.fields?.length ?? 0
  const textStyle =
    'w-full min-w-0 rounded-md border border-input bg-transparent px-3 py-2 text-sm shadow-xs outline-none focus-visible:border-ring focus-visible:ring-[3px] focus-visible:ring-ring/50 dark:bg-input/30'

  return (
    <div className="grid gap-3 rounded-md border bg-card p-3 text-card-foreground shadow-sm" data-testid="discord-template-editor">
      <div className="flex items-center justify-between gap-2">
        <h4 className="text-sm font-medium">
          {part.type === 'field' ? t('notifications.discordTemplate.fieldNumber', { number: part.index + 1 }) : t(`notifications.discordTemplate.part.${part.type}`)}
        </h4>
        <Button type="button" size="icon-xs" variant="ghost" onClick={onClose} aria-label={t('notifications.discordTemplate.close')}>
          <XIcon />
        </Button>
      </div>

      {(part.type === 'title' || part.type === 'author') && (
        <Input
          value={template[part.type] ?? ''}
          onChange={(e) => onChange((tpl) => ({ ...tpl, [part.type]: e.target.value }))}
          maxLength={256}
          aria-label={t(`notifications.discordTemplate.part.${part.type}`)}
          data-testid="discord-template-text"
          {...register((text) => onChange((tpl) => ({ ...tpl, [part.type]: text })), true)}
        />
      )}
      {part.type === 'description' && (
        <textarea
          className={cn(textStyle, 'min-h-20')}
          value={template.description ?? ''}
          onChange={(e) => onChange((tpl) => ({ ...tpl, description: e.target.value }))}
          maxLength={4096}
          aria-label={t('notifications.discordTemplate.part.description')}
          data-testid="discord-template-text"
          {...register((text) => onChange((tpl) => ({ ...tpl, description: text })), true)}
        />
      )}
      {(part.type === 'title' || part.type === 'author' || part.type === 'description') && !(template[part.type] ?? '').trim() && (
        <p className="text-xs text-muted-foreground">{t('notifications.discordTemplate.emptyPart')}</p>
      )}

      {(part.type === 'thumbnail' || part.type === 'image') && (
        <div className="grid gap-2">
          <Label htmlFor="discord-template-slot">{t('notifications.discordTemplate.slotLabel')}</Label>
          <Select value={template[part.type]} onValueChange={(slot) => onChange((tpl) => ({ ...tpl, [part.type]: slot as DiscordImageSlot }))}>
            <SelectTrigger id="discord-template-slot" className="w-full sm:w-56" data-testid="discord-template-slot">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {slots.map((slot) => (
                <SelectItem key={slot} value={slot}>
                  {t(`notifications.discordTemplate.slot.${slot}`)}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
      )}

      {part.type === 'field' && field && (
        <div className="grid gap-2">
          {isBlankField(field) ? (
            <p className="text-xs text-muted-foreground" data-testid="discord-template-blank">
              {t('notifications.discordTemplate.blankHint')}
            </p>
          ) : (
            <>
              <div className="grid gap-1">
                <Label htmlFor="discord-template-field-name">{t('notifications.discordTemplate.fieldName')}</Label>
                <Input
                  id="discord-template-field-name"
                  value={field.name}
                  maxLength={256}
                  aria-invalid={!field.name.trim()}
                  onChange={(e) => onChange((tpl) => updateField(tpl, part.index, { name: e.target.value }))}
                  data-testid="discord-template-field-name"
                  {...register((text) => onChange((tpl) => updateField(tpl, part.index, { name: text })))}
                />
              </div>
              <div className="grid gap-1">
                <Label htmlFor="discord-template-field-value">{t('notifications.discordTemplate.fieldValue')}</Label>
                <textarea
                  id="discord-template-field-value"
                  className={cn(textStyle, 'min-h-16')}
                  value={field.value}
                  maxLength={1024}
                  aria-invalid={!field.value.trim()}
                  onChange={(e) => onChange((tpl) => updateField(tpl, part.index, { value: e.target.value }))}
                  data-testid="discord-template-field-value"
                  {...register((text) => onChange((tpl) => updateField(tpl, part.index, { value: text })), true)}
                />
              </div>
              {(!field.name.trim() || !field.value.trim()) && <p className="text-xs text-destructive">{t('notifications.discordTemplate.required')}</p>}
            </>
          )}
          <div className="flex flex-wrap items-center gap-2">
            <label className="mr-auto flex items-center gap-2 text-sm font-normal">
              <Checkbox checked={field.inline} onCheckedChange={(checked) => onChange((tpl) => updateField(tpl, part.index, { inline: checked === true }))} data-testid="discord-template-field-inline" />
              {t('notifications.discordTemplate.inline')}
            </label>
            <Button
              type="button"
              size="xs"
              variant="outline"
              disabled={part.index === 0}
              onClick={() => {
                onChange((tpl) => moveField(tpl, part.index, -1))
                onPart({ type: 'field', index: part.index - 1 })
              }}
            >
              <ArrowUpIcon />
              {t('notifications.discordTemplate.moveUp')}
            </Button>
            <Button
              type="button"
              size="xs"
              variant="outline"
              disabled={part.index >= count - 1}
              onClick={() => {
                onChange((tpl) => moveField(tpl, part.index, 1))
                onPart({ type: 'field', index: part.index + 1 })
              }}
            >
              <ArrowDownIcon />
              {t('notifications.discordTemplate.moveDown')}
            </Button>
            <Button
              type="button"
              size="xs"
              variant="outline"
              className="text-destructive"
              onClick={() => {
                onChange((tpl) => removeField(tpl, part.index))
                onClose()
              }}
              data-testid="discord-template-field-remove"
            >
              <Trash2Icon />
              {t('notifications.discordTemplate.remove')}
            </Button>
          </div>
        </div>
      )}

      {part.type !== 'thumbnail' && part.type !== 'image' && !isBlankField(field) && (
        <div className="grid gap-1.5">
          <p className="text-xs text-muted-foreground">{t('notifications.discordTemplate.placeholders')}</p>
          <div className="flex max-h-40 flex-wrap gap-1 overflow-y-auto" data-testid="discord-template-placeholders">
            {placeholders.map((p) => (
              <button
                key={p.name}
                type="button"
                className="rounded border bg-muted px-1.5 py-0.5 font-mono text-xs hover:bg-accent hover:text-accent-foreground"
                title={`${p.description} ${values[p.name] ? t('notifications.discordTemplate.sample', { value: values[p.name] }) : t('notifications.discordTemplate.emptySample')}`}
                // Keeps the caret where it is: the token goes there.
                onMouseDown={(e) => e.preventDefault()}
                onClick={() => insert(p.name)}
              >
                {`{${p.name}}`}
              </button>
            ))}
          </div>
        </div>
      )}
    </div>
  )
}

const hex = (color: number | null | undefined) => (color == null ? '#4e5058' : `#${color.toString(16).padStart(6, '0')}`)

type MessageEdit = {
  template: DiscordTemplate
  selected: TemplatePart | null
  onSelect: (part: TemplatePart) => void
  /** The template field each field of the message comes from. */
  fieldSources: number[]
}

/** Discord's own dark look, whatever the app's theme: this is a picture of the channel. With `edit`, each part opens its editor. */
export function DiscordMessage({ payload, edit }: { payload: DiscordPayload; edit?: MessageEdit }) {
  const { t } = useTranslation()
  const name = payload.username ?? 'Bigarr'
  return (
    <div className="min-w-0 overflow-hidden rounded-md bg-[#313338] px-3 py-3 font-sans text-[15px] leading-[1.375] text-[#dbdee1] sm:px-4" data-testid="discord-message">
      <div className="flex gap-3 sm:gap-4">
        {payload.avatar_url ? (
          <img src={payload.avatar_url} alt="" className="size-10 shrink-0 rounded-full object-cover" />
        ) : (
          <div className="flex size-10 shrink-0 items-center justify-center rounded-full bg-[#5865f2] text-lg font-semibold text-white" aria-hidden>
            {name.slice(0, 1).toUpperCase()}
          </div>
        )}
        <div className="min-w-0 flex-1">
          <div className="flex flex-wrap items-baseline gap-x-1.5">
            <span className="font-medium text-[#f2f3f5]">{name}</span>
            <span className="rounded-[3px] bg-[#5865f2] px-1 text-[10px] font-semibold leading-[15px] text-white">{t('notifications.discordApp')}</span>
            <span className="text-xs text-[#949ba4]">{t('notifications.discordToday')}</span>
          </div>
          {payload.content && (
            <div className="break-words whitespace-pre-wrap">
              <Markdown text={payload.content} plain={edit !== undefined} />
            </div>
          )}
          {payload.embeds?.map((embed, i) => (
            <Embed key={`${embed.title}|${embed.description}|${embed.timestamp}`} embed={embed} edit={i === 0 ? edit : undefined} />
          ))}
        </div>
      </div>
    </div>
  )
}

/** A clickable part of the message in the editor, outlined when open; the part itself otherwise. */
function Part({ edit, part, label, className, children }: { edit?: MessageEdit; part: TemplatePart; label: string; className?: string; children: ReactNode }) {
  if (!edit) return <div className={className}>{children}</div>
  const selected = samePart(edit.selected, part)
  return (
    <button
      type="button"
      aria-label={label}
      aria-pressed={selected}
      onClick={() => edit.onSelect(part)}
      className={cn(
        'block w-full min-w-0 cursor-pointer rounded-sm text-left outline-offset-2 hover:outline hover:outline-1 hover:outline-[#00a8fc]/70 focus-visible:outline-2 focus-visible:outline-[#00a8fc]',
        selected && 'outline outline-2 outline-[#00a8fc]',
        className,
      )}
      data-testid={`discord-part-${part.type}`}
    >
      {children}
    </button>
  )
}

/** In the editor, a part the message has not: a dashed slot to click and fill. */
function Ghost({ edit, part, label, className }: { edit: MessageEdit; part: TemplatePart; label: string; className?: string }) {
  const selected = samePart(edit.selected, part)
  return (
    <button
      type="button"
      onClick={() => edit.onSelect(part)}
      className={cn(
        'flex items-center justify-center rounded border border-dashed border-[#4e5058] px-2 py-1 text-xs text-[#949ba4] hover:border-[#00a8fc] hover:text-[#dbdee1]',
        selected && 'border-solid border-[#00a8fc] text-[#dbdee1]',
        className,
      )}
      data-testid={`discord-ghost-${part.type}`}
    >
      {label}
    </button>
  )
}

function Embed({ embed, edit }: { embed: DiscordEmbed; edit?: MessageEdit }) {
  const { t } = useTranslation()
  const fields = embed.fields ?? []
  const plain = edit !== undefined
  const label = (type: Exclude<TemplatePart['type'], 'field'>) => t(`notifications.discordTemplate.part.${type}`)
  return (
    <div className="mt-1 grid max-w-[520px] min-w-0 overflow-hidden rounded-[4px] border-l-4 bg-[#2b2d31]" style={{ borderLeftColor: hex(embed.color) }} data-testid="discord-embed">
      <div className="flex gap-3 py-2 pr-3 pl-3 sm:gap-4 sm:pr-4">
        <div className="grid min-w-0 flex-1 content-start gap-2">
          {embed.author ? (
            <Part edit={edit} part={{ type: 'author' }} label={label('author')} className="flex items-center gap-2 text-sm font-semibold text-[#f2f3f5]">
              {embed.author.icon_url && <img src={embed.author.icon_url} alt="" className="size-6 rounded-full" />}
              <span>{embed.author.name}</span>
            </Part>
          ) : (
            edit && <Ghost edit={edit} part={{ type: 'author' }} label={label('author')} className="justify-start" />
          )}
          {embed.title ? (
            <Part edit={edit} part={{ type: 'title' }} label={label('title')} className="font-semibold break-words text-[#f2f3f5]">
              {embed.url ? <span className="text-[#00a8fc]">{embed.title}</span> : embed.title}
            </Part>
          ) : (
            edit && <Ghost edit={edit} part={{ type: 'title' }} label={label('title')} className="justify-start" />
          )}
          {embed.description ? (
            <Part edit={edit} part={{ type: 'description' }} label={label('description')} className="text-sm break-words whitespace-pre-wrap">
              <Markdown text={embed.description} plain={plain} />
            </Part>
          ) : (
            edit && <Ghost edit={edit} part={{ type: 'description' }} label={label('description')} className="justify-start" />
          )}
          {fields.length > 0 && (
            <div className="grid grid-cols-1 gap-2 sm:grid-cols-3">
              {fields.map((field, i) => {
                const index = edit?.fieldSources[i] ?? i
                if (field.name === blankText && field.value === blankText) {
                  return (
                    <Part key={`${index}|blank`} edit={edit} part={{ type: 'field', index }} label={t('notifications.discordTemplate.blank')} className={field.inline ? 'min-w-0' : 'min-w-0 sm:col-span-3'}>
                      <div
                        className={cn('min-h-10 rounded', edit && 'flex items-center justify-center border border-dashed border-[#4e5058] text-xs text-[#949ba4]')}
                        data-testid="discord-blank-field"
                      >
                        {edit && t('notifications.discordTemplate.blank')}
                      </div>
                    </Part>
                  )
                }
                return (
                  <Part
                    key={`${index}|${field.name}|${field.value}`}
                    edit={edit}
                    part={{ type: 'field', index }}
                    label={field.name}
                    className={field.inline ? 'min-w-0' : 'min-w-0 sm:col-span-3'}
                  >
                    <div className="text-sm font-semibold text-[#f2f3f5]">{field.name}</div>
                    <div className="text-sm break-words whitespace-pre-wrap">
                      <Markdown text={field.value} plain={plain} />
                    </div>
                  </Part>
                )
              })}
            </div>
          )}
          {embed.image ? (
            <Part edit={edit} part={{ type: 'image' }} label={label('image')} className="mt-2">
              <img src={embed.image.url} alt="" className="max-h-[300px] w-full rounded object-cover" />
            </Part>
          ) : (
            edit && <Ghost edit={edit} part={{ type: 'image' }} label={label('image')} className="mt-1 h-10 w-full" />
          )}
          {embed.timestamp && <div className="text-xs text-[#949ba4]">{new Date(embed.timestamp).toLocaleString()}</div>}
        </div>
        {embed.thumbnail ? (
          <Part edit={edit} part={{ type: 'thumbnail' }} label={label('thumbnail')} className="size-16 shrink-0 sm:size-20">
            <img src={embed.thumbnail.url} alt="" className="size-16 rounded object-cover sm:size-20" />
          </Part>
        ) : (
          edit && <Ghost edit={edit} part={{ type: 'thumbnail' }} label={label('thumbnail')} className="size-16 shrink-0 text-center sm:size-20" />
        )}
      </div>
    </div>
  )
}

/**
 * The part of Discord's markdown the messages use: code blocks, inline code, bold, links and user mentions. `plain`
 * shows links as text: in the editor the whole part is a button, and a link inside it would leave the form.
 */
function Markdown({ text, plain = false }: { text: string; plain?: boolean }) {
  const parts: ReactNode[] = []
  const pattern = /```(?:\w*\n)?([\s\S]*?)```|`([^`]+)`|\*\*([^*]+)\*\*|\[([^\]]+)\]\((https?:\/\/[^)\s]+)\)|<@!?(\d+)>/g
  let last = 0
  for (const match of text.matchAll(pattern)) {
    const index = match.index ?? 0
    if (index > last) parts.push(text.slice(last, index))
    const key = index
    if (match[1] !== undefined) {
      parts.push(
        <code key={key} className="my-1 block rounded border border-[#1e1f22] bg-[#1e1f22] p-2 font-mono text-xs whitespace-pre-wrap">
          {match[1].replace(/\n$/, '')}
        </code>,
      )
    } else if (match[2] !== undefined) {
      parts.push(
        <code key={key} className="rounded bg-[#1e1f22] px-1 font-mono text-[0.85em]">
          {match[2]}
        </code>,
      )
    } else if (match[3] !== undefined) {
      parts.push(<strong key={key}>{match[3]}</strong>)
    } else if (match[4] !== undefined) {
      parts.push(
        plain ? (
          <span key={key} className="text-[#00a8fc]">
            {match[4]}
          </span>
        ) : (
          <a key={key} href={match[5]} target="_blank" rel="noreferrer noopener" className="text-[#00a8fc] hover:underline">
            {match[4]}
          </a>
        ),
      )
    } else if (match[6] !== undefined) {
      parts.push(
        <span key={key} className="rounded bg-[#5865f2]/30 px-0.5 font-medium text-[#c9cdfb]">
          @{match[6]}
        </span>,
      )
    }
    last = index + match[0].length
  }
  if (last < text.length) parts.push(text.slice(last))
  return <>{parts}</>
}
