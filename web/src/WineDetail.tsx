import { retailer } from './api'
import type { WineDetail as Wine } from './api'

interface Props {
  wine: Wine | null
  loading: boolean
  onClose: () => void
  onSelect: (id: number) => void
}

function timestamp(seconds: number | null): string {
  if (seconds == null) return ''
  const m = Math.floor(seconds / 60)
  const s = seconds % 60
  return `${m}:${String(s).padStart(2, '0')}`
}

/// The flags read as sentences, not enum names — "BestOfFlight" is a wire value, not something to
/// put in front of a person.
const FLAG_LABELS: Record<string, string> = {
  Unanimous: 'liked by everyone',
  Divisive: 'divided the room',
  BestOfFlight: 'pick of the tasting',
  WouldBuy: 'would buy it',
  Cellarworthy: 'worth cellaring',
}

export function WineDetail({ wine, loading, onClose, onSelect }: Props) {
  return (
    <section className="detail" aria-live="polite">
      <button className="close" onClick={onClose} aria-label="Close">×</button>

      {loading && !wine && <p className="muted">Loading…</p>}

      {wine && (
        <>
          <header>
            <h2>{wine.rawLabel}</h2>
            <p className="meta">
              <span className={`swatch ${wine.colour.toLowerCase()}`} title={wine.colour} />
              {[wine.colour, wine.grapes.join(', ') || wine.grape, wine.region, wine.country]
                .filter(Boolean).join(' · ')}
            </p>
            {/* The shop price leads — it's current and actionable. The video price is the historical
                record of what was said, so it sits underneath and says which it is. */}
            {wine.retail?.priceAud != null && (
              <p className="price">
                ${wine.retail.priceAud.toFixed(2)}
                <span className="muted">
                  {' '}at the shop
                  {wine.retail.isDifferentVintage && wine.retail.vintage != null && ` · ${wine.retail.vintage} vintage`}
                  {wine.retail.inStock ? '' : ' · sold out'}
                </span>
              </p>
            )}

            {wine.priceAud != null && (
              <p className="price-said">
                ${wine.priceAud.toFixed(2)}
                <span className="muted"> {wine.priceConfidence === 'Stated' ? 'said on the video' : 'from the description'}</span>
              </p>
            )}
          </header>

          {/* The payoff of storing timestamps: one click to the moment it is poured. */}
          {wine.watchUrl && (
            <a className="watch" href={wine.watchUrl} target="_blank" rel="noreferrer">
              ▶ Watch this bit <span className="muted">({timestamp(wine.startSeconds)})</span>
            </a>
          )}

          {wine.tastingNotes ? (
            <>
              <h3>Tasting notes</h3>
              <p className="notes">{wine.tastingNotes}</p>
              {wine.descriptors.length > 0 && (
                <ul className="chips">
                  {wine.descriptors.map(d => <li key={d}>{d}</li>)}
                </ul>
              )}
              {/* Score and verdict together, deliberately: the score is a summary of a summary, so
                  a number you disagree with sits next to the sentence it came from. */}
              {(wine.verdict || wine.enthusiasm) && (
                <div className="reception">
                  {wine.enthusiasm && (
                    <p className="score-line">
                      <span className={`score s${wine.enthusiasm.score}`}>{wine.enthusiasm.score}</span>
                      <span className="muted">out of 5</span>
                      {wine.enthusiasm.flags.map(f => (
                        <span key={f} className="flag">{FLAG_LABELS[f] ?? f}</span>
                      ))}
                    </p>
                  )}
                  {wine.verdict && <p className="verdict">{wine.verdict}</p>}
                </div>
              )}
            </>
          ) : (
            <p className="muted">No tasting notes — this video had no usable transcript slice for the wine.</p>
          )}

          {/* Naming the shop is worth the room: the link is whatever the description linked to, and
              knowing it's differentdrop.com rather than a winery's own cart changes whether it's
              worth a click. */}
          {wine.purchaseUrl && (
            <a className="buy" href={wine.purchaseUrl} target="_blank" rel="noreferrer">
              Buy at {retailer(wine.purchaseUrl)} ↗
            </a>
          )}

          {/* A stored price with no date invites being trusted long after it stopped being true. */}
          {wine.retail && (
            <p className="checked-at muted">
              Price checked {new Date(wine.retail.checkedAt).toLocaleDateString()}
              {wine.retail.isDifferentVintage && ' — the vintage tasted has sold through, so this is the current release'}
            </p>
          )}

          <h3>Episode</h3>
          <p>
            <a href={wine.videoUrl} target="_blank" rel="noreferrer">{wine.videoTitle}</a>
            {wine.publishedAt && (
              <span className="muted"> · {new Date(wine.publishedAt).toLocaleDateString()}</span>
            )}
          </p>

          {wine.alsoTastedIn.length > 0 && (
            <>
              <h3>Also tasted in</h3>
              <ul className="mentions">
                {wine.alsoTastedIn.map(m => (
                  <li key={m.id}>
                    <button className="link" onClick={() => onSelect(m.id)}>{m.videoTitle}</button>
                  </li>
                ))}
              </ul>
            </>
          )}
        </>
      )}
    </section>
  )
}
