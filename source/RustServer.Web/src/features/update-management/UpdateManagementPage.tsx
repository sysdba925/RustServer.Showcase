import { useCallback, useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { HttpError } from '../../shared/api/request-json'
import { getApplyState, getApplyTask, getRelease, listReleases, queueApply, resetApply } from './api'
import { getManualUpdateState } from './manual-update-api'
import { hasUnfinishedManualProgress } from './manual-update-presentation'
import type { ApplyTask, ReleaseMode, ReleasePackage, ReleaseSession, ReleaseSummary } from './api'
import { applyStatus, operationFinished, stageProgress, stages, stepState } from './release-apply-presentation'
import styles from './UpdateManagementPage.module.css'
import { ManualUpdatePanel } from './ManualUpdatePanel'

type Tab = 'Manual Update' | 'Release Apply' | 'Direct Update'
const errorText = (e: unknown) => e instanceof HttpError
  ? [e.problemDetails?.title, e.problemDetails?.detail, e.message].filter(Boolean).join('\n')
  : e instanceof Error ? e.message : String(e)

export function UpdateManagementPage() {
  const navigate = useNavigate()
  const [tab, setTab] = useState<Tab>('Release Apply')
  const [list, setList] = useState<ReleaseSummary[]>([])
  const [selected, setSelected] = useState('')
  const [release, setRelease] = useState<ReleasePackage | null>(null)
  const [session, setSession] = useState<ReleaseSession | null>(null)
  const [task, setTask] = useState<ApplyTask | null>(null)
  const [operationId, setOperationId] = useState<string | null>(null)
  const [expectedAttemptId, setExpectedAttemptId] = useState<string | null>(null)
  const [mode, setMode] = useState<ReleaseMode>('normal')
  const [busy, setBusy] = useState(false)
  const [loadingReleases, setLoadingReleases] = useState(false)
  const [manualBusy, setManualBusy] = useState(false)
  const onManualBusyChange = useCallback((busy: boolean) => setManualBusy(busy), [])
  const [checkingManual, setCheckingManual] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [confirm, setConfirm] = useState<'exit' | 'reset' | 'replace' | 'manual-progress' | null>(null)
  const [info, setInfo] = useState('Load Releases to begin.')
  const [completedAttemptId, setCompletedAttemptId] = useState<string | null>(null)
  const [acknowledgedAttemptId, setAcknowledgedAttemptId] = useState<string | null>(null)

  const refresh = useCallback(async () => {
    const value = await getApplyState()
    setSession(value)
    return value
  }, [])

  useEffect(() => { void refresh().catch(e => setError(errorText(e))) }, [refresh])

  useEffect(() => {
    if (!selected) { setRelease(null); return }
    let disposed = false
    setRelease(null)
    void getRelease(selected).then(value => { if (!disposed) setRelease(value) })
      .catch(e => { if (!disposed) setError(errorText(e)) })
    return () => { disposed = true }
  }, [selected])

  useEffect(() => {
    if (!operationId) return
    let disposed = false
    let timer: number | undefined

    const poll = async () => {
      try {
        const next = await getApplyTask(operationId)
        if (disposed) return
        setTask(next)
        const snapshot = await refresh()
        if (disposed) return

        if (operationFinished(next)) {
          setOperationId(null)
          setBusy(false)
          if (next.status === 'succeeded') {
            if (snapshot?.stage === 'completed' && snapshot.id === next.attemptId) {
              setCompletedAttemptId(snapshot.id)
              setInfo('Release Apply operation succeeded.')
            } else {
              setInfo('Stage completed. Continue with the next step.')
            }
          } else {
            setInfo('Release Apply operation failed.')
          }
          if (next.error) setError(next.error)
          return
        }
      } catch (e) {
        // A transient read failure is not an operation failure: retry without clearing the task.
        if (!disposed) setError(errorText(e))
      }
      if (!disposed) timer = window.setTimeout(() => void poll(), 2000)
    }

    void poll()
    return () => { disposed = true; window.clearTimeout(timer) }
  }, [operationId, refresh])

  const load = async () => {
    setLoadingReleases(true); setError(null)
    try {
      const result = await listReleases()
      setList(result)
      setInfo('Loaded ' + result.length + ' releases.')
    } catch (e) { setError(errorText(e)) }
    finally { setLoadingReleases(false) }
  }

  const apply = async (replaceExisting = false) => {
    if (!selected) return
    const continueAttempt = mode === 'advanced' && session?.execution === 'ready' &&
      session.stage !== 'completed' && session.release.releaseId === selected && !replaceExisting

    setBusy(true); setError(null)
    try {
      const result = await queueApply(selected, mode, continueAttempt ? session?.id : undefined, replaceExisting)
      setTask(null)
      setAcknowledgedAttemptId(null)
      setCompletedAttemptId(null)
      setExpectedAttemptId(result.attemptId)
      setOperationId(result.operationId)
      setInfo('Queued operation ' + result.operationId)
    } catch (e) { setError(errorText(e)); setBusy(false) }
  }

  const reset = async () => {
    setBusy(true); setError(null)
    try {
      await resetApply()
      setTask(null); setOperationId(null); setExpectedAttemptId(null)
      setCompletedAttemptId(null); setAcknowledgedAttemptId(null)
      await refresh()
      setInfo('Workflow reset; installed Runtime files and downloaded archives were not rolled back.')
    } catch (e) { setError(errorText(e)) }
    finally { setBusy(false) }
  }

  const releaseOperationBusy = busy || Boolean(operationId) || session?.execution === 'running'
  const blocked = releaseOperationBusy || checkingManual || manualBusy
  const stalled = session?.requiresReconciliation || session?.execution === 'running'
  // Dismissing the success dialog resets only the presentation. The persisted
  // completed attempt still exists in Control and must never be reset here.
  const visibleSession = session && (
    (operationId && expectedAttemptId && session.id !== expectedAttemptId) ||
    (session.stage === 'completed' && session.id === acknowledgedAttemptId)
  ) ? null : session
  const visibleTask = visibleSession ? task : null
  const count = visibleSession ? stageProgress[visibleSession.stage] : 0
  const status = !visibleSession && acknowledgedAttemptId && !operationId
    ? 'Ready to apply another release'
    : applyStatus(visibleSession, visibleTask, operationId)
  const acknowledgeSuccess = () => {
    setAcknowledgedAttemptId(completedAttemptId)
    setCompletedAttemptId(null)
    setExpectedAttemptId(null)
    setSelected('')
    setRelease(null)
    setTask(null)
    setMode('normal')
    setInfo('Choose a release to begin another installation.')
  }
  const canResume = mode === 'advanced' && session?.execution === 'ready' &&
    session.stage !== 'completed' && session.release.releaseId === selected
  const proceedApply = () => {
    if (manualBusy || releaseOperationBusy) return
    if (session && session.stage !== 'completed' && !canResume) setConfirm('replace')
    else void apply()
  }
  const handleApply = async () => {
    if (blocked || !selected || !release) return
    setCheckingManual(true)
    setError(null)
    try {
      // Fresh, read-only validation at the moment of installation. Tab changes
      // never discard Manual Update or invoke Check State.
      const manual = await getManualUpdateState()
      if (hasUnfinishedManualProgress(manual)) setConfirm('manual-progress')
      else proceedApply()
    } catch (e) {
      setError('Unable to verify Manual Update progress before Release Apply: ' + errorText(e))
    } finally {
      setCheckingManual(false)
    }
  }

  return <main className={styles.workspace}>
    <header className={styles.header}>
      <h1>Update Management</h1>
      <div className={styles.headerActions}>
         <button className={styles.exit} onClick={() => setConfirm('exit')}>Exit Update Management</button>
      </div>
    </header>
    <nav className={styles.tabs} aria-label="Update mode">
      {(['Manual Update', 'Release Apply', 'Direct Update'] as Tab[]).map(name =>
        <button key={name} className={tab === name ? styles.selected : ''} onClick={() => setTab(name)}
          aria-current={tab === name ? 'page' : undefined}>{name}</button>)}
    </nav>
    <div hidden={tab !== 'Manual Update'}>
      <ManualUpdatePanel active={tab === 'Manual Update'} releaseApplyBusy={releaseOperationBusy || checkingManual}
        onBusyChange={onManualBusyChange}
        onOpenReleaseApply={() => setTab('Release Apply')} />
    </div>
    {tab === 'Direct Update' ? <section className={styles.panel}>
      <h2>Direct Update</h2>
      <p>Direct Update remains available under Server → Operations.</p>
    </section> : tab === 'Release Apply' ? <>
      <div className={styles.releaseLayout}>
        <section className={styles.panel} aria-label="Published Releases">
          <div className={styles.actions}>
            <h2>Published Releases</h2>
            <button disabled={loadingReleases} onClick={() => void load()}>
              {loadingReleases ? 'Loading…' : list.length ? 'Refresh Releases' : 'Load Releases'}
            </button>
          </div>
          <div className={styles.tableScroll}><table>
            <thead><tr><th>Select</th><th>Release</th><th>Rust Build</th><th>Oxide Version</th></tr></thead>
            <tbody>
              {list.length === 0 && <tr><td colSpan={4}>No releases loaded.</td></tr>}
              {list.map(item => <tr key={item.id}
                className={[styles.releaseRow, selected === item.id ? styles.active : ''].join(' ')}
                onClick={() => setSelected(item.id)}>
                <td><input type="radio" name="release" checked={selected === item.id}
                  onChange={() => setSelected(item.id)} aria-label={'Select ' + item.name} /></td>
                <td>{item.name}</td>
                <td>{selected === item.id ? release?.rustBuildId ?? 'Loading…' : '—'}</td>
                <td>{selected === item.id ? release?.oxideVersion ?? 'Loading…' : '—'}</td>
              </tr>)}
            </tbody>
          </table></div>
          <p className={styles.muted}>{info}</p>
          <div className={styles.catalogControls}>
            <fieldset className={styles.modeFieldset} disabled={blocked}>
              <legend>Execution mode</legend>
              <label><input type="radio" name="execution-mode" value="normal"
                checked={mode === 'normal'} onChange={() => setMode('normal')} /> Normal · all stages</label>
              <label><input type="radio" name="execution-mode" value="advanced"
                checked={mode === 'advanced'} onChange={() => setMode('advanced')} /> Advanced · step-by-step</label>
            </fieldset>
            <button className={styles.primary} disabled={blocked || !release || !!stalled} onClick={handleApply}>
              {canResume ? 'Run next stage' : 'Apply Release'}
            </button>
          </div>
        </section>
        <section className={[styles.panel, styles.progressPanel].join(' ')}
          aria-live="polite" aria-label="Release Apply progress">
          <h2>Release Apply</h2>
          <p className={styles.releaseStatus}>{status}
            {visibleSession ? ' · ' + visibleSession.release.releaseId : ''}
            {stalled && !operationId && visibleSession ? ' · Recovery may be required' : ''}</p>
          <progress value={count} max={5} aria-label="Completed Release Apply stages" />
          <ol className={styles.steps}>{stages.map((name, i) => {
            const step = stepState(visibleSession, visibleTask, operationId, i)
            const iconStyle = step === 'completed' ? styles.doneIcon :
              step === 'working' ? styles.workingIcon :
              step === 'failed' ? styles.failedIcon : styles.pendingIcon
            return <li key={name} className={step === 'completed' ? styles.done : ''}>
              <span className={styles.stepName}>{name}</span>
              <span className={styles.stepStatus}>
                <span className={[styles.stateIcon, iconStyle].join(' ')} role="img" aria-label={step}>
                  {step === 'completed' ? '✓' : step === 'failed' ? '!' : ''}
                </span>
                {step === 'completed' ? 'Completed' : step === 'working' ? 'Working…' :
                  step === 'failed' ? 'Failed' : 'Pending'}
              </span>
            </li>
          })}</ol>
        </section>
      </div>
      <section className={styles.panel}>
        <div className={styles.actions}>
          <h2>Operation Details / Errors</h2>
          <button className={styles.releaseReset} disabled={blocked} onClick={() => setConfirm('reset')}>
            ⚠ Emergency Reset
          </button>
        </div>
        <p>Operation: {task?.operationId ?? 'None'} · {task?.status ?? 'Idle'}</p>
        {session?.error && <pre className={styles.failure}>{session.error}</pre>}
        {task?.error && <pre className={styles.failure}>{task.error}</pre>}
        {error && <div className={styles.failure} role="alert">
          <pre>{error}</pre><button onClick={() => setError(null)}>OK</button>
        </div>}
        <button onClick={() => void refresh().catch(e => setError(errorText(e)))}>
          Refresh State
        </button>
      </section>
    </> : null}
    {completedAttemptId && <div className={styles.overlay}>
      <section role="dialog" aria-modal="true" aria-labelledby="release-success-title"
        className={[styles.dialog, styles.successDialog].join(' ')}>
        <div className={styles.successCheck} aria-hidden="true">✓</div>
        <h2 id="release-success-title">Release installed successfully</h2>
        <p>All five steps finished. Rust and Oxide were verified, and the release was applied.</p>
        <p className={styles.successRelease}>{session?.release.releaseId}</p>
        <p className={styles.muted}>OK returns to release selection. It does not undo the installation.</p>
        <button className={styles.primary} autoFocus onClick={acknowledgeSuccess}>OK</button>
      </section>
    </div>}
    {confirm && <div className={styles.overlay}><section role="dialog" aria-modal="true"
      aria-labelledby="confirm-title" className={styles.dialog}>
      <h2 id="confirm-title">{confirm === 'exit' ? 'Exit Update Management?' :
        confirm === 'reset' ? 'Emergency Reset?' :
          confirm === 'manual-progress' ? 'Manual Update preparation will be invalidated' :
            'Replace unfinished attempt?'}</h2>
      <p>{confirm === 'exit' ?
        'Leaving Update Management does not cancel backend operations. Any running operation continues after exit; return to inspect its persisted state. No Discard or Reset is performed.' :
        confirm === 'reset' ?
          'Emergency Reset clears the Release Apply attempt only, NOT Runtime or Manual Update. Control may reject Reset (409), preserving the existing attempt.' :
          confirm === 'manual-progress' ?
            'A successful Release Apply, including re-applying the same Release, invalidates unfinished Manual Update progress and Drafts. A failed Release Apply does not confirm invalidation. Continue with installation?' :
            'Replace the incomplete Release Apply attempt? Runtime changes are not automatically rolled back.'}</p>
      <div className={styles.actions}><button onClick={() => setConfirm(null)}>Cancel</button>
        <button className={confirm === 'reset' ? styles.emergency : styles.primary}
          onClick={() => {
            const choice = confirm
            setConfirm(null)
            if (choice === 'exit') navigate('/server/operations')
            else if (choice === 'reset') { if (!blocked) void reset() }
            else if (choice === 'manual-progress') { if (!blocked) proceedApply() }
            else if (!blocked) void apply(true)
          }}>
          {confirm === 'exit' ? 'Exit' : confirm === 'reset' ? 'Reset workflow' :
            confirm === 'manual-progress' ? 'Continue to Release Apply' : 'Replace'}
        </button>
      </div>
    </section></div>}
  </main>
}
