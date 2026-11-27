import { useEffect, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { getPluginCatalogFolders, getPluginCatalogSites, getPluginCatalogTags, resolvePluginCatalogContentUrl, type FolderDto, type SiteDto, type TagDto, type PluginSummaryDto, type PluginVersionDto } from '../../../shared/api'
import { PluginCard, PluginRow } from '../../catalog-prototype/PluginParts'
import type { LibraryPlugin } from '../../catalog-prototype/model'
import styles from '../../catalog-prototype/prototype.module.css'
import { pluginCatalogApi, type PluginCatalogApi } from './api'
import { PluginEditor } from './PluginEditor'
import { VersionRefreshCell } from './VersionRefreshCell'
import { LibraryManager } from './LibraryManager'
import { CatalogImportDialog } from './CatalogImportDialog'
import { CatalogWipeDialog } from './CatalogWipeDialog'
import { CatalogRefreshDialog } from './CatalogRefreshDialog'
import { exportPluginCatalog } from '../../../shared/api/plugin-catalog-client'
import actionStyles from './CatalogActions.module.css'

const pageSize = 12
interface CatalogPageProps { api?: Pick<PluginCatalogApi, 'listPlugins'> & Partial<Pick<PluginCatalogApi, 'refreshPluginVersion'>>; getSites?: typeof getPluginCatalogSites; getTags?: typeof getPluginCatalogTags; getFolders?: typeof getPluginCatalogFolders }
type Result = Awaited<ReturnType<PluginCatalogApi['listPlugins']>>
type Options = { sites: SiteDto[]; tags: TagDto[]; folders: FolderDto[] }

function toLibraryPlugin(plugin: PluginSummaryDto, sites: SiteDto[]): LibraryPlugin {
  return {
    id: plugin.id, slug: plugin.slug, name: plugin.name,
    author: plugin.author ?? undefined, description: plugin.shortDescription || undefined,
    iconUrl: plugin.icon ? resolvePluginCatalogContentUrl(plugin.icon.thumbnailAccessUrl) : undefined,
    lastUpdate: plugin.lastPublishedDate ?? undefined,
    sources: plugin.sources.map(source => ({ site: sites.find(site => site.id === source.siteId)?.name ?? source.label ?? 'Website', url: source.url })),
    tags: plugin.tags, folders: plugin.folders.map(folder => folder.name),
    price: plugin.price !== null && plugin.currency !== null ? { amount: Number(plugin.price), currency: plugin.currency } : undefined,
  }
}

export function CatalogPage({ api = pluginCatalogApi, getSites = getPluginCatalogSites, getTags = getPluginCatalogTags, getFolders = getPluginCatalogFolders }: CatalogPageProps) {
  const navigate = useNavigate()
  const [query, setQuery] = useSearchParams()
  const requestedPage = Number(query.get('page'))
  const page = Number.isSafeInteger(requestedPage) && requestedPage >= 1 && requestedPage <= 2147483647
    ? requestedPage : 1
  const search = query.get('search') ?? ''
  const siteId = query.get('siteId') ?? ''
  const tagId = query.get('tagId') ?? ''
  const folderId = query.get('folderId') ?? ''
  const layout = query.get('layout') === 'cards' ? 'cards' : 'table'

  function changeQuery(patch: Record<string, string | null>): void {
    setQuery(previous => {
      const next = new URLSearchParams(previous)
      for (const [key, value] of Object.entries(patch)) {
        if (value) next.set(key, value)
        else next.delete(key)
      }
      return next
    })
  }

  function openPlugin(id: string): void {
    const searchParams = query.toString()
    navigate(`/plugins/catalog/${encodeURIComponent(id)}${searchParams ? `?${searchParams}` : ''}`)
  }

  const [creating, setCreating] = useState(false)
  const [importing, setImporting] = useState(false)
  const [wiping, setWiping] = useState(false)
  const [refreshAllOpen, setRefreshAllOpen] = useState(false)
  const [exporting, setExporting] = useState(false)
  const [exportError, setExportError] = useState('')
  const [managing, setManaging] = useState<Options | null>(null)
  const [input, setInput] = useState(search)
  const [refresh, setRefresh] = useState(0)
  const [options, setOptions] = useState<Options | null>(null)
  const [result, setResult] = useState<Result | null>(null)
  const [error, setError] = useState(false)

  useEffect(() => {
    // oxlint-disable-next-line react/set-state-in-effect -- browser history can restore a different search
    setInput(search)
  }, [search])

  useEffect(() => {
    const timer = window.setTimeout(() => {
      if (input.trim() === search) return
      setQuery(previous => {
        const next = new URLSearchParams(previous)
        if (input.trim()) next.set('search', input.trim())
        else next.delete('search')
        next.delete('page')
        return next
      }, { replace: true })
    }, 300)
    return () => window.clearTimeout(timer)
  }, [input, search, setQuery])

  useEffect(() => {
    const controller = new AbortController()
    // oxlint-disable-next-line react/set-state-in-effect -- discard data from the previous query
    setResult(null); setOptions(null); setError(false)
    void Promise.all([
      api.listPlugins({ page, pageSize, search, ...(siteId && { siteId }), ...(tagId && { tagId }), ...(folderId && { folderId }) }, controller.signal),
      getSites(controller.signal), getTags(controller.signal), getFolders(controller.signal),
    ]).then(([data, sites, tags, folders]) => {
      if (!controller.signal.aborted) { setResult(data); setOptions({ sites, tags, folders }) }
    }).catch(() => { if (!controller.signal.aborted) setError(true) })
    return () => controller.abort()
  }, [api, getSites, getTags, getFolders, page, search, siteId, tagId, folderId, refresh])

  const filters = [
    { label: 'Site', key: 'siteId', value: siteId, items: options?.sites ?? [] },
    { label: 'Tag', key: 'tagId', value: tagId, items: options?.tags ?? [] },
    { label: 'Folder', key: 'folderId', value: folderId, items: options?.folders ?? [] },
  ]
  const plugins = result && options
    ? result.items.map(item => ({ summary: item, view: toLibraryPlugin(item, options.sites) }))
    : []

  async function exportCatalog(): Promise<void> {
    if (exporting) return
    setExporting(true)
    setExportError('')
    try {
      const archive = await exportPluginCatalog()
      const url = URL.createObjectURL(archive)
      const link = document.createElement('a')
      link.href = url
      link.download = 'catalog.zip'
      document.body.append(link)
      link.click()
      link.remove()
      window.setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch {
      setExportError('Could not export the catalog. Check the Catalog service and local media files.')
    } finally {
      setExporting(false)
    }
  }

  function onVersionRefreshed(response: PluginVersionDto): void {
    // Update the visible catalog metadata without resetting search, page or filters.
    setResult(current => current === null ? null : ({
      ...current,
      items: current.items.map(item => item.id === response.pluginId
        ? { ...item, currentKnownVersion: response.latestVersion, lastPublishedDate: response.publishedDate, lastCheckedDate: response.lastCheckedDate }
        : item),
    }))
  }
  function onVersionRefreshFailed(pluginId: string): void {
    // The backend resets lastCheckedDate to Never on failed refreshes.
    // Show that state immediately while keeping the provider error visible.
    setResult(current => current === null ? null : ({
      ...current,
      items: current.items.map(item => item.id === pluginId
        ? { ...item, lastCheckedDate: '0001-01-01' }
        : item),
    }))
  }

  if (creating) return <main className={styles.page}><PluginEditor onCancel={() => setCreating(false)} onComplete={plugin => openPlugin(plugin.id)} /></main>
  return <main className={styles.page}>
    <header className={styles.header}><div><p className={styles.eyebrow}>Plugins</p><h1>Plugin catalog</h1><p className={styles.intro}>Explore known plugin catalog metadata.</p></div></header>
    <div className={`${styles.summary} ${actionStyles.actions}`}>
      <button className={`${actionStyles.action} ${actionStyles.primaryAction}`} type="button" onClick={() => setCreating(true)}>＋ Add Plugin</button>
      <button className={actionStyles.action} type="button" disabled={!options} onClick={() => setManaging(options)}>Manage library</button>
      <button className={actionStyles.action} type="button" aria-haspopup="dialog" onClick={() => setRefreshAllOpen(true)}>Refresh all versions…</button>
      <details className={actionStyles.menu}>
        <summary className={actionStyles.menuToggle}>Catalog actions ▾</summary>
        <div className={actionStyles.menuItems}>
          <button type="button" onClick={event => {
            event.currentTarget.closest('details')?.removeAttribute('open')
            setImporting(true)
          }}>Import catalog…</button>
          <button type="button" disabled={exporting} onClick={event => {
            event.currentTarget.closest('details')?.removeAttribute('open')
            void exportCatalog()
          }}>{exporting ? 'Exporting…' : 'Export catalog (ZIP)'}</button>
          <button className={actionStyles.wipeAction} type="button" aria-haspopup="dialog" onClick={event => {
            event.currentTarget.closest('details')?.removeAttribute('open')
            setWiping(true)
          }}>Wipe catalog…</button>
        </div>
      </details>
    </div>
    {exportError && <p role="alert" className={styles.error}>{exportError}</p>}
    {importing && <CatalogImportDialog onClose={() => setImporting(false)}
      onImported={() => { changeQuery({ page: null }); setRefresh(value => value + 1) }} />}
    {wiping && <CatalogWipeDialog onClose={() => setWiping(false)} />}
    {refreshAllOpen && <CatalogRefreshDialog onClose={() => setRefreshAllOpen(false)} onComplete={() => setRefresh(value => value + 1)} />}
    {managing && <LibraryManager initial={managing} onClose={() => setManaging(null)} onChanged={deleted => { changeQuery({ ...(deleted?.kind === 'sites' && deleted.id === siteId ? { siteId: null } : {}), ...(deleted?.kind === 'tags' && deleted.id === tagId ? { tagId: null } : {}), ...(deleted?.kind === 'folders' && deleted.id === folderId ? { folderId: null } : {}), page: null }); setRefresh(value => value + 1) }} />}
    <section aria-label="Catalog filters" className={styles.toolbar}>
      <label className={styles.search}>Search<input type="search" placeholder="Search plugins or authors" value={input} onChange={event => setInput(event.target.value)} /></label>
      {filters.map(filter => <label key={filter.label}>{filter.label}<select value={filter.value} onChange={event => changeQuery({ [filter.key]: event.target.value, page: null })}><option value="">All {filter.label.toLowerCase()}s</option>{filter.items.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label>)}
    </section>
    {error ? <div role="alert" className={styles.empty}>Catalog unavailable. <button type="button" onClick={() => setRefresh(value => value + 1)}>Retry</button></div> : !result ? <p aria-busy="true" className={styles.empty}>Loading catalog...</p> : <>
      <div className={styles.resultsBar}><span><strong>{result.totalItems}</strong> plugins <span className={styles.muted}>found</span></span><div className={styles.viewSwitch} aria-label="Catalog layout"><button type="button" aria-pressed={layout === 'table'} onClick={() => changeQuery({ layout: null })}>Table</button><button type="button" aria-pressed={layout === 'cards'} onClick={() => changeQuery({ layout: 'cards' })}>Cards</button></div></div>
      {plugins.length === 0 ? <p className={styles.empty}>No plugins match these filters.</p> : layout === 'table' ? <div className={styles.tableWrap}><table><thead><tr><th>Plugin</th><th>Sources</th><th>Tags</th><th>Price</th><th>Folders</th><th>Version</th><th>Last Update</th></tr></thead><tbody>{plugins.map(({ summary, view }) => <PluginRow
      key={summary.id}
      plugin={view}
      onOpen={() => openPlugin(summary.id)}
      versionCell={<VersionRefreshCell
        plugin={summary}
        refreshVersion={api.refreshPluginVersion ?? pluginCatalogApi.refreshPluginVersion}
        onSuccess={onVersionRefreshed}
        onFailure={onVersionRefreshFailed}
      />}
    />)}</tbody></table></div> : <div className={styles.cards}>{plugins.map(({ summary, view }) => <PluginCard key={summary.id} plugin={view} onOpen={() => openPlugin(summary.id)} />)}</div>}
      {result.totalItems > 0 && <nav className={styles.pagination} aria-label="Catalog pages"><span>Showing {(result.page - 1) * result.pageSize + 1}-{Math.min(result.page * result.pageSize, result.totalItems)} of {result.totalItems}</span><div><button type="button" disabled={result.page <= 1} onClick={() => changeQuery({ page: result.page - 1 > 1 ? String(result.page - 1) : null })}>Previous</button><span>Page {result.page} of {result.totalPages}</span><button type="button" disabled={result.page >= result.totalPages} onClick={() => changeQuery({ page: String(result.page + 1) })}>Next</button></div></nav>}
    </>}
  </main>
}

