import type { Facets, WineFilters } from './api'

interface Props {
  facets: Facets | null
  filters: WineFilters
  onChange: (patch: Partial<WineFilters>) => void
  onReset: () => void
}

const label = (v: string, count: number) => `${v} (${count})`

export function Filters({ facets, filters, onChange, onReset }: Props) {
  const dirty =
    filters.search !== '' || filters.colour !== '' || filters.grape !== '' ||
    filters.country !== '' || filters.region !== '' ||
    filters.minPrice !== '' || filters.maxPrice !== '' || filters.hasNotes

  // 231 regions is unusable as one list, so narrow to the selected country when there is one.
  const regions = (facets?.regions ?? [])
    .filter(r => !filters.country || r.country === filters.country)

  return (
    <aside className="filters">
      <div className="filters-head">
        <h2>Filter</h2>
        {dirty && <button className="link" onClick={onReset}>Clear</button>}
      </div>

      <label className="field">
        <span>Colour</span>
        <select value={filters.colour} onChange={e => onChange({ colour: e.target.value })}>
          <option value="">Any</option>
          {facets?.colours.map(c => (
            <option key={c.value} value={c.value}>{label(c.value, c.count)}</option>
          ))}
        </select>
      </label>

      <label className="field">
        <span>Grape</span>
        <select value={filters.grape} onChange={e => onChange({ grape: e.target.value })}>
          <option value="">Any</option>
          {facets?.grapes.map(g => (
            <option key={g.value} value={g.value}>{label(g.value, g.count)}</option>
          ))}
        </select>
      </label>

      <label className="field">
        <span>Country</span>
        {/* Changing country clears the region: a Barossa filter under France finds nothing. */}
        <select
          value={filters.country}
          onChange={e => onChange({ country: e.target.value, region: '' })}
        >
          <option value="">Any</option>
          {facets?.countries.map(c => (
            <option key={c.value} value={c.value}>{label(c.value, c.count)}</option>
          ))}
        </select>
      </label>

      <label className="field">
        <span>Region</span>
        <select value={filters.region} onChange={e => onChange({ region: e.target.value })}>
          <option value="">Any</option>
          {regions.map(r => (
            <option key={`${r.country}|${r.value}`} value={r.value}>{label(r.value, r.count)}</option>
          ))}
        </select>
        {!filters.country && <small className="hint">Pick a country to shorten this list.</small>}
      </label>

      <div className="field">
        <span>Price (AUD)</span>
        <div className="price-row">
          <input
            type="number" inputMode="numeric" placeholder="min" min={0}
            value={filters.minPrice} onChange={e => onChange({ minPrice: e.target.value })} />
          <span className="dash">–</span>
          <input
            type="number" inputMode="numeric" placeholder="max" min={0}
            value={filters.maxPrice} onChange={e => onChange({ maxPrice: e.target.value })} />
        </div>
        {/* Only a small minority of wines have a price at all, so say so rather than let an
            empty result look like a bug. */}
        <small className="hint">Most wines have no price — filtering hides those.</small>
      </div>

      <label className="check">
        <input
          type="checkbox" checked={filters.hasNotes}
          onChange={e => onChange({ hasNotes: e.target.checked })} />
        <span>Has tasting notes</span>
      </label>
    </aside>
  )
}
