import { environment } from '../../shared/config/environment'
import { getJson } from '../../shared/api/get-json'
import { postJson, postJsonWithBody } from '../../shared/api/post-json'
import type { Operation } from '../../shared/api/control-types'

const url = (path: string) => environment.controlApiBaseUrl.replace(/\/+$/, '') + path

/** OpenAPI OperationResponse, including the optional Manual Update fields. */
export interface ManualUpdateOperation extends Operation {
  workflowId?: string | null
  step?: string | null
  description?: string | null
  progress?: number | null
  logs?: string[] | null
  errorDetails?: ManualUpdateError | null
  result?: Record<string, unknown> | null
}

export interface ManualUpdateError {
  code: string
  message: string
}

export interface ManualUpdateSourceRelease {
  releaseId: string
  rustBuildId: string
  cleanRustArchiveReference: string
}

export interface ManualUpdateDraftArtifact {
  reference: string
  sha256: string
  sizeBytes: number
}

export interface ManualUpdateDraftReferences {
  rust?: ManualUpdateDraftArtifact | null
  oxide?: ManualUpdateDraftArtifact | null
}

export interface CheckSourceResult {
  appliedReleaseId: string
  rustBuildId: string
  cleanRustArchiveReference: string
}

export interface PrepareRustResult {
  mode: 'steamCMD' | 'keepCurrent'
  rustBuildId: string
  preparedWorkspaceReference: string
  rustDraft: ManualUpdateDraftArtifact
}

export interface ApplyRustResult {
  rustBuildId: string
  reusedExistingRuntime: boolean
}

export interface ApplyOxideResult {
  oxideVersionId: string
  oxideDraft: ManualUpdateDraftArtifact
}

export interface PublishReleaseResult {
  releaseId: string
}

export interface ManualUpdateStageResults {
  source?: CheckSourceResult | null
  prepareRust?: PrepareRustResult | null
  applyRust?: ApplyRustResult | null
  applyOxide?: ApplyOxideResult | null
  publishRelease?: PublishReleaseResult | null
}

/** The backend publishes status and stage identifiers as strings, not TypeScript enums. */
export interface ManualUpdateWorkflowState {
  workflowId: string
  status: string
  currentStage: string
  completedStages: string[]
  sourceRelease?: ManualUpdateSourceRelease | null
  rustBuildId?: string | null
  oxideVersionId?: string | null
  preparedRustWorkspaceReference?: string | null
  drafts: ManualUpdateDraftReferences
  stageResults: ManualUpdateStageResults
  operationHistory: ManualUpdateOperation[]
  lastError?: ManualUpdateError | null
}

export interface CheckSourceAccepted {
  operationId: string
  workflowId: string
}

/** Reads persisted state; never implicitly triggers a source check. */
export const getManualUpdateState = (signal?: AbortSignal) =>
  getJson<ManualUpdateWorkflowState>(url('/api/releases/management/state'), signal)

/** CheckSourceRequest is an empty object in Control OpenAPI. */
export const checkManualUpdateSource = () =>
  postJsonWithBody<CheckSourceAccepted, Record<string, never>>(
    url('/api/releases/management/source/check'), {},
  )

export type PrepareRustMode = 'steamCMD' | 'keepCurrent'

export const prepareManualRust = (mode: PrepareRustMode) =>
  postJsonWithBody<CheckSourceAccepted, { mode: PrepareRustMode }>(
    url('/api/releases/management/rust/prepare'), { mode },
  )

export const applyManualRust = () =>
  postJsonWithBody<CheckSourceAccepted, Record<string, never>>(
    url('/api/releases/management/rust/apply'), {},
  )

/** UX preflight only. Control rechecks the stopped Runtime when applying. */
export const getManualServerStatus = (signal?: AbortSignal) =>
  getJson<{ isRunning: boolean; isReady: boolean }>(url('/api/server/status'), signal)

/** Exact Oxide Versions contract; compatibility is declared, not tested. */
export interface OxideVersionResponse {
  releaseId: number
  tagName: string
  releaseName?: string | null
  publishedAt?: string | null
  releaseNotes?: string | null
  releasePageUrl?: string | null
  prerelease: boolean
  supportedClientVersion?: string | null
  compatibilityStatus: string
  compatibilityInformationSource?: string | null
  linuxArchiveName: string
  linuxArchiveDownloadUrl?: string | null
  linuxArchiveSize?: number | null
  linuxArchiveChecksum?: string | null
  linuxArchiveAvailable: boolean
}

export const getManualOxideVersions = (signal?: AbortSignal) =>
  getJson<OxideVersionResponse[]>(url('/api/releases/management/oxide/versions'), signal)

export const applyManualOxide = (oxideVersionId: string) =>
  postJsonWithBody<CheckSourceAccepted, { oxideVersionId: string }>(
    url('/api/releases/management/oxide/apply'), { oxideVersionId },
  )

export const publishManualRelease = () =>
  postJsonWithBody<CheckSourceAccepted, Record<string, never>>(
    url('/api/releases/management/publish'), {},
  )

/** Discard is bodyless and returns the authoritative replacement workflow. */
export const discardManualPreparation = () =>
  postJson<ManualUpdateWorkflowState>(url('/api/releases/management/discard'))

export const getManualUpdateOperation = (id: string, signal?: AbortSignal) =>
  getJson<ManualUpdateOperation>(url('/api/operations/' + encodeURIComponent(id)), signal)
