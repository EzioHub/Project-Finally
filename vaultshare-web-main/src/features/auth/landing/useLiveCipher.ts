import { useCallback, useEffect, useRef, useState } from 'react'

/*
  The landing page's live proof. Everything here is real WebCrypto running in
  the visitor's tab: a fresh AES-256-GCM key (non-extractable, never leaves
  this hook), a fresh 96-bit IV per seal, real AAD, real 128-bit tag. The
  "flip one bit" check is a real decrypt that the browser refuses.

  It is a demonstration key, not an account key: nothing here is uploaded.
*/

export const DEMO_CLAUSE =
  '7.2 Either party may terminate this Agreement on ninety (90) days written notice to the other party, provided that all outstanding fees are settled in full prior to the effective date.'

// mirrors the real chunk AAD shape: (fileId, versionId, chunkIndex, isFinalChunk)
export const DEMO_AAD_LABEL = 'demo-file ‖ v1 ‖ chunk 0 ‖ final'
const AAD = new TextEncoder().encode('vaultshare-demo|file:demo|version:1|chunk:0|final:1')
const MAX_CHARS = 600

export type Sealed = {
  ct: Uint8Array // ciphertext without the tag
  iv: Uint8Array
  tag: Uint8Array
  ms: number
  n: number // how many times this tab has sealed
  plainBytes: number
}

export type Check =
  | { kind: 'idle' }
  | { kind: 'ok'; bytes: number; ms: number }
  | { kind: 'rejected'; byte: number; bit: number }
  | { kind: 'unsupported' }

export const hex = (b: Uint8Array) => Array.from(b, (x) => x.toString(16).padStart(2, '0')).join('')

// browsers coarsen performance.now() to ~0.1 ms without cross-origin isolation; never print "0.00 ms"
export const fmtMs = (ms: number) => (ms < 0.1 ? '< 0.1 ms' : `${ms.toFixed(2)} ms`)

export function useLiveCipher() {
  const key = useRef<CryptoKey | null>(null)
  const latest = useRef(0)
  const [text, setTextState] = useState(DEMO_CLAUSE)
  const [sealed, setSealed] = useState<Sealed | null>(null)
  const [check, setCheck] = useState<Check>({ kind: 'idle' })
  const [flipped, setFlipped] = useState<number | null>(null)
  const count = useRef(0)
  const textRef = useRef(text)
  textRef.current = text

  const seal = useCallback(async (plain: string) => {
    const k = key.current
    if (!k) return
    const ticket = ++latest.current
    const iv = crypto.getRandomValues(new Uint8Array(12))
    const data = new TextEncoder().encode(plain)
    const t0 = performance.now()
    const out = new Uint8Array(
      await crypto.subtle.encrypt({ name: 'AES-GCM', iv, additionalData: AAD, tagLength: 128 }, k, data),
    )
    const ms = performance.now() - t0
    // a slower, older seal must not overwrite a newer one
    if (ticket !== latest.current) return
    count.current += 1
    setSealed({
      ct: out.slice(0, out.length - 16),
      tag: out.slice(out.length - 16),
      iv,
      ms,
      n: count.current,
      plainBytes: data.length,
    })
    setCheck({ kind: 'idle' })
    setFlipped(null)
  }, [])

  useEffect(() => {
    let alive = true
    if (!globalThis.crypto?.subtle) {
      setCheck({ kind: 'unsupported' })
      return
    }
    crypto.subtle
      .generateKey({ name: 'AES-GCM', length: 256 }, false, ['encrypt', 'decrypt'])
      .then((k) => {
        if (!alive) return
        key.current = k
        void seal(textRef.current)
      })
      .catch(() => alive && setCheck({ kind: 'unsupported' }))
    return () => {
      alive = false
      key.current = null
    }
  }, [seal])

  // re-seal shortly after typing stops; each keystroke would also be fine (sub-ms), this just keeps React calm
  useEffect(() => {
    if (!key.current) return
    const t = setTimeout(() => void seal(text), 60)
    return () => clearTimeout(t)
  }, [text, seal])

  const setText = useCallback((v: string) => setTextState(v.slice(0, MAX_CHARS)), [])

  const reseal = useCallback(() => void seal(text), [seal, text])

  // decrypt exactly what would be stored. with tamper=true one random bit is flipped first
  const verify = useCallback(
    async (tamper: boolean) => {
      const k = key.current
      if (!k || !sealed) return
      const body = new Uint8Array(sealed.ct.length + 16)
      body.set(sealed.ct)
      body.set(sealed.tag, sealed.ct.length)
      let byte = -1
      let bit = 0
      if (tamper && sealed.ct.length > 0) {
        const r = crypto.getRandomValues(new Uint32Array(2))
        byte = r[0] % sealed.ct.length
        bit = r[1] % 8
        body[byte] ^= 1 << bit
      }
      const t0 = performance.now()
      try {
        const plain = await crypto.subtle.decrypt(
          { name: 'AES-GCM', iv: sealed.iv, additionalData: AAD, tagLength: 128 },
          k,
          body,
        )
        setFlipped(null)
        setCheck({ kind: 'ok', bytes: plain.byteLength, ms: performance.now() - t0 })
      } catch {
        // OperationError: the GCM tag did not match. this is the guarantee, not a failure of the demo
        setFlipped(byte)
        setCheck({ kind: 'rejected', byte, bit })
      }
    },
    [sealed],
  )

  return { text, setText, sealed, check, flipped, reseal, verify, maxChars: MAX_CHARS }
}
