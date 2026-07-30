import { retailer } from './api'
import type { WineListItem } from './api'

interface Props {
  wines: WineListItem[]
  selectedId: number | null
  sort: string
  onSort: (sort: string) => void
  onSelect: (id: number) => void
}

const columns: { key: string; header: string; sort?: string; className?: string }[] = [
  { key: 'wine', header: 'Wine', sort: 'label' },
  { key: 'vintage', header: 'Vintage', sort: 'vintage', className: 'num' },
  { key: 'grape', header: 'Grape' },
  { key: 'origin', header: 'Origin' },
  { key: 'loved', header: 'Loved', sort: 'enthusiasm', className: 'num' },
  { key: 'price', header: 'Price', sort: 'price', className: 'num' },
  { key: 'buy', header: 'Buy', className: 'buy-col' },
  { key: 'video', header: 'Episode', sort: 'recent' },
]

// Clicking an already-active price/vintage column flips it; the others have one useful direction.
function nextSort(current: string, column: string): string {
  if (column === 'price') return current === 'price' ? 'price-desc' : 'price'
  if (column === 'recent') return current === 'recent' ? 'oldest' : 'recent'
  // Most loved first: the useful direction is the one you'd click for.
  if (column === 'enthusiasm') return current === 'enthusiasm' ? 'enthusiasm-asc' : 'enthusiasm'
  return column
}

function sortIndicator(current: string, column: string): string {
  if (column === 'price') return current === 'price' ? ' ↑' : current === 'price-desc' ? ' ↓' : ''
  if (column === 'recent') return current === 'recent' ? ' ↓' : current === 'oldest' ? ' ↑' : ''
  if (column === 'enthusiasm') return current === 'enthusiasm' ? ' ↓' : current === 'enthusiasm-asc' ? ' ↑' : ''
  return current === column ? ' ↓' : ''
}

export function WineTable({ wines, selectedId, sort, onSort, onSelect }: Props) {
  return (
    <table className="wines">
      <thead>
        <tr>
          {columns.map(c => (
            <th key={c.key} className={c.className}>
              {c.sort ? (
                <button className="sort" onClick={() => onSort(nextSort(sort, c.sort!))}>
                  {c.header}{sortIndicator(sort, c.sort)}
                </button>
              ) : c.header}
            </th>
          ))}
        </tr>
      </thead>
      <tbody>
        {wines.map(w => (
          <tr
            key={w.id}
            className={w.id === selectedId ? 'selected' : undefined}
            onClick={() => onSelect(w.id)}
            tabIndex={0}
            onKeyDown={e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); onSelect(w.id) } }}
          >
            <td>
              <span className={`swatch ${w.colour.toLowerCase()}`} title={w.colour} />
              <span className="label">{w.producer ?? w.rawLabel}</span>
              {w.producer && <span className="sub">{w.rawLabel}</span>}
            </td>
            <td className="num">{w.vintage ?? '—'}</td>
            {/* Canonical varieties, so a blend reads as its parts and matches the filter. */}
            <td>{w.grapes.length > 0 ? w.grapes.join(' · ') : w.grape ?? '—'}</td>
            <td className="origin">{[w.region, w.country].filter(Boolean).join(', ') || '—'}</td>
            {/* The shop's current price, not the one said on the video — that's on the detail panel,
                where the 62 wines that have it can be caveated properly. A price for a vintage other
                than the one tasted is marked, because it's a real price for a different bottle. */}
            {/* The score is a summary of a summary, so the row shows the number and the one flag
                that changes what it means; the verdict it came from is one click away in the panel.
                A wine with no verdict was never scored and shows nothing, not a zero. */}
            <td className="num loved">
              {w.enthusiasm == null ? <span className="muted">—</span> : (
                <>
                  <span className={`score s${w.enthusiasm.score}`}>{w.enthusiasm.score}</span>
                  {w.enthusiasm.flags.includes('Divisive') && (
                    <span className="flag" title="Tasters disagreed about this one">split</span>
                  )}
                  {w.enthusiasm.flags.includes('BestOfFlight') && (
                    <span className="flag best" title="Called the pick of the tasting">pick</span>
                  )}
                </>
              )}
            </td>
            <td className="num shop-price">
              {w.retail?.priceAud == null ? '—' : (
                <>
                  <span className={w.retail.inStock ? undefined : 'sold-out'}>
                    ${w.retail.priceAud.toFixed(0)}
                  </span>
                  {w.retail.isDifferentVintage && w.retail.vintage != null && (
                    <span className="other-vintage" title={`Priced from the ${w.retail.vintage} — the ${w.vintage ?? 'tasted'} has sold through`}>
                      {' '}· {w.retail.vintage}
                    </span>
                  )}
                  {!w.retail.inStock && <span className="stock-note">sold out</span>}
                </>
              )}
            </td>
            {/* The link came out of the video description at ingest, so it points at whichever shop
                the channel used. stopPropagation keeps a click on it from also opening the row. */}
            <td className="buy-col">
              {w.purchaseUrl ? (
                <a
                  href={w.purchaseUrl}
                  target="_blank"
                  rel="noreferrer"
                  title={`Buy at ${retailer(w.purchaseUrl)}`}
                  onClick={e => e.stopPropagation()}
                >
                  Buy ↗
                </a>
              ) : <span className="muted">—</span>}
            </td>
            <td className="episode">{w.videoTitle}</td>
          </tr>
        ))}
      </tbody>
    </table>
  )
}
