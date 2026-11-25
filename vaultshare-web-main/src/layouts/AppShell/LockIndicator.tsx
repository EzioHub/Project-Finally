import { useEffect, useState } from 'react'
import { useSession } from '@/store/session'
import { cx } from '@/utils/cx'
import styles from './LockIndicator.module.css'

function mmss(ms: number) {
  const total = Math.max(0, Math.ceil(ms / 1000))
  const m = Math.floor(total / 60)
  const s = total % 60
  return `${m}:${String(s).padStart(2, '0')}`
}

// always visible (book 3.22): the user must know if their keys are in memory right now
export function LockIndicator() {
  const unlocked = useSession((s) => s.privateKey !== null)
  const lockAt = useSession((s) => s.lockAt)
  const [now, setNow] = useState(() => Date.now())

  useEffect(() => {
    if (!unlocked) return
    const t = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(t)
  }, [unlocked])

  const left = lockAt ? lockAt - now : 0
  const soon = unlocked && left < 60_000

  return (
    <span
      className={cx(styles.pill, unlocked ? styles.unlocked : styles.locked, soon && styles.soon)}
      title={
        unlocked ? 'Your private key is in memory on this device' : 'Your keys are not in memory'
      }
    >
      <svg viewBox="0 0 12 12" width={12} height={12} className={styles.bolt} aria-hidden>
        {/* the shackle lifts out of the body while the key is in memory, and drops when it's wiped */}
        <path d="M3.5 5.5V3.75a2.5 2.5 0 0 1 5 0V5.5" className={styles.shackle} />
        <rect x="2" y="5.5" width="8" height="5.5" rx="0.8" className={styles.body} />
        <rect x="5.4" y="7.4" width="1.2" height="1.8" className={styles.pin} />
      </svg>
      {unlocked ? (
        <>
          <span className={styles.word}>Unlocked</span>{' '}
          <span className={styles.time}>{mmss(left)}</span>
        </>
      ) : (
        <span className={styles.word}>Locked</span>
      )}
    </span>
  )
}
