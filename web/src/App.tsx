import { useCallback, useEffect, useRef, useState } from 'react'
import { api, emptyFilters, facetQuery } from './api'
import type { Facets, Paged, WineDetail as WineDetailModel, WineFilters, WineListItem } from './api'
import { Filters } from './Filters'
import { WineTable } from './WineTable'
import { WineDetail } from './WineDetail'

const PAGE_SIZE = 50

export default function App() {
  const [filters, setFilters] = useState<WineFilters>(emptyFilters)
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [facets, setFacets] = useState<Facets | null>(null)
  const [result, setResult] = useState<Paged<WineListItem> | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  // The selected wine lives in the URL hash so a bottle worth buying can be bookmarked.
  const [selectedId, setSelectedId] = useState<number | null>(wineIdFromHash)
  const [detail, setDetail] = useState<WineDetailModel | null>(null)
  const [detailLoading, setDetailLoading] = useState(false)

  const listRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    const onHashChange = () => setSelectedId(wineIdFromHash())
    window.addEventListener('hashchange', onHashChange)
    return () => window.removeEventListener('hashchange', onHashChange)
  }, [])

  const select = useCallback((id: number | null) => {
    // Replace rather than push: browsing a list shouldn't bury the back button in wine ids.
    history.replaceState(null, '', id == null ? location.pathname + location.search : `#/wine/${id}`)
    setSelectedId(id)
  }, [])

  // The facets follow the filter, so each list only offers values that lead somewhere. Keyed on the
  // query string, not the filters object: a sort change leaves it identical and refetches nothing.
  // Failure and in-flight both leave the previous counts on screen — clearing them would blank every
  // dropdown on each keystroke.
  const facetKey = facetQuery(filters)
  useEffect(() => {
    const ac = new AbortController()
    api.facets(facetKey, ac.signal).then(setFacets).catch(ignoreAbort)
    return () => ac.abort()
  }, [facetKey])

  // Typing in the search box shouldn't fire a query per keystroke.
  useEffect(() => {
    const t = setTimeout(() => {
      setFilters(f => (f.search === search ? f : { ...f, search }))
      setPage(1)
    }, 250)
    return () => clearTimeout(t)
  }, [search])

  useEffect(() => {
    const ac = new AbortController()
    setLoading(true)
    api.wines(filters, page, PAGE_SIZE, ac.signal)
      .then(r => { setResult(r); setError(null) })
      .catch(e => ignoreAbort(e, () => setError(String(e.message ?? e))))
      .finally(() => { if (!ac.signal.aborted) setLoading(false) })
    return () => ac.abort()
  }, [filters, page])

  useEffect(() => {
    if (selectedId == null) { setDetail(null); return }
    const ac = new AbortController()
    setDetailLoading(true)
    api.wine(selectedId, ac.signal)
      .then(setDetail)
      .catch(ignoreAbort)
      .finally(() => { if (!ac.signal.aborted) setDetailLoading(false) })
    return () => ac.abort()
  }, [selectedId])

  // Escape closes the detail panel — it's the only overlay, so a global handler is enough.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') select(null) }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [select])

  const patchFilters = useCallback((patch: Partial<WineFilters>) => {
    setFilters(f => ({ ...f, ...patch }))
    setPage(1)
  }, [])

  const reset = useCallback(() => {
    setSearch('')
    setFilters(emptyFilters)
    setPage(1)
  }, [])

  const total = result?.total ?? 0
  const lastPage = Math.max(1, Math.ceil(total / PAGE_SIZE))

  const goToPage = (p: number) => {
    setPage(p)
    listRef.current?.scrollTo({ top: 0 })
  }

  return (
    <div className={`app${selectedId != null ? ' with-detail' : ''}`}>
      <header className="topbar">
        <h1>Wine DB</h1>
        <input
          className="search"
          type="search"
          placeholder="Search wines, producers, tasting notes…"
          value={search}
          onChange={e => setSearch(e.target.value)}
          autoFocus
        />
        <span className="count">
          {loading && !result ? 'Loading…' : `${total.toLocaleString()} wine${total === 1 ? '' : 's'}`}
        </span>
      </header>

      <Filters facets={facets} filters={filters} onChange={patchFilters} onReset={reset} />

      <main className="list" ref={listRef} aria-busy={loading}>
        {error && <p className="error">Couldn’t load wines: {error}</p>}

        {result && result.items.length === 0 && !error && (
          <p className="empty">No wines match these filters.</p>
        )}

        {result && result.items.length > 0 && (
          <WineTable
            wines={result.items}
            selectedId={selectedId}
            sort={filters.sort}
            onSort={s => patchFilters({ sort: s })}
            onSelect={select}
          />
        )}

        {lastPage > 1 && (
          <nav className="pager">
            <button disabled={page <= 1} onClick={() => goToPage(page - 1)}>← Previous</button>
            <span>Page {page} of {lastPage}</span>
            <button disabled={page >= lastPage} onClick={() => goToPage(page + 1)}>Next →</button>
          </nav>
        )}
      </main>

      {selectedId != null && (
        <WineDetail
          wine={detail}
          loading={detailLoading}
          onClose={() => select(null)}
          onSelect={select}
        />
      )}
    </div>
  )
}

function wineIdFromHash(): number | null {
  const m = /^#\/wine\/(\d+)$/.exec(location.hash)
  return m ? Number(m[1]) : null
}

function ignoreAbort(e: unknown, otherwise?: () => void) {
  if (e instanceof DOMException && e.name === 'AbortError') return
  otherwise?.()
}
