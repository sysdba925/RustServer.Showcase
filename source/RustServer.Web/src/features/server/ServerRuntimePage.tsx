import { useControlPlane } from '../control-plane/ControlPlaneContext'
import { SoftwarePanel } from '../overview/components/SoftwarePanel'
import { ServerReadinessIndicators } from './components/ServerReadinessIndicators'
import { ServerRuntimePanel } from './components/ServerRuntimePanel'
import { StartupTracking } from './components/StartupTracking'
import styles from './ServerPage.module.css'

/** Observation-only surface: no lifecycle or software mutation actions. */
export function ServerRuntimePage() {
  const controlPlane = useControlPlane()

  return (
    <>
      <section aria-label="Server readiness" className={styles.readinessBar}>
        <ServerReadinessIndicators
          serverStatus={controlPlane.serverStatus}
          startupSnapshot={controlPlane.startupSnapshot}
        />
      </section>
      <div className={styles.panelGrid}>
        <section aria-labelledby="runtime-heading" className={styles.panel}>
          <header className={styles.panelHeader}>
            <h2 id="runtime-heading">Runtime</h2>
          </header>
          <div className={styles.panelBody}>
            <ServerRuntimePanel
              compact
              actionAvailability={controlPlane.actionAvailability}
              lifecycleError={controlPlane.lifecycleError}
              mutationsBlocked={controlPlane.mutationsBlocked}
              onRestart={controlPlane.restart}
              onStart={controlPlane.start}
              onStop={controlPlane.stop}
              operationDetail={controlPlane.operationDetail}
              pendingLifecycleAction={controlPlane.pendingLifecycleAction}
              serverStatus={controlPlane.serverStatus}
              startupSnapshot={controlPlane.startupSnapshot}
              rustVersions={controlPlane.rustVersions}
            />
            <div className={styles.versionSection}>
              <h3 className={styles.versionHeading}>Software versions</h3>
              <SoftwarePanel
                compact
                readOnly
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
          </div>
        </section>
        <section aria-labelledby="startup-heading" className={styles.panel}>
          <header className={styles.panelHeader}>
            <h2 id="startup-heading">Startup Tracking</h2>
            {controlPlane.startupSchema.status === 'available' &&
              controlPlane.startupSnapshot.status === 'available' &&
              controlPlane.startupSnapshot.data.sessionId !== null && (
                <span className={styles.panelMeta}>
                  {controlPlane.startupSnapshot.data.milestones.filter(
                    (state) => state !== 'pending',
                  ).length}
                  {' / '}
                  {controlPlane.startupSchema.data.milestones.length}
                </span>
              )}
          </header>
          <div className={styles.panelBody}>
            <StartupTracking
              compact
              startupSchema={controlPlane.startupSchema}
              startupSnapshot={controlPlane.startupSnapshot}
            />
          </div>
        </section>
      </div>
    </>
  )
}
