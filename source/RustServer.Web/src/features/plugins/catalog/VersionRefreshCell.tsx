import { useState } from 'react'
import { HttpError, type PluginSummaryDto, type PluginVersionDto } from '../../../shared/api'
import styles from '../../catalog-prototype/prototype.module.css'

interface Props {
  plugin: PluginSummaryDto
  refreshVersion: (pluginId: string) => Promise<PluginVersionDto>
  onSuccess: (response: PluginVersionDto) => void
  onFailure?: (pluginId: string) => void
}

function errorMessage(error: unknown): string {
  if (error instanceof HttpError) {
    if (error.status === 503) return 'Version provider unavailable. Try again later.'
    if (error.status === 422) {
      return error.problemDetails?.detail || 'Cannot check this plugin version. Check its source.'
    }
    return error.problemDetails?.detail || `Version check failed (HTTP ${error.status}).`
  }
  return 'Version check failed. Try again.'
}

/** A catalog-row action. It does not inspect installed or deployed Rust plugins. */
export function VersionRefreshCell({ plugin, refreshVersion, onSuccess, onFailure }: Props) {
  const [checking, setChecking] = useState(false)
  const [status, setStatus] = useState<'updated' | 'unchanged' | null>(null)
  const [error, setError] = useState<string | null>(null)

  async function checkVersion(): Promise<void> {
    if (checking) return
    setChecking(true)
    setStatus(null)
    setError(null)

    try {
      const response = await refreshVersion(plugin.id)
      onSuccess(response)
      setStatus(response.status)
    } catch (cause: unknown) {
      setError(errorMessage(cause))
      onFailure?.(plugin.id)
    } finally {
      setChecking(false)
    }
  }

  return <div className={styles.versionCell}>
    <span className={styles.versionNumber}>{plugin.currentKnownVersion || '—'}</span>
    <button
      className={styles.versionCheckButton}
      type="button"
      disabled={checking}
      aria-label={`Check version of ${plugin.name}`}
      onClick={() => { void checkVersion() }}
    >
      {checking ? 'Checking…' : '↻ Check version'}
    </button>
    <span className={styles.muted}>Last Check: {plugin.lastCheckedDate === '0001-01-01' ? 'Never' : plugin.lastCheckedDate}</span>
    {status && <span className={styles.versionStatus} role="status">
      {status === 'updated' ? 'Updated' : 'Up to date'}
    </span>}
    {error && <span className={styles.versionError} role="alert">{error}</span>}
  </div>
}
