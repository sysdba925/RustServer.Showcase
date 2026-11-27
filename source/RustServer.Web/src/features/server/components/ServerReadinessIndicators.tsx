import type {
  ResourceState,
  ServerStatus,
  StartupSnapshotResponse,
} from '../../control-plane/model'
import styles from '../ServerPage.module.css'

type IndicatorState = 'ok' | 'wait' | 'no' | 'unknown'

function StatusIndicator({ label, state }: { label: string; state: IndicatorState }) {
  return (
    <span className={styles.statusIndicator} data-state={state}>
      <span aria-hidden="true" className={styles.statusIcon} />
      {label}
    </span>
  )
}

/** Availability means the final startup milestone was observed, not an external network probe. */
export function ServerReadinessIndicators({
  serverStatus,
  startupSnapshot,
}: {
  serverStatus: ResourceState<ServerStatus>
  startupSnapshot: ResourceState<StartupSnapshotResponse>
}) {
  const status = serverStatus.status === 'available' ? serverStatus.data : null
  const running = status?.isRunning === true
  const inconsistent = status !== null && !status.isRunning && status.isReady
  const ready = running && status?.isReady === true
  const containerState: IndicatorState = status === null ? 'unknown' : running ? 'ok' : 'no'
  const readyState: IndicatorState = status === null || inconsistent
    ? 'unknown' : ready ? 'ok' : running ? 'wait' : 'no'
  const availabilityKnown = status !== null && startupSnapshot.status === 'available'
  const milestoneReached = status !== null && running &&
    startupSnapshot.status === 'available' &&
    startupSnapshot.data.sessionId !== null && startupSnapshot.data.started
  const availableState: IndicatorState = !availabilityKnown
    ? 'unknown' : milestoneReached ? 'ok' : running ? 'wait' : 'no'

  return (
    <div aria-label="Server readiness indicators" className={styles.indicators}>
      <StatusIndicator
        label={status === null ? 'Container Unknown' : running ? 'Container Running' : 'Container Stopped'}
        state={containerState}
      />
      <StatusIndicator
        label={status === null || inconsistent ? 'Rust Unknown' : ready ? 'Rust Ready' : running ? 'Rust Starting' : 'Rust Stopped'}
        state={readyState}
      />
      <StatusIndicator
        label={!availabilityKnown ? 'Availability Unknown' : milestoneReached ? 'Available' : 'Not Available'}
        state={availableState}
      />
    </div>
  )
}
