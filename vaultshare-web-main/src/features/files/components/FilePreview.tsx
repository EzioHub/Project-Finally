import { useEffect, useState } from 'react'
import { EmptyState } from '@/components'
import { cx } from '@/utils/cx'
import { isTextLike } from '../plaintext'
import styles from './FilePreview.module.css'

type Props = {
  blob: Blob
  mimeType: string
  name: string
  // the detail page shows a shorter page
  compact?: boolean
}

const SAFE_OBJECT_MIMES = new Set([
  'image/png',
  'image/jpeg',
  'image/gif',
  'image/webp',
  'image/avif',
  'image/svg+xml',
  'application/pdf',
])

// renders decrypted bytes straight from memory through a blob: URL that dies with the component
export function FilePreview({ blob, mimeType, name, compact }: Props) {
  const [url, setUrl] = useState<string | null>(null)
  const [text, setText] = useState<string | null>(null)
  const normalizedMime = mimeType.split(';')[0].trim().toLowerCase()

  useEffect(() => {
    if (!SAFE_OBJECT_MIMES.has(normalizedMime)) {
      setUrl(null)
      return
    }
    const safeBlob = new Blob([blob], { type: normalizedMime })
    const u = URL.createObjectURL(safeBlob)
    setUrl(u)
    return () => URL.revokeObjectURL(u)
  }, [blob, normalizedMime])

  useEffect(() => {
    if (!isTextLike(normalizedMime) || normalizedMime === 'image/svg+xml') return
    let alive = true
    blob.text().then((t) => alive && setText(t))
    return () => {
      alive = false
    }
  }, [blob, normalizedMime])

  if (normalizedMime.startsWith('image/') && SAFE_OBJECT_MIMES.has(normalizedMime)) {
    if (!url) return null
    return (
      <div className={cx(styles.frame, styles.image, compact && styles.compact)}>
        <img src={url} alt={name} />
      </div>
    )
  }

  if (normalizedMime === 'application/pdf') {
    if (!url) return null
    return (
      <iframe
        title={name}
        // chrome's viewer: no thumbnail rail, page fitted to the width
        src={`${url}#navpanes=0&view=FitH`}
        className={cx(styles.frame, styles.pdf, compact && styles.compact)}
      />
    )
  }

  if (normalizedMime === 'text/csv' && text !== null) {
    const rows = text
      .trim()
      .split(/\r?\n/)
      .slice(0, 200)
      .map((line) => line.split(','))
    const [head, ...body] = rows
    return (
      <div className={cx(styles.frame, styles.paper, compact && styles.compact)}>
        <table className={styles.csv}>
          <thead>
            <tr>
              {head.map((h, i) => (
                <th key={i}>{h}</th>
              ))}
            </tr>
          </thead>
          <tbody>
            {body.map((r, i) => (
              <tr key={i}>
                {r.map((c, j) => (
                  <td key={j}>{c}</td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    )
  }

  if (text !== null) {
    return (
      <div className={cx(styles.frame, styles.paper, compact && styles.compact)}>
        <pre className={styles.text}>{text}</pre>
      </div>
    )
  }

  if (isTextLike(normalizedMime)) return null

  return (
    <EmptyState icon="eye" title="No preview for this type">
      The file decrypted fine, the browser just can't show {mimeType || 'this format'} inline.
      Download it to open it with its own app.
    </EmptyState>
  )
}
