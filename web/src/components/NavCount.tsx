import { cn } from 'cn'

/** A neutral count next to a sidebar entry: how much is going on there, nothing that asks for attention. */
export function NavCount({ count, label, testId, className }: { count: number; label: string; testId: string; className?: string }) {
  if (count === 0) return null
  return (
    <span
      className={cn('ml-auto inline-flex h-5 min-w-5 items-center justify-center rounded-full bg-muted px-1.5 text-xs font-medium text-muted-foreground tabular-nums', className)}
      data-testid={testId}
    >
      <span aria-hidden="true">{count}</span>
      <span className="sr-only">{label}</span>
    </span>
  )
}
