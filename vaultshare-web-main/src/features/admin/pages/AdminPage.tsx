import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import {
  Avatar,
  Button,
  Callout,
  PageHead,
  SearchBar,
  SectionMark,
  SkeletonRows,
  Tag,
  toast,
} from '@/components'
import {
  adminApi,
  useAdminOverview,
  useAdminSessions,
  useAdminUsers,
  useAdminVaults,
} from '@/api/admin'
import { errorMessage } from '@/api/client'
import type { UserStatus } from '@/api/types'
import { useCrumbs } from '@/hooks/useCrumbs'
import { useSession } from '@/store/session'
import { cx } from '@/utils/cx'
import { formatBytes, timeAgo } from '@/utils/format'
import { verifyChain } from '../auditChain'
import { ActivityChart } from '../components/ActivityChart'
import { KpiSparkCard } from '../components/KpiSparkCard'
import { StorageDonut } from '../components/StorageDonut'
import { UserActions } from '../components/UserActions'
import s from '@/features/settings/settings.module.css'
import styles from './AdminPage.module.css'

type SessionFilter = 'all' | 'active' | 'ended'

function plural(n: number, one: string, many = `${one}s`) {
  return `${n} ${n === 1 ? one : many}`
}

function statusBadge(status: UserStatus) {
  switch (status) {
    case 'active':
      return <Tag tone="accent">Active</Tag>
    case 'pendingKeys':
      return <Tag tone="warn">Pending keys</Tag>
    case 'pendingMfa':
      return <Tag tone="warn">Pending 2FA</Tag>
    case 'disabled':
      return <Tag tone="danger">Suspended</Tag>
  }
}

// figma 48 + live command center: full operational, login/session, vault metadata & account visibility.
// Plaintext file contents and blind-mode names remain end-to-end encrypted on client devices.
export default function AdminPage() {
  useCrumbs({ label: 'Admin', to: '/admin' }, 'Command center')
  const qc = useQueryClient()
  const me = useSession((st) => st.user)
  const isAdmin = me?.systemRole === 'admin'

  const [userSearch, setUserSearch] = useState('')
  const [sessionFilter, setSessionFilter] = useState<SessionFilter>('all')
  const [revokingId, setRevokingId] = useState<string | null>(null)

  const overview = useAdminOverview(isAdmin)
  const sessions = useAdminSessions(isAdmin)
  const vaults = useAdminVaults(isAdmin)
  const users = useAdminUsers(userSearch.trim(), isAdmin)

  const chain = useQuery({
    queryKey: ['admin', 'chain'],
    queryFn: async () => verifyChain(await adminApi.auditAll(), true),
    enabled: isAdmin,
  })

  if (!isAdmin) {
    return (
      <Callout tone="info" title="Administrators only">
        This page is for the organisation&apos;s administrators. Ask one if you need a member
        suspended or a role changed.
      </Callout>
    )
  }

  const o = overview.data
  const list = users.data?.items ?? []
  const allSessions = sessions.data ?? []
  const filteredSessions = allSessions.filter((item) =>
    sessionFilter === 'all' ? true : sessionFilter === 'active' ? item.active : !item.active,
  )
  const allVaults = vaults.data ?? []
  const mfaPct = o ? Math.round((o.security.mfaEnrolled / Math.max(1, o.accounts.total)) * 100) : 0

  async function handleRevokeSession(sessionId: string, label: string) {
    setRevokingId(sessionId)
    try {
      await adminApi.revokeSession(sessionId)
      toast(`Ended session for ${label}.`, 'ok')
      await Promise.all([
        qc.invalidateQueries({ queryKey: ['admin'] }),
        qc.invalidateQueries({ queryKey: ['audit'] }),
      ])
    } catch (err) {
      toast(errorMessage(err), 'danger')
    } finally {
      setRevokingId(null)
    }
  }

  function handleRefreshAll() {
    qc.invalidateQueries({ queryKey: ['admin'] })
    toast('Refreshed organisation telemetry.', 'ok')
  }

  return (
    <>
      <PageHead
        title="Admin dashboard"
        meta={
          o
            ? `${o.accounts.total} accounts  ·  ${o.sessions?.active ?? 0} active sessions  ·  ${o.vaults?.total ?? allVaults.length} vaults  ·  ${formatBytes(o.storage.usedBytes)} stored`
            : ' '
        }
        actions={
          <div className={styles.headActions}>
            <Button variant="ghost" icon="restore" onClick={handleRefreshAll}>
              Refresh
            </Button>
            <Button variant="ghost" icon="list" to="/audit">
              Activity log
            </Button>
          </div>
        }
      />

      {/* privacy boundary: full operational visibility without ever seeing file contents */}
      <dl className={styles.boundary} aria-label="What this page can and cannot see">
        <div className={styles.sees}>
          <dt>
            <span className={styles.dotVisible} aria-hidden />
            What admins can see
          </dt>
          <dd>Accounts · sessions · devices · vault stats · storage used · activity log</dd>
        </div>
        <div className={styles.blind}>
          <dt>
            <span className={styles.dotBlind} aria-hidden />
            Always private (encrypted)
          </dt>
          <dd>File contents · file names · passwords · recovery words</dd>
        </div>
      </dl>

      {overview.isPending && <SkeletonRows rows={4} />}

      {o && (() => {
        const logins = o.activity.map((d) => d.logins ?? 0)
        const uploads = o.activity.map((d) => d.uploads ?? 0)
        const downloads = o.activity.map((d) => d.downloads ?? 0)
        const shares = o.activity.map((d) => d.shares ?? 0)
        const totalOps = o.activity.map(
          (d) => (d.logins ?? 0) + (d.uploads ?? 0) + (d.downloads ?? 0) + (d.shares ?? 0),
        )
        const sum = (xs: number[]) => xs.reduce((a, b) => a + b, 0)
        const activeSessions = o.sessions?.active ?? allSessions.filter((x) => x.active).length
        const shareCount = (o.vaults?.activeShares ?? 0) + (o.vaults?.activeLinks ?? 0)
        const pendingCount = o.security.pendingKeyExchanges.length

        return (
          <div className={styles.kpiGroups}>
            <section className={styles.kpiGroup}>
              <h2 className={styles.groupTitle}>People &amp; sessions</h2>
              <div className={styles.kpiGrid}>
                <KpiSparkCard
                  icon="users"
                  label="Active accounts"
                  value={o.accounts.total}
                  sub={
                    o.accounts.pendingKeys > 0
                      ? `${o.accounts.active} active · ${o.accounts.pendingKeys} setting up`
                      : `${o.accounts.active} active · ${o.accounts.disabled} suspended`
                  }
                  series={totalOps}
                  tone="brand"
                  trend={o.accounts.active > 0 ? 'up' : 'steady'}
                />
                <KpiSparkCard
                  icon="clock"
                  label="Active sessions"
                  value={activeSessions}
                  sub={`${plural(sum(logins), 'sign-in')} · ${o.sessions?.uniqueLoggedInUsers ?? 0} online`}
                  series={logins}
                  tone="sky"
                  trend={sum(logins) > 0 ? 'up' : 'steady'}
                />
                <KpiSparkCard
                  icon="shield"
                  label="2FA enabled"
                  value={`${mfaPct}%`}
                  sub={`${o.security.mfaEnrolled} of ${o.accounts.total} protected`}
                  series={o.activity.map(() => mfaPct)}
                  tone={mfaPct === 100 ? 'accent' : 'warn'}
                  trend={mfaPct === 100 ? 'up' : 'alert'}
                />
                <KpiSparkCard
                  icon="lock"
                  label="Failed sign-ins (7d)"
                  value={o.security.failedSignIns7d}
                  sub={
                    o.security.failedSignIns7d > 0
                      ? `${o.security.failedSignIns7d} failed attempts (7d)`
                      : 'No failed sign-ins (7d)'
                  }
                  series={
                    o.security.failedSignIns7d > 0
                      ? [0, 0, 1, 0, o.security.failedSignIns7d]
                      : [0, 0, 0, 0, 0]
                  }
                  tone={o.security.failedSignIns7d > 0 ? 'warn' : 'neutral'}
                  trend={o.security.failedSignIns7d > 0 ? 'alert' : 'steady'}
                />
              </div>
            </section>

            <section className={styles.kpiGroup}>
              <h2 className={styles.groupTitle}>Vaults, sharing &amp; security</h2>
              <div className={styles.kpiGrid}>
                <KpiSparkCard
                  icon="folder"
                  label="Vaults & files"
                  value={o.vaults?.total ?? allVaults.length}
                  sub={`${plural(o.vaults?.activeFiles ?? 0, 'file')} · ${plural(sum(uploads), 'upload')}`}
                  series={uploads}
                  tone="violet"
                  trend={sum(uploads) > 0 ? 'up' : 'steady'}
                />
                <KpiSparkCard
                  icon="share"
                  label="Active shares"
                  value={shareCount}
                  sub={`${o.vaults?.activeShares ?? 0} direct · ${plural(o.vaults?.activeLinks ?? 0, 'link')} · ${sum(shares)} new`}
                  series={shares}
                  tone="brass"
                  trend={sum(shares) > 0 ? 'up' : 'steady'}
                />
                <KpiSparkCard
                  icon="key"
                  label="Pending invites"
                  value={pendingCount}
                  sub={
                    o.security.pendingKeyExchanges[0]
                      ? `${o.security.pendingKeyExchanges[0].displayName} · ${o.security.pendingKeyExchanges[0].vaultName}`
                      : 'No members waiting'
                  }
                  series={pendingCount > 0 ? [0, 1, pendingCount] : [0, 0, 0]}
                  tone={pendingCount > 0 ? 'warn' : 'neutral'}
                  trend={pendingCount > 0 ? 'alert' : 'steady'}
                />
                <KpiSparkCard
                  icon="list"
                  label="Log integrity"
                  value={chain.isPending ? '…' : chain.data?.ok ? 'Verified' : 'Broken'}
                  sub={
                    chain.data?.ok
                      ? `${chain.data.checked} entries verified`
                      : chain.data
                        ? `Issue at entry #${chain.data.brokenAt}`
                        : 'Checking log entries…'
                  }
                  series={chain.data?.ok ? downloads.map((v, i) => v + i * 0.4 + 1) : [4, 4, 4, 1, 0]}
                  tone={chain.data ? (chain.data.ok ? 'accent' : 'danger') : 'neutral'}
                  trend={chain.data ? (chain.data.ok ? 'up' : 'alert') : 'steady'}
                />
              </div>
            </section>
          </div>
        )
      })()}

      {o && (
        <>
          <div className={styles.split}>
            <section className={s.section}>
              <SectionMark num="01">Activity · last 14 days</SectionMark>
              <ActivityChart days={o.activity} />
            </section>
            <section className={s.section}>
              <SectionMark num="02">Storage by vault</SectionMark>
              <StorageDonut
                vaults={allVaults}
                usedBytes={o.storage.usedBytes}
                quotaBytes={o.storage.quotaBytes}
              />
            </section>
          </div>

          <section className={cx(s.section, styles.policyCard)}>
            <SectionMark num="03">Policy &amp; system health</SectionMark>
            <dl className={styles.policyGrid}>
              <div>
                <dt>Two-factor auth</dt>
                <dd>{o.policy.mfaRequired ? 'Required for everyone' : 'Optional'}</dd>
              </div>
              <div>
                <dt>Auto-lock after</dt>
                <dd>{o.policy.idleLockMinutes} minutes</dd>
              </div>
              <div>
                <dt>Trash retention</dt>
                <dd>{o.policy.trashRetentionDays} days</dd>
              </div>
              <div>
                <dt>Max share link expiry</dt>
                <dd>{o.policy.linkMaxDays} days</dd>
              </div>
              <div>
                <dt>System status</dt>
                <dd className={styles.healthPills}>
                  <span className={styles.healthDot} aria-hidden />
                  API {o.health.api} · DB {o.health.database} · Storage {o.health.storage}
                </dd>
              </div>
            </dl>
          </section>
        </>
      )}

      <section className={cx(s.section, styles.block)}>
        <div className={cx(s.sectionHead, styles.toolbarHead)}>
          <div className={styles.sectionTitleStack}>
            <SectionMark num="04">Logged-in users &amp; sessions</SectionMark>
            <p className={styles.sectionDesc}>
              Every authenticated browser session across the organisation — revoke any session immediately.
            </p>
          </div>
          <div className={styles.filterPills} role="group" aria-label="Filter sessions">
            {(['all', 'active', 'ended'] as SessionFilter[]).map((mode) => (
              <button
                key={mode}
                type="button"
                onClick={() => setSessionFilter(mode)}
                className={cx(styles.pill, sessionFilter === mode && styles.pillActive)}
              >
                {mode === 'all'
                  ? `All (${allSessions.length})`
                  : mode === 'active'
                    ? `Active (${allSessions.filter((x) => x.active).length})`
                    : `Ended (${allSessions.filter((x) => !x.active).length})`}
              </button>
            ))}
          </div>
        </div>

        {sessions.isPending ? (
          <SkeletonRows rows={3} />
        ) : filteredSessions.length === 0 ? (
          <p className={s.note}>No matching sign-in sessions recorded yet.</p>
        ) : (
          <div className={styles.tableWrap}>
            <div role="table" aria-label="Logged-in sessions" className="stack-rows">
              <div role="row" className={cx(styles.sessionRow, styles.head)}>
                <span role="columnheader">User</span>
                <span role="columnheader">Device &amp; browser</span>
                <span role="columnheader">IP</span>
                <span role="columnheader">Status</span>
                <span role="columnheader">Signed in</span>
                <span role="columnheader">Last active</span>
                <span role="columnheader">
                  <span className="sr-only">Action</span>
                </span>
              </div>
              {filteredSessions.map((sess) => (
                <div key={sess.id} role="row" className={styles.sessionRow}>
                  <span role="cell" className={styles.person}>
                    <Avatar name={sess.displayName} size={28} />
                    <span className={styles.personMeta}>
                      <span className={styles.personTitle}>
                        {sess.displayName}
                        {sess.systemRole === 'admin' && <Tag tone="neutral">Admin</Tag>}
                        {sess.systemRole === 'auditor' && <Tag tone="neutral">Auditor</Tag>}
                      </span>
                      <span className={styles.subText}>{sess.email}</span>
                    </span>
                  </span>
                  <span role="cell" className={styles.deviceCell}>
                    <span>{sess.device}</span>
                    <span className={styles.badges}>
                      {sess.mfaSatisfied ? (
                        <Tag tone="neutral">2FA</Tag>
                      ) : (
                        <Tag tone="warn">Onboarding</Tag>
                      )}
                      {sess.trusted && <Tag tone="neutral">Remembered</Tag>}
                    </span>
                  </span>
                  <span role="cell" className={styles.mono}>
                    {sess.ipMasked}
                  </span>
                  <span role="cell">
                    {sess.current ? (
                      <Tag tone="solid">This tab</Tag>
                    ) : sess.active ? (
                      <Tag tone="accent">Active</Tag>
                    ) : (
                      <Tag tone="neutral">Ended</Tag>
                    )}
                  </span>
                  <span role="cell" className={styles.cellNum}>
                    {timeAgo(sess.createdAt)}
                  </span>
                  <span role="cell" className={styles.cellNum}>
                    {timeAgo(sess.lastActiveAt)}
                  </span>
                  <span role="cell" className={styles.actions}>
                    {sess.active && !sess.current && (
                      <Button
                        variant="ghost"
                        size="sm"
                        loading={revokingId === sess.id}
                        onClick={() => handleRevokeSession(sess.id, sess.displayName)}
                      >
                        Revoke
                      </Button>
                    )}
                  </span>
                </div>
              ))}
            </div>
          </div>
        )}
      </section>

      <section className={cx(s.section, styles.block)}>
        <div className={cx(s.sectionHead, styles.toolbarHead)}>
          <div className={styles.sectionTitleStack}>
            <SectionMark num="05">Organisation vaults</SectionMark>
            <p className={styles.sectionDesc}>
              File contents and names stay encrypted. You see sizes and counts only.
            </p>
          </div>
        </div>

        {vaults.isPending ? (
          <SkeletonRows rows={2} />
        ) : allVaults.length === 0 ? (
          <p className={s.note}>No vaults have been created in this organisation yet.</p>
        ) : (
          <div className={styles.tableWrap}>
            <div role="table" aria-label="Organisation vaults" className="stack-rows">
              <div role="row" className={cx(styles.vaultRow, styles.head)}>
                <span role="columnheader">Vault</span>
                <span role="columnheader">Owner</span>
                <span role="columnheader">Members</span>
                <span role="columnheader">Files</span>
                <span role="columnheader">Size</span>
                <span role="columnheader">Created</span>
              </div>
              {allVaults.map((v) => (
                <div key={v.id} role="row" className={styles.vaultRow}>
                  <span role="cell" className={styles.personMeta}>
                    <span className={styles.personTitle}>{v.name}</span>
                    {v.description && <span className={styles.subText}>{v.description}</span>}
                  </span>
                  <span role="cell" className={styles.personMeta}>
                    <span className={styles.ownerName}>{v.ownerName}</span>
                    <span className={styles.subText}>{v.ownerEmail}</span>
                  </span>
                  <span role="cell" className={styles.cellNum}>
                    {v.memberCount} active
                    {v.pendingMemberCount > 0 ? ` · ${v.pendingMemberCount} pending` : ''}
                  </span>
                  <span role="cell" className={styles.personMeta}>
                    <span className={styles.cellNum}>
                      {plural(v.activeFileCount, 'file')} · {v.versionCount} ver
                    </span>
                    {v.trashedFileCount > 0 && (
                      <span className={styles.subText}>{v.trashedFileCount} in trash</span>
                    )}
                  </span>
                  <span role="cell" className={styles.cellNumStrong}>
                    {formatBytes(v.ciphertextBytes)}
                  </span>
                  <span role="cell" className={styles.cellNum}>
                    {timeAgo(v.createdAt)}
                  </span>
                </div>
              ))}
            </div>
          </div>
        )}
      </section>

      <section className={cx(s.section, styles.block)}>
        <div className={cx(s.sectionHead, styles.toolbarHead)}>
          <div className={styles.sectionTitleStack}>
            <SectionMark num="06">All accounts</SectionMark>
            <p className={styles.sectionDesc}>
              Manage roles or suspend members. Admins can never view private files.
            </p>
          </div>
          <SearchBar
            shortcut={false}
            label="Search accounts by name or email"
            placeholder="Filter by name or email…"
            value={userSearch}
            onChange={(e) => setUserSearch(e.target.value)}
            className={styles.searchBox}
          />
        </div>

        <div className={styles.tableWrap}>
          <div role="table" aria-label="Members" className="stack-rows with-menu">
            <div role="row" className={cx(styles.row, styles.head)}>
              <span role="columnheader">Account</span>
              <span role="columnheader">Status</span>
              <span role="columnheader">Role</span>
              <span role="columnheader">Key</span>
              <span role="columnheader">2FA</span>
              <span role="columnheader">Sessions</span>
              <span role="columnheader">Storage</span>
              <span role="columnheader">Last active</span>
              <span role="columnheader">
                <span className="sr-only">Actions</span>
              </span>
            </div>
            {list.map((u) => {
              const matched = allSessions.filter(
                (item) => item.email.toLowerCase() === u.email.toLowerCase(),
              )
              const liveCount =
                (u.activeSessions ?? 0) > 0
                  ? u.activeSessions!
                  : matched.filter((item) => item.active).length
              const totalCount = (u.loginCount ?? 0) > 0 ? u.loginCount! : matched.length

              return (
                <div key={u.id} role="row" className={styles.row}>
                  <span role="cell" className={styles.person}>
                    <Avatar name={u.displayName} size={28} />
                    <span className={styles.personMeta}>
                      <span className={styles.personTitle}>{u.displayName}</span>
                      <span className={styles.subText}>{u.email}</span>
                    </span>
                  </span>
                  <span role="cell">{statusBadge(u.status)}</span>
                  <span role="cell">
                    {u.systemRole === 'admin' ? (
                      <Tag tone="accent">Admin</Tag>
                    ) : u.systemRole === 'auditor' ? (
                      <Tag tone="neutral">Auditor</Tag>
                    ) : (
                      <Tag tone="neutral">Member</Tag>
                    )}
                  </span>
                  <span role="cell" className={styles.mono}>
                    {u.fingerprint ? `${u.fingerprint.slice(0, 9)}…` : 'not set'}
                  </span>
                  <span role="cell" className={cx(styles.cellNum, u.mfa.length ? s.ok : s.warn)}>
                    {u.mfa.length
                      ? u.mfa.map((m) => (m === 'totp' ? 'App' : 'Key')).join(' + ')
                      : 'Not set'}
                  </span>
                  <span role="cell" className={styles.cellNum}>
                    {liveCount} live · {totalCount} total
                  </span>
                  <span role="cell" className={styles.cellNumStrong}>
                    {formatBytes(u.storageBytes)}
                  </span>
                  <span role="cell" className={styles.cellNum}>
                    {u.lastActiveAt ? timeAgo(u.lastActiveAt) : 'Never'}
                  </span>
                  <span role="cell" className={styles.actions}>
                    {u.id !== me?.id && (
                      <UserActions
                        userId={u.id}
                        name={u.displayName}
                        status={u.status}
                        systemRole={u.systemRole}
                      />
                    )}
                  </span>
                </div>
              )
            })}
          </div>
        </div>
      </section>
    </>
  )
}
