import { useEffect, useState } from 'react'
import type { MockMail } from '@/mocks/db'
import { fetchOutbox, fetchTotp, mocksOn } from '@/mocks/devClient'
import styles from './MockHelper.module.css'

/*
  Dev only. With the mock server there is no real mailbox and no phone, so these
  panels show what the "server" sent / what an authenticator app would show.
  They don't render at all when VITE_USE_MOCKS is false.
*/

type InboxItem = {
  id: string
  to: string
  subject: string
  body: string
  code?: string | null
  link?: string | null
  sentAt: string
}

export function MockInbox({
  email,
  onUseCode,
}: {
  email: string
  onUseCode?: (code: string) => void
}) {
  const [mail, setMail] = useState<(MockMail | InboxItem) | null>(null)
  const [publicInboxEnabled, setPublicInboxEnabled] = useState<boolean | null>(null)

  useEffect(() => {
    if (!email) return
    let alive = true

    if (mocksOn) {
      const pollMock = () =>
        fetchOutbox(email).then(
          (list) => alive && setMail(list.find((m) => m.code || m.link) ?? list[0] ?? null),
        )
      pollMock()
      const t = setInterval(pollMock, 2000)
      return () => {
        alive = false
        clearInterval(t)
      }
    }

    let timer: ReturnType<typeof setInterval> | null = null
    const pollPublicInbox = async () => {
      try {
        const res = await fetch(`/api/v1/public/test-inbox?email=${encodeURIComponent(email)}`, {
          credentials: 'same-origin',
        })
        if (!alive) return
        if (!res.ok) {
          setPublicInboxEnabled(false)
          if (timer) clearInterval(timer)
          return
        }
        const data = (await res.json()) as { enabled?: boolean; items?: InboxItem[] }
        if (!data.enabled) {
          setPublicInboxEnabled(false)
          if (timer) clearInterval(timer)
          return
        }
        setPublicInboxEnabled(true)
        const list = data.items ?? []
        setMail(list.find((m) => m.code || m.link) ?? list[0] ?? null)
      } catch {
        // network transient; keep silent
      }
    }
    void pollPublicInbox()
    timer = setInterval(() => void pollPublicInbox(), 2500)
    return () => {
      alive = false
      if (timer) clearInterval(timer)
    }
  }, [email])

  if (!mocksOn && !publicInboxEnabled) return null

  return (
    <div role="note" className={styles.box}>
      <span className={styles.tag}>
        {mocksOn ? 'Mock server' : 'Public test sandbox'} · inbox of {email || '…'}
      </span>
      {!mail && <p className={styles.text}>No email yet.</p>}
      {mail && (
        <>
          <p className={styles.subject}>{mail.subject}</p>
          <p className={styles.text}>{mail.body}</p>
          {mail.code && (
            <button type="button" className={styles.action} onClick={() => onUseCode?.(mail.code!)}>
              Use code {mail.code}
            </button>
          )}
          {mail.link &&
            ((mail.link.startsWith('/') && !mail.link.startsWith('//')) ||
              mail.link.startsWith(`${window.location.origin}/`)) && (
              <a className={styles.action} href={mail.link}>
                Open the link
              </a>
            )}
        </>
      )}
    </div>
  )
}

export function MockAuthenticator({
  email,
  onUseCode,
}: {
  email: string
  onUseCode: (code: string) => void
}) {
  const [state, setState] = useState<{ code: string | null; secondsLeft: number }>({
    code: null,
    secondsLeft: 0,
  })

  useEffect(() => {
    if (!mocksOn || !email) return
    let alive = true
    const poll = () => fetchTotp(email).then((s) => alive && setState(s))
    poll()
    const t = setInterval(poll, 1000)
    return () => {
      alive = false
      clearInterval(t)
    }
  }, [email])

  if (!mocksOn || !state.code) return null

  return (
    <div role="note" className={styles.box}>
      <span className={styles.tag}>Mock server · what your authenticator app shows</span>
      <p className={styles.subject}>
        <span className={styles.code}>{state.code}</span> · changes in {state.secondsLeft}s
      </p>
      <button type="button" className={styles.action} onClick={() => onUseCode(state.code!)}>
        Fill it in
      </button>
    </div>
  )
}
