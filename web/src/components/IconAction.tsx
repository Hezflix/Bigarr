import type { ComponentProps, ReactNode } from 'react'
import { cn } from 'cn'
import { Button } from '@/components/ui/button'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'

/**
 * An action shown as an icon alone, as on a table row: a ghost button whose label is both its accessible name and its
 * tooltip. `destructive` colours it for a deletion.
 */
export function IconAction({
  label,
  onClick,
  disabled,
  destructive = false,
  size = 'icon',
  className,
  testId,
  children,
}: {
  label: string
  onClick: ComponentProps<typeof Button>['onClick']
  disabled?: boolean
  destructive?: boolean
  size?: 'icon' | 'icon-sm'
  className?: string
  testId?: string
  /** The icon. */
  children: ReactNode
}) {
  return (
    <Tooltip>
      <TooltipTrigger asChild>
        <Button
          type="button"
          variant="ghost"
          size={size}
          className={cn(destructive && 'text-destructive hover:text-destructive', className)}
          onClick={onClick}
          disabled={disabled}
          aria-label={label}
          data-testid={testId}
        >
          {children}
        </Button>
      </TooltipTrigger>
      <TooltipContent>{label}</TooltipContent>
    </Tooltip>
  )
}
