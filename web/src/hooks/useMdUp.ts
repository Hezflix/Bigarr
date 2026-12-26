import { useSyncExternalStore } from 'react'

const query = '(min-width: 48rem)'

function subscribe(onChange: () => void) {
  const media = window.matchMedia(query)
  media.addEventListener('change', onChange)
  return () => media.removeEventListener('change', onChange)
}

/** Whether the window is as wide as Tailwind's `md:`, for a page that draws one of two layouts and not the other. */
export const useMdUp = () => useSyncExternalStore(subscribe, () => window.matchMedia(query).matches)
