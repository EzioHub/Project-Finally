import { useMemo } from 'react'
import { cx } from '@/utils/cx'
import { C, sigilGeometry } from './sigil'
import styles from './FingerprintSigil.module.css'

/*
  A key fingerprint you can compare with your eyes: the SHA-256 SPKI
  fingerprint drawn as an engraved seal (see sigil.ts for the mapping).
  Pure function of the fingerprint, so the same key gives the same seal on
  every device. It is a comparison aid next to the hex, never a replacement.
*/
export function FingerprintSigil({
  fingerprint,
  size = 72,
  className,
  label = true,
}: {
  fingerprint: string
  size?: number
  className?: string
  // false when the hex is printed right next to it and a screen reader would hear it twice
  label?: boolean
}) {
  const g = useMemo(() => sigilGeometry(fingerprint), [fingerprint])
  if (!g) return null

  return (
    <svg
      viewBox="0 0 100 100"
      width={size}
      height={size}
      className={cx(styles.sigil, size < 32 && styles.small, className)}
      role={label ? 'img' : undefined}
      aria-hidden={label ? undefined : true}
      aria-label={label ? `Seal for key fingerprint ${fingerprint}` : undefined}
    >
      <circle cx={C} cy={C} r={48} className={styles.rim} />
      <circle cx={C} cy={C} r={45} className={styles.track} />
      {g.ticks.map((t, i) => (
        <line
          key={i}
          x1={t.x1}
          y1={t.y1}
          x2={t.x2}
          y2={t.y2}
          className={cx(styles.tick, t.hot && styles.hot)}
        />
      ))}
      <polygon points={g.poly} className={styles.plate} />
      <circle cx={C} cy={C} r={6.5} className={styles.core} />
      <line x1={C} y1={C} x2={g.nx} y2={g.ny} className={styles.notch} />
    </svg>
  )
}
