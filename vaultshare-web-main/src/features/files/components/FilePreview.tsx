import { useEffect, useState } from 'react'
import { FileKindBox } from '@/components'
import { cx } from '@/utils/cx'
import { formatBytes } from '@/utils/format'
import { fileExt, isTextLike } from '../plaintext'
import styles from './FilePreview.module.css'

type Props = {
  blob: Blob
  mimeType: string
  name: string
  // the detail page shows a shorter page
  compact?: boolean
}

type PreviewKind = 'image' | 'pdf' | 'video' | 'audio' | 'csv' | 'json' | 'text' | 'zip' | 'binary'

const IMAGE_MIMES = new Set([
  'image/png',
  'image/jpeg',
  'image/jpg',
  'image/gif',
  'image/webp',
  'image/avif',
  'image/bmp',
  'image/x-icon',
  'image/vnd.microsoft.icon',
  'image/svg+xml',
])
const IMAGE_EXTS: Record<string, string> = {
  png: 'image/png',
  jpg: 'image/jpeg',
  jpeg: 'image/jpeg',
  gif: 'image/gif',
  webp: 'image/webp',
  avif: 'image/avif',
  bmp: 'image/bmp',
  ico: 'image/x-icon',
  svg: 'image/svg+xml',
}
const VIDEO_EXTS: Record<string, string> = {
  mp4: 'video/mp4',
  m4v: 'video/mp4',
  webm: 'video/webm',
  ogv: 'video/ogg',
  mov: 'video/mp4',
  mkv: 'video/x-matroska',
}
const AUDIO_EXTS: Record<string, string> = {
  mp3: 'audio/mpeg',
  wav: 'audio/wav',
  ogg: 'audio/ogg',
  oga: 'audio/ogg',
  m4a: 'audio/mp4',
  aac: 'audio/aac',
  flac: 'audio/flac',
  opus: 'audio/opus',
  weba: 'audio/webm',
}

function resolvePreview(mimeType: string, name: string): { kind: PreviewKind; blobMime: string } {
  const mime = mimeType.split(';')[0].trim().toLowerCase()
  const ext = fileExt(name)

  if (IMAGE_MIMES.has(mime) || ext in IMAGE_EXTS) {
    return { kind: 'image', blobMime: IMAGE_MIMES.has(mime) ? mime : IMAGE_EXTS[ext] }
  }
  if (mime === 'application/pdf' || ext === 'pdf') {
    return { kind: 'pdf', blobMime: 'application/pdf' }
  }
  if (mime.startsWith('video/') || ext in VIDEO_EXTS) {
    return { kind: 'video', blobMime: mime.startsWith('video/') ? mime : VIDEO_EXTS[ext] }
  }
  if (mime.startsWith('audio/') || ext in AUDIO_EXTS) {
    return { kind: 'audio', blobMime: mime.startsWith('audio/') ? mime : AUDIO_EXTS[ext] }
  }
  if (mime === 'text/csv' || mime === 'text/tab-separated-values' || ext === 'csv' || ext === 'tsv') {
    return { kind: 'csv', blobMime: mime || 'text/csv' }
  }
  if (mime === 'application/json' || ext === 'json') {
    return { kind: 'json', blobMime: 'application/json' }
  }
  if (mime === 'application/zip' || mime === 'application/x-zip-compressed' || ext === 'zip') {
    return { kind: 'zip', blobMime: 'application/zip' }
  }
  if (isTextLike(mime, name)) {
    return { kind: 'text', blobMime: mime || 'text/plain' }
  }
  return { kind: 'binary', blobMime: mime || 'application/octet-stream' }
}

// RFC-4180-aware CSV/TSV parser (handles quoted commas and escaped quotes)
function parseDelimited(input: string, delimiter: string, maxRows = 250): string[][] {
  const rows: string[][] = []
  let row: string[] = []
  let field = ''
  let inQuotes = false

  for (let i = 0; i < input.length; i++) {
    const ch = input[i]
    if (inQuotes) {
      if (ch === '"' && input[i + 1] === '"') {
        field += '"'
        i++
      } else if (ch === '"') {
        inQuotes = false
      } else {
        field += ch
      }
      continue
    }
    if (ch === '"') {
      inQuotes = true
    } else if (ch === delimiter) {
      row.push(field)
      field = ''
    } else if (ch === '\r' || ch === '\n') {
      if (ch === '\r' && input[i + 1] === '\n') i++
      row.push(field)
      if (row.some((cell) => cell.length > 0)) rows.push(row)
      row = []
      field = ''
      if (rows.length >= maxRows) return rows
    } else {
      field += ch
    }
  }
  if (field.length > 0 || row.length > 0) {
    row.push(field)
    if (row.some((cell) => cell.length > 0)) rows.push(row)
  }
  return rows
}

type ZipEntry = { name: string; size: number; isDir: boolean }

// Lightweight pure-JS ZIP Central Directory reader (reads filenames & sizes without external libs)
async function listZipEntries(blob: Blob): Promise<ZipEntry[]> {
  const buf = await blob.arrayBuffer()
  const view = new DataView(buf)
  const bytes = new Uint8Array(buf)
  const minEocd = Math.max(0, bytes.length - 65557)
  let eocdOffset = -1
  for (let i = bytes.length - 22; i >= minEocd; i--) {
    if (view.getUint32(i, true) === 0x06054b50) {
      eocdOffset = i
      break
    }
  }
  if (eocdOffset < 0) return []
  const totalEntries = view.getUint16(eocdOffset + 10, true)
  let offset = view.getUint32(eocdOffset + 16, true)
  const decoder = new TextDecoder('utf-8', { fatal: false })
  const entries: ZipEntry[] = []

  for (let i = 0; i < Math.min(totalEntries, 200); i++) {
    if (offset + 46 > bytes.length || view.getUint32(offset, true) !== 0x02014b50) break
    const uncompressedSize = view.getUint32(offset + 24, true)
    const nameLen = view.getUint16(offset + 28, true)
    const extraLen = view.getUint16(offset + 30, true)
    const commentLen = view.getUint16(offset + 32, true)
    const entryName = decoder.decode(bytes.subarray(offset + 46, offset + 46 + nameLen))
    entries.push({
      name: entryName,
      size: uncompressedSize,
      isDir: entryName.endsWith('/'),
    })
    offset += 46 + nameLen + extraLen + commentLen
  }
  return entries
}

const MAX_TEXT_PREVIEW_BYTES = 512 * 1024

function formatFriendlyType(mimeType: string, name: string) {
  const ext = fileExt(name)
  const labels: Record<string, string> = {
    docx: 'Word document (.docx)',
    doc: 'Word document (.doc)',
    xlsx: 'Excel spreadsheet (.xlsx)',
    xls: 'Excel spreadsheet (.xls)',
    pptx: 'PowerPoint presentation (.pptx)',
    ppt: 'PowerPoint presentation (.ppt)',
    rar: 'RAR archive (.rar)',
    '7z': '7-Zip archive (.7z)',
    tar: 'TAR archive (.tar)',
    gz: 'GZip archive (.gz)',
    zip: 'ZIP archive (.zip)',
  }
  if (ext && labels[ext]) return labels[ext]
  return ext ? `${ext.toUpperCase()} file` : mimeType || 'Binary file'
}

// renders decrypted bytes straight from memory through a blob: URL that dies with the component
export function FilePreview({ blob, mimeType, name, compact }: Props) {
  const { kind, blobMime } = resolvePreview(mimeType, name)
  const [url, setUrl] = useState<string | null>(null)
  const [text, setText] = useState<string | null>(null)
  const [truncated, setTruncated] = useState(false)
  const [zipEntries, setZipEntries] = useState<ZipEntry[] | null>(null)

  useEffect(() => {
    if (kind !== 'image' && kind !== 'pdf' && kind !== 'video' && kind !== 'audio') {
      setUrl(null)
      return
    }
    const safeBlob = new Blob([blob], { type: blobMime })
    const u = URL.createObjectURL(safeBlob)
    setUrl(u)
    return () => URL.revokeObjectURL(u)
  }, [blob, kind, blobMime])

  useEffect(() => {
    if (kind !== 'csv' && kind !== 'json' && kind !== 'text') {
      setText(null)
      setTruncated(false)
      return
    }
    let alive = true
    const slice = blob.size > MAX_TEXT_PREVIEW_BYTES ? blob.slice(0, MAX_TEXT_PREVIEW_BYTES) : blob
    setTruncated(blob.size > MAX_TEXT_PREVIEW_BYTES)
    slice.text().then((t) => {
      if (!alive) return
      if (kind === 'json') {
        try {
          setText(JSON.stringify(JSON.parse(t), null, 2))
          return
        } catch {
          // fall back to raw text if malformed JSON
        }
      }
      setText(t)
    })
    return () => {
      alive = false
    }
  }, [blob, kind])

  useEffect(() => {
    if (kind !== 'zip') {
      setZipEntries(null)
      return
    }
    let alive = true
    listZipEntries(blob)
      .then((entries) => alive && setZipEntries(entries))
      .catch(() => alive && setZipEntries([]))
    return () => {
      alive = false
    }
  }, [blob, kind])

  if (kind === 'image') {
    if (!url) return null
    return (
      <div className={cx(styles.frame, styles.image, compact && styles.compact)}>
        <img src={url} alt={name} />
      </div>
    )
  }

  if (kind === 'pdf') {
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

  if (kind === 'video') {
    if (!url) return null
    return (
      <div className={cx(styles.frame, styles.media, compact && styles.compact)}>
        <video className={styles.video} src={url} controls playsInline preload="metadata">
          Your browser cannot play this video codec directly. Download the file to play it locally.
        </video>
      </div>
    )
  }

  if (kind === 'audio') {
    if (!url) return null
    return (
      <div className={cx(styles.frame, styles.audioCard, compact && styles.compact)}>
        <FileKindBox mimeType={mimeType} name={name} size={40} />
        <p className={styles.cardTitle} title={name}>
          {name}
        </p>
        <p className={styles.cardSub}>
          {formatFriendlyType(mimeType, name)} · {formatBytes(blob.size)}
        </p>
        <audio className={styles.audio} src={url} controls preload="metadata" />
      </div>
    )
  }

  if (kind === 'csv' && text !== null) {
    const ext = fileExt(name)
    const delimiter = ext === 'tsv' || mimeType.includes('tab-separated') ? '\t' : ','
    const rows = parseDelimited(text, delimiter)
    const [head = [], ...body] = rows
    return (
      <div className={cx(styles.frame, styles.paper, styles.tablePaper, compact && styles.compact)}>
        <div className={styles.tableMeta}>
          <span>
            {body.length} {body.length === 1 ? 'row' : 'rows'} · {head.length}{' '}
            {head.length === 1 ? 'column' : 'columns'}
          </span>
          {truncated && <span>Showing first 512 KB</span>}
        </div>
        <div className={styles.tableScroll}>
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
                  {head.map((_, j) => (
                    <td key={j}>{r[j] ?? ''}</td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    )
  }

  if ((kind === 'json' || kind === 'text') && text !== null) {
    return (
      <div className={cx(styles.frame, styles.paper, compact && styles.compact)}>
        {truncated && <p className={styles.truncNote}>Showing first 512 KB of this file.</p>}
        <pre className={styles.text}>{text}</pre>
      </div>
    )
  }

  if (kind === 'zip' && zipEntries !== null) {
    return (
      <div className={cx(styles.frame, styles.inspector, compact && styles.compact)}>
        <div className={styles.inspectorHead}>
          <FileKindBox mimeType={mimeType} name={name} size={40} />
          <div className={styles.inspectorInfo}>
            <p className={styles.cardTitle} title={name}>
              {name}
            </p>
            <p className={styles.cardSub}>
              ZIP archive · {formatBytes(blob.size)} · {zipEntries.length}{' '}
              {zipEntries.length === 1 ? 'item' : 'items'}
            </p>
          </div>
        </div>
        {zipEntries.length > 0 ? (
          <ul className={styles.zipList}>
            {zipEntries.map((entry, idx) => (
              <li key={`${entry.name}-${idx}`} className={styles.zipRow}>
                <span className={styles.zipName} title={entry.name}>
                  {entry.name}
                </span>
                <span className={styles.zipSize}>
                  {entry.isDir ? 'Folder' : formatBytes(entry.size)}
                </span>
              </li>
            ))}
          </ul>
        ) : (
          <p className={styles.cardNote}>
            Archive decrypted and verified. Download to extract its contents.
          </p>
        )}
      </div>
    )
  }

  if (kind === 'csv' || kind === 'json' || kind === 'text' || kind === 'zip') return null

  return (
    <div className={cx(styles.frame, styles.binaryCard, compact && styles.compact)}>
      <FileKindBox mimeType={mimeType} name={name} size={40} />
      <p className={styles.cardTitle} title={name}>
        {name}
      </p>
      <p className={styles.cardSub}>
        {formatFriendlyType(mimeType, name)} · {formatBytes(blob.size)}
      </p>
      <p className={styles.cardNote}>
        File decrypted and verified in your browser. Download it to open with its native app.
      </p>
    </div>
  )
}
