import { Link } from 'react-router-dom'
import { useControlPlane } from '../control-plane/ControlPlaneContext'
import { ActivityPanel } from '../overview/components/ActivityPanel'
import { SoftwarePanel } from '../overview/components/SoftwarePanel'
import { ServerLifecycleBar } from './components/ServerLifecycleBar'
import styles from './ServerPage.module.css'

/** Server mutations and their authoritative operation feedback. */
export function ServerOperationsPage() {
  const controlPlane = useControlPlane()

  return (
    <>
      <div style={{ marginBottom: '1rem' }}><Link to="/server/update-management" style={{ display: 'inline-block', padding: '.75rem 1rem', background: '#647e38', color: '#fff', fontWeight: 800, textDecoration: 'none' }}>Open Update Management</Link></div>
      <ServerLifecycleBar
        actionAvailability={controlPlane.actionAvailability}
        mutationsBlocked={controlPlane.mutationsBlocked}
        onRestart={controlPlane.restart}
        onStart={controlPlane.start}
        onStop={controlPlane.stop}
        pendingLifecycleAction={controlPlane.pendingLifecycleAction}
      />
      {controlPlane.lifecycleError && (
        <p className={styles.runtimeWarning} role="alert">{controlPlane.lifecycleError}</p>
      )}
      <div className={styles.panelGrid}>
        <section aria-labelledby="software-heading" className={styles.panel}>
          <header className={styles.panelHeader}>
            <h2 id="software-heading">Software</h2>
          </header>
          <div className={styles.panelBody}>
            <SoftwarePanel
              compact
              actionAvailability={controlPlane.actionAvailability}
              actionsBlocked={controlPlane.mutationsBlocked}
              onOxideUpdate={controlPlane.requestOxideUpdate}
              onRustUpdate={controlPlane.requestRustUpdate}
              oxideUpdateError={controlPlane.oxideUpdateError}
              oxideUpdateUnavailableReason={controlPlane.updateUnavailableReason}
              oxideVersions={controlPlane.oxideVersions}
              pendingUpdateTarget={controlPlane.pendingUpdateTarget}
              rustUpdateError={controlPlane.rustUpdateError}
              rustUpdateUnavailableReason={controlPlane.updateUnavailableReason}
              rustVersions={controlPlane.rustVersions}
            />
          </div>
        </section>
        <section aria-labelledby="activity-heading" className={`${styles.panel} ${styles.activity}`}>
          <header className={styles.panelHeader}>
            <h2 id="activity-heading">Operation Activity</h2>
          </header>
          <div className={styles.panelBody}>
            <ActivityPanel
              acceptedOperation={controlPlane.acceptedOperation}
              operationDetail={controlPlane.operationDetail}
            />
          </div>
        </section>
      </div>
    </>
  )
}
