import { useCallback, useEffect, useRef, useState } from 'react'

import { getPluginCatalogSites, HttpError, resolvePluginCatalogContentUrl, type PluginDetailsDto, type RuntimePluginResponse } from '../../../shared/api'
import { Badge } from '../../../shared/ui/Badge'
import { asPluginsApiError, getPluginsErrorMessage } from '../model/plugins-error'
import { PluginsDialog } from '../components/PluginsDialog'
import { PluginDetailsPage } from '../catalog/PluginDetailsPage'
import { CSharpScriptFile } from '../components/CSharpScriptFile'
import { installedPluginsApi, type InstalledPluginsApi } from './api'
import styles from './InstalledPluginsPage.module.css'

type PluginStateFilter = 'all' | 'enabled' | 'disabled' | 'conflict'

/** Compare only simple numeric versions; never claim an update for ambiguous strings. */
function hasNewerCatalogVersion(installed: string | null, available: string | null): boolean {
  const numeric = /^\d+(?:\.\d+){1,3}$/
  if (!installed || !available || !numeric.test(installed) || !numeric.test(available)) return false
  const left = installed.split('.').map(Number)
  const right = available.split('.').map(Number)
  if (![...left, ...right].every(Number.isSafeInteger)) return false
  for (let index = 0; index < Math.max(left.length, right.length); index++) {
    if ((right[index] ?? 0) !== (left[index] ?? 0)) return (right[index] ?? 0) > (left[index] ?? 0)
  }
  return false
}

interface MutationFailure {
  path: string
  message: string
  /** Physical placement reported by the failed operation, not Oxide load state. */
  reportedState: string | null
}

interface InstalledPluginsPageProps {
  api?: InstalledPluginsApi
  getCatalogSites?: typeof getPluginCatalogSites
}

function physicalStateFromError(error: unknown): string | null {
  if (!(error instanceof HttpError) || error.status !== 502) {
    return null
  }

  const state = asPluginsApiError(error.responseBody)?.details?.state
  return typeof state === 'string' ? state : null
}

function displayedFileState(
  plugin: RuntimePluginResponse,
  readError: string | null,
  failure: MutationFailure | null,
): string {
  // A failed follow-up GET must not mask the physical state returned by a 502.
  return readError !== null && failure?.path === plugin.path &&
    failure.reportedState !== null ? failure.reportedState : plugin.state
}

function stateLabel(state: string): string {
  switch (state) {
    case 'enabled': return 'Enabled'
    case 'disabled': return 'Disabled'
    case 'conflict': return 'Conflict'
    default: return 'Unknown'
  }
}

/** Installed scripts are read directly from Runtime, independent of Git/Baseline. */
export function InstalledPluginsPage({ api = installedPluginsApi, getCatalogSites = getPluginCatalogSites }: InstalledPluginsPageProps) {
  const [plugins, setPlugins] = useState<RuntimePluginResponse[] | null>(null)
  const [loading, setLoading] = useState(false)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [mutationFailure, setMutationFailure] = useState<MutationFailure | null>(null)
  const [pendingMutations, setPendingMutations] = useState<Readonly<Record<string, 'enabling' | 'disabling'>>>({})
  const [catalogByScript, setCatalogByScript] = useState<Record<string, PluginDetailsDto>>({})
  const [catalogLoading, setCatalogLoading] = useState(false)
  const [catalogError, setCatalogError] = useState<string | null>(null)
  const [selectedUpload, setSelectedUpload] = useState<RuntimePluginResponse | null>(null)
  const [chosenFile, setChosenFile] = useState<File | null>(null)
  const [uploading, setUploading] = useState(false)
  const [uploaded, setUploaded] = useState<string | null>(null)
  const [fileError, setFileError] = useState<string | null>(null)
  const [dragging, setDragging] = useState(false)
  const [openedCatalogId, setOpenedCatalogId] = useState<string | null>(null)
  const [catalogRevision, setCatalogRevision] = useState(0)
  const fileInputRef = useRef<HTMLInputElement | null>(null)
  const [search, setSearch] = useState('')
  const [filter, setFilter] = useState<PluginStateFilter>('all')
  const requestRef = useRef<AbortController | null>(null)
  const pendingRef = useRef<Set<string>>(new Set())

  const reload = useCallback(async (): Promise<void> => {
    requestRef.current?.abort()
    const controller = new AbortController()
    requestRef.current = controller
    setLoading(true)
    setLoadError(null)

    try {
      const response = await api.list(controller.signal)
      if (!controller.signal.aborted) {
        setPlugins(response.plugins)
      }
    } catch (error: unknown) {
      if (!controller.signal.aborted) {
        setLoadError(getPluginsErrorMessage(error))
      }
    } finally {
      if (!controller.signal.aborted && requestRef.current === controller) {
        setLoading(false)
        requestRef.current = null
      }
    }
  }, [api])

  useEffect(() => {
    void reload()
    return () => requestRef.current?.abort()
  }, [reload])

  useEffect(() => {
    if (plugins === null) return
    const controller = new AbortController()
    // Keep current metadata visible while refreshing after closing the card.
    // A successful resolve replaces it; a failed resolve clears it.
    setCatalogError(null)

    const names = [...new Map<string, string>(plugins.map(plugin => [plugin.name.toLowerCase(), plugin.name] as const)).values()]
    if (names.length === 0) {
      setCatalogByScript({})
      setCatalogLoading(false)
      return () => controller.abort()
    }

    setCatalogLoading(true)
    async function enrich(): Promise<void> {
      try {
        // The published Catalog endpoint accepts 1–200 script names per request.
        const batches: string[][] = []
        for (let index = 0; index < names.length; index += 200) batches.push(names.slice(index, index + 200))
        const resolved = await Promise.all(batches.map(batch => api.resolveCatalog(batch, controller.signal)))
        const references = Object.assign({}, ...resolved.map(result => result.matches)) as Record<string, string>
        const ids = [...new Set(Object.values(references))]
        const results = await Promise.allSettled(ids.map(id => api.getCatalogPlugin(id, controller.signal)))
        if (controller.signal.aborted) return

        const byId = new Map<string, PluginDetailsDto>()
        results.forEach((result, index) => {
          if (result.status === 'fulfilled') byId.set(ids[index], result.value)
        })
        const mapped: Record<string, PluginDetailsDto> = {}
        for (const [name, id] of Object.entries(references)) {
          const detail = byId.get(id)
          if (detail) mapped[name.toLowerCase()] = detail
        }
        setCatalogByScript(mapped)
        if (results.some(result => result.status === 'rejected')) {
          setCatalogError('Some catalog details could not be loaded. Runtime controls remain available.')
        }
      } catch {
        if (!controller.signal.aborted) {
          setCatalogByScript({})
          setCatalogError('Catalog matching is unavailable. Runtime controls remain available.')
        }
      } finally {
        if (!controller.signal.aborted) setCatalogLoading(false)
      }
    }
    void enrich()
    return () => controller.abort()
  }, [api, plugins, catalogRevision])

  function closeUpload(): void {
    if (uploading) return
    setUploaded(null)
    setSelectedUpload(null)
    setChosenFile(null)
    setFileError(null)
    setDragging(false)
  }

  function selectFile(file: File | null): void {
    if (uploading || uploaded !== null) return
    if (file !== null) {
      const targetName = selectedUpload?.path.split('/').at(-1)
      const zip = /\.zip$/i.test(file.name)
      const script = /\.cs$/i.test(file.name)
      if (!zip && (!script || file.name !== targetName)) {
        setFileError('Choose a ZIP archive or a .cs file with exactly the installed script name.')
        setChosenFile(null)
        return
      }
      const maxBytes = 20 * 1024 * 1024
      if (file.size === 0 || file.size > maxBytes) {
        setFileError(zip ? 'Choose a nonempty ZIP archive no larger than 20 MiB.'
          : 'Choose a nonempty .cs file no larger than 20 MiB.')
        setChosenFile(null)
        return
      }
    }
    setFileError(null)
    setChosenFile(file)
  }

  async function upload(): Promise<void> {
    if (!selectedUpload || !chosenFile || uploading || uploaded !== null) return
    setUploading(true)
    setFileError(null)
    try {
      if (/\.zip$/i.test(chosenFile.name)) {
        const result = await api.uploadArchive(selectedUpload.path, chosenFile)
        setUploaded(result.changed
          ? `ZIP stored as ${result.storedArchive}. No extraction, Git commit or installed plugin update was performed.`
          : `ZIP at ${result.storedArchive} is already identical. No files were changed.`)
      } else {
        const result = await api.uploadScript(selectedUpload.path, chosenFile)
        setUploaded(result.changed
          ? 'Runtime script replaced. Review Runtime Changes and explicitly Commit + Push it when ready.'
          : 'The uploaded script is identical to the existing Runtime file. No changes were written.')
        // Only a .cs upload changes the installed Runtime script.
        await reload()
      }
    } catch (error: unknown) {
      setFileError(getPluginsErrorMessage(error))
    } finally {
      setUploading(false)
    }
  }

  async function toggle(plugin: RuntimePluginResponse): Promise<void> {
    if (loadError !== null || pendingRef.current.has(plugin.path) ||
      (plugin.state !== 'enabled' && plugin.state !== 'disabled')) {
      return
    }

    pendingRef.current.add(plugin.path)
    setPendingMutations(current => ({
      ...current,
      [plugin.path]: plugin.state === 'enabled' ? 'disabling' : 'enabling',
    }))
    setMutationFailure(null)

    try {
      await api.setEnabled({ path: plugin.path, enabled: plugin.state === 'disabled' })
    } catch (error: unknown) {
      setMutationFailure({
        path: plugin.path,
        message: getPluginsErrorMessage(error),
        reportedState: physicalStateFromError(error),
      })
    } finally {
      // A 502 can be returned after the physical rename. Always re-read the
      // backend, including on success, rather than optimistically changing state.
      await reload()
      pendingRef.current.delete(plugin.path)
      setPendingMutations(current => {
        const next = { ...current }
        delete next[plugin.path]
        return next
      })
    }
  }

  const normalizedSearch = search.trim().toLocaleLowerCase()
  const visible = (plugins ?? []).filter(plugin => {
    const metadata = catalogByScript[plugin.name.toLowerCase()]
    const matchesSearch = plugin.name.toLocaleLowerCase().includes(normalizedSearch) ||
      plugin.path.toLocaleLowerCase().includes(normalizedSearch) ||
      Boolean(metadata?.name.toLocaleLowerCase().includes(normalizedSearch)) ||
      Boolean(metadata?.author?.toLocaleLowerCase().includes(normalizedSearch))
    return matchesSearch && (filter === 'all' || displayedFileState(plugin, loadError, mutationFailure) === filter)
  })
  const enabledCount = (plugins ?? []).filter(plugin => displayedFileState(plugin, loadError, mutationFailure) === 'enabled').length
  const disabledCount = (plugins ?? []).filter(plugin => displayedFileState(plugin, loadError, mutationFailure) === 'disabled').length
  const conflictCount = (plugins ?? []).filter(plugin => displayedFileState(plugin, loadError, mutationFailure) === 'conflict').length

  // In-place detail mode retains search/filter and keeps /plugins/installed unchanged.
  // No Catalog route transition or browser history mutation is performed.
  if (openedCatalogId !== null) {
    return (
      <PluginDetailsPage
        pluginId={openedCatalogId}
        onClose={() => { setOpenedCatalogId(null); setCatalogRevision(value => value + 1) }}
        api={{ getPlugin: api.getCatalogPlugin }}
        getSites={getCatalogSites}
      />
    )
  }

  return (
    <main className={styles.page}>
      <header className={styles.header}>
        <div>
          <p className={styles.eyebrow}>Plugins / Runtime</p>
          <h1>Installed plugins</h1>
          <p className={styles.description}>Manage Oxide C# scripts on this Rust server.</p>
        </div>
        <button className={styles.button} disabled={loading} onClick={() => void reload()} type="button">
          {loading ? 'Refreshing…' : '↻ Refresh'}
        </button>
      </header>

      {plugins !== null && (
        <p className={styles.counts}>
          {plugins.length} installed · {enabledCount} enabled · {disabledCount} disabled
          {conflictCount > 0 && ' · ' + conflictCount + ' conflicts'}
        </p>
      )}

      <div className={styles.filters}>
        <label className={styles.field}>
          Search
          <input
            onChange={event => setSearch(event.target.value)}
            placeholder="Plugin name"
            type="search"
            value={search}
          />
        </label>
        <label className={styles.field}>
          State
          <select onChange={event => setFilter(event.target.value as PluginStateFilter)} value={filter}>
            <option value="all">All states</option>
            <option value="enabled">Enabled</option>
            <option value="disabled">Disabled</option>
            <option value="conflict">Conflict</option>
          </select>
        </label>
      </div>

      {catalogError !== null && <p className={styles.catalogWarning} role="status">{catalogError}</p>}

      {mutationFailure !== null && (
        <p className={styles.error} role="alert">
          {mutationFailure.message}
          {mutationFailure.reportedState !== null &&
            ' Physical file state reported: ' + stateLabel(mutationFailure.reportedState) +
              '. Oxide load state is not verified.'}
        </p>
      )}
      {loadError !== null && (
        <div className={styles.error} role="alert">
          Could not refresh installed plugins: {loadError}
          {plugins !== null && ' Displayed data may be outdated; actions are blocked.'}
          <button className={styles.retryButton} onClick={() => void reload()} type="button">
            Retry
          </button>
        </div>
      )}

      {plugins === null && loadError === null && (
        <p aria-busy="true" className={styles.placeholder}>Loading installed plugins…</p>
      )}

      {plugins !== null && (
        <div className={styles.tableScroll}>
          <table className={styles.table}>
            <thead>
              <tr>
                <th scope="col">Plugin</th>
                <th scope="col">Versions</th>
                <th scope="col">State</th>
                <th scope="col">Actions</th>
              </tr>
            </thead>
            <tbody>
              {visible.map(plugin => {
                const state = displayedFileState(plugin, loadError, mutationFailure)
                const pendingAction = pendingMutations[plugin.path]
                const pending = pendingAction !== undefined
                const toggleAllowed = (state === 'enabled' || state === 'disabled') &&
                  loadError === null && !loading
                const action = state === 'enabled' ? 'Disable' : 'Enable'
                const metadata = catalogByScript[plugin.name.toLowerCase()]
                const updateAvailable = hasNewerCatalogVersion(
                  plugin.installedVersion, metadata?.currentKnownVersion ?? null,
                )

                return (
                  <tr key={plugin.path}>
                    <td>
                      <div className={styles.pluginIdentity}>
                        {metadata?.icon ? (
                          <img
                            alt=""
                            className={styles.pluginIcon}
                            src={resolvePluginCatalogContentUrl(metadata.icon.thumbnailAccessUrl)}
                          />
                        ) : <span aria-hidden="true" className={styles.pluginIconFallback}>CS</span>}
                        <div className={styles.pluginText}>
                          {metadata ? (
                            <button
                              aria-label={`Open ${metadata.name} details`}
                              className={styles.pluginOpen}
                              onClick={() => setOpenedCatalogId(metadata.id)}
                              type="button"
                            >
                              <strong className={styles.pluginName}>{metadata.name}</strong>
                              {metadata.author && <span className={styles.pluginAuthor}>by {metadata.author}</span>}
                            </button>
                          ) : null}
                          <CSharpScriptFile scriptName={plugin.name} compact />
                        </div>
                      </div>
                    </td>
                    <td>
                      <div className={styles.versions}>
                        <div className={styles.versionLine}>
                          <span>Installed</span>
                          <strong>{plugin.installedVersion ?? '—'}</strong>
                        </div>
                        <div className={styles.versionLine}>
                          <span>Catalog</span>
                          <strong>{metadata ? (metadata.currentKnownVersion ?? '—') : catalogLoading ? '…' : 'Not found'}</strong>
                          {updateAvailable && (
                            <span className={styles.updateArrow} aria-label="Update available" title="Catalog version is newer">↑</span>
                          )}
                        </div>
                      </div>
                    </td>
                    <td>
                      <div className={styles.stateColumn}>
                        {state === 'conflict' ? (
                          <span className={styles.conflictState}>
                            <Badge tone="warning">Conflict</Badge>
                            <span className={styles.unavailable}>Resolve file conflict</span>
                          </span>
                        ) : state === 'enabled' || state === 'disabled' ? (
                          <button
                            aria-label={(pending ? (pendingAction === 'enabling' ? 'Enabling ' : 'Disabling ') : action + ' ') + plugin.name}
                            aria-busy={pending}
                            className={[
                              styles.stateButton,
                              state === 'enabled' ? styles.stateEnabled : styles.stateDisabled,
                              pending ? styles.statePending : '',
                            ].filter(Boolean).join(' ')}
                            disabled={!toggleAllowed || pending}
                            onClick={() => void toggle(plugin)}
                            type="button"
                          >
                            <span
                              aria-hidden="true"
                              className={styles.stateIcon}
                              data-state-icon={pending ? 'processing' : state}
                            >
                              {pending ? (
                                <svg className={styles.stateSpinner} viewBox="0 0 24 24" fill="none">
                                  <circle cx="12" cy="12" r="9" stroke="currentColor" strokeWidth="3" strokeDasharray="35 22" />
                                </svg>
                              ) : state === 'enabled' ? (
                                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="3" strokeLinecap="square" strokeLinejoin="miter">
                                  <path d="m4 12 5 5 11-11" />
                                </svg>
                              ) : (
                                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5">
                                  <circle cx="12" cy="12" r="9" />
                                  <path d="M7 12h10" />
                                </svg>
                              )}
                            </span>
                            <span>{pendingAction === 'enabling' ? 'Enabling…' : pendingAction === 'disabling' ? 'Disabling…' : stateLabel(state)}</span>
                          </button>
                        ) : <span className={styles.unavailable}>Unavailable</span>}
                      </div>
                    </td>
                    <td>
                      <button
                        aria-label={(updateAvailable ? 'Update ' : 'Upload / Change ') + plugin.name}
                        className={[styles.button, updateAvailable ? styles.updateAction : ''].filter(Boolean).join(' ')}
                        disabled={loadError !== null || loading || pending}
                        onClick={() => { setSelectedUpload(plugin); setChosenFile(null); setFileError(null); setUploaded(null) }}
                        type="button"
                      >
                        {updateAvailable ? '↑ Update' : 'Upload / Change'}
                      </button>
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
          {plugins.length === 0 && <p className={styles.placeholder}>No installed C# plugins found.</p>}
          {plugins.length > 0 && visible.length === 0 && (
            <p className={styles.placeholder}>No plugins match the current filters.</p>
          )}
        </div>
      )}

      {selectedUpload !== null && (
        <PluginsDialog
          title={`Upload / change ${selectedUpload.name}`}
          onClose={closeUpload}
          footer={
            <>
              <button className={styles.button} disabled={uploading} onClick={closeUpload} type="button">{uploaded ? 'Done' : 'Cancel'}</button>
              {!uploaded && <button className={styles.button} disabled={uploading || !chosenFile} onClick={() => void upload()} type="button">{uploading ? 'Uploading…' : 'Upload File'}</button>}
            </>
          }
        >
          <p className={styles.uploadIntro}>Choose a matching .cs script to replace Runtime, or a ZIP archive to store unchanged for {selectedUpload.name}.</p>
          <div
            className={[styles.dropZone, dragging ? styles.dropZoneActive : ''].filter(Boolean).join(' ')}
            onDragEnter={event => { event.preventDefault(); setDragging(true) }}
            onDragOver={event => { event.preventDefault(); setDragging(true) }}
            onDragLeave={event => { event.preventDefault(); setDragging(false) }}
            onDrop={event => {
              event.preventDefault()
              setDragging(false)
              if (!uploading) selectFile(event.dataTransfer.files?.[0] ?? null)
            }}
          >
            <span className={styles.dropIcon} aria-hidden="true">↓</span>
            <strong>Drop a .cs or .zip file here</strong>
            <span className={styles.dropOr}>or</span>
            <button className={styles.chooseFile} type="button" onClick={() => fileInputRef.current?.click()}>
              Choose file
            </button>
            <input
              ref={fileInputRef}
              aria-label="Plugin package"
              accept=".cs,.zip"
              disabled={uploading || uploaded !== null}
              className={styles.hiddenFileInput}
              onChange={event => selectFile(event.target.files?.[0] ?? null)}
              type="file"
            />
          </div>
          {chosenFile && <p className={styles.selectedFile}>Selected: {chosenFile.name}</p>}
          {uploaded && <p className={styles.selectedFile} role="status">{uploaded}</p>}
          {fileError && <p className={styles.uploadError} role="alert">{fileError}</p>}
          <p className={styles.dialogNotice}>
            .cs replaces the existing Runtime script in Staging + Development; review Runtime Changes and commit explicitly.
            .zip is stored as an opaque archive in the Plugins service state and replaces an earlier archive for this script.
            ZIP contents are never extracted or installed. Neither upload performs an automatic Git commit or Oxide reload.
          </p>
        </PluginsDialog>
      )}
    </main>
  )
}
