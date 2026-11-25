import { cx } from '@/utils/cx'
import styles from './LinkAnatomy.module.css'

/*
  The secure link, dissected. The token half goes to the server; the #k=
  half is the key and never does (browsers don't send fragments, and
  OpenLinkPage has already removed it from the address bar). The key itself
  is never rendered here, not even its length: it is always shown as 12 dots.
*/
export function LinkAnatomy({ token }: { token: string }) {
  const host = typeof location !== 'undefined' ? location.host : 'vaultshare'
  const shortToken = token.length > 12 ? `${token.slice(0, 10)}…` : token
  const dots = '•'.repeat(12)

  return (
    <figure className={styles.wrap} aria-label="How this link splits between the server and your tab">
      <div className={styles.url} aria-hidden>
        <span className={cx(styles.seg, styles.server)}>
          <span className={styles.host}>{host}</span>/s/{shortToken}
        </span>
        <span className={cx(styles.seg, styles.tab)}>#k={dots}</span>
      </div>
      <div className={styles.legend}>
        <div className={styles.side}>
          <span className={cx(styles.tag, styles.tagServer)}>sent to the server</span>
          <p>
            The token finds the link. The server answers with a sealed key, the ciphertext and how
            many opens are left — nothing it can read.
          </p>
        </div>
        <div className={styles.side}>
          <span className={cx(styles.tag, styles.tagTab)}>never sent · this tab only</span>
          <p>
            The part after # is the key. Browsers keep it out of every request; this page also took
            it out of the address bar and history the moment it loaded.
          </p>
        </div>
      </div>
    </figure>
  )
}
