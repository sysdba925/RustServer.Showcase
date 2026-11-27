import { useEffect, useState } from 'react'
import ReactMarkdown from 'react-markdown'
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom'

import { getPluginCatalogSites, HttpError, resolvePluginCatalogContentUrl, type PluginDetailsDto, type SiteDto } from '../../../shared/api'
import { PluginIcon, Price, TagList } from '../../catalog-prototype/PluginParts'
import type { LibraryPlugin } from '../../catalog-prototype/model'
import styles from '../../catalog-prototype/prototype.module.css'
import layout from './PluginCardLayout.module.css'
import { formatCatalogDate, formatCatalogTimestamp } from './catalogDates'
import detailStyles from './CatalogDetails.module.css'
import { pluginCatalogApi, type PluginCatalogApi } from './api'
import { PluginEditor } from './PluginEditor'
import { CatalogMedia } from './CatalogMedia'
import { CSharpScriptFile } from '../components/CSharpScriptFile'
import { Modal } from '../../catalog-prototype/Modal'

interface Props {
  /** Inline card mode keeps the Installed page mounted and its URL unchanged. */
  pluginId?: string
  onClose?: () => void
  api?: Pick<PluginCatalogApi, 'getPlugin'> & Partial<Pick<PluginCatalogApi,
    'updatePlugin' | 'uploadMedia' | 'createExternalMedia' | 'updateMedia' | 'deleteMedia' | 'updateIcon' | 'deletePlugin'>>
  getSites?: typeof getPluginCatalogSites
}

type State =
  | { status: 'loading' }
  | { status: 'not-found' }
  | { status: 'error' }
  | { status: 'ready'; plugin: PluginDetailsDto; sites: SiteDto[] }

export function PluginDetailsPage({ api = pluginCatalogApi, getSites = getPluginCatalogSites, pluginId: inlinePluginId, onClose }: Props) {
  const navigate = useNavigate()
  const location = useLocation()
  const catalogUrl = `/plugins/catalog${location.search}`
  const { pluginId: routePluginId } = useParams<{ pluginId: string }>()
  const pluginId = inlinePluginId ?? routePluginId
  const [state, setState] = useState<State>({ status: 'loading' })
  const [refresh, setRefresh] = useState(0)
  const [editing, setEditing] = useState(false)
  const [organizing, setOrganizing] = useState(false)
  const [deleting, setDeleting] = useState(false)
  const [deleteBusy, setDeleteBusy] = useState(false)
  const [deleteError, setDeleteError] = useState('')

  useEffect(() => {
    const controller = new AbortController()
    // oxlint-disable-next-line react/set-state-in-effect -- hide data from the previous request
    setState({ status: 'loading' })
    if (!pluginId) {
      setState({ status: 'not-found' })
      return () => controller.abort()
    }
    void api.getPlugin(pluginId, controller.signal).then(plugin => {
      return getSites(controller.signal).then(sites => {
        if (!controller.signal.aborted) setState({ status: 'ready', plugin, sites })
      }).catch(() => {
        if (!controller.signal.aborted) setState({ status: 'error' })
      })
    }).catch((error: unknown) => {
      if (!controller.signal.aborted) setState({ status: error instanceof HttpError && error.status === 404 ? 'not-found' : 'error' })
    })
    return () => controller.abort()
  }, [api, getSites, pluginId, refresh])

  return <main className={styles.page}>
    {(!editing || state.status !== 'ready') && <div className={layout.topline} data-testid="plugin-details-toolbar">
      {onClose ? (
        <button className={layout.back} onClick={onClose} type="button">← Back to Installed</button>
      ) : <Link className={layout.back} to={catalogUrl}>← Back to catalog</Link>}
      {state.status === 'ready' && (
        <button className={layout.action} disabled={organizing} onClick={() => setEditing(true)} type="button">✎ Edit plugin</button>
      )}
    </div>}
    {state.status === 'loading' && <p className={styles.empty} aria-busy="true">Loading plugin details...</p>}
    {state.status === 'not-found' && <section className={styles.empty}><h1>Plugin not found</h1><p>This catalog entry does not exist or is no longer available.</p></section>}
    {state.status === 'error' && <section className={styles.empty} role="alert"><h1>Plugin details unavailable</h1><p>Could not load catalog details.</p><button type="button" onClick={() => setRefresh(value => value + 1)}>Retry</button></section>}
    {state.status === 'ready' && (editing ? <PluginEditor plugin={state.plugin} api={{ ...pluginCatalogApi, ...api }} backLabel={onClose ? 'Back to Installed' : 'Back to catalog'} onBack={() => { if (onClose) onClose(); else navigate(catalogUrl) }} onCancel={() => { setEditing(false); setRefresh(value => value + 1) }} onComplete={plugin => { setState({ ...state, plugin }); setEditing(false) }} /> : <>
      <Details key={state.plugin.id} plugin={state.plugin} sites={state.sites} api={{ ...pluginCatalogApi, ...api }} onBusyChange={setOrganizing} onChange={patch => setState(current => current.status === 'ready' ? { ...current, plugin: { ...current.plugin, ...patch } } : current)} />
      <div className={layout.dangerArea}><p>Deleting a catalog entry does not remove installed Rust plugin files.</p><button className={layout.danger} type="button" disabled={organizing} onClick={() => { setDeleteError(''); setDeleting(true) }}>▣ Delete plugin</button></div>
    </>)}
    {deleting && state.status === 'ready' && <Modal titleId="delete-plugin-title" onClose={() => { if (!deleteBusy) setDeleting(false) }}><div className={styles.importBody}><h2 id="delete-plugin-title">Delete {state.plugin.name}?</h2><p>This permanently deletes the catalog entry, {state.plugin.sources.length} source(s), and {state.plugin.media.length} media item(s). Rust server plugin files are not affected.</p>{deleteError && <p role="alert" className={styles.error}>{deleteError}</p>}<button type="button" disabled={deleteBusy} onClick={() => setDeleting(false)}>Cancel</button> <button type="button" disabled={deleteBusy} onClick={() => { setDeleteBusy(true); setDeleteError(''); void (api.deletePlugin ?? pluginCatalogApi.deletePlugin)(state.plugin.id).then(() => { if (onClose) onClose(); else navigate(catalogUrl) }).catch((error: unknown) => setDeleteError(error instanceof HttpError ? error.problemDetails?.detail || error.message : 'Deletion failed. Please try again.')).finally(() => setDeleteBusy(false)) }}>{deleteBusy ? 'Deleting…' : 'Confirm delete'}</button></div></Modal>}
  </main>
}

function Details({ plugin, sites, api, onChange, onBusyChange }: {
  plugin: PluginDetailsDto
  sites: SiteDto[]
  api: PluginCatalogApi
  onChange: (patch: Partial<PluginDetailsDto>) => void
  onBusyChange: (busy: boolean) => void
}) {
  const icon: LibraryPlugin = {
    id: plugin.id, name: plugin.name, slug: plugin.slug, sources: [], tags: [], folders: [],
    iconUrl: plugin.icon ? resolvePluginCatalogContentUrl(plugin.icon.thumbnailAccessUrl) : undefined,
  }
  const price = plugin.price !== null && plugin.currency !== null ? { amount: Number(plugin.price), currency: plugin.currency } : undefined
  return <>
    <header className={layout.hero}>
      <div className={layout.avatar}><PluginIcon plugin={icon} /></div>
      <div className={layout.heroIdentity}>
        <p className={layout.kicker}>Plugin details</p>
        <h1 className={layout.heroTitle}>{plugin.name}</h1>
        <p className={layout.author}>by <strong>{plugin.author || 'Unknown author'}</strong></p>
        <div className={layout.scriptLine}>
          <span className={detailStyles.scriptLabel}>Script file</span>
          {plugin.scriptName ? <CSharpScriptFile scriptName={plugin.scriptName} /> : <span className={detailStyles.unmapped}>Not configured</span>}
        </div>
      </div>
    </header>

    <section className={layout.section} aria-labelledby="plugin-library-title">
      <div className={layout.sectionTitle}><div className={layout.heading}><span className={layout.index}>01</span><h2 id="plugin-library-title">Library</h2></div><p className={layout.sectionHint}>Sources, version and catalog organization</p></div>
      <div className={layout.library}>
        <div className={layout.librarySource}>
          <div>
            <span className={layout.fieldCaption}>Plugin sources</span>
            {plugin.sources.length ? <div className={layout.sourceEntries}>{plugin.sources.map(source => {
              const site = source.siteId ? sites.find(item => item.id === source.siteId)?.name ?? 'Unknown site' : 'External website'
              return <div className={layout.sourceEntry} key={source.id}>
                <span className={layout.siteBadge}>{site}</span>
                {source.label?.trim() && source.label.trim().toLocaleLowerCase() !== site.toLocaleLowerCase() && (
                  <a className={layout.sourceLink} href={source.url} target="_blank" rel="noreferrer">{source.label} ↗</a>
                )}
                <a className={layout.sourceUrl} href={source.url} target="_blank" rel="noreferrer">{source.url}</a>
              </div>
            })}</div> : <p className={layout.emptyText}>No sources yet.</p>}
          </div>
          {plugin.sources.length === 1 && <a className={layout.sourceAction} target="_blank" rel="noreferrer" href={plugin.sources[0].url}>Open plugin page ↗</a>}
        </div>
        <div className={layout.libraryFacts}>
          <div className={[layout.factsTop, layout.versionFacts].join(' ')}>
            <div><span className={layout.fieldCaption}>Catalog-known version</span><div className={layout.factMain}>{plugin.currentKnownVersion || '—'}</div></div>
          </div>
          <div className={layout.factsBottom}>
            <div><span className={layout.fieldCaption}>Last published date</span><div className={layout.factText}>{formatCatalogDate(plugin.lastPublishedDate)}</div></div>
            <div><span className={layout.fieldCaption}>Folders</span><div className={layout.factText}>{plugin.folders.map(folder => folder.name).join(', ') || '—'}</div></div>
          </div>
          <div className={layout.factAux}>
            <div><span className={layout.fieldCaption}>Tags</span><TagList tags={plugin.tags} /></div>
            <div><span className={layout.fieldCaption}>Price</span><div className={layout.factPrice}><Price price={price} tags={plugin.tags} /></div></div>
          </div>
        </div>
      </div>
    </section>

    <section className={layout.section} aria-labelledby="plugin-overview-title">
      <div className={layout.sectionTitle}><div className={layout.heading}><span className={layout.index}>02</span><h2 id="plugin-overview-title">Overview</h2></div><p className={layout.sectionHint}>Description and source documentation</p></div>
      <div className={layout.proseGrid}>
        <article className={layout.proseColumn}><h3>Description</h3><p className={plugin.description ? layout.proseText : layout.emptyText}>{plugin.description || 'No description yet.'}</p></article>
        <article className={layout.proseColumn}><h3>Source description</h3><div className={styles.markdown}><ReactMarkdown>{plugin.sourceDescription || '*No source description yet.*'}</ReactMarkdown></div></article>
      </div>
    </section>

    <div className={layout.lowerGrid}>
      <section className={layout.section} aria-labelledby="plugin-notes-title">
        <div className={layout.sectionTitle}><div className={layout.heading}><span className={layout.index}>03</span><h2 id="plugin-notes-title">Notes</h2></div></div>
        <div className={layout.notesArea}><p className={plugin.notes ? layout.proseText : layout.emptyText}>{plugin.notes || 'No notes.'}</p></div>
      </section>
      <div className={layout.mediaArea}><CatalogMedia plugin={plugin} api={api} onChange={onChange} onBusyChange={onBusyChange} /></div>
    </div>

    <details className={layout.technical}>
      <summary>Technical details</summary>
      <dl className={layout.technicalFacts}>
        <div><dt>Catalog slug</dt><dd>{plugin.slug}</dd></div>
        <div><dt>Created in catalog</dt><dd>{formatCatalogTimestamp(plugin.createdAt)}</dd></div>
        <div><dt>Updated in catalog</dt><dd>{formatCatalogTimestamp(plugin.updatedAt)}</dd></div>
      </dl>
    </details>
  </>
}
