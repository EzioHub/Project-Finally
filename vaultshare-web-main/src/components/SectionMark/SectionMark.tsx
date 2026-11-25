import { cx } from '@/utils/cx'
import styles from './SectionMark.module.css'

type Props = {
  /** kept for compatibility; section numbers are no longer shown */
  num?: string
  children: string
  className?: string
}

// section title with a small brand bar, e.g. "▌ Two-factor methods"
export function SectionMark({ children, className }: Props) {
  return (
    <p className={cx(styles.mark, className)}>
      <span className={styles.rule} aria-hidden />
      <span>{children}</span>
    </p>
  )
}
