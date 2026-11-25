import { useTheme } from '@/store/theme'
import { cx } from '@/utils/cx'
import styles from './ThemeToggle.module.css'

/*
  Compact, tactile Dark / Light mode switch.
  Accessible button with crisp sun/moon glyphs and zero layout shift.
*/
export function ThemeToggle({
  compact = false,
  className,
}: {
  compact?: boolean
  className?: string
}) {
  const theme = useTheme((s) => s.theme)
  const toggle = useTheme((s) => s.toggle)
  const isLight = theme === 'light'

  return (
    <button
      type="button"
      className={cx(styles.btn, compact && styles.compact, className)}
      onClick={toggle}
      aria-label={isLight ? 'Switch to dark mode' : 'Switch to light mode'}
      aria-pressed={isLight}
      title={isLight ? 'Switch to dark mode' : 'Switch to light mode'}
    >
      <span className={styles.icon} aria-hidden>
        {isLight ? (
          <svg viewBox="0 0 18 18" width={15} height={15}>
            <path
              d="M14.5 10.6A6 6 0 0 1 7.4 3.5a6 6 0 1 0 7.1 7.1Z"
              fill="none"
              stroke="currentColor"
              strokeWidth="1.5"
              strokeLinejoin="round"
            />
          </svg>
        ) : (
          <svg viewBox="0 0 18 18" width={15} height={15}>
            <circle cx="9" cy="9" r="3.4" fill="none" stroke="currentColor" strokeWidth="1.5" />
            <path
              d="M9 1.8v1.7M9 14.5v1.7M1.8 9h1.7M14.5 9h1.7M3.9 3.9l1.2 1.2M12.9 12.9l1.2 1.2M14.1 3.9l-1.2 1.2M5.1 12.9l-1.2 1.2"
              stroke="currentColor"
              strokeWidth="1.5"
              strokeLinecap="round"
            />
          </svg>
        )}
      </span>
      {!compact && <span className={styles.label}>{isLight ? 'Dark' : 'Light'}</span>}
    </button>
  )
}
