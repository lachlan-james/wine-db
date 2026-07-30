import type { FacetValue, Facets, WineFilters } from './api'

interface Props {
  facets: Facets | null
  filters: WineFilters
  onChange: (patch: Partial<WineFilters>) => void
  onReset: () => void
}

const label = (v: string, count: number) => `${v} (${count})`

/// The lists arrive already narrowed by the other filters, so the counts are what's reachable from
/// here rather than what exists in the collection. A value the other filters exclude entirely is
/// simply absent — that's the point of it — and a dimension left with nothing says so instead of
/// offering a lone "Any" that leads nowhere.
///
/// `undefined` values means the first load hasn't landed yet; the select stays inert until it does.
function FacetSelect<T extends FacetValue>({ name, value, values, onChange, keyOf = v => v.value }: {
  name: string
  value: string
  values: T[] | undefined
  onChange: (value: string) => void
  keyOf?: (value: T) => string
}) {
  const empty = values?.length === 0

  return (
    <label className="field">
      <span>{name}</span>
      <select
        value={value}
        disabled={values === undefined || empty}
        onChange={e => onChange(e.target.value)}
      >
        <option value="">{empty ? 'None match' : 'Any'}</option>
        {values?.map(v => (
          <option key={keyOf(v)} value={v.value}>{label(v.value, v.count)}</option>
        ))}
      </select>
    </label>
  )
}

export function Filters({ facets, filters, onChange, onReset }: Props) {
  const dirty =
    filters.search !== '' || filters.colour !== '' || filters.grape !== '' ||
    filters.country !== '' || filters.region !== '' ||
    filters.minPrice !== '' || filters.maxPrice !== '' || filters.hasNotes || filters.inStock ||
    filters.minEnthusiasm !== ''

  return (
    <aside className="filters">
      <div className="filters-head">
        <h2>Filter</h2>
        {dirty && <button className="link" onClick={onReset}>Clear</button>}
      </div>

      <FacetSelect
        name="Colour" value={filters.colour} values={facets?.colours}
        onChange={colour => onChange({ colour })} />

      <FacetSelect
        name="Grape" value={filters.grape} values={facets?.grapes}
        onChange={grape => onChange({ grape })} />

      {/* Changing country clears the region: a Barossa filter under France finds nothing. Nothing is
          cleared in the other direction — a filter that strands another one shows an empty result and
          a zero count, which is clearer than silently undoing what was just clicked. */}
      <FacetSelect
        name="Country" value={filters.country} values={facets?.countries}
        onChange={country => onChange({ country, region: '' })} />

      {/* Keyed on country as well: among 231 regions a name shared by two countries is plausible. */}
      <FacetSelect
        name="Region" value={filters.region} values={facets?.regions}
        keyOf={r => `${r.country}|${r.value}`}
        onChange={region => onChange({ region })} />

      {/* Buckets come back per score; the control offers thresholds, so the counts are summed up
          the scale. Only scored wines are counted — the 136 with no verdict were never asked. */}
      <label className="field">
        <span>Most loved</span>
        <select
          value={filters.minEnthusiasm}
          disabled={facets === undefined || facets === null}
          onChange={e => onChange({ minEnthusiasm: e.target.value })}
        >
          <option value="">Any</option>
          {[5, 4, 3].map(threshold => {
            const count = (facets?.enthusiasm ?? [])
              .filter(v => Number(v.value) >= threshold)
              .reduce((sum, v) => sum + v.count, 0)
            return (
              <option key={threshold} value={String(threshold)}>
                {threshold === 5 ? 'Loved (5)' : `${threshold} and up`} ({count})
              </option>
            )
          })}
        </select>
      </label>
      {/* The number is the model's read of the verdict, not a rating — say so once, here, rather
          than qualify it on every row. */}
      <small className="hint">
        Scored from what the tasters said. The verdict behind each score is on the wine.
      </small>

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

      <label className="check">
        <input
          type="checkbox" checked={filters.inStock}
          onChange={e => onChange({ inStock: e.target.checked })} />
        <span>In stock at the shop</span>
      </label>
      {/* Only a fifth of the collection is buyable at any moment, and it moves — say so rather than
          let a short list look like a bug. */}
      <small className="hint">
        Stock is from the last price refresh. Most wines aren’t carried, or have sold through.
      </small>
    </aside>
  )
}
