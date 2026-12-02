import { ChevronRightIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'

/** A closed line under a film or series heading that opens on the other names it is known by. Draws nothing without any. */
export function AlsoKnownAs({ titles }: { titles: string[] }) {
  const { t } = useTranslation()
  if (titles.length === 0) return null
  return (
    <details className="group mt-1 text-sm text-muted-foreground" data-testid="also-known-as">
      <summary className="inline-flex cursor-pointer list-none items-center gap-1 select-none hover:text-foreground [&::-webkit-details-marker]:hidden">
        <ChevronRightIcon className="size-4 shrink-0 transition-transform group-open:rotate-90" />
        {t('alsoKnownAs.summary', { count: titles.length })}
      </summary>
      <ul className="mt-1.5 flex flex-wrap gap-1.5">
        {titles.map((name) => (
          <li key={name} className="rounded-full bg-secondary px-2.5 py-0.5 text-secondary-foreground">
            {name}
          </li>
        ))}
      </ul>
    </details>
  )
}
