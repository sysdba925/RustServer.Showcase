import { http, HttpResponse } from 'msw'
import type { PagedResultDto, PluginSummaryDto, ResolvePluginsRequest, ResolvePluginsResponse } from '../../shared/api/plugin-catalog-types'
import { catalog, folders, sites, tags } from '../data/plugin-catalog'

const api = '/plugin-catalog-api/api'
const byScript = new Map(catalog.map(plugin => [plugin.scriptName?.toLowerCase(), plugin.id]))
const summaries: PluginSummaryDto[] = catalog.map(
  ({ createdAt: _createdAt, media: _media, iconMediaId: _iconMediaId, ...summary }) => summary,
)

function problem(status: number, code: string, title: string) {
  return HttpResponse.json({ status, code, title }, { status, headers: { 'Content-Type': 'application/problem+json' } })
}
function byName(a: { name: string }, b: { name: string }) {
  return a.name.localeCompare(b.name, 'en')
}

export const pluginCatalogHandlers = [
  http.get(api + '/sites', () => HttpResponse.json([...sites].sort(byName))),
  http.get(api + '/tags', () => HttpResponse.json([...tags].sort(byName))),
  http.get(api + '/folders', () => HttpResponse.json([...folders].sort(byName))),
  http.get(api + '/plugins', ({ request }) => {
    const query = new URL(request.url).searchParams
    const page = Number(query.get('page') ?? 1)
    const pageSize = Number(query.get('pageSize') ?? 20)
    if (!Number.isSafeInteger(page) || !Number.isSafeInteger(pageSize) || page < 1 || pageSize < 1) {
      return problem(400, 'validation_failed', 'Invalid page or page size')
    }
    const search = query.get('search')?.trim().toLowerCase()
    const site = query.get('siteId'), tag = query.get('tagId'), folder = query.get('folderId')
    const matches = summaries.filter(p =>
      (!search || [p.name, p.slug, p.description, p.author].some(value => value?.toLowerCase().includes(search))) &&
      (!site || p.sources.some(source => source.siteId === site)) &&
      (!tag || p.tags.some(t => t.id === tag)) &&
      (!folder || p.folders.some(f => f.id === folder)))
    return HttpResponse.json<PagedResultDto<PluginSummaryDto>>({
      items: matches.slice((page - 1) * pageSize, page * pageSize), page, pageSize,
      totalItems: matches.length, totalPages: Math.ceil(matches.length / pageSize),
    })
  }),
  http.get(api + '/plugins/:id', ({ params }) => {
    const plugin = catalog.find(p => p.id === params.id)
    return plugin ? HttpResponse.json(plugin) : problem(404, 'plugin_not_found', 'Plugin not found')
  }),
  http.post(api + '/plugins/resolve', async ({ request }) => {
    const { scriptNames } = await request.json() as ResolvePluginsRequest
    if (!Array.isArray(scriptNames) || !scriptNames.length || scriptNames.length > 200 ||
      scriptNames.some(name => typeof name !== 'string' || !name.trim() || name.length > 200)) {
      return problem(400, 'validation_failed', 'Invalid script names')
    }
    const matches = Object.fromEntries(scriptNames.flatMap(name => {
      const id = byScript.get(name.toLowerCase())
      return id ? [[name, id]] : []
    }))
    return HttpResponse.json<ResolvePluginsResponse>({ matches })
  }),
]
