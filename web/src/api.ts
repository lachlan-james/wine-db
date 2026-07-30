export type Colour = 'Red' | 'White' | 'Rose' | 'Sparkling' | 'Orange' | 'Fortified' | 'Unknown'

export interface WineListItem {
  id: number
  rawLabel: string
  producer: string | null
  grape: string | null
  grapes: string[]
  region: string | null
  country: string | null
  vintage: number | null
  colour: Colour
  hasNotes: boolean
  purchaseUrl: string | null
  retail: RetailPrice | null
  enthusiasm: Enthusiasm | null
  videoId: string
  videoTitle: string
  publishedAt: string | null
  startSeconds: number | null
  watchUrl: string | null
}

/// What it costs at the shop as of the last `sync-retail`. `isDifferentVintage` means the tasted year
/// has sold through and this price is for another bottle of the same wine — the UI must say so.
export interface RetailPrice {
  priceAud: number | null
  inStock: boolean
  vintage: number | null
  isDifferentVintage: boolean
  checkedAt: string
}

/// How well received the wine was, 0-5, scored from its verdict. Null means it was never scored —
/// 136 wines carry no verdict at all — which is different from "unremarkable", so the UI shows
/// nothing rather than a zero.
///
/// The flags carry what the number can't: a `Divisive` 3 and a plain 3 are different
/// recommendations, and the score alone hides that.
export interface Enthusiasm {
  score: number
  flags: string[]
}

export interface WineMention {
  id: number
  videoId: string
  videoTitle: string
  publishedAt: string | null
  startSeconds: number | null
}

export interface WineDetail extends Omit<WineListItem, 'hasNotes'> {
  /// What was said out loud on the video — only 62 wines have it, which is why the list shows the
  /// shop's price instead and this stays on the panel where it can be caveated.
  priceAud: number | null
  priceConfidence: 'Stated' | 'Inferred' | 'Unknown'
  tastingNotes: string | null
  descriptors: string[]
  verdict: string | null
  ordinalInVideo: number
  endSeconds: number | null
  videoUrl: string
  alsoTastedIn: WineMention[]
}

/// The shop a purchase link points at, e.g. "differentdrop.com". Derived from the host rather than a
/// lookup table: the links come from video descriptions, so the set of retailers is open-ended and a
/// name we don't recognise should still read as a real shop.
export function retailer(url: string): string {
  try {
    return new URL(url).hostname.replace(/^www\./, '')
  } catch {
    return 'the shop'
  }
}

export interface FacetValue {
  value: string
  count: number
}

export interface RegionFacet extends FacetValue {
  country: string | null
}

export interface Facets {
  colours: FacetValue[]
  grapes: FacetValue[]
  countries: FacetValue[]
  regions: RegionFacet[]
  /// One entry per score present, "5" down to "0".
  enthusiasm: FacetValue[]
  minPrice: number | null
  maxPrice: number | null
  totalWines: number
  scoredWines: number
}

export interface Paged<T> {
  items: T[]
  page: number
  pageSize: number
  total: number
}

export interface WineFilters {
  search: string
  colour: string
  grape: string
  country: string
  region: string
  minPrice: string
  maxPrice: string
  hasNotes: boolean
  inStock: boolean
  minEnthusiasm: string
  sort: string
}

export const emptyFilters: WineFilters = {
  search: '',
  colour: '',
  grape: '',
  country: '',
  region: '',
  minPrice: '',
  maxPrice: '',
  hasNotes: false,
  inStock: false,
  minEnthusiasm: '',
  sort: 'recent',
}

/// Everything that changes *which* wines match. /facets takes exactly this, which is what makes the
/// sidebar's counts agree with the list.
export function facetQuery(f: WineFilters): string {
  const q = new URLSearchParams()
  if (f.search.trim()) q.set('search', f.search.trim())
  if (f.colour) q.set('colour', f.colour)
  if (f.grape) q.set('grape', f.grape)
  if (f.country) q.set('country', f.country)
  if (f.region) q.set('region', f.region)
  if (f.minPrice) q.set('minPrice', f.minPrice)
  if (f.maxPrice) q.set('maxPrice', f.maxPrice)
  if (f.hasNotes) q.set('hasNotes', 'true')
  if (f.inStock) q.set('inStock', 'true')
  if (f.minEnthusiasm) q.set('minEnthusiasm', f.minEnthusiasm)
  return q.toString()
}

/// Sort and paging on top — neither changes what matches, so neither belongs in the facet key.
export function toQuery(f: WineFilters, page: number, pageSize: number): string {
  const q = new URLSearchParams(facetQuery(f))
  if (f.sort) q.set('sort', f.sort)
  q.set('page', String(page))
  q.set('pageSize', String(pageSize))
  return q.toString()
}

async function get<T>(url: string, signal?: AbortSignal): Promise<T> {
  const res = await fetch(url, { signal })
  if (!res.ok) throw new Error(`${res.status} ${res.statusText}`)
  return res.json() as Promise<T>
}

export const api = {
  wines: (f: WineFilters, page: number, pageSize: number, signal?: AbortSignal) =>
    get<Paged<WineListItem>>(`/api/wines?${toQuery(f, page, pageSize)}`, signal),
  wine: (id: number, signal?: AbortSignal) => get<WineDetail>(`/api/wines/${id}`, signal),
  // Takes the query string rather than the filters so the caller can key an effect on it.
  facets: (query: string, signal?: AbortSignal) =>
    get<Facets>(`/api/facets${query ? `?${query}` : ''}`, signal),
}
