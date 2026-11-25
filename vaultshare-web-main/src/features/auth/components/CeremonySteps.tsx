import { Icon } from '@/components'
import { cx } from '@/utils/cx'
import styles from './CeremonySteps.module.css'

export type StepState = 'waiting' | 'running' | 'done' | 'failed'

export type CeremonyStepRow = {
  label: string
  where: 'browser' | 'server'
  state: StepState
  ms?: number
}

// which data class each side of the ceremony is allowed to hold (report section 3.10)
const ZONE = { browser: 'C1 · RAM', server: 'C2 · sealed' } as const

// each cryptographic step named as it happens, and where it happens (book 3.20.2)
export function CeremonySteps({ steps }: { steps: CeremonyStepRow[] }) {
  return (
    <ol className={styles.list} aria-live="polite">
      {steps.map((st, i) => {
        // a hand-off: the first server step after browser work
        const handoff = st.where === 'server' && steps[i - 1]?.where === 'browser'
        return (
          <li
            key={st.label}
            className={cx(styles.row, styles[st.state], handoff && styles.handoff)}
          >
            <span className={styles.mark} aria-hidden>
              {st.state === 'done' ? (
                <Icon name="check" size={14} />
              ) : st.state === 'running' ? (
                <span className={styles.spin} />
              ) : (
                String(i + 1).padStart(2, '0')
              )}
            </span>
            <span className={styles.label}>
              {st.label}
              <span className="sr-only"> — {st.state}</span>
            </span>
            <span className={styles.ms}>{st.ms !== undefined ? `${st.ms} ms` : ''}</span>
            <span className={cx(styles.where, st.where === 'server' && styles.server)}>
              {st.where}
              <span className={styles.zone}>{ZONE[st.where]}</span>
            </span>
            {st.state === 'running' && <span className={styles.scan} aria-hidden />}
          </li>
        )
      })}
    </ol>
  )
}
