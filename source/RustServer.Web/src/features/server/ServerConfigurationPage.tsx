import { useControlPlane } from '../control-plane/ControlPlaneContext'
import { ServerConfigurationPanel } from './components/ServerConfigurationPanel'
import styles from './ServerPage.module.css'
import { ServerPermissionsPanel } from './components/ServerPermissionsPanel'

export function ServerConfigurationPage() {
  const controlPlane = useControlPlane()

  return (
    <>
      <section aria-labelledby="configuration-heading" className={styles.configurationPanel}>
        <header className={styles.panelHeader}>
          <h2 id="configuration-heading">Server Configuration</h2>
          <span className={styles.panelMeta}>NEXT START / RESTART</span>
        </header>
        <div className={styles.panelBody}>
          <ServerConfigurationPanel
            compact
            configuration={controlPlane.configuration}
            mutationsBlocked={controlPlane.mutationsBlocked}
            onSave={controlPlane.saveConfiguration}
            pendingSave={controlPlane.pendingConfigurationSave}
            saveError={controlPlane.configurationSaveError}
            saveSucceeded={controlPlane.configurationSaveSucceeded}
          />
        </div>
      </section>
      <ServerPermissionsPanel />
    </>
  )
}
