import { VaultEmblem3D, type VaultEmblemMode } from '@/components'
import styles from './AuthAside.module.css'

type Props = {
  title: string
  lead: string
  points: { title: string; text: string }[]
  footer?: string
  sceneMode?: VaultEmblemMode
}

export function AuthAside({ title, lead, points, footer, sceneMode = 'idle' }: Props) {
  return (
    <div className={styles.aside}>
      <div className={styles.sculpture}>
        <VaultEmblem3D
          mode={sceneMode}
          size="lg"
          className={styles.emblem}
          label="VaultShare three-dimensional zero-knowledge cryptographic chamber"
        />
        <div className={styles.telemetry}>
          <span className={styles.pill}>
            <span className={styles.dot} aria-hidden />
            {sceneMode === 'deriving' ? 'DERIVING KEY · ARGON2ID 64 MiB' : 'LOCAL WEBCRYPTO ENGINE'}
          </span>
          <span className={styles.spec}>AES-256-GCM · RSA-OAEP-4096 · DRAG 3D</span>
        </div>
      </div>

      <div className={styles.copy}>
        <h2 className={styles.title}>{title}</h2>
        <p className={styles.lead}>{lead}</p>
        <ol className={styles.points}>
          {points.map((p, i) => (
            <li key={p.title}>
              <span className={styles.idx}>{String(i + 1).padStart(2, '0')}</span>
              <span className={styles.pointBody}>
                <strong>{p.title}</strong>
                <span className={styles.text}>{p.text}</span>
              </span>
            </li>
          ))}
        </ol>
        {footer && <p className={styles.footer}>{footer}</p>}
      </div>
    </div>
  )
}
