import { afterEach, beforeEach, describe, expect, test } from 'bun:test'
import type { LibraryItem, LibraryVersion } from '../src/features/library/core'
import type { ItemLink } from '../src/features/library/LibraryTable'
import { LibraryCard } from '../src/features/library/PosterGrid'
import { mount } from './fakeDom'

const version = (patch: Partial<LibraryVersion> = {}): LibraryVersion => ({
  id: 1,
  name: '1080p',
  isDefault: true,
  monitored: true,
  qualityProfileId: 1,
  status: 'missing',
  quality: null,
  rootFolderId: 1,
  tags: [],
  size: null,
  cutoffMet: null,
  ...patch,
})
const film = (id: number, patch: Partial<LibraryItem> = {}): LibraryItem => ({ id, title: `Film ${id}`, sortTitle: `film ${id}`, year: 2020, posterUrl: null, addedAt: '2026-01-01', versions: [version()], ...patch })

const link: ItemLink<LibraryItem> = (item, props) => <a href={`/movies/${item.id}`} {...props} />
const onToggle = () => {}

describe('a poster card of the library grid', () => {
  let page: Awaited<ReturnType<typeof mount>>
  /** The ids of the cards rendered since the last look: each render of a card asks for its text once. */
  let rendered: number[]
  const info = (item: LibraryItem) => {
    rendered.push(item.id)
    return `${item.title} ${item.versions[0].status}`
  }
  const look = () => rendered.splice(0)
  const show = (items: LibraryItem[], { selected = new Set<number>(), selecting = false, renderInfo = info } = {}) =>
    page.render(
      items.map((item) => (
        <LibraryCard key={item.id} item={item} renderInfo={renderInfo} link={link} testId="movie" selecting={selecting} selected={selected.has(item.id)} onToggle={onToggle} />
      )),
    )

  beforeEach(async () => {
    rendered = []
    page = await mount()
  })
  afterEach(() => page.unmount())

  test('is not rendered again when the grid is, on a scroll', () => {
    const films = [film(1), film(2)]
    show(films)
    expect(look()).toEqual([1, 2])
    show([...films, film(3)])
    expect(look()).toEqual([3])
  })

  test('shows its film as it changes, and only that card is rendered', () => {
    const [first, second] = [film(1), film(2)]
    show([first, second])
    look()
    show([first, { ...second, versions: [version({ status: 'downloading' })] }])
    expect(look()).toEqual([2])
    expect(page.container.textContent).toContain('Film 2 downloading')
    expect(page.container.textContent).not.toContain('Film 2 missing')
  })

  test('shows its own selection, and only that card is rendered', () => {
    const films = [film(1), film(2)]
    const pressed = (id: number) => page.container.find('data-movie-id', String(id))?.find('aria-pressed')?.getAttribute('aria-pressed')
    show(films, { selecting: true })
    look()
    show(films, { selecting: true, selected: new Set([2]) })
    expect(look()).toEqual([2])
    expect([pressed(1), pressed(2)]).toEqual(['false', 'true'])
  })

  test('changes from a link to a toggle in selection mode', () => {
    show([film(1)])
    expect(page.container.find('href')?.getAttribute('href')).toBe('/movies/1')
    show([film(1)], { selecting: true })
    expect(page.container.find('href')).toBeNull()
    expect(page.container.find('aria-pressed')).not.toBeNull()
  })

  test('follows the display options', () => {
    const films = [film(1), film(2)]
    show(films)
    show(films, { renderInfo: (item) => `${item.year}` })
    expect(page.container.textContent).toContain('2020')
    expect(page.container.textContent).not.toContain('missing')
  })
})
