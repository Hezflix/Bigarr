import { type RefObject, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { isInUse, isTouched } from '@/features/search/searchProgress'

/** How often a list held in place looks whether the user has left it. */
const lookAgainMs = 200

/**
 * What to show of results that grow while a search runs: the latest, except that a partial list the user is on stays
 * exactly as it is until they leave it or ask for the rest (`showLatest`). Without rows, or once complete, it is
 * replaced at once.
 */
export function useSteadyResults<T extends { releases: unknown[] }>(latest: { view: T; partial: boolean } | undefined, results: RefObject<Element | null>) {
  const [shown, setShown] = useState(latest)
  const changed = shown?.view !== latest?.view
  const holds = changed && latest !== undefined && shown?.partial === true && shown.view.releases.length > 0
  const touched = useRef(false)
  useEffect(() => {
    const onPointer = (event: PointerEvent) => {
      touched.current = isTouched(results.current, event)
    }
    for (const type of ['pointerdown', 'pointercancel'] as const) window.addEventListener(type, onPointer, true)
    return () => {
      for (const type of ['pointerdown', 'pointercancel'] as const) window.removeEventListener(type, onPointer, true)
    }
  }, [results])
  useLayoutEffect(() => {
    if (changed && !(holds && (touched.current || isInUse(results.current)))) setShown(latest)
  }, [changed, holds, latest, results])
  useEffect(() => {
    if (!holds) return
    const timer = setInterval(() => {
      if (!touched.current && !isInUse(results.current)) setShown(latest)
    }, lookAgainMs)
    return () => clearInterval(timer)
  }, [holds, latest, results])
  return { shown, behind: holds, showLatest: () => setShown(latest) }
}
