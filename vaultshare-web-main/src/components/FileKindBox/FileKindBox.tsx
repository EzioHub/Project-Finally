import { cx } from '@/utils/cx'
import { fileKind } from './fileKind'
import styles from './FileKindBox.module.css'

type Props = {
  mimeType: string
  name?: string
  size?: 30 | 40
}

function toneOf(kind: string) {
  if (kind === 'PDF') return styles.pdf
  if (kind === 'CSV' || kind === 'XLS' || kind === 'JSON') return styles.data
  if (kind === 'IMG' || kind === 'SVG' || kind === 'PNG' || kind === 'JPG') return styles.media
  if (kind === 'MD' || kind === 'TXT' || kind === 'DOC') return styles.doc
  return styles.other
}

// there are no thumbnails on the server (it can't read the file), so the kind box replaces them
export function FileKindBox({ mimeType, name, size = 30 }: Props) {
  const kind = fileKind(mimeType, name)
  return (
    <span className={cx(styles.box, toneOf(kind))} style={{ width: size, height: size }} aria-hidden>
      {kind}
    </span>
  )
}
