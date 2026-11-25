import { useRef } from 'react'
import { Button, Icon, SectionMark, Tag, VaultEmblem3D, type IconName } from '@/components'
import { useDocumentTitle } from '@/hooks/useCrumbs'
import { useReveals } from '@/motion/motion'
import { cx } from '@/utils/cx'
import { HexGrid } from '../landing/HexGrid'
import { fmtMs, hex, useLiveCipher, type Sealed } from '../landing/useLiveCipher'
import styles from './LandingPage.module.css'

const ZONES: {
  code: string
  trust: 'trusted' | 'untrusted' | 'verifiable'
  trustLabel: string
  icon: IconName
  title: string
  detail: string
  spec: string
}[] = [
  {
    code: 'C1',
    trust: 'trusted',
    trustLabel: 'Trusted · Browser RAM',
    icon: 'key',
    title: 'Local key derivation & sealing',
    detail:
      'Your password derives the wrap key via Argon2id and seals every 4 MiB chunk with AES-256-GCM before upload.',
    spec: 'Argon2id 64 MiB · WebCrypto',
  },
  {
    code: 'C2',
    trust: 'untrusted',
    trustLabel: 'Untrusted · Server & Storage',
    icon: 'lock',
    title: 'Blind ciphertext storage',
    detail:
      'Object storage holds only encrypted blobs, IVs, auth tags, and encrypted filenames — zero plaintext keys.',
    spec: 'AES-256-GCM · No KMS escrow',
  },
  {
    code: 'C3',
    trust: 'trusted',
    trustLabel: 'Trusted · Recipient Tab',
    icon: 'users',
    title: 'Per-recipient key unwrap',
    detail:
      'Sharing wraps the data key to each collaborator’s RSA-4096 public key or a URL #fragment key.',
    spec: 'RSA-OAEP-4096 · #k= fragment',
  },
  {
    code: 'C4',
    trust: 'verifiable',
    trustLabel: 'Verifiable · Append-only',
    icon: 'shield',
    title: 'Tamper-evident audit chain',
    detail:
      'Every upload, share, revoke, and admin action links to the previous SHA-256 digest so edits fracture visibly.',
    spec: 'SHA-256 prev → hash chain',
  },
]

const MOMENTS = [
  {
    title: 'Key ceremony',
    zone: 'C1 · Browser RAM',
    text: 'On sign-up your browser generates an RSA-4096 pair. The private half is wrapped with a key derived from your password through Argon2id and only then stored. Twelve recovery words are shown once.',
    facts: ['RSA-4096-OAEP', 'Argon2id m=64 MiB', '12-word BIP-39 kit'],
  },
  {
    title: 'Upload',
    zone: 'C1 → C2 Chunks',
    text: 'Each file gets a fresh AES-256-GCM data key and is encrypted in 4 MiB chunks before the first byte is sent. The data key is wrapped to your public key. File names are metadata, so they are encrypted too.',
    facts: ['AES-256-GCM + AAD', '4 MiB streaming chunks', 'Encrypted filenames'],
  },
  {
    title: 'Share',
    zone: 'C2 Wrap · C4 Audit',
    text: 'Granting access re-wraps that one data key to the recipient’s public key. Revoking deletes their copy. The plaintext key never exists outside a browser, so there is nothing for us to hand over.',
    facts: ['Per-recipient wrap', 'RBAC + expiry + #fragment', 'SHA-256 hash-chained audit'],
  },
]

const COMPARE = [
  [
    'Who holds the decryption key',
    'The vendor, in a KMS',
    'Your browser, derived from your password',
  ],
  ['What a subpoena can compel', 'Readable files', 'Ciphertext and a key nobody has'],
  ['What a breached database exposes', 'Everything, once', 'Random bytes and wrapped key blobs'],
  ['What a rogue admin can read', 'Anything, silently', 'Nothing, and the attempt is chained'],
  ['What happens when you revoke', 'A permission flag flips', 'Their wrapped key copy is deleted'],
]

export default function LandingPage() {
  useDocumentTitle('Zero-knowledge file collaboration')
  const page = useRef<HTMLDivElement>(null)
  useReveals(page)

  const live = useLiveCipher()
  const s = live.sealed

  return (
    <div ref={page} className={styles.page}>
      <section className={styles.hero}>
        <div className={styles.heroText}>
          <p className={styles.kicker}>Zero-knowledge file collaboration</p>
          <h1 className={styles.display}>
            Files leave your browser already unreadable.
          </h1>
          <p className={styles.lead}>
            VaultShare encrypts every file inside the browser tab before a single byte crosses the
            network. The server stores ciphertext, per-recipient wrapped keys, and an append-only
            SHA-256 audit chain — never your keys or plaintext.
          </p>
          <div className={styles.cta}>
            <Button to="/signup" size="lg">
              Create an account
            </Button>
            <Button to="/signin" size="lg" variant="ghost">
              Sign in to vault
            </Button>
          </div>

          <dl className={styles.metrics} aria-label="Cryptographic architecture guarantees">
            <div>
              <dt>AES-256-GCM</dt>
              <dd>Per-file browser encryption</dd>
            </div>
            <div>
              <dt>RSA-4096-OAEP</dt>
              <dd>Per-recipient key wrapping</dd>
            </div>
            <div>
              <dt>Argon2id · 64 MiB</dt>
              <dd>Zero server key escrow</dd>
            </div>
          </dl>
        </div>

        <div className={styles.heroVisual}>
          <VaultEmblem3D
            mode={live.check.kind === 'ok' ? 'verified' : 'idle'}
            size="lg"
            className={styles.heroEmblem}
            label="VaultShare three-dimensional zero-knowledge cryptographic shield"
          />

          <a href="#difference" className={styles.liveRibbon}>
            <div className={styles.ribbonRow}>
              <span className={styles.ribbonLive}>
                <span className={styles.ribbonDot} aria-hidden />
                LIVE WEBCRYPTO
              </span>
              <span className={styles.ribbonEndpoint}>POST /api/v1/uploads/…/commit</span>
              <span className={styles.ribbonTime}>{s ? `SEALED · ${fmtMs(s.ms)}` : 'SEALING…'}</span>
            </div>
            <div className={styles.ribbonMeta}>
              <span>{s ? `${s.ct.length} B ciphertext` : '…'}</span>
              <span>iv {s ? `${hex(s.iv).slice(0, 12)}…` : '…'}</span>
              <span className={styles.ribbonKey}>key: absent</span>
              <span className={styles.ribbonCta}>Inspect live lab ↓</span>
            </div>
          </a>
        </div>
      </section>

      <section id="architecture" className={styles.section}>
        <div className={styles.sectionTop}>
          <SectionMark num="01">Trust architecture</SectionMark>
          <h2 className={styles.h2} data-reveal>
            Four trust zones. Zero server-side decryption.
          </h2>
          <p className={styles.sub} data-reveal data-reveal-delay="60">
            Every capability in VaultShare sits inside an explicit cryptographic boundary so teams
            and reviewers can verify immediately what stays on the device versus what the server
            holds.
          </p>
        </div>

        <ol className={styles.zoneGrid} data-reveal data-reveal-delay="100">
          {ZONES.map((z) => (
            <li key={z.code} className={cx(styles.zoneCard, styles[`zone_${z.trust}`])}>
              <div className={styles.zoneHead}>
                <span className={styles.zoneCode}>{z.code}</span>
                <span className={styles.zonePill}>{z.trustLabel}</span>
              </div>
              <div className={styles.zoneTitleRow}>
                <Icon name={z.icon} size={17} className={styles.zoneIcon} />
                <h3>{z.title}</h3>
              </div>
              <p className={styles.zoneDetail}>{z.detail}</p>
              <span className={styles.zoneSpec}>{z.spec}</span>
            </li>
          ))}
        </ol>
      </section>

      <section id="difference" className={styles.section}>
        <SectionMark num="02">Live cryptographic membrane</SectionMark>
        <h2 className={styles.h2} data-reveal>
          You see a contract. <span className={styles.mutedEm}>The server sees noise.</span>
        </h2>
        <p className={styles.sub} data-reveal data-reveal-delay="60">
          This is real WebCrypto running in your tab. Edit the clause below to re-seal it live with
          AES-256-GCM on every keystroke — the slate on the right is byte-for-byte what crosses the
          wire.
        </p>

        <div className={styles.membraneGrid} data-reveal data-reveal-delay="100">
          <div className={styles.paper}>
            <div className={styles.panelHead}>
              <span className={styles.panelLabel}>C1 · in your browser</span>
              <Tag tone="accent">Decrypted locally</Tag>
            </div>
            <p className={styles.panelTitle}>contract-northgate-2026.pdf</p>
            <label className={styles.clauseLabel} htmlFor="live-clause">
              Clause 7.2 — editable live plaintext
            </label>
            <textarea
              id="live-clause"
              className={styles.clause}
              value={live.text}
              spellCheck={false}
              rows={5}
              maxLength={live.maxChars}
              onChange={(e) => live.setText(e.target.value)}
            />
            <p className={styles.counter}>
              {s ? `${s.plainBytes} bytes of plaintext · exists in this tab's memory only` : ' '}
            </p>
          </div>

          <Membrane sealed={s} />

          <div className={styles.ink}>
            <div className={styles.panelHead}>
              <span className={styles.panelLabel}>C2 · on our disks</span>
              <span className={styles.darkTag}>INDISTINGUISHABLE FROM RANDOM</span>
            </div>
            <p className={styles.panelTitle}>obj_8Kq2f1a7c3</p>
            <HexGrid bytes={s?.ct ?? null} rows={7} cols={6} flipped={live.flipped} />
            <dl className={styles.inkMeta}>
              <dt>iv</dt>
              <dd>{s ? hex(s.iv) : '…'}</dd>
              <dt>tag</dt>
              <dd>{s ? hex(s.tag) : '…'}</dd>
            </dl>
            <div className={styles.inkActions}>
              <button type="button" className={styles.inkBtn} onClick={live.reseal} disabled={!s}>
                Seal again
              </button>
              <button
                type="button"
                className={styles.inkBtn}
                onClick={() => void live.verify(false)}
                disabled={!s}
              >
                Open with the key
              </button>
              <button
                type="button"
                className={cx(styles.inkBtn, styles.inkBtnDanger)}
                onClick={() => void live.verify(true)}
                disabled={!s}
              >
                Flip one bit
              </button>
            </div>
            <p
              className={cx(
                styles.verdict,
                live.check.kind === 'ok' && styles.verdictOk,
                live.check.kind === 'rejected' && styles.verdictBad,
              )}
              role="status"
            >
              {live.check.kind === 'ok' &&
                `Authentic. ${live.check.bytes} bytes back to plaintext in ${fmtMs(live.check.ms)}, with the key that never left the tab.`}
              {live.check.kind === 'rejected' &&
                `Refused. Bit ${live.check.bit} of byte ${live.check.byte} was flipped; the GCM tag no longer matches, so not one byte was decrypted.`}
              {live.check.kind === 'unsupported' &&
                'This browser does not expose WebCrypto here, so the live demo is off. VaultShare itself needs it too.'}
              {live.check.kind === 'idle' &&
                (s
                  ? `Sealed ${s.n} ${s.n === 1 ? 'time' : 'times'} in this tab. Each seal draws a fresh 96-bit IV, so identical text never repeats.`
                  : 'Generating a key in this tab…')}
            </p>
          </div>
        </div>
        <p className={styles.caption}>
          Same text, same millisecond. The key that turns the right slate back into the left page
          was created by your browser and marked non-extractable; reloading discards it forever.
        </p>
      </section>

      <section id="how" className={styles.section}>
        <SectionMark num="03">How it works</SectionMark>
        <h2 className={styles.h2} data-reveal>
          Three moments where most products leak.
        </h2>
        <ol className={styles.moments}>
          {MOMENTS.map((m, i) => (
            <li
              key={m.title}
              className={styles.moment}
              data-reveal
              data-reveal-delay={String(i * 80)}
            >
              <div className={styles.momentTop}>
                <span className={styles.momentNum}>{String(i + 1).padStart(2, '0')}</span>
                <span className={styles.momentWhere}>{m.zone}</span>
              </div>
              <h3>{m.title}</h3>
              <p>{m.text}</p>
              <ul>
                {m.facts.map((f) => (
                  <li key={f}>{f}</li>
                ))}
              </ul>
            </li>
          ))}
        </ol>
      </section>

      <section id="compare" className={styles.section}>
        <SectionMark num="04">Against the usual claim</SectionMark>
        <h2 className={styles.h2} data-reveal>
          “Encrypted at rest” is not encrypted from us.
        </h2>
        <div className={styles.tableFrame} data-reveal data-reveal-delay="60">
          <table className={styles.compare}>
            <thead>
              <tr>
                <th scope="col">
                  <span className="sr-only">Question</span>
                </th>
                <th scope="col" className={styles.them}>
                  Typical cloud storage
                </th>
                <th scope="col" className={styles.us}>
                  VaultShare
                </th>
              </tr>
            </thead>
            <tbody>
              {COMPARE.map(([q, them, us]) => (
                <tr key={q}>
                  <th scope="row">{q}</th>
                  <td className={styles.them}>{them}</td>
                  <td className={styles.usCell}>{us}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>

      <section className={styles.band} data-reveal>
        <div className={styles.bandCopy}>
          <span className={styles.bandEyebrow}>Zero-knowledge by construction</span>
          <h2 className={styles.bandTitle}>
            Stop asking your vendor to be trustworthy.
          </h2>
          <p className={styles.bandText}>
            Make it mathematically incapable of reading your files — while keeping full
            administrative visibility and a tamper-evident SHA-256 audit chain.
          </p>
          <div className={styles.bandActions}>
            <Button to="/signup" size="lg">
              Create an account
            </Button>
            <Button to="/signin" size="lg" variant="ghost">
              Sign in
            </Button>
          </div>
        </div>
        <div className={styles.bandChamber} aria-hidden>
          <VaultEmblem3D mode="verified" size="md" />
        </div>
      </section>
    </div>
  )
}

function Membrane({ sealed }: { sealed: Sealed | null }) {
  return (
    <div className={styles.membrane}>
      <span className={styles.membraneLine} aria-hidden />
      {sealed && <span key={sealed.n} className={styles.packet} aria-hidden />}
      <p className={styles.membraneTitle}>TLS → /api/v1</p>
      <ul className={styles.crossing} aria-label="What crosses to the server">
        <li className={styles.yes}>ciphertext</li>
        <li className={styles.yes}>iv</li>
        <li className={styles.yes}>tag</li>
        <li className={styles.no}>
          key <span className="sr-only">(never sent)</span>
        </li>
        <li className={styles.no}>
          plaintext <span className="sr-only">(never sent)</span>
        </li>
      </ul>
    </div>
  )
}
