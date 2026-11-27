import {
  getInstalledRuntimePlugins,
  getPluginCatalogPlugin,
  resolvePluginCatalogScripts,
  setRuntimePluginEnabled,
  uploadRuntimePluginScript,
  uploadRuntimePluginArchive,
  type GetRuntimePluginsResponse,
  type PluginDetailsDto,
  type ResolvePluginsResponse,
  type SetRuntimePluginStateRequest,
  type SetRuntimePluginStateResponse,
  type UploadPluginScriptResponse,
  type UploadPluginArchiveResponse,
} from '../../../shared/api'

/** Installed Runtime is a separate UI capability from Git Deployment and Catalog. */
export interface InstalledPluginsApi {
  list: (signal?: AbortSignal) => Promise<GetRuntimePluginsResponse>
  resolveCatalog: (scriptNames: string[], signal?: AbortSignal) => Promise<ResolvePluginsResponse>
  getCatalogPlugin: (pluginId: string, signal?: AbortSignal) => Promise<PluginDetailsDto>
  setEnabled: (
    request: SetRuntimePluginStateRequest,
    signal?: AbortSignal,
  ) => Promise<SetRuntimePluginStateResponse>
  uploadScript: (path: string, file: File, signal?: AbortSignal) => Promise<UploadPluginScriptResponse>
  uploadArchive: (path: string, file: File, signal?: AbortSignal) => Promise<UploadPluginArchiveResponse>
}

export const installedPluginsApi: InstalledPluginsApi = {
  list: getInstalledRuntimePlugins,
  resolveCatalog: (scriptNames, signal) => resolvePluginCatalogScripts({ scriptNames }, signal),
  getCatalogPlugin: getPluginCatalogPlugin,
  setEnabled: setRuntimePluginEnabled,
  uploadScript: uploadRuntimePluginScript,
  uploadArchive: uploadRuntimePluginArchive,
}
 