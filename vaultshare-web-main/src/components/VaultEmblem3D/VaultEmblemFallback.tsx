import type { VaultEmblemMode } from './config'
import s from './VaultEmblem3D.module.css'

interface Props {
  mode: VaultEmblemMode
}

export function VaultEmblemFallback({ mode }: Props) {
  return (
    <svg
      className={`${s.fallback} ${s[`mode_${mode}`] ?? ''}`}
      viewBox="0 0 320 320"
      fill="none"
      aria-hidden="true"
    >
      <defs>
        <linearGradient id="vs3d-shield" x1="72" y1="36" x2="248" y2="254" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="#283c40" />
          <stop offset="100%" stopColor="#0f171a" />
        </linearGradient>
        <linearGradient id="vs3d-v" x1="114" y1="100" x2="206" y2="208" gradientUnits="userSpaceOnUse">
          <stop offset="0%" stopColor="var(--accent)" />
          <stop offset="100%" stopColor="var(--accent)" stopOpacity="0.58" />
        </linearGradient>
        <radialGradient id="vs3d-shadow" cx="50%" cy="50%" r="50%">
          <stop offset="0%" stopColor="#000000" stopOpacity="0.34" />
          <stop offset="68%" stopColor="#000000" stopOpacity="0.1" />
          <stop offset="100%" stopColor="#000000" stopOpacity="0" />
        </radialGradient>
      </defs>

      <ellipse cx="160" cy="282" rx="88" ry="15" fill="url(#vs3d-shadow)" />

      <g className={s.fbFloat}>
        <ellipse
          cx="160"
          cy="148"
          rx="116"
          ry="44"
          transform="rotate(-24 160 148)"
          stroke="var(--accent)"
          strokeOpacity="0.38"
          strokeWidth="1.6"
        />
        <ellipse
          cx="160"
          cy="148"
          rx="102"
          ry="36"
          transform="rotate(26 160 148)"
          stroke="var(--accent)"
          strokeOpacity="0.24"
          strokeWidth="1.2"
        />
        <path
          d="M160 44L244 76V146C244 202 208 248 160 264C112 248 76 202 76 146V76L160 44Z"
          fill="url(#vs3d-shield)"
          stroke="var(--accent)"
          strokeOpacity="0.65"
          strokeWidth="3"
          strokeLinejoin="round"
        />
        <path
          d="M160 72L218 94V144C218 184 193 217 160 229C127 217 102 184 102 144V94L160 72Z"
          fill="var(--bg)"
          fillOpacity="0.68"
          stroke="var(--accent)"
          strokeOpacity="0.28"
          strokeWidth="1.5"
        />
        <path
          d="M122 114L160 192L198 114"
          stroke="url(#vs3d-v)"
          strokeWidth="13"
          strokeLinecap="round"
          strokeLinejoin="round"
        />
        <circle cx="160" cy="118" r="14" fill="var(--accent)" />
      </g>
    </svg>
  )
}
