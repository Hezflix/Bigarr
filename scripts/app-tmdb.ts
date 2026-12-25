/**
 * Stands in for TMDB in `scripts/app.ts`: made-up titles for Discover's lists, and pictures drawn here. It knows no film of
 * the library: it answers 503 for those, as an outage, so that a refresh leaves them as they are.
 *   bun scripts/app-tmdb.ts <file to write the port to>
 */
import fs from 'node:fs'

const names = [
  'Harbour Lights', 'The Paper Orchard', 'Northbound', 'Salt and Static', 'A Quiet Engine', 'Lanterns Over Kesh', 'The Ninth Tide', 'Copper Sky',
  'Half a Lighthouse', 'The Cartographer', 'Winter Signal', 'Glass Rivers', 'The Long Platform', 'Ember Street', 'Second Orbit', 'The Beekeeper of Mars',
  'Low Clouds', 'Midnight Bakery', 'The Tin Parade', 'Far From Port',
]
const movieGenres = { 28: 'Action', 12: 'Adventure', 16: 'Animation', 35: 'Comedy', 80: 'Crime', 99: 'Documentary', 18: 'Drama', 14: 'Fantasy', 27: 'Horror', 878: 'Science Fiction' }
const tvGenres = { 10759: 'Action & Adventure', 16: 'Animation', 35: 'Comedy', 80: 'Crime', 99: 'Documentary', 18: 'Drama', 10751: 'Family', 9648: 'Mystery', 10765: 'Sci-Fi & Fantasy' }
const firstId = 9_100_000
const day = (offset: number) => new Date(Date.now() + offset * 86_400_000).toISOString().slice(0, 10)

function item(i: number, kind: 'movie' | 'tv', upcoming = false) {
  const title = names[i % names.length]!
  const genres = Object.keys(kind === 'movie' ? movieGenres : tvGenres).map(Number)
  const date = day(upcoming ? 10 + i * 3 : -40 * (i + 1))
  return {
    id: firstId + i, media_type: kind, original_language: 'en', overview: `${title}: a made-up title for local checks.`,
    poster_path: `/poster-${i}.svg`, backdrop_path: `/backdrop-${i}.svg`, genre_ids: [genres[i % genres.length], genres[(i + 3) % genres.length]],
    popularity: 100 - i, vote_average: 6 + (i % 4) * 0.7, vote_count: 500 + i * 37, adult: false,
    ...(kind === 'movie' ? { title, original_title: title, release_date: date } : { name: title, original_name: title, first_air_date: date, origin_country: ['US'] }),
  }
}

/** One page of a list. The filter shifts the order, so two genres do not open on the same picture. */
function list(kind: 'movie' | 'tv' | 'all', query: URLSearchParams) {
  const upcoming = query.has('primary_release_date.gte') || query.has('first_air_date.gte')
  const shift = [...(query.get('with_genres') ?? '') + (query.get('with_companies') ?? '') + (query.get('with_networks') ?? '')].reduce((a, c) => a * 7 + c.charCodeAt(0), 0)
  const results = names.map((_, n) => {
    const i = (n + shift) % names.length
    return item(i, kind === 'all' ? (i % 2 ? 'tv' : 'movie') : kind, upcoming)
  })
  const text = query.get('query')?.toLowerCase()
  const found = text ? results.filter((r) => ('title' in r ? r.title : r.name).toLowerCase().includes(text)) : results
  return { page: Number(query.get('page') ?? 1), results: found, total_pages: 1, total_results: found.length }
}

function details(id: number, kind: 'movie' | 'tv') {
  const i = id - firstId
  if (i < 0 || i >= names.length) return null
  const base = item(i, kind)
  const all = kind === 'movie' ? movieGenres : tvGenres
  const empty = { page: 1, results: [], total_pages: 1, total_results: 0 }
  return {
    ...base, genres: base.genre_ids.map((g) => ({ id: g, name: all[g as keyof typeof all] })), status: kind === 'movie' ? 'Released' : 'Ended', runtime: 112,
    credits: { cast: [], crew: [] }, videos: { results: [] }, similar: list(kind, new URLSearchParams()), recommendations: empty,
    ...(kind === 'tv' ? { seasons: [], external_ids: {}, number_of_seasons: 0, number_of_episodes: 0, networks: [], episode_run_time: [] } : { production_companies: [], release_dates: { results: [] } }),
  }
}

function picture(name: string) {
  const [, shape, n] = /(poster|backdrop|logo)-(\d+)/.exec(name) ?? [, 'logo', '0']
  const i = Number(n)
  const [w, h] = shape === 'poster' ? [500, 750] : shape === 'backdrop' ? [1280, 720] : [300, 100]
  const hue = (i * 47) % 360
  // Every third picture is bright: text laid over pictures has to stay readable on those too.
  const light = i % 3 === 0 ? 82 : 45
  const label = shape === 'logo' ? 'Studio' : shape === 'poster' ? names[i % names.length] : ''
  return `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}"><defs><linearGradient id="g" x2="1" y2="1"><stop stop-color="hsl(${hue} 70% ${light}%)"/><stop offset="1" stop-color="hsl(${hue + 60} 60% ${light - 20}%)"/></linearGradient></defs>${shape === 'logo' ? '' : `<rect width="${w}" height="${h}" fill="url(#g)"/><circle cx="${w! * 0.7}" cy="${h! * 0.35}" r="${h! * 0.2}" fill="hsl(${hue + 180} 70% ${light}%)"/>`}<text x="50%" y="${shape === 'logo' ? 65 : h! * 0.85}" text-anchor="middle" font-family="sans-serif" font-weight="700" font-size="${shape === 'logo' ? 48 : 40}" fill="white">${label}</text></svg>`
}

const server = Bun.serve({
  port: 0,
  hostname: '127.0.0.1',
  fetch(request) {
    const { pathname, searchParams } = new URL(request.url)
    if (pathname.startsWith('/t/p/')) return new Response(picture(pathname), { headers: { 'Content-Type': 'image/svg+xml' } })
    const route = pathname.replace(/^\/3\//, '')
    const genres = (all: object) => ({ genres: Object.entries(all).map(([id, name]) => ({ id: Number(id), name })) })
    if (route === 'genre/movie/list') return Response.json(genres(movieGenres))
    if (route === 'genre/tv/list') return Response.json(genres(tvGenres))
    if (/^(trending\/|search\/multi)/.test(route)) return Response.json(list('all', searchParams))
    if (/^(movie\/popular|discover\/movie|search\/movie)$/.test(route)) return Response.json(list('movie', searchParams))
    if (/^(tv\/popular|discover\/tv|search\/tv)$/.test(route)) return Response.json(list('tv', searchParams))
    const named = /^(company|network|keyword)\/(\d+)$/.exec(route)
    if (named) return Response.json({ id: Number(named[2]), name: `Studio ${named[2]}`, logo_path: `/logo-${named[2]}.svg` })
    if (/^search\/(keyword|company)$/.test(route)) return Response.json({ page: 1, results: [], total_pages: 1, total_results: 0 })
    const title = /^(movie|tv)\/(\d+)$/.exec(route)
    const found = title && details(Number(title[2]), title[1] as 'movie' | 'tv')
    return found ? Response.json(found) : Response.json({ status_message: 'Not part of the stand-in' }, { status: 503 })
  },
})
fs.writeFileSync(process.argv[2]!, String(server.port))
