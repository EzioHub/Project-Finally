import { useId, useState, type KeyboardEvent } from 'react'
import type { AdminOverviewDto } from '@/api/types'
import { cx } from '@/utils/cx'
import styles from './ActivityChart.module.css'

type Day = AdminOverviewDto['activity'][number]
type SeriesKey = keyof Omit<Day, 'date'>
type Filter = 'all' | SeriesKey

const SERIES: { key: SeriesKey; label: string; colorVar: string }[] = [
  { key: 'uploads', label: 'Uploads', colorVar: 'var(--chart-1)' },
  { key: 'logins', label: 'Sign-ins', colorVar: 'var(--chart-2)' },
  { key: 'downloads', label: 'Downloads', colorVar: 'var(--chart-3)' },
  { key: 'shares', label: 'Shares & links', colorVar: 'var(--chart-4)' },
]

const W = 640
const H = 228
const PAD_L = 34
const PAD_R = 12
const PAD_T = 16
const PAD_B = 28
const PLOT_W = W - PAD_L - PAD_R
const PLOT_H = H - PAD_T - PAD_B

function smoothLine(pts: readonly (readonly [number, number])[]) {
  if (!pts.length) return ''
  let d = `M ${pts[0][0].toFixed(2)} ${pts[0][1].toFixed(2)}`
  for (let i = 1; i < pts.length; i++) {
    const [x0, y0] = pts[i - 1]
    const [x1, y1] = pts[i]
    const cx = (x0 + x1) / 2
    d += ` C ${cx.toFixed(2)} ${y0.toFixed(2)}, ${cx.toFixed(2)} ${y1.toFixed(2)}, ${x1.toFixed(2)} ${y1.toFixed(2)}`
  }
  return d
}

/*
  Interactive 14-day multi-series telemetry chart:
  - smooth cubic SVG area curves + subtle histogram bars on single-series focus
  - series filter tabs (All / Uploads / Sign-ins / Downloads / Shares & links)
  - synchronized hover & keyboard crosshair with live day readout
*/
export function ActivityChart({ days }: { days: Day[] }) {
  const uid = useId()
  const [filter, setFilter] = useState<Filter>('all')
  const [at, setAt] = useState<number | null>(null)

  const activeSeries = filter === 'all' ? SERIES : SERIES.filter((s) => s.key === filter)
  const count = Math.max(2, days.length)
  const allVals = activeSeries.flatMap((s) => days.map((d) => d[s.key] ?? 0))
  const rawMax = Math.max(1, ...allVals)
  const yMax = rawMax <= 4 ? 4 : Math.ceil(rawMax / 4) * 4
  const yTicks = [0, yMax * 0.25, yMax * 0.5, yMax * 0.75, yMax]

  const xOf = (i: number) => PAD_L + (days.length <= 1 ? PLOT_W / 2 : (i / (count - 1)) * PLOT_W)
  const yOf = (v: number) => PAD_T + PLOT_H - (v / yMax) * PLOT_H

  const totals = Object.fromEntries(
    SERIES.map((s) => [s.key, days.reduce((acc, d) => acc + (d[s.key] ?? 0), 0)]),
  ) as Record<SeriesKey, number>

  const day = at !== null ? days[at] : null
  const colW = PLOT_W / Math.max(1, days.length)

  const totalAll = SERIES.reduce((acc, s) => acc + totals[s.key], 0)
  const dailyTotals = days.map((d) => ({
    date: d.date,
    total: SERIES.reduce((acc, s) => acc + (d[s.key] ?? 0), 0),
  }))
  const peak = dailyTotals.reduce(
    (best, cur) => (cur.total > best.total ? cur : best),
    dailyTotals[0] ?? { date: '—', total: 0 },
  )
  const avgPerDay = days.length ? (totalAll / days.length).toFixed(1) : '0.0'
  const topSeries = SERIES.reduce((best, cur) => (totals[cur.key] > totals[best.key] ? cur : best), SERIES[0])

  function onKey(e: KeyboardEvent) {
    if (!days.length) return
    if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') {
      e.preventDefault()
      const delta = e.key === 'ArrowRight' ? 1 : -1
      setAt((i) => Math.min(days.length - 1, Math.max(0, (i ?? days.length) + delta)))
    } else if (e.key === 'Escape') {
      setAt(null)
    }
  }

  return (
    <div
      className={styles.wrap}
      onPointerLeave={() => setAt(null)}
      onKeyDown={onKey}
      onBlur={() => setAt(null)}
      tabIndex={0}
      aria-label="14-day activity telemetry chart. Use left and right arrow keys to inspect individual days."
    >
      <div className={styles.toolbar}>
        <div className={styles.tabs} role="tablist" aria-label="Activity series">
          <button
            type="button"
            role="tab"
            aria-selected={filter === 'all'}
            className={cx(styles.tab, filter === 'all' && styles.tabOn)}
            onClick={() => setFilter('all')}
          >
            All
          </button>
          {SERIES.map((s) => (
            <button
              key={s.key}
              type="button"
              role="tab"
              aria-selected={filter === s.key}
              className={cx(styles.tab, filter === s.key && styles.tabOn)}
              onClick={() => setFilter(s.key)}
            >
              <span className={styles.swatch} style={{ background: s.colorVar }} aria-hidden />
              {s.label}
              <span className={styles.tabNum}>{totals[s.key]}</span>
            </button>
          ))}
        </div>
      </div>

      <div className={styles.readout} aria-live="polite">
        <span className={styles.readoutDate}>{day ? day.date : 'Last 14 days total'}</span>
        <div className={styles.readoutVals}>
          {activeSeries.map((s) => (
            <span key={s.key} className={styles.readoutItem}>
              <span className={styles.swatch} style={{ background: s.colorVar }} aria-hidden />
              <span>{s.label}:</span>
              <strong>{day ? (day[s.key] ?? 0) : totals[s.key]}</strong>
            </span>
          ))}
        </div>
      </div>

      <svg viewBox={`0 0 ${W} ${H}`} className={styles.svg} role="img" aria-label="14-day activity chart">
        <defs>
          {SERIES.map((s) => (
            <linearGradient key={s.key} id={`${uid}-${s.key}`} x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" stopColor={s.colorVar} stopOpacity="0.28" />
              <stop offset="100%" stopColor={s.colorVar} stopOpacity="0.01" />
            </linearGradient>
          ))}
        </defs>

        {/* horizontal dashed reference grid + Y-axis labels */}
        {yTicks.map((tv) => {
          const y = yOf(tv)
          return (
            <g key={tv}>
              <line
                x1={PAD_L}
                x2={W - PAD_R}
                y1={y}
                y2={y}
                className={tv === 0 ? styles.axisLine : styles.gridLine}
              />
              <text x={PAD_L - 8} y={y + 3.5} textAnchor="end" className={styles.tickText}>
                {Math.round(tv)}
              </text>
            </g>
          )
        })}

        {/* subtle column bars when inspecting a single series */}
        {filter !== 'all' &&
          activeSeries.map((s) =>
            days.map((d, i) => {
              const v = d[s.key] ?? 0
              const h = (v / yMax) * PLOT_H
              if (h <= 0) return null
              const bw = Math.min(18, colW * 0.45)
              return (
                <rect
                  key={`${s.key}-bar-${d.date}`}
                  x={xOf(i) - bw / 2}
                  y={PAD_T + PLOT_H - h}
                  width={bw}
                  height={h}
                  rx={2}
                  fill={s.colorVar}
                  opacity={at === i ? 0.34 : 0.14}
                />
              )
            }),
          )}

        {/* vertical hover crosshair */}
        {at !== null && (
          <line
            x1={xOf(at)}
            x2={xOf(at)}
            y1={PAD_T}
            y2={PAD_T + PLOT_H}
            className={styles.crosshair}
          />
        )}

        {/* smooth area + stroke curves */}
        {activeSeries.map((s) => {
          const pts = days.map((d, i) => [xOf(i), yOf(d[s.key] ?? 0)] as const)
          if (!pts.length) return null
          const line = smoothLine(pts)
          const area = `${line} L ${pts[pts.length - 1][0].toFixed(2)} ${(PAD_T + PLOT_H).toFixed(2)} L ${pts[0][0].toFixed(2)} ${(PAD_T + PLOT_H).toFixed(2)} Z`
          return (
            <g key={s.key}>
              <path d={area} fill={`url(#${uid}-${s.key})`} />
              <path d={line} fill="none" stroke={s.colorVar} strokeWidth={2} strokeLinecap="round" />
              {pts.map(([x, y], i) => {
                const active = at === i
                return (
                  <circle
                    key={i}
                    cx={x}
                    cy={y}
                    r={active ? 4.5 : filter !== 'all' ? 2.6 : 0}
                    fill={s.colorVar}
                    stroke="var(--surface)"
                    strokeWidth={active ? 2 : 1}
                  />
                )
              })}
            </g>
          )
        })}

        {/* X-axis dates */}
        {days.map((d, i) => {
          const show = i === 0 || i === Math.floor(days.length / 2) || i === days.length - 1
          if (!show) return null
          return (
            <text
              key={d.date}
              x={xOf(i)}
              y={H - 6}
              textAnchor={i === 0 ? 'start' : i === days.length - 1 ? 'end' : 'middle'}
              className={styles.tickText}
            >
              {i === days.length - 1 ? 'Today' : d.date.slice(5)}
            </text>
          )
        })}

        {/* full-height invisible column hit zones for buttery hover */}
        {days.map((d, i) => (
          <rect
            key={`hit-${d.date}`}
            x={xOf(i) - colW / 2}
            y={PAD_T}
            width={colW}
            height={PLOT_H}
            fill="transparent"
            className={styles.hit}
            onPointerEnter={() => setAt(i)}
          >
            <title>
              {`${d.date} — Uploads: ${d.uploads}, Sign-ins: ${d.logins}, Downloads: ${d.downloads}, Shares: ${d.shares}`}
            </title>
          </rect>
        ))}
      </svg>

      <dl className={styles.summary}>
        <div>
          <dt>Total events (14d)</dt>
          <dd>{totalAll}</dd>
        </div>
        <div>
          <dt>Daily average</dt>
          <dd>{avgPerDay} / day</dd>
        </div>
        <div>
          <dt>Peak activity day</dt>
          <dd>{peak.total > 0 ? `${peak.date.slice(5)} (${peak.total})` : '—'}</dd>
        </div>
        <div>
          <dt>Primary activity</dt>
          <dd>{totals[topSeries.key] > 0 ? topSeries.label : '—'}</dd>
        </div>
      </dl>
    </div>
  )
}
