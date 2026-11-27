import { useEffect, useRef, useState } from 'react'
import { HttpError, previewPluginCatalogRefresh, runPluginCatalogRefresh } from '../../../shared/api'
import type {
  CatalogRefreshCandidate,
  CatalogRefreshMode,
  CatalogRefreshPlan,
  CatalogRefreshReport,
  CatalogRefreshSiteSetting,
} from '../../../shared/api'
import { Modal } from '../../catalog-prototype/Modal'
import styles from './CatalogRefreshDialog.module.css'

interface Props {
  onClose: () => void
  onComplete: () => void
}

const unsupportedTab = '__unsupported__'
const strategies: { mode: CatalogRefreshMode; label: string }[] = [
  { mode: 'bulk', label: 'Bulk API' },
  { mode: 'single', label: 'Individual' },
  { mode: 'skip', label: 'Skip' },
]

function defaultSetting(site: CatalogRefreshPlan['sites'][number]): CatalogRefreshSiteSetting {
  return {
    siteKey: site.siteKey,
    mode: site.plugins.every(plugin => !plugin.supported)
      ? 'skip'
      : site.supportsBulk && site.siteKey !== 'umod.org' ? 'bulk' : 'single',
    intervalMs: 1000,
  }
}

function formatElapsed(seconds: number): string {
  return `${String(Math.floor(seconds / 60)).padStart(2, '0')}:${String(seconds % 60).padStart(2, '0')}`
}

function sourceLink(plugin: CatalogRefreshCandidate, disabled: boolean) {
  if (!plugin.sourceUrl) return <span className={styles.muted}>—</span>
  if (disabled) return <span className={styles.muted} aria-label={`Source for ${plugin.name} unavailable during refresh`}>↗</span>
  return <a className={styles.sourceLink} href={plugin.sourceUrl} target="_blank" rel="noopener noreferrer"
    title={plugin.sourceUrl} aria-label={`Open source for ${plugin.name}`}>↗</a>
}

/** Catalog metadata only. Never downloads plugin files or modifies Rust installations. */
export function CatalogRefreshDialog({ onClose, onComplete }: Props) {
  const [plan, setPlan] = useState<CatalogRefreshPlan | null>(null)
  const [settings, setSettings] = useState<CatalogRefreshSiteSetting[]>([])
  const [activeSiteKey, setActiveSiteKey] = useState<string | null>(null)
  const [report, setReport] = useState<CatalogRefreshReport | null>(null)
  const [loading, setLoading] = useState(true)
  const [running, setRunning] = useState(false)
  const [error, setError] = useState('')
  const [attempted, setAttempted] = useState(false)
  const [elapsedSeconds, setElapsedSeconds] = useState(0)
  const startedAt = useRef<number | null>(null)

  useEffect(() => {
    if (!running) return
    const timer = window.setInterval(() => {
      if (startedAt.current !== null) {
        setElapsedSeconds(Math.floor((Date.now() - startedAt.current) / 1000))
      }
    }, 1000)
    return () => window.clearInterval(timer)
  }, [running])

  useEffect(() => {
    const controller = new AbortController()
    void previewPluginCatalogRefresh(controller.signal).then(value => {
      if (controller.signal.aborted) return
      setPlan(value)
      setSettings(value.sites.map(defaultSetting))
    }).catch(() => {
      if (!controller.signal.aborted) setError('Could not load the Catalog refresh preview.')
    }).finally(() => {
      if (!controller.signal.aborted) setLoading(false)
    })
    return () => controller.abort()
  }, [])

  function configure(siteKey: string, patch: Partial<CatalogRefreshSiteSetting>): void {
    if (running) return
    setSettings(current => current.map(item => item.siteKey === siteKey ? { ...item, ...patch } : item))
  }

  async function run(): Promise<void> {
    if (running || loading || !plan || report) return
    startedAt.current = Date.now()
    setElapsedSeconds(0)
    setAttempted(true)
    setRunning(true)
    setError('')
    try {
      const result = await runPluginCatalogRefresh({ sites: settings })
      setReport(result)
      onComplete()
    } catch (exception) {
      setError(exception instanceof HttpError
        ? exception.problemDetails?.detail || `Refresh failed (HTTP ${exception.status}).`
        : 'Catalog refresh failed. Check the Catalog service and try again.')
      // The synchronous API may have saved partial results before a timeout.
      onComplete()
    } finally {
      if (startedAt.current !== null) {
        setElapsedSeconds(Math.floor((Date.now() - startedAt.current) / 1000))
      }
      setRunning(false)
    }
  }

  const close = () => { if (!running) onClose() }
  const unsupported = plan?.sites.flatMap(site => site.plugins
    .filter(plugin => !plugin.supported)
    .map(plugin => ({ ...plugin, siteKey: site.siteKey }))) ?? []
  const showingUnsupported = activeSiteKey === unsupportedTab && unsupported.length > 0
  const activeSite = showingUnsupported
    ? undefined
    : plan?.sites.find(site => site.siteKey === activeSiteKey) ?? plan?.sites[0]
  const activeSetting = activeSite && settings.find(item => item.siteKey === activeSite.siteKey)
  const supportedCount = activeSite?.plugins.filter(plugin => plugin.supported).length ?? 0
  const bulkExcludedCount = activeSite?.plugins.filter(plugin => plugin.supported && !plugin.bulkSupported).length ?? 0
  const hasWork = plan?.sites.some(site => site.plugins.some(plugin => plugin.supported)
    && settings.some(setting => setting.siteKey === site.siteKey && setting.mode !== 'skip')) ?? false
  const activeResults = activeSite && report
    ? report.results.filter(result => result.siteKey === activeSite.siteKey)
    : []

  return <Modal titleId="catalog-refresh-title" onClose={close} className={styles.modal}>
    <div className={styles.dialog}>
      <header className={styles.header}>
        <div>
          <h2 id="catalog-refresh-title">Refresh catalog versions</h2>
          <p className={styles.description}>Catalog versions only — no downloads or installation.</p>
        </div>
        <button type="button" className={styles.closeButton} aria-label="Close dialog"
          title="Close" disabled={running} onClick={close}><span aria-hidden="true">×</span></button>
      </header>

      <div className={styles.content}>
        {loading && <p role="status">Analyzing catalog sources…</p>}
        {error && <p role="alert" className={styles.error}>{error}</p>}
        {plan && <>
          <div className={styles.overview}>
            <span><strong>{plan.totalPlugins}</strong> plugins · <strong>{plan.sites.length}</strong> sites</span>
            {report
              ? <span role="status">{report.updated} updated · {report.unchanged} unchanged · {report.failed} failed · {report.skipped} skipped</span>
              : running && <span role="status">Checking sources… Keep the dialog open.</span>}
          </div>

          {attempted && <section className={styles.progressSection} aria-label="Catalog refresh progress">
            <div className={styles.progressHeading}>
              <strong>{running ? 'Checking sources…' : report ? 'Refresh finished' : 'Refresh interrupted'}</strong>
              <span aria-label="Elapsed time">Elapsed: {formatElapsed(elapsedSeconds)}</span>
            </div>
            <div className={styles.progressTrack} role="progressbar" aria-label="Catalog refresh progress"
              aria-valuemin={report ? 0 : undefined}
              aria-valuemax={report ? report.total : undefined}
              aria-valuenow={report ? report.results.length : undefined}
              aria-valuetext={report
                ? `${report.results.length} of ${report.total} results received (including failures and skips)`
                : running ? 'Working; exact progress is unavailable until the API responds.' : 'Refresh ended without a complete report.'}>
              <div className={report ? styles.progressComplete : running ? styles.progressIndeterminate : styles.progressStopped}
                style={report ? { width: `${report.total === 0 ? 100 : Math.min(100, report.results.length * 100 / report.total)}%` } : undefined} />
            </div>
            {running && <p className={styles.progressNote}>The Catalog API returns individual outcomes when the request finishes.</p>}
          </section>}

          <nav className={styles.siteTabs} aria-label="Catalog sites">
            {plan.sites.map(site => <button
              key={site.siteKey}
              type="button"
              className={styles.siteTab}
              disabled={running}
              aria-pressed={!showingUnsupported && activeSite?.siteKey === site.siteKey}
              onClick={() => setActiveSiteKey(site.siteKey)}>
              {site.siteKey} <span className={styles.count}>{site.plugins.length}</span>
            </button>)}
            {unsupported.length > 0 && <button
              type="button"
              className={styles.siteTab}
              disabled={running}
              aria-pressed={showingUnsupported}
              onClick={() => setActiveSiteKey(unsupportedTab)}>
              Unsupported <span className={styles.count}>{unsupported.length}</span>
            </button>}
          </nav>

          {showingUnsupported ? <>
            <div className={styles.siteHeader}>
              <div><h3>Unsupported updaters</h3>
                <p className={styles.description}>No registered provider for these sources. They will be skipped.</p>
              </div>
            </div>
            <div className={styles.tableViewport}>
              <table className={styles.table}>
                <thead><tr><th className={styles.pluginColumn}>Plugin</th><th>Site</th><th className={styles.checkedColumn}>Known version</th><th className={styles.sourceColumn}>Source</th></tr></thead>
                <tbody>{unsupported.map(plugin => <tr key={plugin.pluginId}>
                  <td className={styles.pluginName}>{plugin.name}</td>
                  <td>{plugin.siteKey}</td>
                  <td className={styles.checkedColumn}>{plugin.currentKnownVersion || 'Unknown'}</td>
                  <td className={styles.sourceColumn}>{sourceLink(plugin, running)}</td>
                </tr>)}</tbody>
              </table>
            </div>
          </> : activeSite && <>
            <div className={styles.siteHeader}>
              <div><h3>{activeSite.siteKey}</h3>
                <p className={styles.description}>{supportedCount} supported of {activeSite.plugins.length} plugins</p>
              </div>
              {!report && <div className={styles.strategyControls}>
                <div className={styles.strategyLabel}>Update method</div>
                <div className={styles.strategyButtons} role="group" aria-label={`${activeSite.siteKey} update method`}>
                  {strategies.map(({ mode, label }) => {
                    const unsupportedMode = mode === 'bulk' && !activeSite.supportsBulk
                      || mode === 'single' && supportedCount === 0
                    return <button
                      key={mode}
                      type="button"
                      className={styles.strategyButton}
                      aria-pressed={activeSetting?.mode === mode}
                      title={unsupportedMode ? 'This update method is unavailable for this site.' : undefined}
                      disabled={running || unsupportedMode}
                      onClick={() => configure(activeSite.siteKey, { mode })}>{label}</button>
                  })}
                </div>
                {activeSetting?.mode === 'single' && <label className={styles.interval}>
                  Interval (ms)
                  <input type="number" aria-label={`${activeSite.siteKey} interval (ms)`}
                    min={250} max={60000} step={250}
                    value={activeSetting.intervalMs} disabled={running}
                    onChange={event => configure(activeSite.siteKey, {
                      intervalMs: Math.min(60000, Math.max(250, Number(event.target.value) || 1000)),
                    })} />
                </label>}
              </div>}
            </div>

            {activeSetting?.mode === 'bulk' && bulkExcludedCount > 0 && !report && <p className={styles.notice}>
              {bulkExcludedCount} source(s) support individual checks only and will be skipped in Bulk mode.
            </p>}

            <div className={styles.tableViewport} key={activeSite.siteKey}>
              {report ? <table className={styles.table}>
                <thead><tr><th className={styles.pluginColumn}>Plugin</th><th>Status</th><th>Detail</th></tr></thead>
                <tbody>{activeResults.map(result => <tr key={result.pluginId}>
                  <td className={styles.pluginName}>{result.name}</td>
                  <td><span className={styles.resultStatus}>{result.status}</span></td>
                  <td className={styles.detail}>{result.detail || '—'}</td>
                </tr>)}</tbody>
              </table> : <table className={styles.table}>
                <thead><tr><th className={styles.pluginColumn}>Plugin</th><th>Known version</th><th className={styles.checkedColumn}>Last check</th><th className={styles.sourceColumn}>Source</th></tr></thead>
                <tbody>{activeSite.plugins.map(plugin => <tr key={plugin.pluginId}>
                  <td className={styles.pluginName}>{plugin.name}
                    {!plugin.supported && <span className={styles.pluginNotice}>Unsupported</span>}
                    {plugin.supported && !plugin.bulkSupported && <span className={styles.pluginNotice}>Individual only</span>}
                  </td>
                  <td>{plugin.currentKnownVersion || 'Unknown'}</td>
                  <td className={styles.checkedColumn}>{plugin.lastCheckedDate === '0001-01-01' ? 'Never' : plugin.lastCheckedDate}</td>
                  <td className={styles.sourceColumn}>{sourceLink(plugin, running)}</td>
                </tr>)}</tbody>
              </table>}
            </div>
          </>}
        </>}
      </div>

      <footer className={styles.footer}>
        <span className={styles.footerHint}>{running ? 'Refresh in progress — controls are locked' : report ? 'Refresh complete' : 'One configuration for all sites'}</span>
        <button type="button" disabled={running} onClick={close}>{report ? 'Done' : 'Cancel'}</button>
        <button type="button" className={styles.primary}
          disabled={loading || running || !hasWork || report !== null}
          onClick={() => void run()}>{running ? 'Refreshing…' : 'Refresh selected'}</button>
      </footer>
    </div>
  </Modal>
}
