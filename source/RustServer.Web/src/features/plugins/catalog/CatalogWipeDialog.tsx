import { useState } from 'react'
import { Modal } from '../../catalog-prototype/Modal'
import styles from './CatalogWipeDialog.module.css'

/**
 * UI-only confirmation until PluginCatalog publishes a Wipe API contract.
 * Deliberately makes no network requests or catalog mutations.
 */
export function CatalogWipeDialog({ onClose }: { onClose: () => void }) {
  const [understandsDeletion, setUnderstandsDeletion] = useState(false)
  const [understandsRecovery, setUnderstandsRecovery] = useState(false)
  const confirmed = understandsDeletion && understandsRecovery

  return <Modal titleId="catalog-wipe-title" onClose={onClose}>
    <div className={styles.dialog}>
      <header className={styles.header}>
        <h2 id="catalog-wipe-title">Wipe catalog</h2>
        <button type="button" className={styles.close} onClick={onClose}>Close</button>
      </header>

      <div className={styles.body}>
        <p className={styles.warning}>
          This action permanently deletes all catalog data, including plugins, their metadata and associated media.
        </p>

        <div className={styles.confirmations}>
          <div className={styles.confirmationRow}>
            <input
              type="checkbox"
              aria-label="Confirm that catalog data will be deleted"
              checked={understandsDeletion}
              onChange={event => setUnderstandsDeletion(event.currentTarget.checked)}
            />
            <span>I understand that catalog data will be deleted.</span>
          </div>

          <div className={styles.confirmationRow}>
            <input
              type="checkbox"
              aria-label="Confirm that recovery requires a backup"
              checked={understandsRecovery}
              onChange={event => setUnderstandsRecovery(event.currentTarget.checked)}
            />
            <span>I understand that recovery requires a backup.</span>
          </div>
        </div>

        <p className={styles.unavailable} role="status">
          Wipe API is not available yet. This confirmation is a preview only; no data can be deleted.
        </p>
      </div>

      <footer className={styles.footer}>
        <button type="button" className={styles.cancel} onClick={onClose}>Cancel</button>
        <button
          type="button"
          className={confirmed ? styles.wipeReady : styles.wipePending}
          disabled
          title="Catalog Wipe API has not been implemented"
        >
          Wipe catalog data
        </button>
      </footer>
    </div>
  </Modal>
}
