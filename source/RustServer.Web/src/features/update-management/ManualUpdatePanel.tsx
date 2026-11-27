import { useCallback, useEffect, useRef, useState } from 'react'
import { HttpError } from '../../shared/api/request-json'
import {
  applyManualOxide, applyManualRust, checkManualUpdateSource, discardManualPreparation, getManualOxideVersions,
  getManualServerStatus, getManualUpdateOperation, getManualUpdateState,
  prepareManualRust, publishManualRelease,
} from './manual-update-api'
import type {
  CheckSourceAccepted, ManualUpdateOperation, ManualUpdateWorkflowState,
  OxideVersionResponse, PrepareRustMode,
} from './manual-update-api'
import {
  activeManualOperation, canRunManualStage, hasUnfinishedManualProgress, isManualOperationActive,
  isManualOperationFinished, lastStageOperation, manualOperationMilestones, manualStageIndicator,
  manualStages, operationMatchesStage,
} from './manual-update-presentation'
import type { ExecutableManualStage, ManualStage } from './manual-update-presentation'
import { ManualUpdateStage } from './ManualUpdateStage'
import styles from './ManualUpdatePanel.module.css'

interface Props {
  active: boolean
  onOpenReleaseApply: () => void
  releaseApplyBusy?: boolean
  onBusyChange?: (busy: boolean) => void
}

function errorText(error: unknown): string {
  if (error instanceof HttpError) {
    return [error.problemDetails?.title, error.problemDetails?.detail].filter(Boolean).join('\n') ||
      error.message
  }
  return error instanceof Error ? error.message : String(error)
}

const operationLabel: Record<ExecutableManualStage, string> = {
  Source: 'Check State',
  UpdateRust: 'Rust preparation',
  ApplyRust: 'Apply Rust',
  Oxide: 'Apply Oxide',
  CreateRelease: 'Create Release',
}

export function ManualUpdatePanel({ active, onOpenReleaseApply, releaseApplyBusy = false, onBusyChange }: Props) {
  const hasAuthoritativeSnapshot = useRef(false)
  const [selectedStage, setSelectedStage] = useState<ManualStage>('Source')
  const [preparationMode, setPreparationMode] = useState<PrepareRustMode>('steamCMD')
  const [requestedPreparationMode, setRequestedPreparationMode] = useState<PrepareRustMode | null>(null)
  const [workflow, setWorkflow] = useState<ManualUpdateWorkflowState | null>(null)
  const [workflowFresh, setWorkflowFresh] = useState(false)
  const [workflowLoading, setWorkflowLoading] = useState(true)
  const [workflowError, setWorkflowError] = useState<string | null>(null)
  const [operation, setOperation] = useState<ManualUpdateOperation | null>(null)
  const [operationId, setOperationId] = useState<string | null>(null)
  const [operationPollError, setOperationPollError] = useState<string | null>(null)
  const [submittingStage, setSubmittingStage] = useState<ExecutableManualStage | null>(null)
  const [stageActionErrors, setStageActionErrors] = useState<Partial<Record<ExecutableManualStage, string>>>({})
  const [acknowledgedErrors, setAcknowledgedErrors] = useState<Partial<Record<ExecutableManualStage, string>>>({})
  const [oxideVersions, setOxideVersions] = useState<OxideVersionResponse[] | null>(null)
  const [oxideLoading, setOxideLoading] = useState(false)
  const [oxideError, setOxideError] = useState<string | null>(null)
  const [selectedOxideTag, setSelectedOxideTag] = useState<string | null>(null)
  const [publishConfirmationOpen, setPublishConfirmationOpen] = useState(false)
  const [discardConfirmationOpen, setDiscardConfirmationOpen] = useState(false)
  const [discardBusy, setDiscardBusy] = useState(false)
  const [discardError, setDiscardError] = useState<string | null>(null)

  const acceptSnapshot = useCallback((snapshot: ManualUpdateWorkflowState) => {
    hasAuthoritativeSnapshot.current = true
    setWorkflow(snapshot)
    const activeOperation = activeManualOperation(snapshot)
    setOperationId(activeOperation?.id ?? null)
    setOperation(activeOperation)
    setWorkflowFresh(true)
    setWorkflowError(null)
  }, [])

  const refreshWorkflow = useCallback(async (signal?: AbortSignal) => {
    setWorkflowFresh(false)
    setWorkflowLoading(true)
    try {
      const snapshot = await getManualUpdateState(signal)
      if (signal?.aborted) return
      acceptSnapshot(snapshot)
    } catch (error) {
      if (!signal?.aborted) {
        setWorkflowFresh(false)
        setWorkflowError(errorText(error))
      }
    } finally {
      if (!signal?.aborted) setWorkflowLoading(false)
    }
  }, [acceptSnapshot])

  // The first load also runs while hidden to recover persisted operations.
  // Mark a snapshot as loaded only *after* a successful read: StrictMode's
  // aborted first effect must not suppress the second authoritative read.
  useEffect(() => {
    if (!active && hasAuthoritativeSnapshot.current) return
    const controller = new AbortController()
    void refreshWorkflow(controller.signal)
    return () => controller.abort()
  }, [active, refreshWorkflow])

  // Existing single polling loop, shared by all five Manual Update operations.
  useEffect(() => {
    if (!operationId) return
    let disposed = false
    let timer: number | undefined

    const poll = async () => {
      try {
        const latest = await getManualUpdateOperation(operationId)
        if (disposed) return
        setOperation(latest)
        setOperationPollError(null)
        if (isManualOperationFinished(latest)) {
          try {
            const snapshot = await getManualUpdateState()
            if (disposed) return
            acceptSnapshot(snapshot)
            // A lagging persisted snapshot may still show the running operation.
            if (activeManualOperation(snapshot)?.id !== operationId) return
          } catch (error) {
            if (disposed) return
            setWorkflowFresh(false)
            setWorkflowError(errorText(error))
          }
        }
      } catch (error) {
        if (!disposed) setOperationPollError(errorText(error))
      }
      if (!disposed) timer = window.setTimeout(() => void poll(), 2000)
    }
    void poll()
    return () => { disposed = true; window.clearTimeout(timer) }
  }, [operationId, acceptSnapshot])

  const canRun = (stage: ExecutableManualStage) =>
    workflowFresh && !workflowLoading && submittingStage === null && operationId === null &&
    !discardBusy && !releaseApplyBusy &&
    canRunManualStage(workflow, operation, stage)

  const submit = async (
    stage: ExecutableManualStage,
    action: () => Promise<CheckSourceAccepted>,
  ) => {
    if (!canRun(stage)) return
    setSubmittingStage(stage)
    setStageActionErrors(previous => ({ ...previous, [stage]: undefined }))
    setAcknowledgedErrors(previous => ({ ...previous, [stage]: undefined }))
    try {
      const accepted = await action()
      setOperation(null)
      setOperationId(accepted.operationId)
      setWorkflowFresh(false)
      try {
        const snapshot = await getManualUpdateState()
        acceptSnapshot(snapshot)
        // Keep the accepted operation ID even if the workflow read lags behind.
        setOperationId(accepted.operationId)
      } catch (error) {
        setWorkflowFresh(false)
        setWorkflowError(errorText(error))
      }
    } catch (error) {
      setStageActionErrors(previous => ({ ...previous, [stage]: errorText(error) }))
    } finally {
      setSubmittingStage(null)
    }
  }

  const prepareRust = () => {
    if (!canRun('UpdateRust')) return
    setRequestedPreparationMode(preparationMode)
    void submit('UpdateRust', () => prepareManualRust(preparationMode))
  }

  const applyRust = () => {
    void submit('ApplyRust', async () => {
      const status = await getManualServerStatus()
      if (status.isRunning) throw new Error('Stop the game server before Apply Rust. No Runtime files were changed.')
      return applyManualRust()
    })
  }

  const loadOxideVersions = async () => {
    if (oxideLoading) return
    setOxideLoading(true)
    setOxideError(null)
    setOxideVersions(null)
    setSelectedOxideTag(null)
    try {
      setOxideVersions(await getManualOxideVersions())
    } catch (error) {
      setOxideError(errorText(error))
    } finally {
      setOxideLoading(false)
    }
  }

  const selectedOxideVersion = oxideVersions?.find(version => version.tagName === selectedOxideTag)
  const canLoadOxideVersions = workflow?.completedStages.includes('ApplyRust') === true &&
    workflowFresh && !workflowLoading && !oxideLoading && operationId === null
  const canApplyOxide = canRun('Oxide') &&
    selectedOxideVersion != null && selectedOxideVersion.linuxArchiveAvailable

  const applyOxide = () => {
    if (!canApplyOxide || !selectedOxideVersion) return
    const tag = selectedOxideVersion.tagName
    void submit('Oxide', async () => {
      const status = await getManualServerStatus()
      if (status.isRunning) throw new Error('Stop the game server before Apply Oxide. No Runtime files were changed.')
      return applyManualOxide(tag)
    })
  }

  const requestPublish = () => {
    if (canRun('CreateRelease')) setPublishConfirmationOpen(true)
  }

  const confirmPublish = () => {
    if (!publishConfirmationOpen || !canRun('CreateRelease')) return
    setPublishConfirmationOpen(false)
    void submit('CreateRelease', publishManualRelease)
  }

  const ownMutationActive = operationId !== null || submittingStage !== null ||
    (workflow !== null && (activeManualOperation(workflow) !== null ||
      workflow.status.toLowerCase() === 'runningoperation')) || discardBusy
  const manualMutationActive = ownMutationActive || releaseApplyBusy
  const canDiscard = workflowFresh && !workflowLoading && !manualMutationActive &&
    workflow !== null && hasUnfinishedManualProgress(workflow)
  const discard = async () => {
    if (!canDiscard) return
    setDiscardConfirmationOpen(false)
    setDiscardBusy(true)
    setDiscardError(null)
    try {
      const snapshot = await discardManualPreparation()
      acceptSnapshot(snapshot)
      setOxideVersions(null)
      setSelectedOxideTag(null)
      setPublishConfirmationOpen(false)
      setStageActionErrors({})
      setAcknowledgedErrors({})
      setDiscardError(null)

    } catch (error) {
      if (error instanceof HttpError && error.status === 409) {
        const message = 'Control rejected Discard (409): ' + errorText(error) +
          '. Preparation was preserved. If Runtime has already been modified, restore a published pair through Release Apply.'
        setDiscardError(message)
      } else {
        setWorkflowFresh(false)
        const message = 'Discard outcome could not be verified: ' + errorText(error)
        setWorkflowError(message)
      }
    } finally {
      setDiscardBusy(false)
    }
  }

  // Share only the mutation guard with Release Apply. Each workflow
  // keeps its existing independent polling and operation details.
  useEffect(() => { onBusyChange?.(ownMutationActive) }, [ownMutationActive, onBusyChange])

  const currentOperation = operation && operationMatchesStage(operation, selectedStage)
    ? operation : workflow ? lastStageOperation(workflow, selectedStage) : null
  // Keep the right-hand monitor on the active server operation even if the
  // operator inspects another stage; stage-specific errors stay associated
  // with the selected stage below.
  const monitoredOperation = operationId
    ? operation?.id === operationId ? operation :
      workflow?.operationHistory.find(item => item.id === operationId) ?? null
    : (operation && isManualOperationActive(operation) ? operation :
      workflow ? activeManualOperation(workflow) : null) ?? currentOperation
  const activeStageOperation = isManualOperationActive(currentOperation)
  const activeMonitoredOperation = isManualOperationActive(monitoredOperation)
  const monitoredStage = manualStages.find(({ id }) =>
    monitoredOperation && operationMatchesStage(monitoredOperation, id))?.id ?? selectedStage
  const label = operationLabel[selectedStage]
  const monitoredLabel = operationLabel[monitoredStage]
  const milestoneMode = monitoredStage === 'UpdateRust'
    ? workflow?.stageResults.prepareRust?.mode ?? requestedPreparationMode ?? preparationMode
    : null
  const milestones = manualOperationMilestones(monitoredStage, monitoredOperation, milestoneMode)
  const operationCompleted = monitoredOperation?.status.toLowerCase() === 'completed'
  const displayedProgress = operationCompleted ? 100 : monitoredOperation?.progress
  const progressLabel = monitoredStage === 'Source' ? 'Check State progress' :
    monitoredStage === 'UpdateRust' ? 'Rust preparation progress' :
      monitoredStage === 'ApplyRust' ? 'Apply Rust progress' :
        monitoredStage === 'Oxide' ? 'Apply Oxide progress' : 'Create Release progress'
  const serverError = currentOperation?.errorDetails?.message ??
    currentOperation?.error ??
    (workflow?.currentStage === selectedStage ? workflow.lastError?.message : null) ?? null
  const failure = stageActionErrors[selectedStage] ?? serverError
  const showError = failure != null && failure !== acknowledgedErrors[selectedStage]
  const requiresRecovery = workflow?.currentStage === selectedStage &&
    (['failed', 'interrupted'].includes(workflow.status.toLowerCase()) ||
      ['failed', 'interrupted'].includes(currentOperation?.status.toLowerCase() ?? ''))

  return <section className={styles.root} aria-label="Manual Update workspace">
    <div className={styles.heading}>
      <h2>Manual Update</h2>
      <span className={styles.workflowStatus}>
        {workflowLoading && !workflow ? 'Loading saved workflow…' :
          workflow ? 'Workflow: ' + workflow.status : 'Workflow not available'}
      </span>
    </div>
    <nav className={styles.stageNav} aria-label="Manual Update stages">
      {manualStages.map(({ id, label: stageLabel }) => {
        const indicator = manualStageIndicator(workflow, id)
        return <button key={id} type="button" data-state={indicator}
          aria-current={selectedStage === id ? 'step' : undefined}
          onClick={() => { setSelectedStage(id); setPublishConfirmationOpen(false) }}>
          <span className={styles.stageIcon} aria-label={indicator}>
            {indicator === 'completed' ? '✓ Completed' :
              indicator === 'running' ? '◌ Working' :
              indicator === 'failed' ? '! Failed' :
              indicator === 'interrupted' ? '! Interrupted' :
              indicator === 'next' ? '● Next' : '○ Pending'}
          </span>
          <span className={styles.stageLabel}>{stageLabel}</span>
        </button>
      })}
    </nav>
    <div className={styles.workspaceColumns} aria-label="Manual Update columns">
      <div className={styles.stageColumn} aria-label="Selected stage and actions">
        <section className={[styles.panel, styles.stagePanel].join(' ')} aria-label={selectedStage + ' stage'}>
      <ManualUpdateStage
        stage={selectedStage}
        workflow={workflow}
        operation={currentOperation}
        canCheck={canRun('Source')}
        checking={submittingStage === 'Source' || (selectedStage === 'Source' && activeStageOperation)}
        onCheck={() => void submit('Source', checkManualUpdateSource)}
        preparationMode={preparationMode}
        requestedPreparationMode={requestedPreparationMode}
        onPreparationModeChange={setPreparationMode}
        canPrepare={canRun('UpdateRust')}
        preparing={submittingStage === 'UpdateRust' || (selectedStage === 'UpdateRust' && activeStageOperation)}
        onPrepare={prepareRust}
        canApply={canRun('ApplyRust')}
        applying={submittingStage === 'ApplyRust' || (selectedStage === 'ApplyRust' && activeStageOperation)}
        onApply={applyRust}
        oxideVersions={oxideVersions}
        oxideLoading={oxideLoading}
        oxideError={oxideError}
        selectedOxideTag={selectedOxideTag}
        onSelectOxide={setSelectedOxideTag}
        onLoadOxideVersions={() => void loadOxideVersions()}
        canLoadOxideVersions={canLoadOxideVersions}
        canApplyOxide={canApplyOxide}
        applyingOxide={submittingStage === 'Oxide' || (selectedStage === 'Oxide' && activeStageOperation)}
        onApplyOxide={applyOxide}
        canPublish={canRun('CreateRelease')}
        publishing={submittingStage === 'CreateRelease' ||
          (selectedStage === 'CreateRelease' && activeStageOperation)}
        publishConfirmationOpen={publishConfirmationOpen}
        onRequestPublish={requestPublish}
        onConfirmPublish={confirmPublish}
        onCancelPublish={() => setPublishConfirmationOpen(false)}
        onOpenReleaseApply={onOpenReleaseApply}
      />
          {requiresRecovery && <p className={styles.note} role="status">
            {selectedStage === 'Source'
              ? 'Check State is unavailable after a failed or interrupted Source check.'
              : label + ' is unavailable after a failed or interrupted operation.'}
            {serverError && <> Persisted error: {serverError}.</>}
            {' '}Reconciliation or a workflow reset may be required before another attempt.
            This interface cannot retry or reset the workflow automatically.
          </p>}
        </section>
        <section className={styles.panel} aria-label="Discard preparation">
          <div className={styles.stageHeading}>
            <h3>Discard preparation</h3>
            <button type="button" disabled={!canDiscard} onClick={() => setDiscardConfirmationOpen(true)}>
              {discardBusy ? 'Discarding…' : 'Discard preparation'}
            </button>
          </div>
          <p className={styles.note}>Discard deletes unpublished Manual Update preparation, not installed Runtime files.
            If Runtime has already changed, restoring a published pair requires Release Apply.</p>
          {discardError && <div className={styles.errorBox} role="alert">{discardError}</div>}
          {discardConfirmationOpen && <div className={styles.confirmation} role="dialog"
            aria-label="Confirm Discard preparation">
            <p>Discard unpublished Drafts and clean Workspaces? Installed Runtime files are not rolled back.
              Control may reject Discard when Runtime has already changed.</p>
            <div className={styles.stageActions}>
              <button type="button" disabled={!canDiscard} onClick={() => void discard()}>
                Confirm Discard</button>
              <button type="button" onClick={() => setDiscardConfirmationOpen(false)}>Cancel</button>
            </div>
          </div>}
        </section>
      </div>
      <div className={styles.monitorColumn} aria-label="Operation monitoring">
        <section className={styles.panel} aria-label="Manual Update operation state">
          <h3>Operation State / Progress</h3>
          {workflowError && <div className={styles.workflowError} role="alert">
            <strong>Unable to refresh Manual Update workflow</strong>
            <p>{workflowError}</p>
            <p>Previous values remain visible for inspection, but all mutating actions are blocked until a successful workflow refresh.</p>
            <button type="button" disabled={workflowLoading} onClick={() => void refreshWorkflow()}>
              {workflowLoading ? 'Refreshing…' : 'Refresh Workflow'}
            </button>
          </div>}
          {operationPollError && <p className={styles.note} role="alert">
            Unable to read the tracked operation: {operationPollError}. Monitoring will retry.
          </p>}
          {monitoredOperation ? <>
            <p>{monitoredOperation.description ?? monitoredLabel + ' operation'}</p>
            <dl className={styles.operationFacts}>
              <dt>Operation ID</dt><dd>{monitoredOperation.id}</dd>
              <dt>Status</dt><dd>{monitoredOperation.status}</dd>
              <dt>Step</dt><dd>{monitoredOperation.step ?? 'Not reported'}</dd>
            </dl>
            <div className={styles.progress} role="status">
              {typeof displayedProgress === 'number'
                ? <progress value={Math.max(0, Math.min(displayedProgress, 100))} max={100}
                  aria-label={progressLabel} />
                : activeMonitoredOperation ? <progress aria-label={monitoredLabel + ' in progress'} /> : null}
              <p className={styles.operationStatus}>
                {operationCompleted ? '100% · Completed' :
                  typeof displayedProgress === 'number' ? displayedProgress + '% reported by Control' :
                    activeMonitoredOperation ? 'Progress not reported by Control' : 'No percentage reported'}
              </p>
            </div>
          </> : operationId && !monitoredOperation ? <>
            <p>{label} accepted by Control. Awaiting operation details.</p>
            <p className={styles.operationStatus}>Operation ID: {operationId}</p>
          </> : <p className={styles.operationStatus}>No operation recorded for this stage.</p>}
          <ol className={styles.milestones} aria-label="Manual Update milestones">
            {milestones.map(milestone => <li key={milestone.id} data-state={milestone.state}>
              <span className={styles.milestoneName}>{milestone.label}</span>
              <span className={styles.milestoneStatus}>
                <span className={styles.milestoneIcon} aria-hidden="true">
                  {milestone.state === 'completed' ? '✓' :
                    milestone.state === 'failed' || milestone.state === 'interrupted' ? '!' :
                      milestone.state === 'working' ? '◌' : '○'}
                </span>
                {milestone.state === 'completed' ? 'Completed' :
                  milestone.state === 'working' ? 'Working…' :
                    milestone.state === 'failed' ? 'Failed' :
                      milestone.state === 'interrupted' ? 'Interrupted' : 'Pending'}
              </span>
            </li>)}
          </ol>
        </section>
        <section className={styles.panel} aria-label="Manual Update operation details">
          <h3>Operation Details / Error</h3>
          <pre className={styles.log}>{monitoredOperation?.logs?.length
            ? monitoredOperation.logs.join('\n')
            : 'No operation logs yet.'}</pre>
          {showError && <div className={styles.errorBox} role="alert">
            <strong>Operation failed or could not be loaded</strong>
            <pre>{monitoredOperation?.errorDetails?.code
              ? monitoredOperation.errorDetails.code + '\n' + failure : failure}</pre>
            <button type="button" onClick={() =>
              setAcknowledgedErrors(previous => ({ ...previous, [selectedStage]: failure ?? undefined }))}>OK</button>
          </div>}
        </section>
      </div>
    </div>
  </section>
}
