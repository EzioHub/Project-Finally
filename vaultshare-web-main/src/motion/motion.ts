import { useEffect, useLayoutEffect, useRef, type RefObject } from 'react'

/*
  Precision mechanical motion system.
  One damped spring (semi-implicit Euler, fixed 1/120 s substeps). Loops run
  strictly on demand and stop the frame everything settles.
*/

export const reducedMotion = () =>
  typeof window !== 'undefined' && window.matchMedia('(prefers-reduced-motion: reduce)').matches

export type Spring = { x: number; v: number; target: number }

export function stepSpring(s: Spring, dt: number, stiffness = 180, damping = 26) {
  const a = stiffness * (s.target - s.x) - damping * s.v
  s.v += a * dt
  s.x += s.v * dt
}

const settled = (s: Spring) => Math.abs(s.target - s.x) < 0.001 && Math.abs(s.v) < 0.001

/*
  Pointer tilt + specular sheen for elevated cryptographic slates.
  Listens to both mouse and fine-pointer events (ignoring touch), writes
  --rx, --ry (degrees) and --lx, --ly (0..1) on the element.
*/
export function useTilt<T extends HTMLElement>(ref: RefObject<T | null>, maxDeg = 4.2) {
  useEffect(() => {
    const el = ref.current
    if (!el || reducedMotion()) return

    const rx: Spring = { x: 0, v: 0, target: 0 }
    const ry: Spring = { x: 0, v: 0, target: 0 }
    const lx: Spring = { x: 0.5, v: 0, target: 0.5 }
    const ly: Spring = { x: 0.5, v: 0, target: 0.5 }
    const springs = [rx, ry, lx, ly]
    let raf = 0
    let last = 0

    const write = () => {
      el.style.setProperty('--rx', `${rx.x.toFixed(3)}deg`)
      el.style.setProperty('--ry', `${ry.x.toFixed(3)}deg`)
      el.style.setProperty('--lx', lx.x.toFixed(3))
      el.style.setProperty('--ly', ly.x.toFixed(3))
    }

    const tick = (t: number) => {
      const dt = Math.min(0.05, last ? (t - last) / 1000 : 1 / 60)
      last = t
      const steps = Math.max(1, Math.round(dt * 120))
      for (let i = 0; i < steps; i++) springs.forEach((s) => stepSpring(s, dt / steps))
      write()
      if (springs.every(settled)) {
        springs.forEach((s) => (s.x = s.target))
        write()
        raf = 0
        last = 0
        return
      }
      raf = requestAnimationFrame(tick)
    }
    const kick = () => {
      if (!raf) raf = requestAnimationFrame(tick)
    }

    const update = (clientX: number, clientY: number) => {
      const r = el.getBoundingClientRect()
      if (!r.width || !r.height) return
      const px = Math.min(1, Math.max(0, (clientX - r.left) / r.width))
      const py = Math.min(1, Math.max(0, (clientY - r.top) / r.height))
      ry.target = (px - 0.5) * 2 * maxDeg
      rx.target = -(py - 0.5) * 2 * maxDeg
      lx.target = px
      ly.target = py
      kick()
    }

    const onPointerMove = (e: PointerEvent) => {
      if (e.pointerType === 'touch') return
      update(e.clientX, e.clientY)
    }
    const onMouseMove = (e: MouseEvent) => update(e.clientX, e.clientY)
    const leave = () => {
      rx.target = ry.target = 0
      lx.target = ly.target = 0.5
      kick()
    }

    el.addEventListener('pointermove', onPointerMove)
    el.addEventListener('mousemove', onMouseMove)
    el.addEventListener('pointerleave', leave)
    el.addEventListener('mouseleave', leave)
    return () => {
      el.removeEventListener('pointermove', onPointerMove)
      el.removeEventListener('mousemove', onMouseMove)
      el.removeEventListener('pointerleave', leave)
      el.removeEventListener('mouseleave', leave)
      cancelAnimationFrame(raf)
    }
  }, [ref, maxDeg])
}

/*
  Scroll reveals below the fold. Never hides elements already visible on load,
  and never hides anything under prefers-reduced-motion.
*/
export function useReveals<T extends HTMLElement>(root: RefObject<T | null>) {
  useLayoutEffect(() => {
    const host = root.current
    if (!host || reducedMotion() || typeof IntersectionObserver === 'undefined') return

    const els = [...host.querySelectorAll<HTMLElement>('[data-reveal]')]
    const vh = window.innerHeight
    const io = new IntersectionObserver(
      (entries) => {
        for (const en of entries) {
          if (!en.isIntersecting) continue
          const el = en.target as HTMLElement
          el.dataset.reveal = 'shown'
          io.unobserve(el)
        }
      },
      { rootMargin: '0px 0px -6% 0px', threshold: 0.08 },
    )

    for (const el of els) {
      if (el.getBoundingClientRect().top < vh * 0.94) continue
      const d = el.dataset.revealDelay
      if (d) el.style.setProperty('--reveal-delay', `${d}ms`)
      el.dataset.reveal = 'armed'
      io.observe(el)
    }

    return () => {
      io.disconnect()
      els.forEach((el) => (el.dataset.reveal = ''))
    }
  }, [root])
}

export function useActiveSection(ids: string[], onChange: (id: string | null) => void) {
  const cb = useRef(onChange)
  cb.current = onChange
  const key = ids.join('|')

  useEffect(() => {
    const list = key ? key.split('|') : []
    if (!list.length || typeof IntersectionObserver === 'undefined') return

    let io: IntersectionObserver | null = null
    let mo: MutationObserver | null = null

    const attach = () => {
      const els = list
        .map((id) => document.getElementById(id))
        .filter((x): x is HTMLElement => x !== null)
      if (els.length < list.length) return false
      const visible = new Map<string, number>()
      io = new IntersectionObserver(
        (entries) => {
          for (const en of entries)
            visible.set(en.target.id, en.isIntersecting ? en.intersectionRatio : 0)
          let best: string | null = null
          let ratio = 0
          for (const [id, r] of visible) if (r > ratio) [best, ratio] = [id, r]
          cb.current(best)
        },
        { rootMargin: '-28% 0px -50% 0px', threshold: [0, 0.25, 0.5, 1] },
      )
      els.forEach((el) => io!.observe(el))
      return true
    }

    if (!attach()) {
      mo = new MutationObserver(() => {
        if (attach()) mo?.disconnect()
      })
      mo.observe(document.body, { childList: true, subtree: true })
    }
    return () => {
      mo?.disconnect()
      io?.disconnect()
      cb.current(null)
    }
  }, [key])
}
