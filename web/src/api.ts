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
  priceAud: number | null
  priceConfidence: 'Stated' | 'Inferred' | 'Unknown'
  hasNotes: boolean
  videoId: string
  videoTitle: string
  publishedAt: string | null
  startSeconds: number | null
  watchUrl: string | null
}

export interface WineMention {
  id: number
  videoId: string
  videoTitle: string
  publishedAt: string | null
  startSeconds: number | null
}

export interface WineDetail extends Omit<WineListItem, 'hasNotes'> {
  tastingNotes: string | null
  descriptors: string[]
  verdict: string | null
  purchaseUrl: string | null
  ordinalInVideo: number
  endSeconds: number | null
  videoUrl: string
  alsoTastedIn: WineMention[]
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
  minPrice: number | null
  maxPrice: number | null
  totalWines: number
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
  sort: 'recent',
}

export function toQuery(f: WineFilters, page: number, pageSize: number): string {
  const q = new URLSearchParams()
  if (f.search.trim()) q.set('search', f.search.trim())
  if (f.colour) q.set('colour', f.colour)
  if (f.grape) q.set('grape', f.grape)
  if (f.country) q.set('country', f.country)
  if (f.region) q.set('region', f.region)
  if (f.minPrice) q.set('minPrice', f.minPrice)
  if (f.maxPrice) q.set('maxPrice', f.maxPrice)
  if (f.hasNotes) q.set('hasNotes', 'true')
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
  facets: (signal?: AbortSignal) => get<Facets>('/api/facets', signal),
}
