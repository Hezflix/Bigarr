import type { ReactNode } from 'react'
import { cn } from 'cn'

/** A page's title: the one `h1` of the page, in the size every page shares. */
export function PageTitle({ className, children }: { className?: string; children: ReactNode }) {
  return <h1 className={cn('text-2xl font-semibold tracking-tight', className)}>{children}</h1>
}

/**
 * The top line of a page: its title, then whatever sits next to it (a count, filters, the "add" button). The line
 * wraps on a narrow screen; a child pushes itself to the right with `ml-auto`.
 */
export function PageHeader({ title, className, children }: { title: ReactNode; className?: string; children?: ReactNode }) {
  return (
    <div className={cn('flex flex-wrap items-center gap-3', className)}>
      <PageTitle>{title}</PageTitle>
      {children}
    </div>
  )
}
