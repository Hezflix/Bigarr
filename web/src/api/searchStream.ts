import type { SearchProgress, SearchResult } from './client'

/** Reads a search told one JSON object per line, up to the complete answer. A stream cut before it is a failed search. */
export async function readSearch(response: Response, onProgress: (line: SearchProgress) => void): Promise<SearchResult> {
  const reader = response.body?.pipeThrough(new TextDecoderStream()).getReader()
  let rest = ''
  while (reader) {
    const { done, value } = await reader.read()
    if (done) break
    const lines = (rest + value).split('\n')
    rest = lines.pop() ?? ''
    for (const line of lines) {
      const progress = JSON.parse(line) as SearchProgress
      if (progress.result) return progress.result
      onProgress(progress)
    }
  }
  throw new Error('The connection was lost before the search ended.')
}
