import { http, HttpResponse } from 'msw'
import {
  noActiveStartup, serverConfigurationUnconfirmed, serverReady, serverStopped,
  startupCompleted, startupSchema, rustVersionStopped, oxideVersionStopped,
} from '../../features/control-plane/fixtures/control-plane-scenarios'
import type {
  ApplyPermissionsRequest, ApplyPermissionsResult, NetworkAccessResponse, OperationAcceptedResponse,
  PermissionsPreview, UpdateServerConfigurationRequest, WipePlanRequest, WipeOperationResultResponse,
} from '../../shared/api/control-types'
import type { ApplyAccepted, ApplyTask, ReleaseMode, ReleasePackage, ReleaseSession, ReleaseStage } from '../../features/update-management/api'
import type { CheckSourceAccepted, ManualUpdateOperation, ManualUpdateWorkflowState, OxideVersionResponse, PrepareRustMode } from '../../features/update-management/manual-update-api'
import { runtime } from '../runtime'

const api = '/control-api/api'
let configuration = { ...serverConfigurationUnconfirmed }
let network: NetworkAccessResponse = { publicEnabled: false, maintenancePort: 28015 }
const permissions: PermissionsPreview = {
  status: 'inSync', previewVersion: 'demo:1', desiredCount: 1, currentCount: 1,
  entries: [{ steamId64: '76561198123456789', userName: 'Demo admin', desiredRole: 'owner', currentRole: 'owner', action: 'none' }],
  issues: [],
}
const release: ReleasePackage = {
  releaseId: 'demo-release-1', rustBuildId: String(rustVersionStopped.installedBuildId),
  oxideVersion: oxideVersionStopped.availableVersion,
  rustArchive: { fileName: 'rust.zip', sha256: 'a'.repeat(64), sizeBytes: 923000000 },
  oxideArchive: { fileName: 'oxide.zip', sha256: 'b'.repeat(64), sizeBytes: 5200000 },
}
const oxide: OxideVersionResponse = {
  releaseId: 101, tagName: release.oxideVersion, releaseName: 'Oxide.Rust ' + release.oxideVersion,
  publishedAt: '2026-09-22T09:00:00Z', prerelease: false, compatibilityStatus: 'Unknown',
  linuxArchiveName: 'Oxide.Rust-linux.zip', linuxArchiveAvailable: true,
}
const operations = new Map<string, ManualUpdateOperation>()
const tasks = new Map<string, ApplyTask>()
let session: ReleaseSession | null = null
const stages: ReleaseStage[] = ['selected', 'downloaded', 'extracted', 'rustApplied', 'oxideApplied', 'verified', 'completed']

function initialWorkflow(): ManualUpdateWorkflowState {
  return { workflowId: crypto.randomUUID(), status: 'Idle', currentStage: 'Source', completedStages: [],
    drafts: {}, stageResults: {}, operationHistory: [] }
}
let workflow = initialWorkflow()

function conflict(detail: string) {
  return HttpResponse.json({ status: 409, title: 'Conflict', detail }, {
    status: 409, headers: { 'Content-Type': 'application/problem+json' },
  })
}

function startRuntime() {
  runtime.sessionId = crypto.randomUUID()
  configuration.effective = configuration.desired
  return HttpResponse.json(serverReady)
}

function terminalOperation(type: string, status: string): ManualUpdateOperation {
  const now = new Date().toISOString()
  return { id: crypto.randomUUID(), type, status, createdAt: now, startedAt: now, finishedAt: now, exitCode: 0 }
}

function acceptUpdate(type: string, wipeResult?: WipeOperationResultResponse) {
  if (runtime.sessionId) return conflict('Stop the server first.')
  const operation = { ...terminalOperation(type, 'Succeeded'), wipeResult }
  operations.set(operation.id, operation)
  return HttpResponse.json<OperationAcceptedResponse>({ id: operation.id, status: 'Pending' }, {
    status: 202, headers: { Location: '/api/operations/' + operation.id },
  })
}

function completeStep(type: string, stage: string, next: string, result: Record<string, unknown>) {
  const operation = { ...terminalOperation(type, 'Completed'), workflowId: workflow.workflowId, result, progress: 100 }
  operations.set(operation.id, operation)
  workflow.operationHistory.push(operation)
  workflow.completedStages = [...new Set([...workflow.completedStages, stage])]
  workflow.currentStage = next
  workflow.status = type === 'PublishRelease' ? 'Completed' : 'WaitingForOperator'
  return HttpResponse.json<CheckSourceAccepted>({ operationId: operation.id, workflowId: workflow.workflowId }, { status: 202 })
}

const management = api + '/releases/management'
export const controlHandlers = [
  http.get(api + '/server/status', () => HttpResponse.json(runtime.sessionId ? serverReady : serverStopped)),
  http.post(api + '/server/start', startRuntime),
  http.post(api + '/server/restart', startRuntime),
  http.post(api + '/server/stop', () => {
    runtime.sessionId = null
    return HttpResponse.json(serverStopped)
  }),
  http.get(api + '/server/startup/schema', () => HttpResponse.json(startupSchema)),
  http.get(api + '/server/startup', () => HttpResponse.json(runtime.sessionId
    ? { ...startupCompleted, sessionId: runtime.sessionId } : noActiveStartup)),
  http.get(api + '/server/configuration', () => HttpResponse.json(configuration)),
  http.put(api + '/server/configuration', async ({ request }) => {
    configuration.desired = await request.json() as UpdateServerConfigurationRequest
    return HttpResponse.json(configuration)
  }),
  http.get(api + '/server/network-access', () => HttpResponse.json(network)),
  http.put(api + '/server/network-access', async ({ request }) => {
    network = await request.json() as NetworkAccessResponse
    return HttpResponse.json(network)
  }),
  http.get(api + '/server/permissions', () => HttpResponse.json(permissions)),
  http.post(api + '/server/permissions/apply', async ({ request }) => {
    const { previewVersion } = await request.json() as ApplyPermissionsRequest
    if (previewVersion !== permissions.previewVersion) return conflict('Refresh the permissions preview.')
    return HttpResponse.json<ApplyPermissionsResult>({ added: 0, removed: 0, updated: 0, unchanged: 1 })
  }),
  http.post(api + '/server/update', () => acceptUpdate('RustUpdate')),
  http.post(api + '/updates/oxide', () => acceptUpdate('OxideUpdate')),
  http.post(api + '/server/wipe', async ({ request }) => {
    const plan = await request.json() as WipePlanRequest
    const targets = [{ target: 'world', action: plan.world }, { target: 'blueprints', action: plan.blueprints }, ...plan.pluginData ?? []]
    return acceptUpdate('Wipe', { succeeded: true, targets: targets.map(({ target, action }) => ({
      target, action, outcome: { keep: 'preserved', delete: 'deleted', transform: 'transformed' }[action],
      affectedItems: action === 'keep' ? 0 : 1,
    })) })
  }),
  http.get(api + '/operations/:id', ({ params }) => {
    const operation = operations.get(String(params.id))
    return operation ? HttpResponse.json(operation) : new HttpResponse(null, { status: 404 })
  }),
  http.get(api + '/releases', () => HttpResponse.json([{ id: release.releaseId, name: 'Rust + Oxide demo release' }])),
  http.get(api + '/releases/:id', ({ params }) => params.id === release.releaseId
    ? HttpResponse.json(release) : new HttpResponse(null, { status: 404 })),
  http.get(api + '/releases/apply/state', () => session ? HttpResponse.json(session) : new HttpResponse(null, { status: 204 })),
  http.post(api + '/releases/:id/apply', async ({ params, request }) => {
    const { mode = 'normal', attemptId, replaceExisting } = await request.json() as {
      mode?: ReleaseMode, attemptId?: string, replaceExisting: boolean
    }
    if (params.id !== release.releaseId || (attemptId && attemptId !== session?.id)) return conflict('Unknown release or attempt.')
    const previous = attemptId && session ? session.stage : 'selected'
    const stage = mode === 'normal' ? 'completed' : stages[Math.min(stages.indexOf(previous) + 1, stages.length - 1)]
    session = { id: attemptId ?? crypto.randomUUID(), release, stage, execution: 'ready', error: null, requiresReconciliation: false }
    const now = new Date().toISOString()
    const operationId = crypto.randomUUID()
    tasks.set(operationId, { operationId, attemptId: session.id, releaseId: release.releaseId, mode, replaceExisting,
      selectFirst: !attemptId, status: 'succeeded', createdAt: now, startedAt: now, finishedAt: now, error: null })
    return HttpResponse.json<ApplyAccepted>({ operationId, attemptId: session.id, status: 'pending' }, { status: 202 })
  }),
  http.get(api + '/releases/apply/operations/:id', ({ params }) => {
    const task = tasks.get(String(params.id))
    return task ? HttpResponse.json(task) : new HttpResponse(null, { status: 404 })
  }),
  http.post(api + '/releases/apply/reset', () => {
    session = null
    return new HttpResponse(null, { status: 204 })
  }),
  http.get(management + '/state', () => HttpResponse.json(workflow)),
  http.post(management + '/source/check', () => {
    const { releaseId, rustBuildId } = release
    const cleanRustArchiveReference = release.rustArchive.fileName
    workflow.sourceRelease = { releaseId, rustBuildId, cleanRustArchiveReference }
    const result = { appliedReleaseId: releaseId, rustBuildId, cleanRustArchiveReference }
    workflow.stageResults.source = result
    return completeStep('CheckSource', 'Source', 'UpdateRust', result)
  }),
  http.post(management + '/rust/prepare', async ({ request }) => {
    const { mode } = await request.json() as { mode: PrepareRustMode }
    const rustDraft = { reference: 'draft/rust.zip', sha256: release.rustArchive.sha256, sizeBytes: release.rustArchive.sizeBytes }
    const result = { mode, rustBuildId: release.rustBuildId, preparedWorkspaceReference: 'prepared/rust', rustDraft }
    workflow.drafts.rust = rustDraft
    workflow.rustBuildId = result.rustBuildId
    workflow.preparedRustWorkspaceReference = result.preparedWorkspaceReference
    workflow.stageResults.prepareRust = result
    return completeStep('PrepareRust', 'UpdateRust', 'ApplyRust', result)
  }),
  http.post(management + '/rust/apply', () => {
    if (runtime.sessionId) return conflict('Stop the server first.')
    const result = { rustBuildId: release.rustBuildId, reusedExistingRuntime: workflow.stageResults.prepareRust?.mode === 'keepCurrent' }
    workflow.stageResults.applyRust = result
    return completeStep('ApplyRust', 'ApplyRust', 'Oxide', result)
  }),
  http.get(management + '/oxide/versions', () => HttpResponse.json([oxide])),
  http.post(management + '/oxide/apply', async ({ request }) => {
    if (runtime.sessionId) return conflict('Stop the server first.')
    const { oxideVersionId } = await request.json() as { oxideVersionId: string }
    const oxideDraft = { reference: 'draft/oxide.zip', sha256: release.oxideArchive.sha256, sizeBytes: release.oxideArchive.sizeBytes }
    const result = { oxideVersionId, oxideDraft }
    workflow.oxideVersionId = oxideVersionId
    workflow.drafts.oxide = oxideDraft
    workflow.stageResults.applyOxide = result
    return completeStep('ApplyOxide', 'Oxide', 'CreateRelease', result)
  }),
  http.post(management + '/publish', () => {
    const result = { releaseId: release.releaseId }
    workflow.stageResults.publishRelease = result
    return completeStep('PublishRelease', 'CreateRelease', 'CreateRelease', result)
  }),
  http.post(management + '/discard', () => {
    workflow = initialWorkflow()
    return HttpResponse.json(workflow)
  }),
]
