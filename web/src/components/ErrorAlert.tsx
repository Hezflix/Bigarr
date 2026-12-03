import { useTranslation } from 'react-i18next'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { errorMessage } from '@/lib/errorMessage'

/**
 * A failed call, said in place: the API's own message when it sent one, otherwise the fallback ("Something went
 * wrong" unless one is given). Nothing while there is no error, so it takes a query's or a mutation's `error` as is.
 */
export function ErrorAlert({ error, fallback, className, testId }: { error: unknown; fallback?: string; className?: string; testId?: string }) {
  const { t } = useTranslation()
  if (!error) return null
  return (
    <Alert variant="destructive" className={className} data-testid={testId}>
      <AlertDescription>{errorMessage(error, fallback ?? t('common.unexpectedError'))}</AlertDescription>
    </Alert>
  )
}
