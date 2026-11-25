import type { MouseEvent } from 'react'
import { Link, useLocation } from 'react-router-dom'
import styles from './Logo.module.css'

type Props = {
  to?: string
  size?: 'md' | 'lg'
}

export function Logo({ to = '/', size = 'md' }: Props) {
  const { pathname } = useLocation()

  // already on the target page (e.g. the landing page): glide back to the top
  const onClick = (e: MouseEvent<HTMLAnchorElement>) => {
    if (pathname === to) {
      e.preventDefault()
      window.scrollTo({ top: 0, behavior: 'smooth' })
      if (window.location.hash) window.history.replaceState(null, '', to)
    }
  }

  return (
    <Link
      to={to}
      onClick={onClick}
      className={styles.logo}
      data-size={size}
      aria-label="VaultShare home"
    >
      <svg viewBox="0 0 32 32" className={styles.mark} aria-hidden>
        {/* Sculpted architectural shield container */}
        <path
          d="M16 2.5L27 6.8V15.4C27 22.1 22.3 27.6 16 29.5C9.7 27.6 5 22.1 5 15.4V6.8L16 2.5Z"
          className={styles.shield}
        />
        {/* Interlocking VaultShare "V" gate */}
        <path
          d="M10.4 10.8L16 21.4L21.6 10.8"
          className={styles.chevron}
        />
        {/* Central cryptographic key aperture */}
        <circle cx="16" cy="11.6" r="2.2" className={styles.core} />
      </svg>
      <span className={styles.name}>VaultShare</span>
    </Link>
  )
}
