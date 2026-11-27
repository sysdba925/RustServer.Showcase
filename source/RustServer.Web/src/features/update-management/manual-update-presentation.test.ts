import { describe, expect, it } from 'vitest'
import type { ManualUpdateOperation, ManualUpdateWorkflowState } from './manual-update-api'
import {
  activeManualOperation, canCheckManualSource, canRunManualStage, isManualOperationFinished,
  lastSourceOperation, manualOperationMilestones, manualStageIndicator, nextManualStage, oxideCompatibilityLabel,
} from './manual-update-presentation'

const operation = (status: string): ManualUpdateOperation => ({
  id: 'operation-1', type: 'CheckSource', status, createdAt: '2026-11-04T10:00:00Z',
  logs: [], progress: null,
})
const workflow = (overrides: Partial<ManualUpdateWorkflowState> = {}): ManualUpdateWorkflowState => ({
  workflowId: 'workflow-1', status: 'Idle', currentStage: 'Source', completedStages: [],
  drafts: {}, stageResults: {}, operationHistory: [], ...overrides,
})

describe('Manual Update backend-derived presentation', () => {
  it('highlights the server-reported next stage without completing it locally', () => {
    const state = workflow({ status: 'WaitingForOperator', currentStage: 'UpdateRust', completedStages: ['Source'] })
    expect(manualStageIndicator(state, 'Source')).toBe('completed')
    expect(manualStageIndicator(state, 'UpdateRust')).toBe('next')
    expect(manualStageIndicator(state, 'ApplyRust')).toBe('pending')
  })

  it('shows a failed or interrupted source without claiming completion', () => {
    expect(manualStageIndicator(workflow({ status: 'Failed' }), 'Source')).toBe('failed')
    expect(manualStageIndicator(workflow({ status: 'Interrupted' }), 'Source')).toBe('interrupted')
    expect(canCheckManualSource(workflow({ status: 'Interrupted' }), null)).toBe(false)
  })

  it('restores the newest active operation from persisted history', () => {
    const state = workflow({ operationHistory: [operation('Completed'), { ...operation('Running'), id: 'operation-2' }] })
    expect(activeManualOperation(state)?.id).toBe('operation-2')
    expect(lastSourceOperation(state)?.id).toBe('operation-2')
    expect(isManualOperationFinished(operation('Completed'))).toBe(true)
    expect(isManualOperationFinished(operation('Running'))).toBe(false)
  })

  it('allows Check State only for a fresh Source workflow, not failed or interrupted attempts', () => {
    expect(canCheckManualSource(workflow(), null)).toBe(true)
    expect(canCheckManualSource(workflow({ status: 'RunningOperation' }), operation('Running'))).toBe(false)
    expect(canCheckManualSource(workflow({ status: 'Failed', operationHistory: [operation('Failed')] }), operation('Failed'))).toBe(false)
    expect(canCheckManualSource(workflow({ status: 'Interrupted', operationHistory: [operation('Interrupted')] }), operation('Interrupted'))).toBe(false)
    expect(canCheckManualSource(workflow({ operationHistory: [operation('Failed')] }), null)).toBe(false)
    expect(canCheckManualSource(workflow({ currentStage: 'UpdateRust', completedStages: ['Source'] }), null)).toBe(false)
  })
  it('enables only the backend-ready Rust stage with a verified previous result', () => {
    const source = { releaseId: 'release-1', rustBuildId: 'rust-1', cleanRustArchiveReference: 'clean-ref' }
    const updateReady = workflow({
      status: 'WaitingForOperator',
      currentStage: 'UpdateRust',
      completedStages: ['Source'],
      sourceRelease: source,
    })
    expect(canRunManualStage(updateReady, null, 'UpdateRust')).toBe(true)
    expect(canRunManualStage(updateReady, null, 'ApplyRust')).toBe(false)
    expect(canRunManualStage(workflow({ ...updateReady, sourceRelease: null }), null, 'UpdateRust')).toBe(false)

    const applyReady = workflow({
      status: 'WaitingForOperator',
      currentStage: 'ApplyRust',
      completedStages: ['Source', 'UpdateRust'],
      stageResults: { prepareRust: {
        mode: 'keepCurrent', rustBuildId: 'rust-1',
        preparedWorkspaceReference: 'workspace',
        rustDraft: { reference: 'rust.zip', sha256: 'hash', sizeBytes: 100 },
      } },
      preparedRustWorkspaceReference: 'workspace',
      drafts: { rust: { reference: 'rust.zip', sha256: 'hash', sizeBytes: 100 } },
    })
    expect(canRunManualStage(applyReady, null, 'ApplyRust')).toBe(true)
    expect(canRunManualStage(workflow({ ...applyReady, drafts: {} }), null, 'ApplyRust')).toBe(false)
    expect(canRunManualStage(workflow({ ...applyReady, status: 'RunningOperation' }), null, 'ApplyRust')).toBe(false)
  })

  it('does not silently retry failed or interrupted preparation and Apply Rust operations', () => {
    const source = { releaseId: 'release-1', rustBuildId: 'rust-1', cleanRustArchiveReference: 'clean-ref' }
    for (const status of ['Failed', 'Interrupted']) {
      const failedPrepare = workflow({
        status, currentStage: 'UpdateRust', completedStages: ['Source'],
        sourceRelease: source,
        operationHistory: [{ ...operation(status), type: 'PrepareRust' }],
      })
      expect(canRunManualStage(failedPrepare, null, 'UpdateRust')).toBe(false)
      expect(canRunManualStage(workflow({ ...failedPrepare, status: 'WaitingForOperator' }), null, 'UpdateRust')).toBe(false)

      const failedApply = workflow({
        status, currentStage: 'ApplyRust', completedStages: ['Source', 'UpdateRust'],
        preparedRustWorkspaceReference: 'workspace',
        stageResults: { prepareRust: {
          mode: 'steamCMD', rustBuildId: 'rust-2', preparedWorkspaceReference: 'workspace',
          rustDraft: { reference: 'rust.zip', sha256: 'hash', sizeBytes: 100 },
        } },
        drafts: { rust: { reference: 'rust.zip', sha256: 'hash', sizeBytes: 100 } },
        operationHistory: [{ ...operation(status), type: 'ApplyRust' }],
      })
      expect(canRunManualStage(failedApply, null, 'ApplyRust')).toBe(false)
      expect(canRunManualStage(workflow({ ...failedApply, status: 'WaitingForOperator' }), null, 'ApplyRust')).toBe(false)
    }
  })

  it('requires persisted ApplyRust success before Oxide and both Drafts before publication', () => {
    const oxideReady = workflow({
      status: 'WaitingForOperator',
      currentStage: 'Oxide',
      completedStages: ['Source', 'UpdateRust', 'ApplyRust'],
      stageResults: { applyRust: { rustBuildId: 'rust-2', reusedExistingRuntime: false } },
    })
    expect(canRunManualStage(oxideReady, null, 'Oxide')).toBe(true)
    expect(canRunManualStage(workflow({ ...oxideReady, stageResults: {} }), null, 'Oxide')).toBe(false)
    expect(canRunManualStage(oxideReady, operation('Running'), 'Oxide')).toBe(false)

    const publishedReady = workflow({
      ...oxideReady,
      currentStage: 'CreateRelease',
      completedStages: ['Source', 'UpdateRust', 'ApplyRust', 'Oxide'],
      rustBuildId: 'rust-2',
      oxideVersionId: '2.0.7840',
      stageResults: {
        ...oxideReady.stageResults,
        applyOxide: {
          oxideVersionId: '2.0.7840',
          oxideDraft: { reference: 'oxide-draft', sha256: 'sha2', sizeBytes: 800 },
        },
      },
      drafts: {
        rust: { reference: 'rust-draft', sha256: 'sha1', sizeBytes: 2500 },
        oxide: { reference: 'oxide-draft', sha256: 'sha2', sizeBytes: 800 },
      },
    })
    expect(canRunManualStage(publishedReady, null, 'CreateRelease')).toBe(true)
    expect(canRunManualStage(workflow({ ...publishedReady, drafts: { rust: publishedReady.drafts.rust } }),
      null, 'CreateRelease')).toBe(false)
    expect(canRunManualStage(workflow({ ...publishedReady, drafts: {
      ...publishedReady.drafts,
      oxide: { reference: '', sha256: 'sha2', sizeBytes: 800 },
    } }), null, 'CreateRelease')).toBe(false)
    expect(canRunManualStage(workflow({ ...publishedReady, stageResults: {} }),
      null, 'CreateRelease')).toBe(false)
    expect(canRunManualStage(workflow({ ...publishedReady, status: 'Completed' }),
      null, 'CreateRelease')).toBe(false)
  })

  it('keeps upstream Declared compatibility explicitly untested and missing metadata Unknown', () => {
    const base = {
      releaseId: 42, tagName: 'oxide-tag', linuxArchiveName: 'Oxide.Rust-linux.zip',
      linuxArchiveAvailable: true, prerelease: false, compatibilityStatus: 'Unknown',
    }
    expect(oxideCompatibilityLabel(base)).toBe('Unknown')
    expect(oxideCompatibilityLabel({ ...base, compatibilityStatus: 'Declared' })).toBe('Unknown')
    expect(oxideCompatibilityLabel({
      ...base, compatibilityStatus: 'Declared', supportedClientVersion: '26150001',
    })).toBe('26150001 (declared, not tested)')
  })

  it('blocks silent retries after ApplyOxide or PublishRelease failed/interrupted', () => {
    for (const [stage, type] of [['Oxide', 'ApplyOxide'], ['CreateRelease', 'PublishRelease']] as const) {
      for (const status of ['Failed', 'Interrupted']) {
        const state = workflow({
          status, currentStage: stage,
          operationHistory: [{ ...operation(status), type }],
        })
        expect(canRunManualStage(state, null, stage)).toBe(false)
      }
    }
  })

  it('derives each next stage from ordered Control completedStages even when currentStage is the last completed one', () => {
    const sourceRelease = { releaseId: 'release-1', rustBuildId: 'rust-1', cleanRustArchiveReference: 'clean-ref' }
    const rustDraft = { reference: 'rust-draft.zip', sha256: 'rust-sha', sizeBytes: 1000 }
    const oxideDraft = { reference: 'oxide-draft.zip', sha256: 'oxide-sha', sizeBytes: 500 }
    const snapshots: { completed: string[]; next: 'Source' | 'UpdateRust' | 'ApplyRust' | 'Oxide' | 'CreateRelease' | null;
      additional: Partial<ManualUpdateWorkflowState> }[] = [
      { completed: [], next: 'Source', additional: {} },
      { completed: ['Source'], next: 'UpdateRust', additional: { sourceRelease } },
      { completed: ['Source', 'UpdateRust'], next: 'ApplyRust', additional: {
        sourceRelease, preparedRustWorkspaceReference: 'clean-workspace', drafts: { rust: rustDraft },
        stageResults: { prepareRust: {
          mode: 'steamCMD', rustBuildId: 'rust-2', preparedWorkspaceReference: 'clean-workspace',
          rustDraft,
        } },
      } },
      { completed: ['Source', 'UpdateRust', 'ApplyRust'], next: 'Oxide', additional: {
        stageResults: { applyRust: { rustBuildId: 'rust-2', reusedExistingRuntime: false } },
      } },
      { completed: ['Source', 'UpdateRust', 'ApplyRust', 'Oxide'], next: 'CreateRelease', additional: {
        rustBuildId: 'rust-2', oxideVersionId: 'oxide-2.0.7899',
        drafts: { rust: rustDraft, oxide: oxideDraft },
        stageResults: { applyOxide: { oxideVersionId: 'oxide-2.0.7899', oxideDraft } },
      } },
      { completed: ['Source', 'UpdateRust', 'ApplyRust', 'Oxide', 'CreateRelease'],
        next: null, additional: {} },
    ]
    const stages = ['Source', 'UpdateRust', 'ApplyRust', 'Oxide', 'CreateRelease'] as const
    for (const { completed, next, additional } of snapshots) {
      const state = workflow({ status: next ? 'WaitingForOperator' : 'Completed',
        currentStage: completed.at(-1) ?? 'Source', completedStages: completed, ...additional })
      expect(nextManualStage(state)).toBe(next)
      for (const stage of stages) {
        expect(manualStageIndicator(state, stage)).toBe(completed.includes(stage)
          ? 'completed' : stage === next ? 'next' : 'pending')
        expect(canRunManualStage(state, null, stage)).toBe(stage === next)
      }
    }
  })

  it('keeps Failed and Interrupted guards when currentStage is a completed predecessor', () => {
    const sourceRelease = { releaseId: 'release-1', rustBuildId: 'rust-1', cleanRustArchiveReference: 'clean-ref' }
    for (const status of ['Failed', 'Interrupted']) {
      const state = workflow({ status, currentStage: 'Source', completedStages: ['Source'],
        sourceRelease, operationHistory: [{ ...operation(status), type: 'PrepareRust' }],
      })
      expect(manualStageIndicator(state, 'Source')).toBe('completed')
      expect(manualStageIndicator(state, 'UpdateRust')).toBe(status.toLowerCase())
      expect(canRunManualStage(state, null, 'UpdateRust')).toBe(false)
    }
  })

  it('exposes all fixed milestones for the five Control operations', () => {
    const expected: [string, number][] = [
      ['Source', 2], ['UpdateRust', 5], ['ApplyRust', 3], ['Oxide', 5], ['CreateRelease', 5],
    ]
    for (const [stage, count] of expected) {
      const steps = manualOperationMilestones(stage as Parameters<typeof manualOperationMilestones>[0], null)
      expect(steps).toHaveLength(count)
      expect(steps.every(item => item.state === 'pending')).toBe(true)
    }
  })

  it('maps Control step to completed, working and pending milestones without guessing progress', () => {
    const running = manualOperationMilestones('UpdateRust', {
      ...operation('Running'), type: 'PrepareRust', step: 'CreatingRustDraft',
    }, 'steamCMD')
    expect(running.map(item => item.state)).toEqual([
      'completed', 'completed', 'completed', 'working', 'pending',
    ])
    expect(running[2].label).toBe('Update Rust with SteamCMD')
    const reuse = manualOperationMilestones('UpdateRust', {
      ...operation('Running'), type: 'PrepareRust', step: 'ReusingCurrentRust',
    }, 'keepCurrent')
    expect(reuse[2]).toMatchObject({ label: 'Reuse current Rust', state: 'working' })
    expect(manualOperationMilestones('Source', {
      ...operation('Running'), step: 'UnsupportedStep',
    }).every(item => item.state === 'pending')).toBe(true)
  })

  it('marks the actual failed step and treats a completed operation as fully verified', () => {
    const failed = manualOperationMilestones('CreateRelease', {
      ...operation('Failed'), type: 'PublishRelease', step: 'VerifyingPublication', progress: 85,
    })
    expect(failed.map(item => item.state)).toEqual([
      'completed', 'completed', 'completed', 'completed', 'failed',
    ])
    const completed = manualOperationMilestones('CreateRelease', {
      ...operation('Completed'), type: 'PublishRelease', step: 'VerifyingPublication', progress: 99,
    })
    expect(completed.every(item => item.state === 'completed')).toBe(true)
    expect(manualOperationMilestones('ApplyRust', {
      ...operation('Interrupted'), type: 'ApplyRust', step: 'ApplyingWorkspaceToRuntime',
    }).map(item => item.state)).toEqual(['completed', 'interrupted', 'pending'])
  })

})
