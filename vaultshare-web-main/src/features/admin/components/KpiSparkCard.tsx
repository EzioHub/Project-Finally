import { useId } from 'react'
import { Icon, type IconName } from '@/components'
import { cx } from '@/utils/cx'
import styles from './KpiSparkCard.module.css'

export type SparkTone =
  | 'brand'
  | 'accent'
  | 'violet'
  | 'sky'
  | 'brass'
  | 'warn'
  | 'danger'
  | 'neutral'

/*
  Converts a numeric series into a smooth monotone-like cubic SVG curve
  anchored cleanly to the bottom of the sparkline viewport.
*/
function buildSparkPaths(values: number[], width: number, height: number) {
  const padTop = 7
  const padBottom = 3
  const usableH = height - padTop - padBottom
  const count = Math.max(2, values.length)
  const arr = values.length >= 2 ? values : [values[0] ?? 0, values[0] ?? 0]
  const max = Math.max(...arr)
  const min = Math.min(...arr)
  const flat = max === min

  const pts = arr.map((v, i) => {
    const x = (i / (count - 1)) * width
    const y = flat
      ? height - padBottom - (max > 0 ? usableH * 0.28 : 0)
      : height - padBottom - ((v - min) / (max - min)) * usableH
    return [x, y] as const
  })

  let line = `M ${pts[0][0].toFixed(2)} ${pts[0][1].toFixed(2)}`
  for (let i = 1; i < pts.length; i++) {
    const [x0, y0] = pts[i - 1]
    const [x1, y1] = pts[i]
    const cx = (x0 + x1) / 2
    line += ` C ${cx.toFixed(2)} ${y0.toFixed(2)}, ${cx.toFixed(2)} ${y1.toFixed(2)}, ${x1.toFixed(2)} ${y1.toFixed(2)}`
  }

  const area = `${line} L ${width} ${height} L 0 ${height} Z`
  return { line, area, flat: flat && max === 0 }
}

export function KpiSparkCard({
  icon,
  label,
  value,
  sub,
  series,
  tone = 'brand',
  trend = 'steady',
}: {
  icon: IconName
  label: string
  value: string | number
  sub: string
  series: number[]
  tone?: SparkTone
  trend?: 'up' | 'steady' | 'alert'
}) {
  const gradId = useId()
  const W = 240
  const H = 40
  const { line, area, flat } = buildSparkPaths(series, W, H)

  return (
    <article className={cx(styles.card, styles[tone])}>
      <div className={styles.head}>
        <span className={styles.icon}>
          <Icon name={icon} size={16} />
        </span>
        <span className={styles.label}>{label}</span>
      </div>

      <div className={styles.value}>{value}</div>

      <p className={styles.sub}>
        <span className={styles.subText}>{sub}</span>
        <span className={styles.trend} aria-hidden>
          {trend === 'up' ? '↗' : trend === 'alert' ? '!' : '•'}
        </span>
      </p>

      <svg
        viewBox={`0 0 ${W} ${H}`}
        preserveAspectRatio="none"
        className={styles.spark}
        aria-hidden
      >
        <defs>
          <linearGradient id={gradId} x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stopColor="currentColor" stopOpacity="0.34" />
            <stop offset="100%" stopColor="currentColor" stopOpacity="0.01" />
          </linearGradient>
        </defs>
        {!flat && <path d={area} fill={`url(#${gradId})`} />}
        <path
          d={line}
          fill="none"
          stroke="currentColor"
          strokeWidth="2.2"
          strokeLinecap="round"
          vectorEffect="non-scaling-stroke"
        />
      </svg>
    </article>
  )
}
