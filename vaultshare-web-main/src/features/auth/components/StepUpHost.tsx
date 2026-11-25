import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { startAuthentication } from '@simplewebauthn/browser'
import { Button, CodeInput, Icon, Modal, Tag } from '@/components'
import { authApi, mfaApi } from '@/api/auth'
import { errorMessage, setStepUpHandler } from '@/api/client'
import type { StepUpAction } from '@/api/types'
import { useSession } from '@/store/session'
import { MockAuthenticator } from './MockHelper'
import styles from './StepUpHost.module.css'

// what the person is about to do, in their words
const ACTION_TEXT: Record<StepUpAction, string> = {
  'share.grant': 'giving someone a key to a file',
  'share.change': "changing someone's access to a file",
  'share.revoke': "taking someone's key to a file away",
  'member.role': "changing a member's role",
  'member.revoke': 'removing a member from a vault',
  'member.invite': 'inviting someone to a vault',
  'link.create': 'creating a secure link',
  'link.revoke': 'revoking a secure link',
  'vault.delete': 'deleting a vault',
  'vault.transfer': 'handing a vault to someone else',
  'account.delete': 'deleting your account',
  'keys.rotate': 'rotating your keys',
  'keys.recovery': 'making a new recovery kit',
  'mfa.remove': 'removing a sign-in factor',
  'mfa.add': 'adding a sign-in factor',
  'mfa.regenerate': 'making new recovery codes',
  'audit.export': 'exporting the audit log',
  'file.move': 'moving a file and changing who can read it',
  'file.purge': 'permanently deleting files',
  'admin.user': 'changing account access or administrative privileges',
  'storage.retention': 'changing the trash retention policy',
}

type Ask = { action: StepUpAction; resolve: (token: string | null) => void }

/*
  FR-17. Any request that answers 403 STEP_UP_REQUIRED lands here (see
  setStepUpHandler in api/client): we ask for a fresh second factor, get a
  5-minute token bound to that one action, and the original request is sent
  again by itself. Tokens are reused per action until they run out, so
  revoking three links asks once.
*/
export function StepUpHost() {
  const email = useSession((s) => s.user?.email ?? '')
  const [queue, setQueue] = useState<Ask[]>([])
  const tokens = useRef(new Map<StepUpAction, { token: string; until: number }>())
  const waiting = useRef(new Map<StepUpAction, Promise<string | null>>())

  useEffect(() => {
    setStepUpHandler((action) => {
      // requests go out without a token first; a fresh one from earlier is reused as is
      const cached = tokens.current.get(action)
      if (cached && cached.until > Date.now()) return Promise.resolve(cached.token)
      let pending = waiting.current.get(action)
      if (!pending) {
        pending = new Promise<string | null>((resolve) =>
          setQueue((q) => [...q, { action, resolve }]),
        ).finally(() => waiting.current.delete(action))
        waiting.current.set(action, pending)
      }
      return pending
    })
    // a locked vault or a sign-out forgets every confirmation
    const unsubscribe = useSession.subscribe((s, prev) => {
      if (prev.privateKey && !s.privateKey) tokens.current.clear()
    })
    return () => {
      setStepUpHandler(null)
      unsubscribe()
    }
  }, [])

  const ask = queue[0]
  if (!ask) return null

  function finish(token: string | null) {
    ask.resolve(token)
    setQueue((q) => q.slice(1))
  }

  return (
    <StepUpDialog
      key={ask.action}
      action={ask.action}
      email={email}
      onDone={(token, expiresAt) => {
        tokens.current.set(ask.action, {
          token,
          until: new Date(expiresAt).getTime() - 15_000,
        })
        finish(token)
      }}
      onCancel={() => finish(null)}
    />
  )
}

function StepUpDialog({
  action,
  email,
  onDone,
  onCancel,
}: {
  action: StepUpAction
  email: string
  onDone: (token: string, expiresAt: string) => void
  onCancel: () => void
}) {
  const [code, setCode] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [chosenMethod, setChosenMethod] = useState<'totp' | 'webauthn' | null>(null)
  const factors = useQuery({ queryKey: ['step-up-factors'], queryFn: mfaApi.factors })
  const hasTotp = factors.data?.some((f) => f.type === 'totp') ?? false
  const hasKey = factors.data?.some((f) => f.type === 'webauthn') ?? false
  const method = chosenMethod ?? (hasTotp ? 'totp' : 'webauthn')

  async function confirm(value = code) {
    if (busy || !factors.isSuccess || (method === 'totp' && value.length !== 6)) return
    setBusy(true)
    setError('')
    try {
      let res
      if (method === 'webauthn') {
        const { options } = await authApi.stepUpWebauthnOptions(action)
        const assertion = await startAuthentication({
          optionsJSON: options as Parameters<typeof startAuthentication>[0]['optionsJSON'],
        })
        res = await authApi.stepUp({ action, method: 'webauthn', assertion })
      } else {
        res = await authApi.stepUp({ action, method: 'totp', code: value })
      }
      onDone(res.stepUpToken, res.expiresAt)
    } catch (err) {
      setError(errorMessage(err))
      setCode('')
      setBusy(false)
    }
  }

  return (
    <Modal
      open
      onClose={onCancel}
      dismissable={!busy}
      width={620}
      title="Confirm it is still you"
      subtitle={`step-up authentication · required for ${ACTION_TEXT[action]}`}
      footer={
        <>
          <Button variant="ghost" onClick={onCancel} disabled={busy}>
            Cancel
          </Button>
          <Button loading={busy} disabled={!factors.isSuccess || (!hasTotp && !hasKey) || (method === 'totp' && code.length !== 6)} onClick={() => confirm()}>
            {method === 'webauthn' ? 'Use security key' : 'Confirm'}
          </Button>
        </>
      }
    >
      <div className={styles.body}>
        <div className={styles.what}>
          <Icon name="shield" />
          <span>{ACTION_TEXT[action][0].toUpperCase() + ACTION_TEXT[action].slice(1)}</span>
          <Tag tone="warn">Elevated</Tag>
        </div>

        <div className={styles.factor}>
          <span className={styles.rings} aria-hidden>
            <Icon name="key" size={18} />
          </span>
          {hasTotp && hasKey && (
            <div role="group" aria-label="Choose a second factor">
              <Button variant={method === 'totp' ? 'primary' : 'ghost'} disabled={busy} onClick={() => setChosenMethod('totp')}>Authenticator app</Button>
              <Button variant={method === 'webauthn' ? 'primary' : 'ghost'} disabled={busy} onClick={() => setChosenMethod('webauthn')}>Security key</Button>
            </div>
          )}
          <p className={styles.factorTitle}>{method === 'totp' ? 'Enter the code from your authenticator app' : 'Confirm with your registered security key or passkey'}</p>
          {method === 'totp' && <CodeInput
            label="Six-digit code"
            value={code}
            onChange={(v) => {
              setCode(v)
              setError('')
            }}
            onComplete={confirm}
            error={Boolean(error)}
            disabled={busy}
            autoFocus
          />}
          {factors.isError && <p className={styles.error}>Your second factors could not be loaded. Close this dialog and try again.</p>}
          {error && <p className={styles.error}>{error}</p>}
        </div>

        {method === 'totp' && <MockAuthenticator
          email={email}
          onUseCode={(c) => {
            setCode(c)
            confirm(c)
          }}
        />}

        <p className={styles.note}>
          Changing who can read something needs a fresh second factor, even inside an unlocked
          session. The confirmation is good for this kind of action for 5 minutes, and it is written
          to the audit chain either way.
        </p>
      </div>
    </Modal>
  )
}
