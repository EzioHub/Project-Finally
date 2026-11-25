import type { ReactNode } from 'react'
import { Logo, ThemeToggle } from '@/components'
import styles from './AuthSplit.module.css'

type Props = {
  children: ReactNode
  aside?: ReactNode
  step?: string
}

export function AuthSplit({ children, aside, step }: Props) {
  return (
    <div className={styles.page}>
      <header className={styles.head}>
        <Logo />
        <div className={styles.headTools}>
          <span className={styles.step}>{step ?? 'C1 · CLIENT KEY UNWRAP'}</span>
          <ThemeToggle compact />
        </div>
      </header>

      <main className={styles.shell}>
        <section className={styles.formCol}>
          {children}
          <p className={styles.compactTrust}>
            AES-256-GCM · RSA-OAEP-4096 · Argon2id 64 MiB · zero key escrow
          </p>
        </section>
        {aside && <aside className={styles.asideCol}>{aside}</aside>}
      </main>
    </div>
  )
}
