import { useEffect, useRef, useState } from 'react'
import ReactMarkdown from 'react-markdown'
import { getPluginCatalogFolders, getPluginCatalogSites, getPluginCatalogTags, HttpError, resolvePluginCatalogContentUrl, type FolderDto, type PluginDetailsDto, type SiteDto, type TagDto } from '../../../shared/api'
import { pluginCatalogApi, type PluginCatalogApi } from './api'
import styles from '../../catalog-prototype/prototype.module.css'
import form from './PluginEditor.module.css'
import layout from './PluginCardLayout.module.css'
import { formatCatalogDate, formatCatalogTimestamp } from './catalogDates'

type Source = { url: string; siteId: string | null; label: string | null }
type Options = { sites: SiteDto[]; tags: TagDto[]; folders: FolderDto[] }

export function PluginEditor({ plugin, api = pluginCatalogApi, onCancel, onComplete, onBack, backLabel = 'Back to catalog' }: { plugin?: PluginDetailsDto; api?: PluginCatalogApi; onCancel: () => void; onComplete: (plugin: PluginDetailsDto) => void; onBack?: () => void; backLabel?: string }) {
  const [saved, setSaved] = useState(plugin)
  const [name, setName] = useState(plugin?.name ?? '')
  const [scriptName, setScriptName] = useState(plugin?.scriptName ?? '')
  const [author, setAuthor] = useState(plugin?.author ?? '')
  const [description, setDescription] = useState(plugin?.description ?? '')
  const [notes, setNotes] = useState(plugin?.notes ?? '')
  const [markdown, setMarkdown] = useState(plugin?.sourceDescription ?? '')
  const [sources, setSources] = useState<Source[]>(plugin?.sources.map(({ url, siteId, label }) => ({ url, siteId, label })) ?? [{ url: '', siteId: null, label: null }])
  const [tags, setTags] = useState(plugin?.tags.map(x => x.id) ?? [])
  const [folders, setFolders] = useState(plugin?.folders.map(x => x.id) ?? [])
  const [options, setOptions] = useState<Options | null>(null)
  const initialVersion = plugin?.currentKnownVersion ?? ''
  const [legacy, setLegacy] = useState(initialVersion && !/^\d+\.\d+\.\d+$/.test(initialVersion) ? initialVersion : '')
  const [version, setVersion] = useState(initialVersion && !/^\d+\.\d+\.\d+$/.test(initialVersion) ? ['', '', ''] : initialVersion ? initialVersion.split('.') : ['', '', ''])
  const versionRefs = useRef<(HTMLInputElement | null)[]>([])
  const [price, setPrice] = useState(plugin?.price?.toString() ?? '')
  const [currency, setCurrency] = useState(plugin?.currency ?? '')
  const [date, setDate] = useState(plugin?.lastPublishedDate ?? '')
  const [icon, setIcon] = useState<File | null>(null)
  const [iconUrl, setIconUrl] = useState('')
  const [removeIcon, setRemoveIcon] = useState(false)
  const [uploadedIcon, setUploadedIcon] = useState<string | null>(null)
  const [preview, setPreview] = useState(false)
  const [expanded, setExpanded] = useState(false)
  const [error, setError] = useState('')
  const [saving, setSaving] = useState(false)
  const [createOutcomeUnknown, setCreateOutcomeUnknown] = useState(false)
  const lock = useRef(false)
  useEffect(() => { const controller = new AbortController(); void Promise.all([getPluginCatalogSites(controller.signal), getPluginCatalogTags(controller.signal), getPluginCatalogFolders(controller.signal)]).then(([sites, tags, folders]) => setOptions({ sites, tags, folders })).catch(() => { if (!controller.signal.aborted) setError('Could not load sites, tags and folders. Reload the page to try again.') }); return () => controller.abort() }, [])
  useEffect(() => { if (!icon) { setIconUrl(''); return }; const url = URL.createObjectURL(icon); setIconUrl(url); return () => URL.revokeObjectURL(url) }, [icon])
  function changeSource(index: number, patch: Partial<Source>) { setSources(items => items.map((item, i) => i === index ? { ...item, ...patch } : item)) }
  async function save() {
    if (lock.current || !options) return
    if (!name.trim()) { setError('Name is required.'); return }
    const scriptNameValue = scriptName.trim()
    if (scriptNameValue && (/[\\/]/.test(scriptNameValue) || /(?:\.cs|\.disabled)$/i.test(scriptNameValue))) {
      setError('Script name must not contain a path or file extension.'); return
    }
    if (plugin?.scriptName && !scriptNameValue) {
      setError('Script name cannot be cleared through the current Catalog API.'); return
    }
    if (Boolean(price.trim()) !== Boolean(currency.trim()) || (price.trim() && (!/^(?:0|[1-9]\d{0,15})(?:\.\d{1,2})?$/.test(price.trim()) || !/^[A-Za-z]{3}$/.test(currency.trim())))) { setError('Enter a non-negative price with up to two decimals and a three-letter currency together.'); return }
    if (!legacy && version.join('.').length > 100) { setError('Version must be at most 100 characters.'); return }
    if (!legacy && version.some(Boolean) && !version.every(Boolean)) { setError('Enter all three version segments.'); return }
    if (sources.some(s => !s.url.trim() && (s.siteId || s.label))) { setError('A source with a site or label needs a URL.'); return }
    if (icon && (icon.size > 10 * 1024 * 1024 || !['image/png', 'image/jpeg', 'image/webp', 'image/gif'].includes(icon.type))) { setError('Choose a PNG, JPEG, WebP or GIF image up to 10 MiB.'); return }
    lock.current = true; setSaving(true); setError('')
    try {
      const request = { name: name.trim(), ...(scriptNameValue ? { scriptName: scriptNameValue } : {}), author: author || null, description: description || null, notes: notes || null, sourceDescription: markdown || null, price: price.trim() || null, currency: currency.trim().toUpperCase() || null, currentKnownVersion: legacy || (version.some(Boolean) ? version.join('.') : null), lastPublishedDate: date || null, sources: sources.filter(s => s.url.trim()).map(s => ({ ...s, url: s.url.trim(), label: s.label?.trim() || null })), tagIds: tags, folderIds: folders }
      if (!saved) setCreateOutcomeUnknown(true)
      let current = saved ? await api.updatePlugin(saved.id, request) : await api.createPlugin(request)
      setCreateOutcomeUnknown(false)
      setSaved(current)
      if (icon) {
        let mediaId = uploadedIcon
        if (!mediaId) { const data = new FormData(); data.append('file', icon); data.append('kind', 'Icon'); data.append('sortOrder', '0'); const media = await api.uploadMedia(current.id, data); mediaId = media.id; setUploadedIcon(mediaId) }
        current = await api.updateIcon(current.id, { mediaId })
      } else if (removeIcon && current.iconMediaId) current = await api.updateIcon(current.id, { mediaId: null })
      onComplete(current)
    } catch (reason) { const message = reason instanceof HttpError ? reason.problemDetails?.detail || reason.problemDetails?.title || reason.message : reason instanceof Error ? reason.message : 'Could not save plugin.'; setError(`${message} ${!saved && !plugin ? 'If creation failed, check the catalog before trying again. If the card was saved, retry will update it.' : 'The card may already be saved; retry to finish.'}`) }
    finally { lock.current = false; setSaving(false) }
  }
  const selectedIcon = iconUrl || (!removeIcon && saved?.icon ? resolvePluginCatalogContentUrl(saved.icon.thumbnailAccessUrl) : '')

  // Both modes share one layout and the existing save/validation workflow.
  function leaveEditor(): void {
    // A partially completed Create may already have a saved Catalog record.
    if (!plugin && saved) onComplete(saved)
    else onCancel()
  }

  return <form className={layout.editView} onSubmit={e => { e.preventDefault(); void save() }}>
    <div className={layout.topline} data-testid="edit-plugin-toolbar">
      {(onBack || !plugin) && <button className={layout.back} type="button" disabled={saving} onClick={onBack ?? leaveEditor}>← {backLabel}</button>}
      <div className={layout.toplineActions}>
        <button className={layout.mutedAction} type="button" disabled={saving} onClick={leaveEditor}>Cancel</button>
        <button className={layout.action} type="submit" disabled={saving || !options || (createOutcomeUnknown && !saved)}>{saving ? 'Saving…' : plugin ? 'Save changes' : 'Create plugin'}</button>
      </div>
    </div>
    <header className={[layout.hero, layout.editHero].join(' ')} data-testid="edit-plugin-hero">
      <div className={layout.editAvatarGroup}>
        <div className={layout.avatar}>
          {selectedIcon ? <img src={selectedIcon} alt="Selected icon" /> : <span aria-hidden="true">{name.split(' ').map(part => part[0]).slice(0, 2).join('')}</span>}
        </div>
        <label className={layout.iconPicker}>
          {selectedIcon || plugin ? 'Change icon' : 'Select icon'}
          <input
            aria-label="Select plugin icon"
            className={layout.iconFileInput}
            type="file"
            accept="image/png,image/jpeg,image/webp,image/gif"
            onChange={e => { setIcon(e.target.files?.[0] ?? null); setUploadedIcon(null); setRemoveIcon(false) }}
          />
        </label>
        {(selectedIcon || icon) && (
          <button className={layout.iconRemove} type="button" onClick={() => { setIcon(null); setUploadedIcon(null); setRemoveIcon(true) }}>
            Remove icon
          </button>
        )}
      </div>
      <div className={layout.heroIdentity}>
        <p className={layout.kicker}>{plugin ? 'Edit plugin' : 'Add plugin'}</p>
        <div className={layout.editFields}>
          <label className={layout.editField}>Name *<input name="pluginName" required maxLength={200} value={name} onChange={e => setName(e.target.value)} /></label>
          <div className={layout.editFieldsPair}>
            <label className={layout.editField}>Author<input maxLength={200} value={author} onChange={e => setAuthor(e.target.value)} /></label>
            <label className={layout.editField}>Script name
              <span className={form.scriptField}>
                <input aria-label="Script name" maxLength={200} placeholder={name.replace(/\s/g, '')} value={scriptName} onChange={e => setScriptName(e.target.value)} />
                <span className={form.scriptExtension} aria-hidden="true">.cs</span>
              </span>
              <small className={form.scriptHint}>{plugin ? 'Catalog matching key. Editing does not rename Runtime files.' : 'Catalog matching key. Leave blank on Create to generate it from the plugin name.'}</small>
            </label>
          </div>
        </div>
      </div>
    </header>
    {error && <p role="alert" className={layout.errorMessage}>{error}</p>}

    <section className={layout.section} aria-labelledby="edit-library-title">
      <div className={layout.sectionTitle}><div className={layout.heading}><span className={layout.index}>01</span><h2 id="edit-library-title">Library</h2></div><p className={layout.sectionHint}>Sources, version and catalog organization</p></div>
      <div className={layout.library}>
        <div className={layout.librarySource}>
          <span className={layout.fieldCaption}>Plugin sources</span>
          <div className={layout.sourceEntries}>{sources.map((source, i) => <div className={layout.editorSource} key={i}>
            <div className={layout.editorSourceRow}>
              <label className={layout.editField}>Site
                <select value={source.siteId ?? ''} onChange={e => changeSource(i, { siteId: e.target.value || null })}>
                  <option value="">None</option>{options?.sites.map(site => <option key={site.id} value={site.id}>{site.name}</option>)}
                </select>
              </label>
              <label className={layout.editField}>Source label<input maxLength={200} value={source.label ?? ''} onChange={e => changeSource(i, { label: e.target.value || null })} /></label>
              <button className={[layout.mutedAction, layout.editorSourceRemove].join(' ')} type="button" aria-label={'Remove source ' + (i + 1)} onClick={() => setSources(sources.filter((_, n) => n !== i))}>×</button>
            </div>
            <label className={layout.editField}>Plugin URL<input type="url" maxLength={2048} value={source.url} onChange={e => changeSource(i, { url: e.target.value })} /></label>
          </div>)}</div>
          <button className={[layout.mutedAction, layout.libraryButton].join(' ')} type="button" onClick={() => setSources([...sources, { url: '', siteId: null, label: null }])}>＋ Add source</button>
        </div>
        <div className={layout.libraryFacts}>
          <div className={layout.factsTop}>
            <div><span className={layout.fieldCaption}>Price / Currency</span><div className={layout.editFieldsPair}>
              <label className={layout.editField}>Price<input inputMode="decimal" value={price} onChange={e => setPrice(e.target.value)} /></label>
              <label className={layout.editField}>Currency<select value={currency} onChange={e => setCurrency(e.target.value)}><option value="">None</option>{Array.from(new Set([...Intl.supportedValuesOf('currency'), ...(currency ? [currency] : [])])).sort().map(code => <option key={code} value={code}>{code}</option>)}</select></label>
            </div></div>
            <div><span className={layout.fieldCaption}>Catalog-known version</span>
              {legacy ? <div className={layout.factText}>Existing value: {legacy} <button className={layout.mutedAction} type="button" onClick={() => { setLegacy(''); setVersion(['', '', '']) }}>Change version</button></div> :
                <div className={layout.editVersion}>{version.map((value, i) => <span key={i}>{i > 0 && <b>.</b>}<input aria-label={['Major', 'Minor', 'Patch'][i]} inputMode="numeric" ref={el => { versionRefs.current[i] = el }} value={value} onChange={e => setVersion(v => v.map((part, n) => n === i ? e.target.value.replace(/\D/g, '') : part))} onKeyDown={e => { if ((e.key === '.' || e.key === ',' || e.key === 'ArrowRight') && i < 2) { e.preventDefault(); versionRefs.current[i + 1]?.focus() } else if ((e.key === 'ArrowLeft' || (e.key === 'Backspace' && !value)) && i > 0) { e.preventDefault(); versionRefs.current[i - 1]?.focus() } }} onPaste={e => { const parts = e.clipboardData.getData('text').split(/[.,]/); if (parts.length > 1 && parts.every(p => /^\d+$/.test(p)) && parts.length <= 3 - i) { e.preventDefault(); setVersion(v => v.map((part, n) => n >= i && n < i + parts.length ? parts[n - i] : part)); versionRefs.current[Math.min(i + parts.length - 1, 2)]?.focus() } }} /></span>)}</div>}
            </div>
          </div>
          <div className={layout.factsBottom}>
            <div><span className={layout.fieldCaption}>Last published date</span><Calendar value={date} onChange={setDate} /></div>
            <div><span className={layout.fieldCaption}>Folders</span><MultiSelect label="Folders" options={options?.folders ?? []} value={folders} onChange={setFolders} /></div>
          </div>
          <div className={layout.factAux}><div><span className={layout.fieldCaption}>Tags</span><MultiSelect label="Tags" options={options?.tags ?? []} value={tags} onChange={setTags} /></div></div>
        </div>
      </div>
    </section>

    <section className={layout.section} aria-labelledby="edit-overview-title">
      <div className={layout.sectionTitle}><div className={layout.heading}><span className={layout.index}>02</span><h2 id="edit-overview-title">Overview</h2></div></div>
      <div className={layout.proseGrid}>
        <div className={layout.proseColumn}><h3>Description</h3><label className={layout.editField}><span className={styles.srOnly}>Description</span><textarea maxLength={8000} rows={3} value={description} onChange={e => setDescription(e.target.value)} /></label></div>
        <div className={layout.proseColumn}><h3>Source description</h3>
          <div className={layout.markdownTools}>
            <button className={layout.mutedAction} type="button" aria-pressed={!preview} onClick={() => setPreview(false)}>Edit Markdown</button>
            <button className={layout.mutedAction} type="button" aria-pressed={preview} onClick={() => setPreview(true)}>Preview</button>
            <button className={layout.mutedAction} type="button" onClick={() => setExpanded(!expanded)}>{expanded ? 'Collapse' : 'Expand'}</button>
          </div>
          {preview ? <div className={[styles.markdown, layout.markdownPreview, expanded ? layout.markdownExpanded : ''].join(' ')}><ReactMarkdown>{markdown || '*No source description.*'}</ReactMarkdown></div> :
            <label className={layout.editField}><span className={styles.srOnly}>Source description Markdown</span><textarea rows={expanded ? 16 : 4} value={markdown} onChange={e => setMarkdown(e.target.value)} /></label>}
        </div>
      </div>
    </section>

    <div className={layout.lowerGrid}>
      <section className={layout.section} aria-labelledby="edit-notes-title">
        <div className={layout.sectionTitle}><div className={layout.heading}><span className={layout.index}>03</span><h2 id="edit-notes-title">Notes</h2></div></div>
        <div className={layout.notesArea}><label className={layout.editField}><span className={styles.srOnly}>Notes</span><textarea rows={3} value={notes} onChange={e => setNotes(e.target.value)} /></label></div>
      </section>
      <section className={layout.section}>
        <div className={layout.sectionTitle}><div className={layout.heading}><h2>Media gallery</h2></div><p className={layout.sectionHint}>Media is managed from Details</p></div>
        <p className={layout.emptyText}>{plugin ? (plugin.media.length ? plugin.media.length + ' media item(s). Save or cancel to manage media in Details.' : 'No media has been added. Save or cancel to add media in Details.') : 'No media has been added. Create the plugin to manage media in Details.'}</p>
      </section>
    </div>

    {plugin && <details className={layout.technical}>
      <summary>Technical details</summary>
      <dl className={layout.technicalFacts}>
        <div><dt>Catalog slug</dt><dd>{plugin.slug}</dd></div>
        <div><dt>Created in catalog</dt><dd>{formatCatalogTimestamp(plugin.createdAt)}</dd></div>
        <div><dt>Updated in catalog</dt><dd>{formatCatalogTimestamp(plugin.updatedAt)}</dd></div>
      </dl>
    </details>}
  </form>


}
function MultiSelect({ label, options, value, onChange }: { label: string; options: { id: string; name: string }[]; value: string[]; onChange: (v: string[]) => void }) { return <fieldset className={form.multiselect}><legend>{label}</legend><div>{options.length ? options.map(item => <label key={item.id}><input type="checkbox" checked={value.includes(item.id)} onChange={e => onChange(e.target.checked ? [...value, item.id] : value.filter(id => id !== item.id))} /> {item.name}</label>) : 'No options'}</div></fieldset> }
function Calendar({ value, onChange }: { value: string; onChange: (v: string) => void }) {
  const now = new Date(); const [year, setYear] = useState(value ? Number(value.slice(0, 4)) : now.getFullYear()); const [month, setMonth] = useState(value ? Number(value.slice(5, 7)) : now.getMonth() + 1)
  const days = new Date(year, month, 0).getDate(); const pad = (n: number) => String(n).padStart(2, '0')
  return <details className={form.calendar}><summary>Last published date: {formatCatalogDate(value)}</summary><div><label>Year <select value={year} onChange={e => setYear(Number(e.target.value))}>{Array.from({ length: 201 }, (_, i) => now.getFullYear() + 20 - i).concat(year < now.getFullYear() - 180 || year > now.getFullYear() + 20 ? [year] : []).map(y => <option key={y} value={y}>{y}</option>)}</select></label> <label>Month <select value={month} onChange={e => setMonth(Number(e.target.value))}>{Array.from({ length: 12 }, (_, i) => <option key={i} value={i + 1}>{new Intl.DateTimeFormat(undefined, { month: 'long' }).format(new Date(2000, i, 1))}</option>)}</select></label><div className={form.days}>{Array.from({ length: days }, (_, i) => <button type="button" key={i} aria-pressed={value === `${year}-${pad(month)}-${pad(i + 1)}`} onClick={() => onChange(`${year}-${pad(month)}-${pad(i + 1)}`)}>{i + 1}</button>)}</div><button type="button" onClick={() => { setYear(now.getFullYear()); setMonth(now.getMonth() + 1); onChange(`${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`) }}>Today</button> <button type="button" onClick={() => onChange('')}>Clear</button></div></details>
}
