import { useEffect, useLayoutEffect, useRef, useState, type CSSProperties, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { Icon } from '../Icon/Icon'
import { cx } from '@/utils/cx'
import styles from './Menu.module.css'

export type MenuItem = {
  label: string
  onSelect: () => void
  danger?: boolean
  disabled?: boolean
  hint?: string
}

type TriggerProps = { onClick: () => void; 'aria-expanded': boolean; 'aria-haspopup': 'menu' }

type Props = {
  label: string
  items: MenuItem[]
  // defaults to the "⋮" button used in file rows
  trigger?: (props: TriggerProps) => ReactNode
  align?: 'left' | 'right'
}

const dotsTrigger = (label: string) => (props: TriggerProps) => (
  <button type="button" className={styles.dots} aria-label={label} {...props}>
    <Icon name="dots" />
  </button>
)

// the row "⋮" menu, portaled to body so tables with overflow never clip it
export function Menu({ label, items, trigger, align = 'right' }: Props) {
  const [open, setOpen] = useState(false)
  const [pos, setPos] = useState<CSSProperties | null>(null)
  const wrapRef = useRef<HTMLDivElement>(null)
  const listRef = useRef<HTMLUListElement>(null)

  useLayoutEffect(() => {
    if (!open || !wrapRef.current) return
    const rect = wrapRef.current.getBoundingClientRect()
    const menuH = listRef.current?.offsetHeight ?? items.length * 36 + 16
    const menuW = Math.max(listRef.current?.offsetWidth ?? 196, 196)
    const spaceBelow = window.innerHeight - rect.bottom
    const openUp = spaceBelow < menuH + 12 && rect.top > menuH + 12
    const top = openUp ? Math.max(8, rect.top - menuH - 4) : Math.min(window.innerHeight - menuH - 8, rect.bottom + 4)
    const rawLeft = align === 'right' ? rect.right - menuW : rect.left
    const left = Math.max(8, Math.min(window.innerWidth - menuW - 8, rawLeft))
    setPos({ position: 'fixed', top, left })
  }, [open, align, items.length])

  useEffect(() => {
    if (!open) return
    listRef.current?.querySelector<HTMLButtonElement>('button:not(:disabled)')?.focus()
    const onDown = (e: MouseEvent) => {
      const target = e.target as Node
      if (!wrapRef.current?.contains(target) && !listRef.current?.contains(target)) setOpen(false)
    }
    const onScrollOrResize = () => setOpen(false)
    document.addEventListener('mousedown', onDown)
    window.addEventListener('scroll', onScrollOrResize, true)
    window.addEventListener('resize', onScrollOrResize)
    return () => {
      document.removeEventListener('mousedown', onDown)
      window.removeEventListener('scroll', onScrollOrResize, true)
      window.removeEventListener('resize', onScrollOrResize)
    }
  }, [open])

  function onKeyDown(e: React.KeyboardEvent) {
    const buttons = [
      ...(listRef.current?.querySelectorAll<HTMLButtonElement>('button:not(:disabled)') ?? []),
    ]
    const i = buttons.indexOf(document.activeElement as HTMLButtonElement)
    if (e.key === 'Escape') {
      setOpen(false)
      wrapRef.current?.querySelector<HTMLElement>('[aria-haspopup]')?.focus()
    } else if (e.key === 'ArrowDown') {
      e.preventDefault()
      buttons[(i + 1) % buttons.length]?.focus()
    } else if (e.key === 'ArrowUp') {
      e.preventDefault()
      buttons[(i - 1 + buttons.length) % buttons.length]?.focus()
    }
  }

  return (
    <div className={styles.wrap} ref={wrapRef} onKeyDown={onKeyDown}>
      {(trigger ?? dotsTrigger(label))({
        onClick: () => setOpen((o) => !o),
        'aria-expanded': open,
        'aria-haspopup': 'menu',
      })}
      {open &&
        createPortal(
          <ul
            ref={listRef}
            role="menu"
            aria-label={label}
            className={cx(styles.menu)}
            style={pos ?? { position: 'fixed', visibility: 'hidden' }}
            onKeyDown={onKeyDown}
          >
            {items.map((item) => (
              <li key={item.label} role="none">
                <button
                  type="button"
                  role="menuitem"
                  disabled={item.disabled}
                  title={item.hint}
                  className={cx(item.danger && styles.danger)}
                  onClick={() => {
                    setOpen(false)
                    item.onSelect()
                  }}
                >
                  {item.label}
                </button>
              </li>
            ))}
          </ul>,
          document.body,
        )}
    </div>
  )
}
