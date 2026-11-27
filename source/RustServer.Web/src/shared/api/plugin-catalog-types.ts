/** Mirrors the PluginCatalog API's `PluginMediaKind` enum. */
export type PluginMediaKind =
  | 'Icon'
  | 'Screenshot'
  | 'AnimatedImage'
  | 'Video'
  | 'Preview'
  | 'Technical'

/** Local-upload kinds accepted by the PluginCatalog media endpoint. */
export const localPluginMediaKinds = [
  'Icon',
  'Screenshot',
  'AnimatedImage',
  'Preview',
  'Technical',
] as const

/** Local-upload kinds accepted by the PluginCatalog media endpoint. */
export type LocalPluginMediaKind = typeof localPluginMediaKinds[number]

/** External-link kinds accepted by the PluginCatalog media endpoint. */
export const externalPluginMediaKinds = ['Video', 'Preview', 'Technical'] as const

/** External-link kinds accepted by the PluginCatalog media endpoint. */
export type ExternalPluginMediaKind = typeof externalPluginMediaKinds[number]

/** Mirrors the PluginCatalog API's `PluginIconDto` schema. */
export interface PluginIconDto {
  id: string
  accessUrl: string
  thumbnailAccessUrl: string
  contentType: string
}

/** Mirrors the PluginCatalog API's `PluginSourceDto` schema. */
export interface PluginSourceDto {
  id: string
  siteId: string | null
  url: string
  label: string | null
}

/** Mirrors the PluginCatalog API's `PluginMediaDto` schema. */
export interface PluginMediaDto {
  id: string
  kind: PluginMediaKind
  caption: string | null
  sortOrder: number
  contentType: string | null
  accessUrl: string
  thumbnailAccessUrl: string | null
}

/** Mirrors the PluginCatalog API's `PluginSummaryDto` schema. */
export interface PluginSummaryDto {
  id: string
  name: string
  scriptName: string | null
  slug: string
  shortDescription: string
  description: string | null
  author: string | null
  notes: string | null
  sourceDescription: string | null
  price: number | string | null
  currency: string | null
  tags: TagDto[]
  folders: FolderDto[]
  currentKnownVersion: string | null
  lastPublishedDate: string | null
  lastCheckedDate: string
  updatedAt: string
  icon: PluginIconDto | null
  sources: PluginSourceDto[]
}

/** Read-only batch ScriptName resolution; missing entries are omitted from matches. */
export interface ResolvePluginsRequest {
  scriptNames: string[]
}
export interface ResolvePluginsResponse {
  matches: Record<string, string>
}

/** Mirrors the PluginCatalog API's `PluginDetailsDto` schema. */
export interface PluginDetailsDto extends PluginSummaryDto {
  createdAt: string
  iconMediaId: string | null
  media: PluginMediaDto[]
}

/** Mirrors the PluginCatalog API's `PagedResultDto<T>` schema. */
export interface PagedResultDto<T> {
  items: T[]
  page: number
  pageSize: number
  totalItems: number
  totalPages: number
}

export interface CreatePluginRequest {
  name: string
  scriptName?: string | null
  author?: string | null
  description?: string | null
  sourceDescription?: string | null
  notes?: string | null
  price?: number | string | null
  currency?: string | null
  currentKnownVersion?: string | null
  lastPublishedDate?: string | null
  sources?: PluginSourceInput[] | null
  tagIds?: string[] | null
  folderIds?: string[] | null
}
export type UpdatePluginRequest = CreatePluginRequest
export interface SiteDto { id: string; name: string; baseUrl: string | null }
export interface PluginVersionDto { 
    pluginId: string,
    sourceId: string,
    previousVersion: string | null,
    latestVersion: string,
    publishedDate: string | null,
    lastCheckedDate: string,
    status: 'updated' | 'unchanged' }
export interface SiteRequest { name: string; baseUrl?: string | null }
export interface TagDto { id: string; name: string; color: string }
export interface TagRequest { name: string; color: string }
export interface FolderDto { id: string; name: string }
export interface FolderRequest { name: string }

/** Mirrors the PluginCatalog API's `PluginSourceInput` schema. */
export interface PluginSourceInput {
  siteId?: string | null
  url: string
  label?: string | null
}

/** Mirrors the PluginCatalog API's external-media request schema. */
export interface CreateExternalPluginMediaRequest {
  kind: ExternalPluginMediaKind
  externalUrl: string
  caption?: string | null
  sortOrder: number
}

/** Mirrors the PluginCatalog API's `UpdateMediaRequest` schema. */
export interface UpdatePluginMediaRequest {
  caption: string | null
  sortOrder: number
}

/** Mirrors the PluginCatalog API's icon-selection request schema. */
export interface UpdatePluginIconRequest {
  mediaId: string | null
}

/** Query parameters published for the PluginCatalog list operation. */
export interface ListPluginsQuery {
  page: number
  pageSize: number
  search?: string
  siteId?: string
  tagId?: string
  folderId?: string
}

/** POST /api/restore/preview; read-only validation and insert-only prediction. */
export type CatalogRestoreStatus = 'OK' | 'Warning' | 'Error'

export type CatalogRestoreIssueCategory =
  | 'InvalidField'
  | 'UnmappedField'
  | 'MissingRequiredField'
  | 'InvalidRelationship'
  | 'MissingMedia'
  | 'InvalidMedia'
  | 'DuplicateIdentifier'

export interface CatalogRestoreIssue {
  category: CatalogRestoreIssueCategory
  path: string
  message: string
}

export interface CatalogImportOutcome {
  sitesAdded: number
  tagsAdded: number
  foldersAdded: number
  pluginsAdded: number
  sitesUpdated: number
  pluginsUpdated: number
}

export interface CatalogRestorePluginPreview {
  pluginId: string | null
  name: string
  status: CatalogRestoreStatus
  issues: CatalogRestoreIssue[]
  importAction: 'Add' | 'Skip' | null
}

export interface CatalogRestorePreview {
  summary: {
    status: CatalogRestoreStatus
    totalPlugins: number
    okPlugins: number
    warningPlugins: number
    errorPlugins: number
    globalIssueCount: number
  }
  plugins: CatalogRestorePluginPreview[]
  globalIssues: CatalogRestoreIssue[]
  plannedChanges: CatalogImportOutcome | null
}


/** GET /api/catalog/refresh/preview: read-only catalog-only scope. */
export interface CatalogRefreshCandidate {
  pluginId: string
  name: string
  currentKnownVersion: string | null
  lastCheckedDate: string
  sourceId: string | null
  sourceUrl: string | null
  supported: boolean
  bulkSupported: boolean
}
export interface CatalogRefreshSite {
  siteKey: string
  supportsBulk: boolean
  plugins: CatalogRefreshCandidate[]
}
export interface CatalogRefreshPlan {
  totalPlugins: number
  sites: CatalogRefreshSite[]
}
export type CatalogRefreshMode = 'bulk' | 'single' | 'skip'
export interface CatalogRefreshSiteSetting {
  siteKey: string
  mode: CatalogRefreshMode
  intervalMs: number
}
export interface CatalogRefreshRequest {
  sites: CatalogRefreshSiteSetting[]
}
export interface CatalogRefreshResult {
  pluginId: string
  name: string
  siteKey: string
  status: 'updated' | 'unchanged' | 'failed' | 'skipped'
  detail: string | null
}
export interface CatalogRefreshReport {
  total: number
  updated: number
  unchanged: number
  failed: number
  skipped: number
  results: CatalogRefreshResult[]
}
