import type { ManualUpdateDraftArtifact, ManualUpdateOperation, ManualUpdateWorkflowState, OxideVersionResponse } from './manual-update-api'

export const manualStages = [
  { id: 'Source', label: 'Source' },
  { id: 'UpdateRust', label: 'Update Rust' },
  { id: 'ApplyRust', label: 'Apply Rust' },
  { id: 'Oxide', label: 'Oxide' },
  { id: 'CreateRelease', label: 'Create Release' },
] as const

export type ManualStage = (typeof manualStages)[number]['id']
export type ManualStageIndicator = 'completed' | 'next' | 'running' | 'failed' | 'interrupted' | 'pending'

export type ManualMilestoneState = 'completed' | 'working' | 'failed' | 'interrupted' | 'pending'

export interface ManualMilestone {
  id: string
  label: string
  state: ManualMilestoneState
}

interface MilestoneDefinition {
  id: string
  label: string
  steps: readonly string[]
}

/** Ordered Control operation steps; these are UI labels for the existing public step strings. */
const manualMilestones: Record<ManualStage, readonly MilestoneDefinition[]> = {
  Source: [
    { id: 'ValidatingAppliedRelease', label: 'Validate applied Release', steps: ['ValidatingAppliedRelease'] },
    { id: 'CheckingCleanArchive', label: 'Verify clean Rust archive', steps: ['CheckingCleanArchive'] },
  ],
  UpdateRust: [
    { id: 'Validating', label: 'Validate preparation', steps: ['Validating'] },
    { id: 'RestoringWorkspace', label: 'Restore Rust workspace', steps: ['RestoringWorkspace'] },
    { id: 'PreparingRust', label: 'Update or reuse Rust', steps: ['UpdatingWithSteamCMD', 'ReusingCurrentRust'] },
    { id: 'CreatingRustDraft', label: 'Create Rust draft', steps: ['CreatingRustDraft'] },
    { id: 'Verifying', label: 'Verify Rust draft', steps: ['Verifying'] },
  ],
  ApplyRust: [
    { id: 'ValidatingStoppedRuntime', label: 'Validate stopped server', steps: ['ValidatingStoppedRuntime'] },
    { id: 'ApplyingWorkspaceToRuntime', label: 'Apply Rust to Runtime', steps: ['ApplyingWorkspaceToRuntime'] },
    { id: 'VerifyingBuild', label: 'Verify installed Rust', steps: ['VerifyingBuild'] },
  ],
  Oxide: [
    { id: 'Validating', label: 'Validate Oxide selection', steps: ['Validating'] },
    { id: 'Downloading', label: 'Download Oxide', steps: ['Downloading'] },
    { id: 'Extracting', label: 'Extract Oxide archive', steps: ['Extracting'] },
    { id: 'ApplyingToRuntime', label: 'Apply Oxide to Runtime', steps: ['ApplyingToRuntime'] },
    { id: 'VerifyingAndRetainingArchive', label: 'Verify and retain Oxide draft', steps: ['VerifyingAndRetainingArchive'] },
  ],
  CreateRelease: [
    { id: 'ValidatingPairAndDrafts', label: 'Validate applied pair and drafts', steps: ['ValidatingPairAndDrafts'] },
    { id: 'PreparingManifest', label: 'Prepare Release manifest', steps: ['PreparingManifest'] },
    { id: 'CreatingGitHubRelease', label: 'Create GitHub Release', steps: ['CreatingGitHubRelease'] },
    { id: 'UploadingAssets', label: 'Upload three Release assets', steps: ['UploadingAssets'] },
    { id: 'VerifyingPublication', label: 'Verify published assets', steps: ['VerifyingPublication'] },
  ],
}

/** Milestones reflect Control's last persisted step, not an estimated percentage.
 * A terminal Completed status proves all steps; a failure marks the reported
 * current step, never a later one. Missing/unknown steps stay unconfirmed.
 */
export function manualOperationMilestones(
  stage: ManualStage,
  operation: ManualUpdateOperation | null,
  mode?: PreparationMode | null,
): ManualMilestone[] {
  const definitions = manualMilestones[stage]
  const status = normalize(operation?.status)
  const current = definitions.findIndex(definition =>
    definition.steps.some(step => step.toLowerCase() === normalize(operation?.step ?? undefined)))

  return definitions.map((definition, index) => {
    let state: ManualMilestoneState = 'pending'
    if (status === 'completed') state = 'completed'
    else if (current >= 0 && status !== 'queued') {
      if (index < current) state = 'completed'
      else if (index === current) {
        if (status === 'running') state = 'working'
        else if (status === 'failed') state = 'failed'
        else if (status === 'interrupted') state = 'interrupted'
      }
    }

    const label = definition.id === 'PreparingRust' && stage === 'UpdateRust'
      ? mode === 'steamCMD' ? 'Update Rust with SteamCMD'
        : mode === 'keepCurrent' ? 'Reuse current Rust' : definition.label
      : definition.label
    return { id: definition.id, label, state }
  })
}


const normalize = (status: string | undefined) => status?.toLowerCase() ?? ''

export function isManualOperationActive(operation: ManualUpdateOperation | null): boolean {
  return operation !== null && ['queued', 'running'].includes(normalize(operation.status))
}

export function isManualOperationFinished(operation: ManualUpdateOperation): boolean {
  return ['completed', 'failed', 'interrupted'].includes(normalize(operation.status))
}

export function activeManualOperation(state: ManualUpdateWorkflowState): ManualUpdateOperation | null {
  for (let i = state.operationHistory.length - 1; i >= 0; i--) {
    const operation = state.operationHistory[i]
    if (isManualOperationActive(operation)) return operation
  }
  return null
}

export type ExecutableManualStage = 'Source' | 'UpdateRust' | 'ApplyRust' | 'Oxide' | 'CreateRelease'
export type PreparationMode = 'steamCMD' | 'keepCurrent'

const operationTypes: Record<ExecutableManualStage, string> = {
  Source: 'checksource',
  UpdateRust: 'preparerust',
  ApplyRust: 'applyrust',
  Oxide: 'applyoxide',
  CreateRelease: 'publishrelease',
}

export function lastStageOperation(
  state: ManualUpdateWorkflowState,
  stage: ExecutableManualStage,
): ManualUpdateOperation | null {
  for (let i = state.operationHistory.length - 1; i >= 0; i--) {
    const operation = state.operationHistory[i]
    if (normalize(operation.type) === operationTypes[stage]) return operation
  }
  return null
}

export const lastSourceOperation = (state: ManualUpdateWorkflowState) =>
  lastStageOperation(state, 'Source')

export function operationMatchesStage(operation: ManualUpdateOperation, stage: ExecutableManualStage) {
  return normalize(operation.type) === operationTypes[stage]
}

/** Control may report the last *completed* stage as currentStage.
 * Executable progression follows the ordered persisted completedStages instead.
 */
export function nextManualStage(state: ManualUpdateWorkflowState): ManualStage | null {
  return manualStages.find(({ id }) => !state.completedStages.includes(id))?.id ?? null
}

export function manualStageIndicator(
  state: ManualUpdateWorkflowState | null,
  stage: ManualStage,
): ManualStageIndicator {
  if (!state) return 'pending'
  if (state.completedStages.includes(stage)) return 'completed'
  if (nextManualStage(state) !== stage) return 'pending'
  const last = lastStageOperation(state, stage)
  const status = normalize(state.status)
  if (status === 'failed' || normalize(last?.status) === 'failed') return 'failed'
  if (status === 'interrupted' || normalize(last?.status) === 'interrupted') return 'interrupted'
  if (status === 'runningoperation' || isManualOperationActive(last)) return 'running'
  return 'next'
}

/** The backend's persisted stage and previous terminal outcome govern readiness.
 * No retry command is published for failed/interrupted Manual operations.
 */
export function canRunManualStage(
  state: ManualUpdateWorkflowState | null,
  operation: ManualUpdateOperation | null,
  stage: ExecutableManualStage,
): boolean {
  if (!state || nextManualStage(state) !== stage) return false
  if (!['idle', 'waitingforoperator'].includes(normalize(state.status))) return false
  if (isManualOperationActive(operation) || activeManualOperation(state)) return false
  if (['failed', 'interrupted'].includes(normalize(operation?.status))) return false

  const previous = lastStageOperation(state, stage)
  if (previous && ['failed', 'interrupted'].includes(normalize(previous.status))) return false

  if (stage === 'UpdateRust') return state.completedStages.includes('Source') && state.sourceRelease != null
  if (stage === 'ApplyRust') {
    return state.completedStages.includes('UpdateRust') &&
      state.stageResults.prepareRust != null &&
      state.preparedRustWorkspaceReference != null &&
      state.drafts.rust != null
  }
  if (stage === 'Oxide') {
    return state.completedStages.includes('ApplyRust') && state.stageResults.applyRust != null
  }
  if (stage === 'CreateRelease') {
    return state.completedStages.includes('Oxide') &&
      state.stageResults.applyOxide != null &&
      state.rustBuildId != null &&
      state.oxideVersionId != null &&
      hasDraftMetadata(state.drafts.rust) && hasDraftMetadata(state.drafts.oxide)
  }
  return true
}

export const canCheckManualSource = (
  state: ManualUpdateWorkflowState | null,
  operation: ManualUpdateOperation | null,
) => canRunManualStage(state, operation, 'Source')

/** Only submitted/verified metadata is eligible for publishing, never placeholders. */
export function hasDraftMetadata(draft: ManualUpdateDraftArtifact | null | undefined): boolean {
  return !!draft && draft.reference.trim() !== '' && draft.sha256.trim() !== '' &&
    Number.isSafeInteger(draft.sizeBytes) && draft.sizeBytes > 0
}

/** 'Declared' describes upstream metadata, not verified Rust compatibility. */
export function oxideCompatibilityLabel(version: OxideVersionResponse): string {
  return version.compatibilityStatus.toLowerCase() === 'declared' &&
    version.supportedClientVersion?.trim()
    ? version.supportedClientVersion + ' (declared, not tested)'
    : 'Unknown'
}

/** Read-only warning before Release Apply: only an unfinished Manual workflow
 * with real persisted progress can be invalidated by a successful installation.
 */
export function hasUnfinishedManualProgress(state: ManualUpdateWorkflowState): boolean {
  if (normalize(state.status) === 'completed') return false
  return state.completedStages.length > 0 ||
    state.currentStage !== 'Source' ||
    state.sourceRelease != null ||
    state.drafts.rust != null || state.drafts.oxide != null ||
    activeManualOperation(state) != null ||
    ['failed', 'interrupted', 'runningoperation'].includes(normalize(state.status))
}
