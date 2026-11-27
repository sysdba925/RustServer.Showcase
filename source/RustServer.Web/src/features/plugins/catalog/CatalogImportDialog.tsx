import { useRef, useState } from 'react'
import { commitPluginCatalogTransfer, previewPluginCatalogTransfer } from '../../../shared/api/plugin-catalog-client'
import { HttpError } from '../../../shared/api/request-json'
import type { CatalogImportOutcome, CatalogRestorePreview } from '../../../shared/api/plugin-catalog-types'
import { Modal } from '../../catalog-prototype/Modal'
import styles from '../../catalog-prototype/prototype.module.css'

const maxArchiveBytes = 68 * 1024 * 1024

function errorMessage(reason: unknown): string {
  if (reason instanceof HttpError) {
    const body = reason.responseBody
    if (body !== null && typeof body === 'object' && 'detail' in body && typeof body.detail === 'string') {
      return body.detail
    }

    switch (reason.status) {
      case 400: return 'The catalog document or archive is invalid.'
      case 413: return 'The catalog transfer exceeds the supported size limits.'
      case 415: return 'Only JSON and ZIP files are supported.'
      case 422: return 'The catalog contains invalid data. Select a corrected file.'
      default: return `Catalog service error (HTTP ${reason.status}).`
    }
  }

  return 'Could not contact the catalog service.'
}

export function CatalogImportDialog({ onClose, onImported }: { onClose: () => void; onImported: () => void }) {
  const [file, setFile] = useState<File | null>(null)
  const [preview, setPreview] = useState<CatalogRestorePreview | null>(null)
  const [result, setResult] = useState<CatalogImportOutcome | null>(null)
  const [busy, setBusy] = useState<'preview' | 'commit' | null>(null)
  const [error, setError] = useState('')
  const pending = useRef(false)

  async function choose(selected?: File): Promise<void> {
    if (pending.current) return
    setFile(null)
    setPreview(null)
    setResult(null)
    setError('')

    if (!selected) return
    const lowerName = selected.name.toLowerCase()
    if (!lowerName.endsWith('.json') && !lowerName.endsWith('.zip')) {
      setError('Choose a JSON or ZIP catalog file.')
      return
    }

    if (selected.size > maxArchiveBytes) {
      setError('The file must be no larger than 68 MiB.')
      return
    }

    pending.current = true
    setBusy('preview')
    try {
      const response = await previewPluginCatalogTransfer(selected)
      setFile(selected)
      setPreview(response)
    } catch (reason) {
      setError(errorMessage(reason))
    } finally {
      pending.current = false
      setBusy(null)
    }
  }

  async function commit(): Promise<void> {
    if (pending.current || !file || !preview || preview.summary.status === 'Error' || !preview.plannedChanges) return

    pending.current = true
    setBusy('commit')
    setError('')
    try {
      const response = await commitPluginCatalogTransfer(file)
      setResult(response)
      onImported()
    } catch (reason) {
      setError(`${errorMessage(reason)} The import might have partially completed; check the catalog before retrying.`)
    } finally {
      pending.current = false
      setBusy(null)
    }
  }

  return <Modal titleId="catalog-import-title" onClose={() => { if (!pending.current) onClose() }}>
    <header className={styles.dialogHeader}>
      <div>
        <h2 id="catalog-import-title">Import catalog</h2>
        <p>Choose JSON or ZIP, review the changes, then confirm the import.</p>
      </div>
      <button type="button" disabled={busy !== null} onClick={onClose}>Close</button>
    </header>
    <div className={styles.importBody}>
      <label className={styles.field}>
        Catalog file (JSON or ZIP, maximum 68 MiB)
        <input
          type="file"
          accept=".json,.zip,application/json,application/zip"
          disabled={busy !== null || result !== null}
          onChange={event => {
            const selected = event.currentTarget.files?.[0]
            event.currentTarget.value = ''
            void choose(selected)
          }}
        />
      </label>
      {file && <p><strong>Selected:</strong> {file.name}</p>}
      {busy && <p role="status">{busy === 'preview' ? 'Checking catalog…' : 'Importing catalog…'}</p>}
      {error && <p role="alert" className={styles.error}>{error}</p>}

      {preview && <>
        <h3>Preview</h3>
        <p>Validation: <strong>{preview.summary.status}</strong>. {preview.summary.totalPlugins} plugin(s), {preview.summary.errorPlugins} error(s), {preview.summary.warningPlugins} warning(s).</p>
        {preview.plannedChanges && <p>
          Add: {preview.plannedChanges.pluginsAdded} plugins · {preview.plannedChanges.sitesAdded} sites · {preview.plannedChanges.tagsAdded} tags · {preview.plannedChanges.foldersAdded} folders.
          Existing records will be skipped.
        </p>}
        {preview.globalIssues.length > 0 && <div className={styles.importRows}>
          {preview.globalIssues.map((issue, index) =>
            <p key={index} className={issue.category === 'UnmappedField' ? undefined : styles.error}>
              {issue.path}: {issue.message}
            </p>)}
        </div>}
        <div className={styles.importRows}>
          {preview.plugins.map((plugin, index) => <details key={index} open={plugin.issues.some(issue => issue.category !== 'UnmappedField')}>
            <summary>{plugin.name} · {plugin.importAction ?? plugin.status}</summary>
            {plugin.issues.length === 0 ? <p>No issues.</p> : plugin.issues.map((issue, issueIndex) =>
              <p key={issueIndex}>{issue.path}: {issue.message}</p>)}
          </details>)}
        </div>
        <p>Preview is read-only. Commit checks the current catalog again and only inserts missing records.</p>
        {preview.summary.status === 'Error' && <p className={styles.error}>Fix the reported errors before importing.</p>}
        {!result && <button
          type="button"
          disabled={busy !== null || preview.summary.status === 'Error' || !preview.plannedChanges}
          onClick={() => void commit()}
        >Confirm import</button>}
      </>}
      {result && <p role="status">
        Import complete. Added {result.pluginsAdded} plugins, {result.sitesAdded} sites, {result.tagsAdded} tags and {result.foldersAdded} folders.
      </p>}
    </div>
  </Modal>
}
