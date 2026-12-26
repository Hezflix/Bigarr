import { useMemo, useState, type FormEvent, type ReactNode } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ChevronDownIcon, EyeIcon, EyeOffIcon, PlusIcon, SearchIcon, TagsIcon, Trash2Icon, XIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import {
  movies as moviesApi,
  tags as tagsApi,
  type BulkDeleteResponse,
  type BulkUpdateRequest,
  minimumAvailabilities,
  type MovieSummary,
  type QualityProfile,
  type Tag,
  type TagsMode,
  type VersionSelector,
} from '@/api/client'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { BulkDeleteDialog } from './BulkDeleteDialog'
import type { BulkReport } from './BulkResults'
import { targetVersions, type LibraryItem, type VersionName } from './core'
import { forgetDeleted } from './forgetDeleted'
import { toastError } from '@/lib/toastError'

type Props = {
  library: MovieSummary[]
  shown: MovieSummary[]
  filtered: boolean
  selected: ReadonlySet<number>
  onSelect: (ids: number[]) => void
  onDeselect: (ids: number[]) => void
  onClear: () => void
  onDone: () => void
  names: VersionName[]
  profiles: QualityProfile[]
  tags: Tag[]
  onReport: (report: BulkReport) => void
}

/**
 * Selection mode's bar, sticky at the bottom of the viewport: what is selected, which version of each film the
 * actions touch, and the actions. Every action is one request; the server reports film by film.
 */
export function BulkToolbar({ library, shown, filtered, selected, onSelect, onDeselect, onClear, onDone, names, profiles, tags, onReport }: Props) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [target, setTarget] = useState<VersionSelector>('default')
  const [deleting, setDeleting] = useState(false)

  const targetPhrase = useTargetPhrase(target)
  const { ids, count, covered } = useBulkSelection(library, selected, target)

  const invalidate = () => {
    void queryClient.invalidateQueries({ queryKey: ['movies'] })
    void queryClient.invalidateQueries({ queryKey: ['movie'] })
    void queryClient.invalidateQueries({ queryKey: ['wanted'] })
  }
  const onError = (e: Error) => toastError(e, t('bulk.failed'))

  const update = useMutation({
    mutationFn: ({ body }: { body: Omit<BulkUpdateRequest, 'movieIds' | 'versions'>; action: string }) => moviesApi.bulkUpdate({ movieIds: ids, versions: target, ...body }),
    onSuccess: (response, { action }) => {
      onReport({ action, results: response.results })
      invalidate()
    },
    onError,
  })
  const search = useMutation({
    mutationFn: () => moviesApi.bulkSearch(ids, target),
    onSuccess: (response) => {
      onReport({ action: t('bulk.actions.search', { target: targetPhrase }), results: response.results })
      void queryClient.invalidateQueries({ queryKey: ['queue'] })
    },
    onError,
  })
  const onDeleted = (response: BulkDeleteResponse) => {
    onReport({ action: t('bulk.actions.delete', { target: targetPhrase }), results: response.results })
    const gone = response.results.filter((r) => r.outcome === 'movieDeleted').map((r) => r.movieId)
    onDeselect(gone)
    void forgetDeleted(queryClient, 'movie', gone).then(invalidate)
  }

  const busy = update.isPending || search.isPending
  const disabled = count === 0 || busy

  return (
    <BulkBar
      count={count}
      total={library.length}
      shown={shown.length}
      filtered={filtered}
      onSelectAll={() => onSelect(library.map((m) => m.id))}
      onSelectShown={() => onSelect(shown.map((m) => m.id))}
      onClear={onClear}
      onDone={onDone}
      names={names}
      target={target}
      onTarget={setTarget}
      uncovered={count - covered}
    >
      <BulkActions
        disabled={disabled}
        profiles={profiles}
        tags={tags}
        targetPhrase={targetPhrase}
        onUpdate={(body, action) => update.mutate({ body, action })}
        onDelete={() => setDeleting(true)}
        menus={
          <BulkMenu
            label={t('bulk.availability')}
            testId="bulk-availability"
            disabled={disabled}
            items={minimumAvailabilities.map((value) => ({
              key: value,
              label: t(`availability.${value}`),
              onSelect: () =>
                update.mutate({ body: { minimumAvailability: value }, action: t('bulk.actions.availability', { target: targetPhrase, value: t(`availability.${value}`) }) }),
            }))}
          />
        }
        beforeDelete={
          <Button type="button" variant="outline" size="sm" disabled={disabled} onClick={() => search.mutate()} data-testid="bulk-search">
            <SearchIcon className={search.isPending ? 'animate-pulse' : undefined} />
            {t('bulk.search')}
          </Button>
        }
      />

      <BulkDeleteDialog open={deleting} onOpenChange={setDeleting} movieIds={ids} target={target} targetPhrase={targetPhrase} onDeleted={onDeleted} />
    </BulkBar>
  )
}

/** The selected items of the library, and how many of them have the target version. */
export function useBulkSelection<T extends LibraryItem>(library: T[], selected: ReadonlySet<number>, target: VersionSelector) {
  const selectedItems = useMemo(() => library.filter((item) => selected.has(item.id)), [library, selected])
  const ids = useMemo(() => selectedItems.map((item) => item.id), [selectedItems])
  const covered = useMemo(() => selectedItems.filter((item) => targetVersions(item, target).length > 0).length, [selectedItems, target])
  return { ids, count: selectedItems.length, covered }
}

/** The update fields every bulk bar offers, films and series alike. */
type CommonBulkUpdate = { monitored: boolean } | { qualityProfileId: number } | { tagIds: number[]; applyTags: TagsMode }

type ActionsProps = {
  disabled: boolean
  profiles: QualityProfile[]
  tags: Tag[]
  targetPhrase: string
  onUpdate: (body: CommonBulkUpdate, action: string) => void
  onDelete: () => void
  /** The kind's own menus, after the quality profile. */
  menus: ReactNode
  /** The kind's own buttons, between the tags and delete. */
  beforeDelete?: ReactNode
}

/** The actions row of a bulk bar: monitor, unmonitor, quality profile, the kind's own menus, tags, then delete. */
export function BulkActions({ disabled, profiles, tags, targetPhrase, onUpdate, onDelete, menus, beforeDelete }: ActionsProps) {
  const { t } = useTranslation()
  return (
    <div className="flex flex-wrap items-center gap-2">
      <Button
        type="button"
        variant="outline"
        size="sm"
        disabled={disabled}
        onClick={() => onUpdate({ monitored: true }, t('bulk.actions.monitor', { target: targetPhrase }))}
        data-testid="bulk-monitor"
      >
        <EyeIcon />
        {t('bulk.monitor')}
      </Button>
      <Button
        type="button"
        variant="outline"
        size="sm"
        disabled={disabled}
        onClick={() => onUpdate({ monitored: false }, t('bulk.actions.unmonitor', { target: targetPhrase }))}
        data-testid="bulk-unmonitor"
      >
        <EyeOffIcon />
        {t('bulk.unmonitor')}
      </Button>

      <BulkMenu
        label={t('bulk.profile')}
        testId="bulk-profile"
        disabled={disabled}
        items={profiles.map((profile) => ({
          key: profile.id,
          label: profile.name,
          onSelect: () => onUpdate({ qualityProfileId: profile.id }, t('bulk.actions.profile', { target: targetPhrase, name: profile.name })),
        }))}
      />

      {menus}

      <TagsPopover
        tags={tags}
        disabled={disabled}
        onApply={(mode, tagIds) => onUpdate({ tagIds, applyTags: mode }, t('bulk.actions.tags', { target: targetPhrase, mode: t(`bulk.tagsMode.${mode}`) }))}
      />

      {beforeDelete}

      <Button type="button" variant="destructive" size="sm" className="ml-auto" disabled={disabled} onClick={onDelete} data-testid="bulk-delete">
        <Trash2Icon />
        {t('bulk.delete.button')}
      </Button>
    </div>
  )
}

type MenuItem = { key: string | number; label: string; onSelect: () => void }

/** A dropdown of a bulk bar; each item's test id is the menu's followed by the item's key. */
export function BulkMenu({ label, testId, disabled, items }: { label: string; testId: string; disabled: boolean; items: MenuItem[] }) {
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button type="button" variant="outline" size="sm" disabled={disabled} data-testid={testId}>
          {label}
          <ChevronDownIcon />
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="start">
        {items.map((item) => (
          <DropdownMenuItem key={item.key} onSelect={item.onSelect} data-testid={`${testId}-${item.key}`}>
            {item.label}
          </DropdownMenuItem>
        ))}
      </DropdownMenuContent>
    </DropdownMenu>
  )
}

type BarProps = {
  count: number
  /** Items in the library, and shown by the current view. */
  total: number
  shown: number
  filtered: boolean
  onSelectAll: () => void
  onSelectShown: () => void
  onClear: () => void
  onDone: () => void
  names: VersionName[]
  target: VersionSelector
  onTarget: (target: VersionSelector) => void
  /** Selected items without the target version: skipped. */
  uncovered: number
  /** The actions row, then any dialog. */
  children: ReactNode
}

/**
 * Selection mode's bar, sticky at the bottom of the viewport, for films and series: what is selected, which version of
 * each item the actions touch, and the actions (`children`).
 */
export function BulkBar({ count, total, shown, filtered, onSelectAll, onSelectShown, onClear, onDone, names, target, onTarget, uncovered, children }: BarProps) {
  const { t } = useTranslation()
  const targetName = target.slice('version:'.length)
  return (
    <div className="sticky bottom-3 z-20 flex flex-col gap-2 rounded-xl border bg-background/95 p-3 shadow-lg backdrop-blur" data-testid="bulk-toolbar">
      <div className="flex flex-wrap items-center gap-x-3 gap-y-2 text-sm">
        <span className="font-medium tabular-nums" data-testid="bulk-count">
          {t('bulk.selected', { count })}
        </span>
        <Button type="button" variant="link" size="xs" className="h-auto px-0" onClick={onSelectAll} disabled={count === total} data-testid="bulk-select-all">
          {t('bulk.selectAll', { count: total })}
        </Button>
        {filtered && (
          <Button type="button" variant="link" size="xs" className="h-auto px-0" onClick={onSelectShown} disabled={shown === 0} data-testid="bulk-select-shown">
            {t('bulk.selectShown', { count: shown })}
          </Button>
        )}
        {count > 0 && (
          <Button type="button" variant="link" size="xs" className="h-auto px-0 text-muted-foreground" onClick={onClear} data-testid="bulk-clear">
            {t('bulk.clear')}
          </Button>
        )}

        <div className="ml-auto flex flex-wrap items-center gap-2">
          <Label htmlFor="bulk-target" className="text-muted-foreground">
            {t('bulk.target')}
          </Label>
          <Select value={target} onValueChange={(value) => onTarget(value as VersionSelector)}>
            <SelectTrigger id="bulk-target" size="sm" className="min-w-36" data-testid="bulk-target">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value="default" data-testid="bulk-target-default">
                {t('bulk.targets.default')}
              </SelectItem>
              <SelectItem value="all" data-testid="bulk-target-all">
                {t('bulk.targets.all')}
              </SelectItem>
              {names.map(({ name }) => (
                <SelectItem key={name} value={`version:${name}`} data-testid={`bulk-target-${name}`}>
                  {name}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
          {count > 0 && uncovered > 0 && (
            <span className="text-xs text-muted-foreground" data-testid="bulk-coverage">
              {t('bulk.coverage', { count: uncovered, name: targetName })}
            </span>
          )}
          <Button type="button" variant="ghost" size="sm" onClick={onDone} data-testid="bulk-done">
            <XIcon />
            {t('bulk.done')}
          </Button>
        </div>
      </div>

      {children}
    </div>
  )
}

/** "the default version", "every version", "the 4k version": the target inside a sentence. */
export function useTargetPhrase(target: VersionSelector) {
  const { t } = useTranslation()
  return target === 'default' || target === 'all' ? t(`bulk.inline.${target}`) : t('bulk.inline.version', { name: target.slice('version:'.length) })
}

/** Add, remove or replace version tags; a missing tag can be created on the spot. */
function TagsPopover({ tags, disabled, onApply }: { tags: Tag[]; disabled: boolean; onApply: (mode: TagsMode, tagIds: number[]) => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [open, setOpen] = useState(false)
  const [mode, setMode] = useState<TagsMode>('add')
  const [picked, setPicked] = useState<number[]>([])
  const [label, setLabel] = useState('')

  const create = useMutation({
    mutationFn: (value: string) => tagsApi.add(value),
    onSuccess: (tag) => {
      setPicked((current) => (current.includes(tag.id) ? current : [...current, tag.id]))
      setLabel('')
      void queryClient.invalidateQueries({ queryKey: ['tags'] })
    },
    onError: (e) => toastError(e, t('common.unexpectedError')),
  })

  const submitLabel = (event: FormEvent) => {
    event.preventDefault()
    if (label.trim() !== '') create.mutate(label.trim())
  }

  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger asChild>
        <Button type="button" variant="outline" size="sm" disabled={disabled} data-testid="bulk-tags">
          <TagsIcon />
          {t('bulk.tags')}
        </Button>
      </PopoverTrigger>
      <PopoverContent align="start" className="flex w-72 flex-col gap-3" data-testid="bulk-tags-popover">
        <div className="flex rounded-md border p-0.5" role="tablist">
          {(['add', 'remove', 'replace'] as const).map((value) => (
            <Button
              key={value}
              type="button"
              role="tab"
              aria-selected={mode === value}
              variant={mode === value ? 'secondary' : 'ghost'}
              size="xs"
              className="flex-1"
              onClick={() => setMode(value)}
              data-testid={`bulk-tags-${value}`}
            >
              {t(`bulk.tagsMode.${value}`)}
            </Button>
          ))}
        </div>
        <p className="text-xs text-muted-foreground">{t(`bulk.tagsHint.${mode}`)}</p>
        <div className="flex max-h-48 flex-col gap-1.5 overflow-y-auto">
          {tags.length === 0 && <p className="text-sm text-muted-foreground">{t('bulk.noTags')}</p>}
          {tags.map((tag) => (
            <label key={tag.id} className="flex items-center gap-2 text-sm">
              <Checkbox
                checked={picked.includes(tag.id)}
                onCheckedChange={(checked) => setPicked((current) => (checked === true ? [...current, tag.id] : current.filter((id) => id !== tag.id)))}
              />
              {tag.label}
            </label>
          ))}
        </div>
        <form onSubmit={submitLabel} className="flex gap-2">
          <Input value={label} onChange={(e) => setLabel(e.target.value)} placeholder={t('bulk.newTag')} className="h-8" maxLength={64} />
          <Button type="submit" variant="outline" size="sm" disabled={label.trim() === '' || create.isPending}>
            <PlusIcon />
            {t('bulk.createTag')}
          </Button>
        </form>
        <Button
          type="button"
          size="sm"
          disabled={picked.length === 0 && mode !== 'replace'}
          onClick={() => {
            onApply(mode, picked)
            setOpen(false)
          }}
          data-testid="bulk-tags-apply"
        >
          {mode === 'replace' && picked.length === 0 ? t('bulk.clearTags') : t('bulk.applyTags', { count: picked.length })}
        </Button>
      </PopoverContent>
    </Popover>
  )
}
