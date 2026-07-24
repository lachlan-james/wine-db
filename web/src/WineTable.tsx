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
  { key: 'price', header: 'Price', sort: 'price', className: 'num' },
  { key: 'video', header: 'Episode', sort: 'recent' },
]

// Clicking an already-active price/vintage column flips it; the others have one useful direction.
function nextSort(current: string, column: string): string {
  if (column === 'price') return current === 'price' ? 'price-desc' : 'price'
  if (column === 'recent') return current === 'recent' ? 'oldest' : 'recent'
  return column
}

function sortIndicator(current: string, column: string): string {
  if (column === 'price') return current === 'price' ? ' ↑' : current === 'price-desc' ? ' ↓' : ''
  if (column === 'recent') return current === 'recent' ? ' ↓' : current === 'oldest' ? ' ↑' : ''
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
            <td className="num">
              {w.priceAud == null ? '—' : (
                <span className={w.priceConfidence === 'Inferred' ? 'inferred' : undefined}
                      title={w.priceConfidence === 'Inferred' ? 'Inferred from the description' : 'Said aloud on the video'}>
                  ${w.priceAud.toFixed(0)}
                </span>
              )}
            </td>
            <td className="episode">{w.videoTitle}</td>
          </tr>
        ))}
      </tbody>
    </table>
  )
}
