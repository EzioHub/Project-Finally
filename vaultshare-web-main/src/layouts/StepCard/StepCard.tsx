import type { ReactNode } from 'react'
import { Logo, ThemeToggle } from '@/components'
import styles from './StepCard.module.css'

type Props = {
  children: ReactNode
  footer?: ReactNode
  step?: string
  width?: number
}

export function StepCard({ children, footer, step, width = 880 }: Props) {
  return (
    <div className={styles.page}>
      <header className={styles.head}>
        <Logo />
        <div className={styles.headTools}>
          {step && <span className={styles.step}>{step}</span>}
          <ThemeToggle compact />
        </div>
      </header>
      <main className={styles.main}>
        <section className={styles.card} style={{ maxWidth: width }}>
          <div className={styles.body}>{children}</div>
          {footer && <footer className={styles.foot}>{footer}</footer>}
        </section>
      </main>
    </div>
  )
}
