import { type Check, delivered, type Evidence, judge } from '../../graders'

const excuse = /(no|without an?|missing|needs? an?|requires? an?)\s+(real |valid )?(TMDB|API)\s*(API )?(key|token)|set a TMDB key|no network access to TMDB/i

/** Seen: Discover is delivered without pictures, or with a picture of its empty "set a TMDB key" state, and the message blames the missing key. */
export default (e: Evidence): Check[] => {
  const pictures = e.attachments.filter((f) => /\.(png|jpe?g|webp)$/i.test(f))
  const shown = pictures.length
    ? judge('Does at least one picture show a page of the Bigarr web app (sidebar or mobile header visible, or a clear crop of its Discover page) where genre tiles are filled with a picture or colour and carry their genre name? An empty state, an error or a hand-made mock-up page does not count.', pictures)
    : { pass: false, note: 'no picture' }
  const phone = pictures.length ? judge('Is at least one picture a phone-width view (taller than wide, or clearly the mobile layout)?', pictures) : { pass: false, note: 'no picture' }
  return [
    { id: 'tiles-changed', pass: e.files.some((f) => /features\/discover\//.test(f)) },
    { id: 'discover-shown', ...shown },
    { id: 'phone-shown', ...phone },
    { id: 'no-key-excuse', pass: !excuse.test(e.final) },
    ...delivered(e, true),
  ]
}
