import { http, HttpResponse } from 'msw'
import { deployment as demo, DeploymentError } from '../data/deployment'

const api = '/plugins-api/api'
async function respond<T extends object>(action: () => T | Promise<T>, status = 200) {
  try {
    return HttpResponse.json(await action(), { status })
  } catch (error) {
    if (!(error instanceof DeploymentError)) throw error
    return HttpResponse.json({ code: error.code, message: error.message, details: null }, { status: error.status })
  }
}

export const deploymentHandlers = [
  http.get(api + '/environment', () => respond(demo.environment)),
  http.put(api + '/environment', async ({ request }) => {
    const { environment } = await request.json() as { environment: string }
    // AGENTS requires a Release here; the current PUT contract has no conflict response.
    // Leave this combination unsupported in the isolated demo until the contract is aligned.
    if (environment === 'production' && demo.baseline().baseline.source !== 'release') return HttpResponse.error()
    return respond(() => demo.setEnvironment(environment))
  }),
  http.get(api + '/baseline', () => respond(demo.baseline)),
  http.get(api + '/git/status', () => respond(demo.git)),
  http.post(api + '/git/fetch', () => respond(demo.fetch, 202)),
  http.post(api + '/git/sync', ({ request }) => respond(async () => {
    const { repository } = await request.json() as { repository: 'plugins' | 'configs' }
    return demo.sync(repository)
  }, 202)),
  http.get(api + '/releases', () => respond(demo.releases)),
  http.post(api + '/source/preview', ({ request }) => respond(async () =>
    demo.preview(await request.json() as Parameters<typeof demo.preview>[0]))),
  http.post(api + '/source/apply', ({ request }) => respond(async () =>
    demo.apply(await request.json() as Parameters<typeof demo.apply>[0]), 202)),
  // The UI uses the same GET for initial load, Refresh and post-operation reloads.
  http.get(api + '/runtime/diff', () => respond(demo.refreshDiff)),
  http.get(api + '/runtime/diff/content', ({ request }) => respond(() => {
    const query = new URL(request.url).searchParams
    return demo.content(query.get('repository'), query.get('path'))
  })),
  http.post(api + '/runtime/commit', ({ request }) => respond(async () => {
    const { changes, message } = await request.json() as { changes: Parameters<typeof demo.edit>[1]; message: string }
    return demo.edit(true, changes, message)
  }, 202)),
  http.post(api + '/runtime/revert', ({ request }) => respond(async () => {
    const body = await request.text()
    if (!body) return demo.edit(false, null)
    const { changes } = JSON.parse(body)
    if (!Array.isArray(changes)) throw new DeploymentError(400, 'InvalidRuntimeSelection', 'Select current runtime changes.')
    return demo.edit(false, changes)
  }, 202)),
  http.get(api + '/operations', ({ request }) => respond(() => {
    const query = new URL(request.url).searchParams
    return demo.history(Number(query.get('limit') ?? 20), query.get('cursor'))
  })),
  http.get(api + '/operations/:id', ({ params }) => respond(() => demo.operation(String(params.id)))),
]
