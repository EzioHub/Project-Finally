import { filesApi, storage } from '@/api/files'
import { sharingApi } from '@/api/sharing'
import { queryClient } from '@/api/queryClient'
import type { ChunkMeta } from '@/api/types'
import {
  chunkAad,
  decryptChunk,
  decryptText,
  encryptChunk,
  encryptText,
  nameAad,
  newDataKey,
  noteAad,
  toBase64,
  versionDigest,
  wrapDataKey,
  fromBase64,
  sha256,
  IntegrityError,
} from '@/crypto'
import { dataKeyFor, forgetDataKey } from './keys'
import { LockedError } from './keys'
import { useSession } from '@/store/session'
import { putWithRetry } from './upload'

/*
  Key rotation after a revoke. Deleting someone's wrapped key stops the app
  from giving them the key again, but it can't make them forget one they
  already unwrapped. Rotating re-encrypts the version under a brand new key,
  so whatever they kept no longer opens what's stored.

  Per version: decrypt with the old key, encrypt again with a fresh one (same
  AAD, same ids), upload next to the old bytes, wrap the new key for whoever
  holds access now, re-seal the note (and the name for the current version),
  then commit, which swaps everything in one go.
*/

export type RekeyTarget = { fileId: string; versionId: string }

export type RekeyProgress = { done: number; total: number; current?: string }

export async function rekeyVersions(
  targets: RekeyTarget[],
  onProgress?: (p: RekeyProgress) => void,
) {
  const byFile = new Map<string, string[]>()
  for (const t of targets) byFile.set(t.fileId, [...new Set([...(byFile.get(t.fileId) ?? []), t.versionId])])
  const total = [...byFile.values()].reduce((n, versions) => n + versions.length, 0)

  let done = 0
  for (const [fileId, versionIds] of byFile) {
    const [detail, versions] = await Promise.all([
      filesApi.detail(fileId),
      filesApi.versions(fileId),
    ])
    const file = detail.file
    for (const versionId of versionIds) {
      const version = versions.find((v) => v.id === versionId)
      if (!version) continue
      onProgress?.({ done, total, current: `v${version.versionNo}` })
      await rekeyOne(fileId, version, file.currentVersion.id === versionId ? file : null)
      onProgress?.({ done: ++done, total })
    }
  }
  queryClient.removeQueries({ queryKey: ['names'] })
  queryClient.removeQueries({ queryKey: ['notes'] })
}

async function rekeyOne(
  fileId: string,
  version: Awaited<ReturnType<typeof filesApi.versions>>[number],
  currentFile: { encName: string; nameIv: string } | null,
) {
  const privateKey = useSession.getState().privateKey
  if (!privateKey) throw new LockedError()
  const requireUnlocked = () => {
    if (useSession.getState().privateKey !== privateKey) throw new LockedError()
  }
  const info = await filesApi.download(fileId, version.id)
  const oldKey = await dataKeyFor(info.wrappedKey)
  requireUnlocked()
  const init = await sharingApi.rekey(version.id, info.chunkCount)
  const { key, raw } = await newDataKey()
  try {
    const chunks: ChunkMeta[] = []
    const digests: Uint8Array[] = []
    for (let i = 0; i < info.chunkCount; i++) {
      requireUnlocked()
      const source = info.chunks[i]
      if (!source || source.index !== i) throw new IntegrityError(i, 'the chunk order is invalid')
      const ciphertext = await storage.get(source.url)
      if (toBase64(await sha256(ciphertext)) !== source.digest) {
        throw new IntegrityError(i, 'the stored bytes do not match their digest')
      }
      requireUnlocked()
      // Keep only one 4 MiB plaintext chunk in memory while rotating a large file.
      const slice = await decryptChunk(oldKey, ciphertext, fromBase64(source.iv), chunkAad(fileId, version.id, i))
      const sealed = await (async () => {
        try { return await encryptChunk(key, slice, chunkAad(fileId, version.id, i)) }
        finally { slice.fill(0) }
      })()
      await putWithRetry(init.uploadUrls[i].url, sealed.ciphertext, i, undefined, async () => {
        requireUnlocked()
        return (await filesApi.renewRekey(version.id, init.rekeyId, [i])).uploadUrls[0].url
      })
      chunks.push({
        index: i,
        iv: toBase64(sealed.iv),
        tag: toBase64(sealed.tag),
        digest: toBase64(sealed.digest),
      })
      digests.push(sealed.digest)
    }

    const wrappedKeys = await Promise.all(
      init.recipients.map(async (r) => ({
        userId: r.userId,
        keyVersion: r.keyVersion,
        wrapped: await wrapDataKey(raw, r.publicKey),
      })),
    )

    let note: { enc: string; iv: string } | undefined
    if (version.encNote && version.noteIv) {
      const text = await decryptText(oldKey, version.encNote, version.noteIv, noteAad(version.id))
      note = await encryptText(key, text, noteAad(version.id))
    }
    let name: { enc: string; iv: string } | undefined
    if (currentFile) {
      const text = await decryptText(
        oldKey,
        currentFile.encName,
        currentFile.nameIv,
        nameAad(fileId),
      )
      name = await encryptText(key, text, nameAad(fileId))
    }

    requireUnlocked()
    await sharingApi.commitRekey(version.id, init.rekeyId, {
      chunks,
      digest: toBase64(await versionDigest(digests)),
      wrappedKeys,
      encNote: note?.enc,
      noteIv: note?.iv,
      encName: name?.enc,
      nameIv: name?.iv,
    })
  } catch (error) {
    filesApi.abortRekey(version.id, init.rekeyId).catch(() => {})
    throw error
  } finally {
    raw.fill(0)
    forgetDataKey(version.id)
  }
}
