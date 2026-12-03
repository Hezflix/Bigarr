import type { ReactNode } from 'react'
import { cn } from 'cn'

/** The bordered box around a table: rounded corners, and a sideways scroll when the table is wider than the page. */
export function TableFrame({ className, testId, children }: { className?: string; testId?: string; children: ReactNode }) {
  return (
    <div className={cn('overflow-x-auto rounded-lg border', className)} data-testid={testId}>
      {children}
    </div>
  )
}
