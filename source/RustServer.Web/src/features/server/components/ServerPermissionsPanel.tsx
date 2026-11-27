import { useEffect, useId, useRef, useState } from 'react'

import { applyServerPermissions, getServerPermissions } from '../../../shared/api/control-client'
import type { ApplyPermissionsRequest, ApplyPermissionsResult, PermissionsPreview } from '../../../shared/api/control-types'
import { HttpError } from '../../../shared/api/request-json'
import { Badge } from '../../../shared/ui/Badge'
import serverStyles from '../ServerPage.module.css'
import styles from './ServerPermissionsPanel.module.css'

interface PermissionsApi {
  get: (signal?: AbortSignal) => Promise<PermissionsPreview>
  apply: (request: ApplyPermissionsRequest, signal?: AbortSignal) => Promise<ApplyPermissionsResult>
}

const controlApi: PermissionsApi = { get: getServerPermissions, apply: applyServerPermissions }

// Display vocabulary is separate from the backend's open string types.
const statusLabels: Record<string, string> = {
  inSync: 'In Sync', changesPending: 'Changes Pending', blocked: 'Blocked',
}
const roleLabels: Record<string, string> = { owner: 'Owner', moderator: 'Moderator' }
const actionLabels: Record<string, string> = { none: 'None', add: 'Add', remove: 'Remove', update: 'Update' }
const displayLabel = (labels: Record<string, string>, value: string) => Object.hasOwn(labels, value) ? labels[value] : value
const roleLabel = (role?: string | null) => role == null ? '—' : displayLabel(roleLabels, role)

function errorMessage(error: unknown, applying: boolean): string {
  const problem = error instanceof HttpError ? error.problemDetails : undefined
  const code = typeof problem?.code === 'string' ? problem.code : undefined
  const detail = problem?.detail || problem?.title || (error instanceof Error ? error.message : 'Request failed.')
  let guidance = applying
    ? 'Apply failed. The current state is unverified; Refresh before trying again.'
    : 'Permissions unavailable. Refresh to try again.'
  if (error instanceof HttpError && error.status === 409 && code === 'permissionsPreviewStale') {
    guidance = 'The permissions preview is out of date. Refresh to review the latest changes.'
  } else if (code === 'permissionsRconPartialFailure') {
    guidance = 'Permissions may have been partially applied. The current state is uncertain. Refresh to verify it before applying again.'
  }
  const validation = problem?.errors
  const messages = validation && typeof validation === 'object'
    ? Object.values(validation).flatMap(value => Array.isArray(value) ? value.filter(item => typeof item === 'string') : [])
    : []
  return [guidance, code ? `${code}: ${detail}` : detail, ...messages].join(' ')
}

/** Feature-local state; only Control owns the preview and permission mutation. */
export function ServerPermissionsPanel({ api = controlApi }: { api?: PermissionsApi }) {
  const headingId = useId()
  const [preview, setPreview] = useState<PermissionsPreview | null>(null)
  const [phase, setPhase] = useState<'loading' | 'applying' | 'idle'>('loading')
  const [error, setError] = useState<string | null>(null)
  const [result, setResult] = useState<ApplyPermissionsResult | null>(null)
  const active = useRef<AbortController | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    active.current = controller
    void api.get(controller.signal).then(data => {
      if (!controller.signal.aborted) setPreview(data)
    }).catch((failure: unknown) => {
      if (!controller.signal.aborted) setError(errorMessage(failure, false))
    }).finally(() => {
      if (!controller.signal.aborted) {
        active.current = null
        setPhase('idle')
      }
    })
    return () => {
      controller.abort()
      active.current?.abort()
      active.current = null
    }
  }, [api])

  const busy = phase !== 'idle'
  const unknownStatus = preview !== null && !Object.hasOwn(statusLabels, preview.status)
  const canApply = !error && !unknownStatus && preview?.status === 'changesPending' &&
    preview.issues.length === 0 && typeof preview.previewVersion === 'string' && preview.previewVersion.trim() !== ''
  const displayStatus = error || unknownStatus || !preview ? 'Unavailable' : statusLabels[preview.status]
  const counts = { add: 0, remove: 0, update: 0 }
  for (const entry of preview?.entries ?? []) {
    if (entry.action === 'add' || entry.action === 'remove' || entry.action === 'update') counts[entry.action]++
  }

  async function runAction() {
    if (active.current) return
    const apply = canApply && preview !== null
    const removals = preview?.entries.filter(entry => entry.action === 'remove' &&
      (entry.currentRole === 'owner' || entry.currentRole === 'moderator')) ?? []
    if (apply && removals.length > 0 && !window.confirm(
      `Remove Owner/Moderator access for ${removals.length} account(s)?\n${removals.map(entry => `${entry.userName ?? entry.userId ?? 'Rust-only user'} — ${entry.steamId64}`).join('\n')}`,
    )) return

    const controller = new AbortController()
    active.current = controller
    setError(null)
    setResult(null)
    setPhase(apply ? 'applying' : 'loading')
    let applying = apply
    try {
      if (apply) {
        const applied = await api.apply({ previewVersion: preview.previewVersion! }, controller.signal)
        if (controller.signal.aborted) return
        setResult(applied)
        applying = false
        setPhase('loading')
      }
      const fresh = await api.get(controller.signal)
      if (!controller.signal.aborted) setPreview(fresh)
    } catch (failure) {
      if (!controller.signal.aborted) setError(errorMessage(failure, applying))
    } finally {
      if (!controller.signal.aborted) {
        active.current = null
        setPhase('idle')
      }
    }
  }

  return (
    <section aria-labelledby={headingId} className={serverStyles.configurationPanel}>
      <header className={serverStyles.panelHeader}>
        <h2 id={headingId}>Server Permissions</h2>
        <Badge tone={busy ? 'neutral' : displayStatus === 'In Sync' ? 'success' : displayStatus === 'Unavailable' ? 'danger' : 'warning'}>
          {busy ? (phase === 'applying' ? 'Applying...' : 'Loading...') : displayStatus}
        </Badge>
      </header>
      <div className={serverStyles.panelBody} aria-busy={busy}>
        <p className={serverStyles.configurationIntro}>Auth Admin → Owner · Moderator → Moderator. Review changes before applying them to Rust.</p>
        {busy && <p role="status" className={styles.loading}><span aria-hidden="true" className={serverStyles.spinner} />{phase === 'applying' ? 'Applying permissions...' : 'Loading permissions...'}</p>}
        {preview && <p className={serverStyles.runtimeMuted}>Desired: {preview.desiredCount} · Current: {preview.currentCount} · Add: {counts.add} · Remove: {counts.remove} · Update: {counts.update}</p>}
        <div className={styles.tableScroll}>
          <table className={styles.table} aria-label="Server permissions">
            <thead><tr><th scope="col">User</th><th scope="col">SteamID64</th><th scope="col">Auth (desired)</th><th scope="col">Rust (current)</th><th scope="col">Action</th></tr></thead>
            <tbody>
              {(preview?.entries ?? []).map(entry => <tr key={entry.steamId64}>
                <td>{entry.userName ?? entry.userId ?? 'Rust-only user'}</td>
                <td className={styles.steamId}>{entry.steamId64}</td>
                <td>{roleLabel(entry.desiredRole)}</td><td>{roleLabel(entry.currentRole)}</td>
                <td>{displayLabel(actionLabels, entry.action)}</td>
              </tr>)}
              {!preview?.entries.length && <tr><td colSpan={5}>{preview ? 'No permission entries.' : 'No verified permissions loaded.'}</td></tr>}
            </tbody>
          </table>
        </div>
        {preview?.issues.length ? <div role="alert" className={serverStyles.runtimeWarning}>
          <strong>Permission issues</strong>
          <ul className={styles.issues}>{preview.issues.map((issue, index) => <li key={`${issue.code}-${issue.userId ?? index}`}>
            {issue.userName ?? issue.userId ?? 'Permissions'}: {issue.message} ({issue.code})
          </li>)}</ul>
        </div> : null}
        {unknownStatus && <p role="alert" className={serverStyles.runtimeWarning}>Unsupported permissions status: {preview?.status}. Refresh to verify the current state.</p>}
        {!busy && !error && preview?.status === 'changesPending' && !preview.previewVersion?.trim() && <p role="alert" className={serverStyles.runtimeWarning}>The preview has no valid version. Refresh before applying changes.</p>}
        {error && <p role="alert" className={serverStyles.runtimeWarning}>{error}</p>}
        {error && preview && <p className={serverStyles.runtimeMuted}>The table shows the last preview, not a verified current state.</p>}
        {result && <p role="status" className={styles.result}>Apply result — Added: {result.added} · Removed: {result.removed} · Updated: {result.updated} · Unchanged: {result.unchanged}</p>}
        <div className={serverStyles.configurationActions}>
          <button type="button" disabled={busy} onClick={() => { void runAction() }}>
            {busy ? (phase === 'applying' ? 'Applying...' : 'Loading...') : canApply ? 'Apply Changes' : 'Refresh'}
          </button>
        </div>
      </div>
    </section>
  )
}
