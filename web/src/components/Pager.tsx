import { useTranslation } from 'react-i18next'
import { cn } from 'cn'
import { Button } from '@/components/ui/button'

/**
 * Previous, "page x of y", next, under a paged list. Nothing when there is a single page, unless `always` keeps it
 * for a label that says more than the page (a total, say). `labelFirst` puts the label before the two buttons.
 */
export function Pager({
  page,
  pages,
  onPage,
  label,
  always = false,
  labelFirst = false,
  className,
}: {
  page: number
  pages: number
  onPage: (page: number) => void
  /** Replaces "Page x of y". */
  label?: string
  always?: boolean
  labelFirst?: boolean
  className?: string
}) {
  const { t } = useTranslation()
  if (pages <= 1 && !always) return null
  const text = <span className="text-muted-foreground tabular-nums">{label ?? t('common.page', { page, pages })}</span>
  return (
    <div className={cn('flex items-center justify-end gap-2 text-sm', className)} data-testid="pager">
      {labelFirst && text}
      <Button type="button" variant="outline" size="sm" onClick={() => onPage(Math.max(1, page - 1))} disabled={page <= 1}>
        {t('common.previous')}
      </Button>
      {!labelFirst && text}
      <Button type="button" variant="outline" size="sm" onClick={() => onPage(Math.min(pages, page + 1))} disabled={page >= pages}>
        {t('common.next')}
      </Button>
    </div>
  )
}
