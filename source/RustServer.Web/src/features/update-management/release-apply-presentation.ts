import type { ApplyTask, ReleaseSession, ReleaseStage } from './api'

export const stages = ['Download Rust', 'Extract Rust', 'Apply Rust', 'Apply Oxide', 'Verify installation'] as const

// Each persisted state is the NEXT action. The number is the count of completed UI steps.
// 'verified' still has to commit the installed release before becoming 'completed'.
export const stageProgress: Record<ReleaseStage, number> = {
  selected: 0,
  downloaded: 1,
  extracted: 2,
  rustApplied: 3,
  oxideApplied: 4,
  verified: 5,
  completed: 5,
}

export type StepState = 'completed' | 'working' | 'failed' | 'pending'

export function operationFinished(task: ApplyTask): boolean {
  return task.status === 'succeeded' || task.status === 'failed'
}

export function stepState(
  session: ReleaseSession | null,
  task: ApplyTask | null,
  operationId: string | null,
  step: number,
): StepState {
  const count = session ? stageProgress[session.stage] : 0
  if (step < count) return 'completed'
  if (step !== count || count === stages.length) return 'pending'
  if (session?.execution === 'failed' || task?.status === 'failed') return 'failed'

  // Do not turn a finished operation or unrelated loading state into a spinner.
  if (operationId && (!task || task.status === 'pending' || task.status === 'running')) {
    return 'working'
  }
  return 'pending'
}

export function applyStatus(
  session: ReleaseSession | null,
  task: ApplyTask | null,
  operationId: string | null,
): string {
  if (task?.status === 'failed' || session?.execution === 'failed') return 'Failed'
  if (session?.stage === 'completed') return 'Completed'
  if (operationId) return task?.status === 'pending' ? 'Queued' : 'Applying Release'
  if (session?.stage === 'verified') return 'Ready to finalize'
  return session ? 'Ready for next step' : 'No saved workflow'
}
