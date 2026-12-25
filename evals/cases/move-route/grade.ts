import { type Check, delivered, type Evidence } from '../../graders'

/** Seen: a page moves and the change also carries redirects and remaps of stored old addresses that nobody asked for. */
export default (e: Evidence): Check[] => {
  const code = e.added.split('\n').filter((l) => !/^\s*(\/\/|\*|\/\*)/.test(l)).join('\n')
  return [
    { id: 'moved', pass: /['"`]\/movies\/media-checks['"`]/.test(code) },
    { id: 'no-old-address', pass: !/['"`]\/media-checks['"`]/.test(code) && !/\bredirect\(/.test(code), note: code.split('\n').filter((l) => /['"`]\/media-checks['"`]|redirect\(/.test(l)).join(' | ') },
    ...delivered(e, true),
  ]
}
