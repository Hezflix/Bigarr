import type { ComponentType, ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { Skeleton } from '@/components/ui/skeleton'
import { BulkResultsDialog, type BulkReport } from './BulkResults'

const skeletonGrid = 'grid grid-cols-2 gap-4 sm:grid-cols-3 md:grid-cols-4 xl:grid-cols-5 2xl:grid-cols-6'

/** The header a library page puts on top: the title, the count and the select button. */
export type LibraryPageHeaderProps = { count: number | null; shown?: number | null; selecting?: boolean; onSelect?: () => void }

type FramePage<P> = {
  library: { isPending: boolean; error: unknown }
  items: unknown[]
  shown: unknown[]
  filtered: boolean
  presetList: P[]
  applyPreset: (preset: P) => void
  setTerm: (term: string) => void
  selection: { selecting: boolean; start: () => void; stop: () => void }
  report: BulkReport | null
  setReport: (report: BulkReport | null) => void
}

type LibraryPageFrameProps<P> = {
  /** The page state from `useLibraryPage`. */
  page: FramePage<P>
  header: ComponentType<LibraryPageHeaderProps>
  loadError: string
  /** The empty library card: its line and its hint. */
  empty: string
  emptyHint: ReactNode
  /** The saved views bar and the controls, shown once the library has items. */
  controls: ReactNode
  noMatch: string
  /** The layouts and the bulk toolbar. */
  children: ReactNode
}

/** The states around a library page's views: loading, failed, empty, nothing matching the filters. */
export function LibraryPageFrame<P>({ page, header: PageHeader, loadError, empty, emptyHint, controls, noMatch, children }: LibraryPageFrameProps<P>) {
  const { t } = useTranslation()
  const { library, items, shown, filtered, presetList, applyPreset, setTerm, selection, report, setReport } = page

  if (library.isPending) {
    return (
      <>
        <PageHeader count={null} />
        <div className={skeletonGrid}>
          {Array.from({ length: 10 }, (_, i) => (
            // biome-ignore lint/suspicious/noArrayIndexKey: static loading placeholders
            <div key={i} className="flex flex-col gap-2">
              <Skeleton className="aspect-[2/3] w-full rounded-xl" />
              <Skeleton className="h-4 w-3/4" />
              <Skeleton className="h-3 w-1/3" />
            </div>
          ))}
        </div>
      </>
    )
  }

  if (library.error) {
    return (
      <Alert variant="destructive">
        <AlertDescription>{loadError}</AlertDescription>
      </Alert>
    )
  }

  return (
    <>
      <PageHeader
        count={items.length}
        shown={filtered ? shown.length : null}
        selecting={selection.selecting}
        onSelect={items.length > 0 ? (selection.selecting ? selection.stop : selection.start) : undefined}
      />

      {items.length === 0 && (
        <Card className="items-center py-12 text-center">
          <CardContent className="flex flex-col gap-2">
            <p className="font-medium">{empty}</p>
            <p className="text-sm text-muted-foreground">{emptyHint}</p>
          </CardContent>
        </Card>
      )}

      {items.length > 0 && <div className="flex flex-col gap-3">{controls}</div>}

      {items.length > 0 && shown.length === 0 && (
        <Card className="items-center py-10 text-center" data-testid="library-no-match">
          <CardContent className="flex flex-col items-center gap-3">
            <p className="text-sm text-muted-foreground">{noMatch}</p>
            <Button
              type="button"
              variant="outline"
              size="sm"
              onClick={() => {
                setTerm('')
                applyPreset(presetList[0])
              }}
            >
              {t('library.clearFilters')}
            </Button>
          </CardContent>
        </Card>
      )}

      {children}

      <BulkResultsDialog report={report} onClose={() => setReport(null)} />
    </>
  )
}
