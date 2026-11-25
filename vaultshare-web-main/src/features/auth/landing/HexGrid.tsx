import { Fragment, useMemo } from 'react'
import { cx } from '@/utils/cx'
import styles from './HexGrid.module.css'

/*
  Ciphertext as it would sit on disk: two-byte groups, fixed columns,
  tabular figures. `flipped` marks one byte (the tamper demo) and `fill`
  pads with real random bytes so the block never changes height while the
  first seal is still in flight.
*/
export function HexGrid({
  bytes,
  cols = 6,
  rows,
  flipped = null,
  tone = 'ink',
  className,
}: {
  bytes: Uint8Array | null
  cols?: number
  rows: number
  flipped?: number | null
  tone?: 'ink' | 'paper'
  className?: string
}) {
  const filler = useMemo(() => crypto.getRandomValues(new Uint8Array(rows * cols * 2)), [rows, cols])
  const shown = bytes ?? filler
  const cap = rows * cols * 2
  const visible = shown.slice(0, cap)
  const more = shown.length - visible.length

  const lines: { i: number; b: number }[][] = []
  for (let r = 0; r < rows; r++) {
    const line: { i: number; b: number }[] = []
    for (let c = 0; c < cols * 2; c++) {
      const i = r * cols * 2 + c
      if (i < visible.length) line.push({ i, b: visible[i] })
    }
    lines.push(line)
  }

  return (
    <pre className={cx(styles.grid, styles[tone], !bytes && styles.pending, className)} aria-hidden>
      {lines.map((line, r) => (
        <span key={r} className={styles.line}>
          {line.map(({ i, b }) => (
            <Fragment key={i}>
              {i % 2 === 0 && i % (cols * 2) !== 0 ? ' ' : ''}
              <span className={cx(i === flipped && styles.flipped)}>
                {b.toString(16).padStart(2, '0')}
              </span>
            </Fragment>
          ))}
          {r === rows - 1 && more > 0 && <span className={styles.more}> +{more} B</span>}
        </span>
      ))}
    </pre>
  )
}
