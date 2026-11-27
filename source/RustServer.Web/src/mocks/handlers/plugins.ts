import { http, HttpResponse } from 'msw'
import type { SetRuntimePluginStateRequest, SetRuntimePluginStateResponse } from '../../shared/api/plugins-types'
import { installedPlugins } from '../data/plugins'
import { deployment } from '../data/deployment'
import { runtime } from '../runtime'

const api = '/plugins-api/api/runtime/plugins'
export const installedHandlers = [
  http.get(api, () => HttpResponse.json({ plugins: installedPlugins })),
  http.put(api + '/state', async ({ request }) => {
    const { path, enabled } = await request.json() as SetRuntimePluginStateRequest
    const plugin = installedPlugins.find(p => p.path === path)
    if (!plugin) return HttpResponse.json({ code: 'PluginNotInstalled', message: 'Script not installed.', details: null }, { status: 404 })
    if (plugin.state === 'conflict') {
      return HttpResponse.json({ code: 'PluginFileConflict', message: 'Conflicting script files.', details: null }, { status: 409 })
    }
    const state = enabled ? 'enabled' : 'disabled'
    const changed = state !== plugin.state
    plugin.state = state
    return HttpResponse.json<SetRuntimePluginStateResponse>({ path: plugin.path, state,
      rcon: changed ? (runtime.sessionId ? 'commandSent' : 'skippedServerStopped') : 'notSent',
      operationId: changed ? deployment.recordToggle() : null,
    })
  }),
]
