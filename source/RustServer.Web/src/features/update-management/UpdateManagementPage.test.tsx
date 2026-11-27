import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { HttpError } from '../../shared/api/request-json'
import type { ApplyTask, ReleasePackage, ReleaseSession } from './api'
import { UpdateManagementPage } from './UpdateManagementPage'

const api = vi.hoisted(() => ({
  getApplyState: vi.fn(),
  getApplyTask: vi.fn(),
  getRelease: vi.fn(),
  listReleases: vi.fn(),
  queueApply: vi.fn(),
  resetApply: vi.fn(),
}))

vi.mock('./api', () => api)

const manualApi = vi.hoisted(() => ({
  getManualUpdateState: vi.fn(),
  getManualServerStatus: vi.fn(),
  getManualUpdateOperation: vi.fn(),
  checkManualUpdateSource: vi.fn(),
  prepareManualRust: vi.fn(),
  applyManualRust: vi.fn(),
  getManualOxideVersions: vi.fn(),
  applyManualOxide: vi.fn(),
  publishManualRelease: vi.fn(),
  discardManualPreparation: vi.fn(),
}))
vi.mock('./manual-update-api', () => manualApi)

const serverApi = vi.hoisted(() => ({ startServer: vi.fn(), stopServer: vi.fn() }))
vi.mock('../../shared/api/control-client', () => serverApi)

const freshManual = () => ({
  workflowId: 'manual-wf', status: 'Idle', currentStage: 'Source', completedStages: [],
  sourceRelease: null, rustBuildId: null, oxideVersionId: null,
  preparedRustWorkspaceReference: null, drafts: {}, stageResults: {},
  operationHistory: [], lastError: null,
})
const unfinishedManual = () => ({
  ...freshManual(), status: 'WaitingForOperator', currentStage: 'ApplyRust',
  completedStages: ['Source', 'UpdateRust'],
  sourceRelease: { releaseId: 'old-release', rustBuildId: 'rust-1', cleanRustArchiveReference: 'clean.zip' },
  drafts: { rust: { reference: 'draft-rust.zip', sha256: 'hash', sizeBytes: 100 } },
})

const release: ReleasePackage = {
  releaseId: 'rust-26139947-oxide-2.0.7839',
  rustBuildId: '26139947',
  oxideVersion: '2.0.7839',
  rustArchive: { fileName: 'rust.zip', sha256: 'a'.repeat(64), sizeBytes: 42 },
  oxideArchive: { fileName: 'oxide.zip', sha256: 'b'.repeat(64), sizeBytes: 42 },
}

function snapshot(stage: ReleaseSession['stage'], execution: ReleaseSession['execution'] = 'ready'): ReleaseSession {
  return { id: 'attempt-1', release, stage, execution, error: null, requiresReconciliation: false }
}

function operation(status: ApplyTask['status']): ApplyTask {
  return {
    operationId: 'op-1',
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
  }
}

function renderPage() {
  return render(<MemoryRouter><UpdateManagementPage /></MemoryRouter>)
}

beforeEach(() => {
  vi.resetAllMocks()
  api.getApplyState.mockResolvedValue(null)
  api.getRelease.mockResolvedValue(release)
  api.listReleases.mockResolvedValue([{ id: release.releaseId, name: release.releaseId }])
  api.queueApply.mockResolvedValue({ operationId: 'op-1', attemptId: 'attempt-1', status: 'pending' })
  api.getApplyTask.mockResolvedValue(operation('succeeded'))
  api.resetApply.mockResolvedValue(undefined)
  manualApi.getManualUpdateState.mockResolvedValue(freshManual())
  manualApi.getManualServerStatus.mockResolvedValue({ isRunning: false, isReady: false })
})

describe('Release Apply API-driven UI', () => {
  it('restores five green completed stages from persisted completed session', async () => {
    api.getApplyState.mockResolvedValue(snapshot('completed'))
    renderPage()

    const progress = screen.getByRole('region', { name: 'Release Apply progress' })
    await waitFor(() => expect(within(progress).getAllByRole('img', { name: 'completed' })).toHaveLength(5))
    expect(within(progress).getByRole('progressbar')).toHaveAttribute('value', '5')
    expect(within(progress).queryByText('Working…')).not.toBeInTheDocument()
  })

  it('shows a failed stage without marking unfinished stages complete', async () => {
    api.getApplyState.mockResolvedValue({ ...snapshot('extracted', 'failed'), error: 'Archive extraction failed.' })
    renderPage()

    const progress = screen.getByRole('region', { name: 'Release Apply progress' })
    await waitFor(() => expect(within(progress).getByRole('img', { name: 'failed' })).toBeInTheDocument())
    expect(within(progress).getAllByRole('img', { name: 'completed' })).toHaveLength(2)
    expect(within(progress).getAllByRole('img', { name: 'pending' })).toHaveLength(2)
    expect(screen.getByText('Archive extraction failed.')).toBeInTheDocument()
  })

  it('stops the active UI operation when Control reports succeeded', async () => {
    api.getApplyState.mockResolvedValueOnce(null).mockResolvedValue(snapshot('completed'))
    renderPage()

    fireEvent.click(screen.getByRole('button', { name: 'Load Releases' }))
    const radio = await screen.findByRole('radio', { name: 'Select ' + release.releaseId })
    fireEvent.click(radio)
    await waitFor(() => expect(screen.getByRole('button', { name: 'Apply Release' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Apply Release' }))

    await waitFor(() => expect(api.getApplyTask).toHaveBeenCalledWith('op-1'))
    await waitFor(() => expect(screen.getByText('Release Apply operation succeeded.')).toBeInTheDocument())
    expect(screen.getByRole('button', { name: 'Apply Release' })).toBeEnabled()
    const confirmation = await screen.findByRole('dialog', { name: 'Release installed successfully' })
    expect(within(confirmation).getByText(/All five steps finished/)).toBeVisible()
    const progress = screen.getByRole('region', { name: 'Release Apply progress' })
    expect(within(progress).getAllByRole('img', { name: 'completed' })).toHaveLength(5)
    expect(within(progress).queryByText('Working…')).not.toBeInTheDocument()
    fireEvent.click(within(confirmation).getByRole('button', { name: 'OK' }))
    expect(screen.queryByRole('dialog', { name: 'Release installed successfully' })).not.toBeInTheDocument()
    expect(within(progress).getByText('Ready to apply another release')).toBeInTheDocument()
    expect(within(progress).getAllByRole('img', { name: 'pending' })).toHaveLength(5)
    expect(screen.getByText('Choose a release to begin another installation.')).toBeVisible()
    expect(api.resetApply).not.toHaveBeenCalled()
  })

  it('resumes Advanced mode using the persisted attempt ID', async () => {
    api.getApplyState.mockResolvedValue(snapshot('downloaded'))
    renderPage()
    fireEvent.click(screen.getByRole('button', { name: 'Load Releases' }))
    fireEvent.click(await screen.findByRole('radio', { name: 'Select ' + release.releaseId }))
    fireEvent.click(screen.getByRole('radio', { name: 'Advanced · step-by-step' }))

    const next = await screen.findByRole('button', { name: 'Run next stage' })
    await waitFor(() => expect(next).toBeEnabled())
    fireEvent.click(next)

    await waitFor(() => expect(api.queueApply).toHaveBeenCalledWith(release.releaseId, 'advanced', 'attempt-1', false))
  })
  it('selects a release by clicking anywhere in its table row', async () => {
    renderPage()
    fireEvent.click(screen.getByRole('button', { name: 'Load Releases' }))
    const radio = await screen.findByRole('radio', { name: 'Select ' + release.releaseId })
    fireEvent.click(radio.closest('tr')!)
    expect(radio).toBeChecked()
    expect(radio.closest('tr')?.className.trim().split(/\s+/)).toHaveLength(2)
  })

  it('uses separate radio controls for Normal and Advanced execution modes', () => {
    renderPage()
    const normal = screen.getByRole('radio', { name: 'Normal · all stages' })
    const advanced = screen.getByRole('radio', { name: 'Advanced · step-by-step' })
    expect(normal).toBeChecked()
    expect(advanced).not.toBeChecked()
    fireEvent.click(advanced)
    expect(advanced).toBeChecked()
    expect(normal).not.toBeChecked()
  })

  it('does not show success acknowledgement after an intermediate Advanced operation', async () => {
    api.getApplyState.mockResolvedValue(snapshot('downloaded'))
    renderPage()
    fireEvent.click(screen.getByRole('button', { name: 'Load Releases' }))
    fireEvent.click(await screen.findByRole('radio', { name: 'Select ' + release.releaseId }))
    fireEvent.click(screen.getByRole('radio', { name: 'Advanced · step-by-step' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Run next stage' }))

    await waitFor(() => expect(api.getApplyTask).toHaveBeenCalledWith('op-1'))
    await waitFor(() => expect(screen.getByText('Stage completed. Continue with the next step.')).toBeVisible())
    expect(screen.queryByRole('dialog', { name: 'Release installed successfully' })).not.toBeInTheDocument()
    expect(api.resetApply).not.toHaveBeenCalled()
  })

  it('keeps Emergency Reset inside Release Apply, confirms it and preserves installed Runtime', async () => {
    api.getApplyState.mockResolvedValueOnce(snapshot('downloaded')).mockResolvedValue(null)
    renderPage()
    const resetButton = screen.getByRole('button', { name: /Emergency Reset/ })
    fireEvent.click(resetButton)
    const dialog = screen.getByRole('dialog', { name: 'Emergency Reset?' })
    expect(within(dialog).getByText(/Release Apply attempt only, NOT Runtime or Manual Update/)).toBeVisible()
    expect(api.resetApply).not.toHaveBeenCalled()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Reset workflow' }))

    await waitFor(() => expect(api.resetApply).toHaveBeenCalledTimes(1))
    await waitFor(() => expect(api.getApplyState).toHaveBeenCalledTimes(2))
    expect(screen.getByText(/installed Runtime files and downloaded archives were not rolled back/)).toBeVisible()
    expect(manualApi.discardManualPreparation).not.toHaveBeenCalled()
  })

  it('preserves Release Apply state when Reset is rejected with HTTP 409', async () => {
    api.getApplyState.mockResolvedValue(snapshot('downloaded'))
    api.resetApply.mockRejectedValue(new HttpError({
      method: 'POST', url: '/api/releases/apply/reset', status: 409,
      statusText: 'Conflict',
      problemDetails: { title: 'Operation in progress', detail: 'Reset denied' },
    }))
    renderPage()
    const progress = screen.getByRole('region', { name: 'Release Apply progress' })
    await waitFor(() => expect(within(progress).getAllByRole('img', { name: 'completed' })).toHaveLength(1))
    fireEvent.click(screen.getByRole('button', { name: /Emergency Reset/ }))
    fireEvent.click(within(screen.getByRole('dialog', { name: 'Emergency Reset?' }))
      .getByRole('button', { name: 'Reset workflow' }))

    const alert = await screen.findByRole('alert')
    expect(within(alert).getByText(/Reset denied/)).toBeVisible()
    expect(within(progress).getAllByRole('img', { name: 'completed' })).toHaveLength(1)
    expect(api.getApplyState).toHaveBeenCalledTimes(1)
    expect(manualApi.discardManualPreparation).not.toHaveBeenCalled()
  })

  it('exits during an active Release Apply operation without cancellation, Discard or Reset', async () => {
    api.getApplyTask.mockResolvedValue(operation('running'))
    render(<MemoryRouter initialEntries={['/update-management']}>
      <Routes>
        <Route path="/update-management" element={<UpdateManagementPage />} />
        <Route path="/server/operations" element={<p>Server Operations destination</p>} />
      </Routes>
    </MemoryRouter>)
    fireEvent.click(screen.getByRole('button', { name: 'Load Releases' }))
    fireEvent.click(await screen.findByRole('radio', { name: 'Select ' + release.releaseId }))
    const apply = await screen.findByRole('button', { name: 'Apply Release' })
    await waitFor(() => expect(apply).toBeEnabled())
    fireEvent.click(apply)
    await waitFor(() => expect(api.getApplyTask).toHaveBeenCalledWith('op-1'))
    fireEvent.click(screen.getByRole('button', { name: 'Exit Update Management' }))
    const dialog = screen.getByRole('dialog', { name: 'Exit Update Management?' })
    expect(within(dialog).getByText(/Any running operation continues after exit/)).toBeVisible()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Exit' }))
    expect(await screen.findByText('Server Operations destination')).toBeVisible()
    expect(api.resetApply).not.toHaveBeenCalled()
    expect(manualApi.discardManualPreparation).not.toHaveBeenCalled()
  })

  it('switches tabs without discarding either workflow or running Check State automatically', async () => {
    manualApi.getManualUpdateState.mockResolvedValue(unfinishedManual())
    renderPage()
    fireEvent.click(screen.getByRole('button', { name: 'Manual Update' }))
    await waitFor(() => expect(manualApi.getManualUpdateState).toHaveBeenCalledTimes(2))
    expect(screen.getByText('Workflow: WaitingForOperator')).toBeVisible()
    expect(screen.queryByRole('button', { name: /Emergency Reset/ })).not.toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: 'Release Apply' }))
    expect(screen.getByRole('button', { name: /Emergency Reset/ })).toBeVisible()
    fireEvent.click(screen.getByRole('button', { name: 'Manual Update' }))
    await waitFor(() => expect(manualApi.getManualUpdateState).toHaveBeenCalledTimes(3))
    expect(screen.getByText('Workflow: WaitingForOperator')).toBeVisible()
    expect(api.resetApply).not.toHaveBeenCalled()
    expect(manualApi.discardManualPreparation).not.toHaveBeenCalled()
    expect(manualApi.checkManualUpdateSource).not.toHaveBeenCalled()
  })

  it('warns about unfinished Manual progress before applying a published Release', async () => {
    manualApi.getManualUpdateState.mockResolvedValue(unfinishedManual())
    renderPage()
    fireEvent.click(screen.getByRole('button', { name: 'Load Releases' }))
    fireEvent.click(await screen.findByRole('radio', { name: 'Select ' + release.releaseId }))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Apply Release' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Apply Release' }))

    const dialog = await screen.findByRole('dialog', {
      name: 'Manual Update preparation will be invalidated',
    })
    expect(within(dialog).getByText(/including re-applying the same Release/)).toBeVisible()
    expect(api.queueApply).not.toHaveBeenCalled()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }))
    expect(api.queueApply).not.toHaveBeenCalled()

    fireEvent.click(screen.getByRole('button', { name: 'Apply Release' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Continue to Release Apply' }))
    await waitFor(() => expect(api.queueApply).toHaveBeenCalledWith(
      release.releaseId, 'normal', undefined, false,
    ))
    expect(manualApi.discardManualPreparation).not.toHaveBeenCalled()
  })

  it('blocks Release Apply when the Manual workflow cannot be verified', async () => {
    manualApi.getManualUpdateState.mockRejectedValue(new Error('Manual state unavailable'))
    renderPage()
    fireEvent.click(screen.getByRole('button', { name: 'Load Releases' }))
    fireEvent.click(await screen.findByRole('radio', { name: 'Select ' + release.releaseId }))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Apply Release' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Apply Release' }))
    expect(await screen.findByText(/Unable to verify Manual Update progress before Release Apply/)).toBeVisible()
    expect(api.queueApply).not.toHaveBeenCalled()
  })

  it('retains Manual progress after failed Release Apply; re-reads only on return', async () => {
    manualApi.getManualUpdateState.mockResolvedValue(unfinishedManual())
    api.queueApply.mockRejectedValue(new Error('Release application rejected'))
    renderPage()
    fireEvent.click(screen.getByRole('button', { name: 'Load Releases' }))
    fireEvent.click(await screen.findByRole('radio', { name: 'Select ' + release.releaseId }))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Apply Release' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Apply Release' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Continue to Release Apply' }))
    expect(await screen.findByText('Release application rejected')).toBeVisible()

    fireEvent.click(screen.getByRole('button', { name: 'Manual Update' }))
    await waitFor(() => expect(manualApi.getManualUpdateState).toHaveBeenCalledTimes(3))
    expect(screen.getByText('Workflow: WaitingForOperator')).toBeVisible()
    expect(manualApi.checkManualUpdateSource).not.toHaveBeenCalled()
    expect(manualApi.discardManualPreparation).not.toHaveBeenCalled()
  })

  it('re-reads reset Manual state on return after successful Release Apply', async () => {
    const manualStates = [unfinishedManual(), unfinishedManual(), freshManual()]
    manualApi.getManualUpdateState.mockImplementation(async () => manualStates.shift() ?? freshManual())
    api.getApplyState.mockResolvedValueOnce(null).mockResolvedValue(snapshot('completed'))
    renderPage()
    fireEvent.click(screen.getByRole('button', { name: 'Load Releases' }))
    fireEvent.click(await screen.findByRole('radio', { name: 'Select ' + release.releaseId }))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Apply Release' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Apply Release' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Continue to Release Apply' }))
    await waitFor(() => expect(api.getApplyTask).toHaveBeenCalledWith('op-1'))
    expect(await screen.findByRole('dialog', { name: 'Release installed successfully' })).toBeVisible()

    fireEvent.click(screen.getByRole('button', { name: 'Manual Update' }))
    await waitFor(() => expect(manualApi.getManualUpdateState).toHaveBeenCalledTimes(3))
    expect(screen.getByText('Workflow: Idle')).toBeVisible()
    expect(manualApi.checkManualUpdateSource).not.toHaveBeenCalled()
  })

  it('restores a persisted Manual mutation while Release Apply is selected and blocks only writes', async () => {
    const running = {
      id: 'manual-running', type: 'PrepareRust', status: 'Running',
      createdAt: '2026-11-05T10:00:00Z', description: 'Preparing a clean Rust archive',
      step: 'CreatingRustDraft', progress: 47, logs: ['Preparing Rust Draft'], error: null,
    }
    manualApi.getManualUpdateState.mockResolvedValue({
      ...unfinishedManual(), status: 'RunningOperation', currentStage: 'Source',
      completedStages: ['Source'], operationHistory: [running],
    })
    manualApi.getManualUpdateOperation.mockResolvedValue(running)
    renderPage()
    await waitFor(() => expect(manualApi.getManualUpdateOperation).toHaveBeenCalledWith('manual-running'))
    fireEvent.click(screen.getByRole('button', { name: 'Load Releases' }))
    const radio = await screen.findByRole('radio', { name: 'Select ' + release.releaseId })
    fireEvent.click(radio)
    expect(screen.getByRole('button', { name: 'Apply Release' })).toBeDisabled()
    expect(screen.getByRole('button', { name: /Emergency Reset/ })).toBeDisabled()
    expect(screen.queryByRole('complementary', { name: 'Current operation' })).not.toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Manual Update' }))
    const right = screen.getByLabelText('Operation monitoring')
    expect(within(right).getByText('Preparing Rust Draft')).toBeVisible()
    expect(within(right).getByRole('progressbar', { name: 'Rust preparation progress' }))
      .toHaveAttribute('value', '47')
    expect(manualApi.checkManualUpdateSource).not.toHaveBeenCalled()
    expect(api.queueApply).not.toHaveBeenCalled()
  })

  it('keeps Release Apply polling and mutating protection when inspecting the Manual tab', async () => {
    api.getApplyTask.mockResolvedValue(operation('running'))
    renderPage()
    fireEvent.click(screen.getByRole('button', { name: 'Load Releases' }))
    fireEvent.click(await screen.findByRole('radio', { name: 'Select ' + release.releaseId }))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Apply Release' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Apply Release' }))
    await waitFor(() => expect(api.getApplyTask).toHaveBeenCalledWith('op-1'))
    fireEvent.click(screen.getByRole('button', { name: 'Manual Update' }))
    expect(screen.getByRole('button', { name: 'Check State' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Discard preparation' })).toBeDisabled()
    expect(screen.queryByRole('button', { name: 'Start Server' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Stop Server' })).not.toBeInTheDocument()
    expect(screen.queryByRole('complementary', { name: 'Current operation' })).not.toBeInTheDocument()
    expect(manualApi.checkManualUpdateSource).not.toHaveBeenCalled()
    expect(manualApi.discardManualPreparation).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('button', { name: 'Release Apply' }))
    expect(screen.getByRole('region', { name: 'Release Apply progress' })).toBeVisible()
  })

})
