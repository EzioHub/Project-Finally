import type { CSSProperties } from 'react'
import type { Strength } from '@/utils/passwordStrength'
import { cx } from '@/utils/cx'
import styles from './StrengthMeter.module.css'

// the "strong · 92 bits · never posted" box from figma 31, now read off a calibrated scale
export function StrengthMeter({ strength }: { strength: Strength }) {
  const tone = strength.score >= 3 ? 'ok' : strength.score === 2 ? 'warn' : 'bad'
  const fill = Math.min(1, strength.bits / 100)

  return (
    <div className={styles.box} aria-live="polite">
      <div className={styles.text}>
        <span className={styles.label}>Strength</span>
        <span className={cx(styles.value, styles[tone])}>
          {strength.label}
          {strength.bits > 0 && ` · ${strength.bits} bits`} · never posted
        </span>
        {strength.hint && <span className={styles.hint}>{strength.hint}</span>}
      </div>
      <div className={styles.gauge} aria-hidden>
        <div className={styles.track}>
          <span
            className={cx(styles.fill, styles[tone])}
            style={{ '--fill': fill } as CSSProperties}
          />
        </div>
        <div className={styles.scale}>
          <span>0</span>
          <span>50</span>
          <span>100+ bits</span>
        </div>
      </div>
    </div>
  )
}
