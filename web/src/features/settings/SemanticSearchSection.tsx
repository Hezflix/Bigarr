import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { SparklesIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { semanticSearch, type SemanticStatus } from '@/api/client'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Progress } from '@/components/ui/progress'
import { formatBytes } from '@/i18n'
import { toastError } from '@/lib/toastError'

/** The model's two files, as the server pins them: shown before anything is downloaded. */
const modelBytes = 123_377_236

const busy = (status: SemanticStatus | undefined) => status?.state === 'downloading' || status?.state === 'indexing'

/** Search by description: turned on here (the model is downloaded), off (it is deleted), with its progress. */
export function SemanticSearchSection() {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const status = useQuery({
    queryKey: ['semanticSearch'],
    queryFn: semanticSearch.status,
    // The download and the first pass move every second; nothing does otherwise.
    refetchInterval: (query) => (busy(query.state.data) ? 1000 : false),
  })
  const set = (next: SemanticStatus) => queryClient.setQueryData(['semanticSearch'], next)
  const enable = useMutation({ mutationFn: semanticSearch.enable, onSuccess: set, onError: (e) => toastError(e, t('settings.semantic.enableFailed')) })
  const disable = useMutation({ mutationFn: semanticSearch.disable, onSuccess: set, onError: (e) => toastError(e, t('settings.semantic.disableFailed')) })

  const s = status.data
  const on = s !== undefined && s.state !== 'off' && s.state !== 'failed'
  const progress = s?.state === 'downloading' ? (s.totalBytes > 0 ? (s.downloadedBytes / s.totalBytes) * 100 : 0) : s && s.total > 0 ? (s.indexed / s.total) * 100 : 0

  return (
    <section className="flex flex-col gap-3" data-testid="semantic-search">
      <h2 className="flex items-center gap-2 text-xl font-semibold tracking-tight">
        {t('settings.semantic.title')}
        {s && <StateBadge status={s} />}
      </h2>
      <p className="max-w-3xl text-sm text-muted-foreground">{t('settings.semantic.hint')}</p>

      {s && busy(s) && (
        <div className="flex max-w-md flex-col gap-1" role="status">
          <Progress value={progress} />
          <span className="text-xs text-muted-foreground tabular-nums">
            {s.state === 'downloading'
              ? t('settings.semantic.downloading', { done: formatBytes(s.downloadedBytes), total: formatBytes(s.totalBytes) })
              : t('settings.semantic.indexing', { indexed: s.indexed, total: s.total })}
          </span>
        </div>
      )}
      {s?.state === 'ready' && <p className="max-w-3xl text-xs text-muted-foreground">{t('settings.semantic.tryIt')}</p>}
      {s?.state === 'failed' && s.error && (
        <p className="max-w-3xl text-sm text-destructive" role="alert">
          {t('settings.semantic.failed', { error: s.error })}
        </p>
      )}
      {!on && <p className="max-w-3xl text-xs text-muted-foreground">{t('settings.semantic.download', { size: formatBytes(modelBytes) })}</p>}

      <div>
        {on ? (
          <Button type="button" variant="outline" size="sm" onClick={() => disable.mutate()} disabled={disable.isPending} data-testid="semantic-disable">
            {t('settings.semantic.disable')}
          </Button>
        ) : (
          <Button type="button" size="sm" onClick={() => enable.mutate()} disabled={enable.isPending || status.isPending} data-testid="semantic-enable">
            <SparklesIcon />
            {t(s?.state === 'failed' ? 'settings.semantic.retry' : 'settings.semantic.enable')}
          </Button>
        )}
      </div>
    </section>
  )
}

function StateBadge({ status }: { status: SemanticStatus }) {
  const { t } = useTranslation()
  switch (status.state) {
    case 'ready':
      return <Badge variant="secondary">{t('settings.semantic.ready', { count: status.indexed })}</Badge>
    case 'off':
      return <Badge variant="outline">{t('settings.semantic.off')}</Badge>
    default:
      return null
  }
}
