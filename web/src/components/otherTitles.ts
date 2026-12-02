/**
 * The alternative titles worth showing under a heading: the main and original titles are already on screen, so they
 * are left out, and so is any repeat. Two names that differ only in case or spacing count as one; the first spelling
 * wins and the provider's order is kept.
 */
export function otherTitles(title: string, originalTitle: string | null | undefined, alternatives: readonly { title: string }[]): string[] {
  const key = (name: string) => name.trim().replace(/\s+/g, ' ').toLocaleLowerCase()
  const seen = new Set([key(title), ...(originalTitle ? [key(originalTitle)] : [])])
  const result: string[] = []
  for (const { title: name } of alternatives) {
    const k = key(name)
    if (k === '' || seen.has(k)) continue
    seen.add(k)
    result.push(name.trim())
  }
  return result
}
