import type { AdminVaultDto } from '@/api/types'
import { formatBytes } from '@/utils/format'
import styles from './StorageDonut.module.css'

const COLORS = ['var(--chart-1)', 'var(--chart-2)', 'var(--chart-3)', 'var(--chart-4)', 'var(--chart-5)']

/*
  Donut + proportional breakdown of encrypted ciphertext storage across vaults.
  All figures are ciphertext bytes (C3 metadata) — zero plaintext inspection.
*/
export function StorageDonut({
  vaults,
  usedBytes,
  quotaBytes,
}: {
  vaults: AdminVaultDto[]
  usedBytes: number
  quotaBytes: number
}) {
  const sorted = [...vaults].sort((a, b) => b.ciphertextBytes - a.ciphertextBytes)
  const total = Math.max(
    1,
    sorted.reduce((sum, v) => sum + v.ciphertextBytes, 0),
  )

  const R = 44
  const CIRC = 2 * Math.PI * R
  let offset = 0
  const slices = sorted.slice(0, 5).map((v, i) => {
    const frac = v.ciphertextBytes / total
    const len = Math.max(frac > 0 ? 4 : 0, frac * CIRC)
    const slice = {
      id: v.id,
      name: v.name,
      bytes: v.ciphertextBytes,
      files: v.activeFileCount,
      pct: Math.round(frac * 100),
      color: COLORS[i % COLORS.length],
      dash: `${len.toFixed(2)} ${(CIRC - len).toFixed(2)}`,
      offset: -offset,
    }
    offset += len
    return slice
  })

  const quotaPct = quotaBytes > 0 ? ((usedBytes / quotaBytes) * 100).toFixed(usedBytes / quotaBytes < 0.01 ? 3 : 1) : '0'

  return (
    <div className={styles.wrap}>
      <div className={styles.ringBox}>
        <svg viewBox="0 0 112 112" className={styles.ring} role="img" aria-label={`Ciphertext storage: ${formatBytes(usedBytes)} of ${formatBytes(quotaBytes)}`}>
          <circle cx="56" cy="56" r={R} className={styles.track} />
          {slices.map((s) => (
            <circle
              key={s.id}
              cx="56"
              cy="56"
              r={R}
              fill="none"
              stroke={s.color}
              strokeWidth="10"
              strokeDasharray={s.dash}
              strokeDashoffset={s.offset}
              transform="rotate(-90 56 56)"
            />
          ))}
        </svg>
        <div className={styles.center}>
          <strong>{formatBytes(usedBytes)}</strong>
          <span>{quotaPct}% quota</span>
        </div>
      </div>

      <ul className={styles.legend}>
        {slices.map((s) => (
          <li key={s.id} className={styles.item}>
            <div className={styles.itemTop}>
              <span className={styles.name}>
                <span className={styles.dot} style={{ background: s.color }} aria-hidden />
                {s.name}
              </span>
              <span className={styles.meta}>
                {formatBytes(s.bytes)} · {s.pct}%
              </span>
            </div>
            <div className={styles.barTrack} aria-hidden>
              <span className={styles.barFill} style={{ width: `${Math.max(4, s.pct)}%`, background: s.color }} />
            </div>
          </li>
        ))}
        {slices.length === 0 && <li className={styles.empty}>No ciphertext stored yet.</li>}
      </ul>
    </div>
  )
}
