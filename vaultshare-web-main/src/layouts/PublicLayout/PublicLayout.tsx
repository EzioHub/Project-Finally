import { useState } from 'react'
import { Outlet, useLocation } from 'react-router-dom'
import { Button, Logo, ThemeToggle } from '@/components'
import { useActiveSection } from '@/motion/motion'
import { cx } from '@/utils/cx'
import styles from './PublicLayout.module.css'

const NAV = [
  { id: 'architecture', label: 'Architecture' },
  { id: 'difference', label: 'Live crypto' },
  { id: 'how', label: 'How it works' },
  { id: 'compare', label: 'Compared' },
]

export function PublicLayout() {
  const { pathname } = useLocation()
  const [current, setCurrent] = useState<string | null>(null)
  useActiveSection(pathname === '/' ? NAV.map((n) => n.id) : [], setCurrent)

  return (
    <div className={styles.page}>
      <header className={styles.head}>
        <div className={styles.inner}>
          <Logo />
          <nav aria-label="Sections" className={styles.nav}>
            {NAV.map((n, i) => (
              <a
                key={n.id}
                href={`#${n.id}`}
                aria-current={current === n.id ? 'location' : undefined}
                className={cx(styles.navLink, current === n.id && styles.navOn)}
              >
                <span className={styles.navNum}>{String(i + 1).padStart(2, '0')}</span>
                {n.label}
              </a>
            ))}
          </nav>
          <div className={styles.actions}>
            <ThemeToggle compact />
            <Button to="/signin" variant="ghost" size="sm">
              Sign in
            </Button>
            <Button to="/signup" variant="primary" size="sm">
              Create account
            </Button>
          </div>
        </div>
      </header>

      <main>
        <Outlet />
      </main>

      <footer className={styles.foot}>
        <div className={styles.inner}>
          <span>VaultShare · 2026</span>
          <span>Zero-knowledge collaboration · HTI Computer Science</span>
        </div>
      </footer>
    </div>
  )
}
