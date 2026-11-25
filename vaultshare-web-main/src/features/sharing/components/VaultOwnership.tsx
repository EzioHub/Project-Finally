import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useQueryClient } from '@tanstack/react-query'
import { Button, Callout, Modal, Select, TextField, toast } from '@/components'
import { vaultsApi } from '@/api/vaults'
import { errorMessage } from '@/api/client'
import type { MemberDto, VaultDto } from '@/api/types'
import styles from './VaultOwnership.module.css'

export function VaultOwnership({ vault, members }: { vault: VaultDto; members: MemberDto[] }) {
  const navigate = useNavigate()
  const qc = useQueryClient()
  const [action, setAction] = useState<'transfer' | 'delete' | null>(null)
  const [recipient, setRecipient] = useState('')
  const [confirmation, setConfirmation] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const candidates = members.filter((m) => m.status === 'active' && m.publicKey && m.userId !== vault.ownerId)

  function open(next: 'transfer' | 'delete') {
    setAction(next)
    setConfirmation('')
    setError('')
    setRecipient(candidates[0]?.userId ?? '')
  }

  async function submit() {
    if (!action || confirmation !== vault.name) return
    setBusy(true)
    setError('')
    try {
      if (action === 'transfer') {
        await vaultsApi.transfer(vault.id, recipient)
        toast('Ownership transferred. You are now a manager of this vault.', 'ok')
      } else {
        await vaultsApi.remove(vault.id)
        toast('Vault access removed. Stored ciphertext is queued for permanent deletion.', 'ok')
        navigate('/vaults')
      }
      await qc.invalidateQueries()
      setAction(null)
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className={styles.section} aria-label="Vault ownership">
      <div>
        <h2>Vault ownership</h2>
        <p>The owner is responsible for this vault's storage quota.</p>
      </div>
      <div className={styles.actions}>
        <Button variant="ghost" disabled={!candidates.length || vault.myStatus !== 'active'} onClick={() => open('transfer')}>
          Transfer ownership
        </Button>
        <Button variant="danger" onClick={() => open('delete')}>Delete vault</Button>
      </div>
      {action && (
        <Modal
          open
          title={action === 'transfer' ? 'Transfer vault ownership' : 'Delete vault permanently'}
          onClose={() => setAction(null)}
          dismissable={!busy}
          footer={
            <>
              <Button variant="ghost" disabled={busy} onClick={() => setAction(null)}>Cancel</Button>
              <Button
                variant={action === 'delete' ? 'danger' : 'primary'}
                loading={busy}
                disabled={confirmation !== vault.name || (action === 'transfer' && !recipient)}
                onClick={submit}
              >
                {action === 'transfer' ? 'Transfer ownership' : 'Delete permanently'}
              </Button>
            </>
          }
        >
          <div className={styles.form}>
            <Callout tone="warn" title={action === 'transfer' ? 'Storage responsibility changes' : 'This cannot be undone'}>
              {action === 'transfer'
                ? 'The new owner must have every file key and enough quota for all versions and trash. Your role becomes manager. Finish any pending uploads first.'
                : 'Every file, historical version, pending upload, share and secure link in this vault loses access. Ciphertext is permanently removed by the cleanup worker.'}
            </Callout>
            {action === 'transfer' && (
              <Select
                label="New owner"
                value={recipient}
                options={candidates.map((m) => ({ value: m.userId, label: `${m.displayName} (${m.email})` }))}
                onChange={(e) => setRecipient(e.target.value)}
              />
            )}
            <TextField
              label={`Type ${vault.name} to confirm`}
              value={confirmation}
              onChange={(e) => setConfirmation(e.target.value)}
              autoComplete="off"
            />
            {error && <Callout tone="danger" title="The operation could not be completed">{error}</Callout>}
          </div>
        </Modal>
      )}
    </section>
  )
}
