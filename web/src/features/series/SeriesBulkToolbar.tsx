import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import {
  series as seriesApi,
  type NewItemMonitoring,
  type QualityProfile,
  type SeriesBulkDeleteResponse,
  type SeriesBulkUpdateRequest,
  seriesTypes,
  type Tag,
  type VersionSelector,
} from '@/api/client'
import { BulkDeleteDialog } from '@/features/library/BulkDeleteDialog'
import { forgetDeleted } from '@/features/library/forgetDeleted'
import type { BulkReport } from '@/features/library/BulkResults'
import { BulkActions, BulkBar, BulkMenu, useBulkSelection, useTargetPhrase } from '@/features/library/BulkToolbar'
import type { VersionName } from '@/features/library/core'
import type { SeriesRow } from './seriesView'
import { toastError } from '@/lib/toastError'

const newItemOptions: NewItemMonitoring[] = ['all', 'none']

type Props = {
  library: SeriesRow[]
  shown: SeriesRow[]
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
 * The film bulk bar on series: monitoring, quality profile, new seasons, tags and delete act on the chosen version of
 * each series; the series type on the series themselves. Every action is one request; the server reports series by series.
 */
export function SeriesBulkToolbar({ library, shown, filtered, selected, onSelect, onDeselect, onClear, onDone, names, profiles, tags, onReport }: Props) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [target, setTarget] = useState<VersionSelector>('default')
  const [deleting, setDeleting] = useState(false)
  const targetPhrase = useTargetPhrase(target)

  const { ids, count, covered } = useBulkSelection(library, selected, target)

  const invalidate = () => {
    void queryClient.invalidateQueries({ queryKey: ['series'] })
    void queryClient.invalidateQueries({ queryKey: ['seriesDetail'] })
  }
  const onError = (e: Error) => toastError(e, t('bulk.failed'))

  const update = useMutation({
    mutationFn: ({ body }: { body: Omit<SeriesBulkUpdateRequest, 'seriesIds' | 'versions'>; action: string }) => seriesApi.bulkUpdate({ seriesIds: ids, versions: target, ...body }),
    onSuccess: (response, { action }) => {
      onReport({ action, results: response.results })
      invalidate()
    },
    onError,
  })
  const onDeleted = (response: SeriesBulkDeleteResponse) => {
    onReport({ action: t('bulk.actions.delete', { target: targetPhrase }), results: response.results })
    const gone = response.results.filter((r) => r.outcome === 'seriesDeleted').map((r) => r.seriesId)
    onDeselect(gone)
    void forgetDeleted(queryClient, 'series', gone).then(invalidate)
  }

  const disabled = count === 0 || update.isPending

  return (
    <BulkBar
      count={count}
      total={library.length}
      shown={shown.length}
      filtered={filtered}
      onSelectAll={() => onSelect(library.map((s) => s.id))}
      onSelectShown={() => onSelect(shown.map((s) => s.id))}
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
          <>
            <BulkMenu
              label={t('seriesLibrary.bulk.newSeasons')}
              testId="bulk-new-seasons"
              disabled={disabled}
              items={newItemOptions.map((value) => ({
                key: value,
                label: t(`seriesLibrary.newSeasons.${value}`),
                onSelect: () =>
                  update.mutate({
                    body: { monitorNewItems: value },
                    action: t('seriesLibrary.bulk.actions.newSeasons', { target: targetPhrase, value: t(`seriesLibrary.newSeasons.${value}`) }),
                  }),
              }))}
            />
            <BulkMenu
              label={t('seriesLibrary.bulk.seriesType')}
              testId="bulk-series-type"
              disabled={disabled}
              items={seriesTypes.map((value) => ({
                key: value,
                label: t(`seriesType.${value}`),
                onSelect: () => update.mutate({ body: { seriesType: value }, action: t('seriesLibrary.bulk.actions.seriesType', { value: t(`seriesType.${value}`), count }) }),
              }))}
            />
          </>
        }
      />

      <BulkDeleteDialog
        open={deleting}
        onOpenChange={setDeleting}
        movieIds={ids}
        target={target}
        targetPhrase={targetPhrase}
        onDeleted={onDeleted}
        kind="series"
        run={({ versions, deleteFiles, dryRun }) => seriesApi.bulkDelete({ seriesIds: ids, versions, deleteFiles, dryRun })}
      />
    </BulkBar>
  )
}
