import { describe, expect, it } from 'vitest'
import type { ApplyTask, ReleasePackage, ReleaseSession, ReleaseStage } from './api'
import { applyStatus, operationFinished, stageProgress, stepState } from './release-apply-presentation'

const release: ReleasePackage = {
  releaseId: 'release-1',
  rustBuildId: '26139947',
  oxideVersion: '2.0.7839',
  rustArchive: { fileName: 'rust.zip', sha256: 'a'.repeat(64), sizeBytes: 100 },
  oxideArchive: { fileName: 'oxide.zip', sha256: 'b'.repeat(64), sizeBytes: 100 },
}

const session = (stage: ReleaseStage, execution: ReleaseSession['execution'] = 'ready'): ReleaseSession => ({
  id: 'attempt-1',
  release,
  stage,
  execution,
  error: null,
  requiresReconciliation: false,
})

const task = (status: ApplyTask['status']): ApplyTask => ({
  operationId: 'operation-1',
  attemptId: 'attempt-1',
  releaseId: release.releaseId,
  mode: 'normal',
  selectFirst: true,
  replaceExisting: false,
  status,
  createdAt: '2026-11-02T20:00:00Z',
  startedAt: null,
  finishedAt: null,
  error: null,
})

describe('Release Apply API stage presentation', () => {
  it.each([
    ['selected', 0],
    ['downloaded', 1],
    ['extracted', 2],
    ['rustApplied', 3],
    ['oxideApplied', 4],
    ['verified', 5],
    ['completed', 5],
  ] as const)('maps %s to %i completed UI steps', (stage, count) => {
    expect(stageProgress[stage]).toBe(count)
  })

  it('never shows Working on succeeded task with completed session', () => {
    const completed = session('completed')
    const succeeded = task('succeeded')
    expect(applyStatus(completed, succeeded, null)).toBe('Completed')
    for (let i = 0; i < 5; i++) {
      expect(stepState(completed, succeeded, null, i)).toBe('completed')
    }
    expect(operationFinished(succeeded)).toBe(true)
  })

  it('only animates the active step for an executing operation', () => {
    const current = session('extracted', 'running')
    const running = task('running')
    expect(stepState(current, running, running.operationId, 0)).toBe('completed')
    expect(stepState(current, running, running.operationId, 1)).toBe('completed')
    expect(stepState(current, running, running.operationId, 2)).toBe('working')
    expect(stepState(current, running, running.operationId, 3)).toBe('pending')
    expect(operationFinished(running)).toBe(false)
  })

  it('shows failure without losing previously completed stages', () => {
    const failed = session('rustApplied', 'failed')
    expect(stepState(failed, task('failed'), null, 0)).toBe('completed')
    expect(stepState(failed, task('failed'), null, 3)).toBe('failed')
    expect(stepState(failed, task('failed'), null, 4)).toBe('pending')
    expect(applyStatus(failed, task('failed'), null)).toBe('Failed')
  })

  it('does not show Working while an unrelated releases list is loading', () => {
    expect(stepState(session('selected'), null, null, 0)).toBe('pending')
  })

  it('keeps the final commit distinct from full completion', () => {
    expect(applyStatus(session('verified'), null, null)).toBe('Ready to finalize')
    expect(applyStatus(session('verified', 'running'), task('running'), 'operation-1')).toBe('Applying Release')
  })
})
