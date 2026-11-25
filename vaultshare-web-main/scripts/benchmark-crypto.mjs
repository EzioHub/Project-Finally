import { chromium } from '@playwright/test'
import { createServer } from 'vite'
import { cpus, platform, arch, totalmem } from 'node:os'
import { mkdir, writeFile } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'

// Synthetic data only. This measures real browser crypto; it does not simulate
// object storage, network upload, backend latency, or an authenticated unlock.
process.env.VITE_USE_MOCKS = 'false'
const root = fileURLToPath(new URL('..', import.meta.url))
const server = await createServer({ root, server: { host: '127.0.0.1', port: 5193, strictPort: true } })
let browser
try {
  await server.listen()
  browser = await chromium.launch({ executablePath: chromium.executablePath() })
  const page = await browser.newPage({ serviceWorkers: 'block' })
  await page.goto('http://127.0.0.1:5193')
  const measurements = await page.evaluate(async () => {
    const { argon2id } = await import('/src/crypto/kdf.ts')
    const { KDF } = await import('/src/crypto/params.ts')
    const { CHUNK_SIZE, newDataKey, encryptChunk, chunkAad, versionDigest } = await import('/src/crypto/files.ts')
    const argon2Ms = []
    for (let run = 0; run < 6; run++) {
      const salt = crypto.getRandomValues(new Uint8Array(16))
      const start = performance.now()
      const key = await argon2id('synthetic benchmark input; not an account credential', salt)
      const elapsed = performance.now() - start
      key.fill(0)
      if (run > 0) argon2Ms.push(Number(elapsed.toFixed(2)))
    }
    const fileId = crypto.randomUUID(), versionId = crypto.randomUUID()
    const { raw, key } = await newDataKey()
    raw.fill(0)
    const bytes = 100_000_000
    const digests = []
    const start = performance.now()
    let ciphertextBytes = 0
    for (let offset = 0, index = 0; offset < bytes; offset += CHUNK_SIZE, index++) {
      const plaintext = new Uint8Array(Math.min(CHUNK_SIZE, bytes - offset))
      const encrypted = await encryptChunk(key, plaintext, chunkAad(fileId, versionId, index))
      ciphertextBytes += encrypted.ciphertext.byteLength
      digests.push(encrypted.digest)
    }
    await versionDigest(digests)
    const encryptionMs = Number((performance.now() - start).toFixed(2))
    const sorted = [...argon2Ms].sort((a, b) => a - b)
    return { userAgent: navigator.userAgent, kdf: KDF, argon2Ms, argon2MedianMs: sorted[2],
      argon2ReferenceTargetMs: 1500, plaintextBytes: bytes, ciphertextBytes, chunkCount: digests.length, encryptionMs }
  })
  const result = { measuredAt: new Date().toISOString(), machine: { platform: platform(), arch: arch(),
    cpu: cpus()[0]?.model, logicalCpus: cpus().length, memoryGiB: Number((totalmem() / 1024 ** 3).toFixed(2)) },
    browser: browser.version(), methodology: 'Headless Chromium, real browser worker Argon2id (one warm-up plus five samples), sequential AES-GCM plus SHA-256 for synthetic 100 MB; no upload or backend included.',
    ...measurements }
  const destination = new URL('../../vaultshare-backend/docs/crypto-benchmark.json', import.meta.url)
  await mkdir(new URL('.', destination), { recursive: true })
  await writeFile(destination, JSON.stringify(result, null, 2) + '\n')
  console.log(JSON.stringify(result, null, 2))
} finally {
  await browser?.close()
  await server.close()
}
