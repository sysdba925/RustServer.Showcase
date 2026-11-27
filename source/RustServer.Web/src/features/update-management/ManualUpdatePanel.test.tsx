import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { StrictMode } from 'react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { HttpError } from '../../shared/api/request-json'
import type { ManualUpdateOperation, ManualUpdateWorkflowState } from './manual-update-api'
import { ManualUpdatePanel } from './ManualUpdatePanel'

const api = vi.hoisted(() => ({
  getManualUpdateState: vi.fn(),
  getManualUpdateOperation: vi.fn(),
  checkManualUpdateSource: vi.fn(),
  prepareManualRust: vi.fn(),
  applyManualRust: vi.fn(),
  getManualServerStatus: vi.fn(),
  getManualOxideVersions: vi.fn(),
  applyManualOxide: vi.fn(),
  publishManualRelease: vi.fn(),
  discardManualPreparation: vi.fn(),
}))
vi.mock('./manual-update-api', () => api)

const serverApi = vi.hoisted(() => ({ startServer: vi.fn(), stopServer: vi.fn() }))
vi.mock('../../shared/api/control-client', () => serverApi)

const operation = (status: string): ManualUpdateOperation => ({
  id: 'operation-1',
  type: 'CheckSource',
  status,
  createdAt: '2026-11-04T10:00:00Z',
  description: 'Validating the applied Release',
  step: 'CheckingCleanArchive',
  progress: 70,
  logs: ['Checking original rust.zip'],
  error: null,
})

const state = (overrides: Partial<ManualUpdateWorkflowState> = {}): ManualUpdateWorkflowState => ({
  workflowId: 'workflow-1',
  status: 'Idle',
  currentStage: 'Source',
  completedStages: [],
  sourceRelease: null,
  rustBuildId: null,
  oxideVersionId: null,
  preparedRustWorkspaceReference: null,
  drafts: {},
  stageResults: {},
  operationHistory: [],
  lastError: null,
  ...overrides,
})


const cleanSource = {
  releaseId: 'release-1',
  rustBuildId: 'rust-1',
  cleanRustArchiveReference: 'clean-rust.zip',
}
const rustDraft = { reference: 'draft-rust.zip', sha256: 'hash-1', sizeBytes: 1024 }

const updateReady = () => state({
  status: 'WaitingForOperator',
  currentStage: 'UpdateRust',
  completedStages: ['Source'],
  sourceRelease: cleanSource,
})
const applyReady = () => state({
  status: 'WaitingForOperator',
  currentStage: 'ApplyRust',
  completedStages: ['Source', 'UpdateRust'],
  sourceRelease: cleanSource,
  rustBuildId: 'rust-2',
  preparedRustWorkspaceReference: 'clean-workspace',
  drafts: { rust: rustDraft },
  stageResults: {
    prepareRust: {
      mode: 'steamCMD',
      rustBuildId: 'rust-2',
      preparedWorkspaceReference: 'clean-workspace',
      rustDraft,
    },
  },
})
const pickStage = (label: string) =>
  fireEvent.click(within(screen.getByRole('navigation', { name: 'Manual Update stages' })).getByText(label))


const oxideReady = () => state({
  ...applyReady(),
  status: 'WaitingForOperator',
  currentStage: 'Oxide',
  completedStages: ['Source', 'UpdateRust', 'ApplyRust'],
  stageResults: {
    ...applyReady().stageResults,
    applyRust: { rustBuildId: 'rust-2', reusedExistingRuntime: false },
  },
})
const oxideDraft = { reference: 'oxide-draft.zip', sha256: 'oxide-sha', sizeBytes: 2048 }
const createReady = () => state({
  ...oxideReady(),
  currentStage: 'CreateRelease',
  completedStages: ['Source', 'UpdateRust', 'ApplyRust', 'Oxide'],
  oxideVersionId: 'oxide-2.0.7899',
  drafts: { rust: rustDraft, oxide: oxideDraft },
  stageResults: {
    ...oxideReady().stageResults,
    applyOxide: { oxideVersionId: 'oxide-2.0.7899', oxideDraft },
  },
})
const publishedOxide = {
  releaseId: 101, tagName: 'oxide-2.0.7899', publishedAt: '2026-11-01T10:20:00Z',
  compatibilityStatus: 'Declared', supportedClientVersion: '26150001', linuxArchiveName: 'Oxide.Rust-linux.zip',
  linuxArchiveAvailable: true, prerelease: false,
}
const unavailableOxide = {
  ...publishedOxide, releaseId: 102, tagName: 'oxide-not-linux', publishedAt: null,
  compatibilityStatus: 'Unknown', supportedClientVersion: null,
  linuxArchiveAvailable: false, prerelease: true,
}

beforeEach(() => {
  vi.resetAllMocks()
  api.getManualUpdateState.mockResolvedValue(state())
  api.getManualUpdateOperation.mockResolvedValue(operation('Running'))
  api.checkManualUpdateSource.mockResolvedValue({ operationId: 'operation-1', workflowId: 'workflow-1' })
  api.prepareManualRust.mockResolvedValue({ operationId: 'operation-2', workflowId: 'workflow-1' })
  api.applyManualRust.mockResolvedValue({ operationId: 'operation-3', workflowId: 'workflow-1' })
  api.getManualServerStatus.mockResolvedValue({ isRunning: false, isReady: false })
  api.getManualOxideVersions.mockResolvedValue([])
  api.applyManualOxide.mockResolvedValue({ operationId: 'operation-4', workflowId: 'workflow-1' })
  api.publishManualRelease.mockResolvedValue({ operationId: 'operation-5', workflowId: 'workflow-1' })
  api.discardManualPreparation.mockResolvedValue(state())
  serverApi.startServer.mockResolvedValue({ isRunning: true, isReady: true })
  serverApi.stopServer.mockResolvedValue({ isRunning: false, isReady: false })
})

describe('Manual Update Part 1', () => {
  it('loads persisted workflow but never checks the source automatically', async () => {
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)

    await waitFor(() => expect(screen.getByRole('button', { name: 'Check State' })).toBeEnabled())
    expect(api.getManualUpdateState).toHaveBeenCalledTimes(1)
    expect(api.checkManualUpdateSource).not.toHaveBeenCalled()
    const navigation = screen.getByRole('navigation', { name: 'Manual Update stages' })
    expect(within(navigation).getAllByRole('button')).toHaveLength(5)
    fireEvent.click(within(navigation).getByText('Update Rust'))
    expect(screen.getByRole('heading', { name: 'Update Rust' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Update Rust' })).toBeDisabled()
  })

  it('submits Check State, reads operation progress and logs, and stays on Source after completion', async () => {
    const completed = state({
      status: 'WaitingForOperator',
      currentStage: 'Source',
      completedStages: ['Source'],
      sourceRelease: { releaseId: 'rust-1-oxide-2', rustBuildId: '1', cleanRustArchiveReference: 'clean-rust-ref' },
      operationHistory: [{ ...operation('Completed'), progress: 100, logs: ['Validated original rust.zip'] }],
    })
    const queued = state({ status: 'RunningOperation', operationHistory: [operation('Queued')] })
    api.getManualUpdateState.mockResolvedValueOnce(state()).mockResolvedValueOnce(queued).mockResolvedValue(completed)
    api.getManualUpdateOperation.mockResolvedValue({ ...operation('Completed'), progress: 100, logs: ['Validated original rust.zip'] })
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)

    await waitFor(() => expect(screen.getByRole('button', { name: 'Check State' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Check State' }))
    await waitFor(() => expect(api.checkManualUpdateSource).toHaveBeenCalledTimes(1))
    await waitFor(() => expect(api.getManualUpdateOperation).toHaveBeenCalledWith('operation-1'))
    expect(await screen.findByText('Validated original rust.zip')).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Source' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Check State' })).toBeDisabled()
    const navigation = screen.getByRole('navigation', { name: 'Manual Update stages' })
    expect(within(navigation).getByText('Source').closest('button')).toHaveAttribute('data-state', 'completed')
    expect(within(navigation).getByText('Update Rust').closest('button')).toHaveAttribute('data-state', 'next')
  })

  it('resumes an active operation from durable history after reopening the page', async () => {
    api.getManualUpdateState.mockResolvedValue(state({
      status: 'RunningOperation',
      operationHistory: [operation('Running')],
    }))
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)

    await waitFor(() => expect(api.getManualUpdateOperation).toHaveBeenCalledWith('operation-1'))
    expect(await screen.findByText('Checking original rust.zip')).toBeInTheDocument()
    expect(screen.getByRole('progressbar', { name: 'Check State progress' })).toHaveAttribute('value', '70')
    expect(api.checkManualUpdateSource).not.toHaveBeenCalled()
  })

  it('preserves the inspected stage when the parent hides and shows the tab', async () => {
    const { rerender } = render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    await waitFor(() => expect(api.getManualUpdateState).toHaveBeenCalledTimes(1))
    fireEvent.click(screen.getByRole('navigation', { name: 'Manual Update stages' }).querySelectorAll('button')[3])
    expect(screen.getByRole('heading', { name: 'Oxide' })).toBeInTheDocument()

    rerender(<ManualUpdatePanel active={false} onOpenReleaseApply={vi.fn()} />)
    rerender(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    await waitFor(() => expect(api.getManualUpdateState).toHaveBeenCalledTimes(2))
    expect(screen.getByRole('heading', { name: 'Oxide' })).toBeInTheDocument()
    expect(api.checkManualUpdateSource).not.toHaveBeenCalled()
  })

  it('shows persisted Source failure and lets the operator acknowledge its error', async () => {
    api.getManualUpdateState.mockResolvedValue(state({
      status: 'Failed',
      operationHistory: [{ ...operation('Failed'), progress: null, errorDetails: { code: 'SOURCE_INVALID', message: 'Clean source archive not found' } }],
      lastError: { code: 'SOURCE_INVALID', message: 'Clean source archive not found' },
    }))
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)

    const alert = await screen.findByRole('alert')
    expect(within(alert).getByText(/Clean source archive not found/)).toBeVisible()
    fireEvent.click(within(alert).getByRole('button', { name: 'OK' }))
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Check State' })).toBeDisabled()
    expect(screen.getByText(/Reconciliation or a workflow reset may be required/)).toBeVisible()
    expect(screen.getByText(/Persisted error: Clean source archive not found/)).toBeVisible()
    expect(api.checkManualUpdateSource).not.toHaveBeenCalled()
  })

  it('blocks Check State after an interrupted Source operation', async () => {
    api.getManualUpdateState.mockResolvedValue(state({
      status: 'Interrupted',
      operationHistory: [{ ...operation('Interrupted'), error: 'Source operation was interrupted' }],
      lastError: { code: 'SOURCE_INTERRUPTED', message: 'Source operation was interrupted' },
    }))
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)

    expect(await screen.findByText(/Reconciliation or a workflow reset may be required/)).toBeVisible()
    expect(screen.getByRole('button', { name: 'Check State' })).toBeDisabled()
    fireEvent.click(screen.getByRole('button', { name: 'Check State' }))
    expect(api.checkManualUpdateSource).not.toHaveBeenCalled()
  })
  it('prepares Rust through SteamCMD and shows backend progress without changing Runtime', async () => {
    const queued = state({
      ...updateReady(),
      status: 'RunningOperation',
      operationHistory: [{ ...operation('Queued'), id: 'operation-2', type: 'PrepareRust' }],
    })
    api.getManualUpdateState.mockResolvedValueOnce(updateReady()).mockResolvedValue(queued)
    api.getManualUpdateOperation.mockResolvedValue({
      ...operation('Running'),
      id: 'operation-2', type: 'PrepareRust',
      step: 'UpdatingWithSteamCMD',
      description: 'Updating clean Rust Workspace',
      progress: null,
      logs: ['SteamCMD clean workspace log'],
    })
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Update Rust')

    await waitFor(() => expect(screen.getByRole('button', { name: 'Update Rust' })).toBeEnabled())
    expect(screen.getByRole('radio', { name: /Update Rust with SteamCMD/ })).toBeChecked()
    fireEvent.click(screen.getByRole('button', { name: 'Update Rust' }))

    await waitFor(() => expect(api.prepareManualRust).toHaveBeenCalledWith('steamCMD'))
    expect(await screen.findByText('SteamCMD clean workspace log')).toBeVisible()
    expect(screen.getByText(/UpdatingWithSteamCMD/)).toBeVisible()
    expect(screen.getByRole('progressbar', { name: 'Rust preparation in progress' })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Update Rust' })).toBeVisible()
    expect(api.applyManualRust).not.toHaveBeenCalled()
  })

  it('keeps current Rust archive but still requires a separate Apply Rust stage', async () => {
    const queued = state({
      ...updateReady(),
      status: 'RunningOperation',
      operationHistory: [{ ...operation('Queued'), id: 'operation-2', type: 'PrepareRust' }],
    })
    const completed = state({
      ...applyReady(),
      stageResults: {
        prepareRust: { mode: 'keepCurrent', rustBuildId: 'rust-1', preparedWorkspaceReference: 'reused-workspace', rustDraft },
      },
      rustBuildId: 'rust-1', preparedRustWorkspaceReference: 'reused-workspace',
      operationHistory: [{ ...operation('Completed'), id: 'operation-2', type: 'PrepareRust',
        progress: 100, logs: ['Verified reusable source archive'] }],
    })
    api.getManualUpdateState.mockResolvedValueOnce(updateReady()).mockResolvedValueOnce(queued).mockResolvedValue(completed)
    api.getManualUpdateOperation.mockResolvedValue({
      ...operation('Completed'), id: 'operation-2', type: 'PrepareRust',
      progress: 100, logs: ['Verified reusable source archive'],
    })
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Update Rust')

    await waitFor(() => expect(screen.getByRole('button', { name: 'Update Rust' })).toBeEnabled())
    fireEvent.click(screen.getByRole('radio', { name: /Keep current Rust/ }))
    fireEvent.click(screen.getByRole('button', { name: 'Update Rust' }))
    await waitFor(() => expect(api.prepareManualRust).toHaveBeenCalledWith('keepCurrent'))

    expect(await screen.findByText('Verified reusable source archive')).toBeVisible()
    expect(await screen.findByText('reused-workspace')).toBeVisible()
    expect(screen.getByText('draft-rust.zip')).toBeVisible()
    expect(screen.getByRole('heading', { name: 'Update Rust' })).toBeVisible()
    const stages = screen.getByRole('navigation', { name: 'Manual Update stages' })
    expect(within(stages).getByText('Update Rust').closest('button')).toHaveAttribute('data-state', 'completed')
    expect(within(stages).getByText('Apply Rust').closest('button')).toHaveAttribute('data-state', 'next')
    expect(api.applyManualRust).not.toHaveBeenCalled()
    pickStage('Apply Rust')
    expect(screen.getByRole('button', { name: 'Apply Rust' })).toBeEnabled()
  })

  it('checks stopped-server status and applies the prepared workspace with verification', async () => {
    const queued = state({
      ...applyReady(),
      status: 'RunningOperation',
      operationHistory: [{ ...operation('Queued'), id: 'operation-3', type: 'ApplyRust' }],
    })
    const completed = state({
      ...applyReady(),
      status: 'WaitingForOperator',
      currentStage: 'Oxide',
      completedStages: ['Source', 'UpdateRust', 'ApplyRust'],
      stageResults: {
        ...applyReady().stageResults,
        applyRust: { rustBuildId: 'rust-2', reusedExistingRuntime: false },
      },
      operationHistory: [{ ...operation('Completed'), id: 'operation-3', type: 'ApplyRust', progress: 100,
        step: 'VerifyingBuild', logs: ['Verified Rust Build rust-2'] }],
    })
    api.getManualUpdateState.mockResolvedValueOnce(applyReady()).mockResolvedValueOnce(queued).mockResolvedValue(completed)
    api.getManualUpdateOperation.mockResolvedValue({
      ...operation('Completed'), id: 'operation-3', type: 'ApplyRust', progress: 100,
      step: 'VerifyingBuild', logs: ['Verified Rust Build rust-2'],
    })
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Apply Rust')

    await waitFor(() => expect(screen.getByRole('button', { name: 'Apply Rust' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Apply Rust' }))
    await waitFor(() => expect(api.getManualServerStatus).toHaveBeenCalledTimes(1))
    await waitFor(() => expect(api.applyManualRust).toHaveBeenCalledTimes(1))
    expect(await screen.findByText('Verified Rust Build rust-2')).toBeVisible()
    expect(await screen.findByText('Rust applied and verified')).toBeVisible()
    expect(screen.getByRole('heading', { name: 'Apply Rust' })).toBeVisible()
    expect(screen.getByRole('button', { name: 'Apply Rust' })).toBeDisabled()
  })

  it('does not call Apply Rust if the game server is running', async () => {
    api.getManualUpdateState.mockResolvedValue(applyReady())
    api.getManualServerStatus.mockResolvedValue({ isRunning: true, isReady: true })
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Apply Rust')

    await waitFor(() => expect(screen.getByRole('button', { name: 'Apply Rust' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Apply Rust' }))

    const alert = await screen.findByRole('alert')
    expect(within(alert).getByText(/Stop the game server before Apply Rust/)).toBeVisible()
    expect(api.applyManualRust).not.toHaveBeenCalled()
  })

  it.each([
    ['Update Rust', 'PrepareRust', 'operation-2', 'Rust preparation progress'],
    ['Apply Rust', 'ApplyRust', 'operation-3', 'Apply Rust progress'],
  ])('restores active %s from saved backend history after reload', async (stage, type, id, progress) => {
    const previous = stage === 'Update Rust' ? updateReady() : applyReady()
    const saved = { ...previous, status: 'RunningOperation',
      operationHistory: [{ ...operation('Running'), id, type, step: 'PersistedStep',
        progress: 47, logs: ['Recovered operation logs'] }] }
    api.getManualUpdateState.mockResolvedValue(saved)
    api.getManualUpdateOperation.mockResolvedValue(saved.operationHistory[0])
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage(stage)

    await waitFor(() => expect(api.getManualUpdateOperation).toHaveBeenCalledWith(id))
    expect(await screen.findByText('Recovered operation logs')).toBeVisible()
    expect(screen.getByRole('progressbar', { name: progress })).toHaveAttribute('value', '47')
    expect(api.prepareManualRust).not.toHaveBeenCalled()
    expect(api.applyManualRust).not.toHaveBeenCalled()
  })

  it.each([
    { stage: 'Update Rust', type: 'PrepareRust', makeState: updateReady },
    { stage: 'Apply Rust', type: 'ApplyRust', makeState: applyReady },
  ])('does not retry a failed $stage operation after acknowledging the persisted error', async ({ stage, type, makeState }) => {
    const failed = { ...makeState(), status: 'Failed',
      operationHistory: [{ ...operation('Failed'), type,
        errorDetails: { code: 'RECONCILIATION_REQUIRED', message: 'Runtime state needs review' } }],
      lastError: { code: 'RECONCILIATION_REQUIRED', message: 'Runtime state needs review' } }
    api.getManualUpdateState.mockResolvedValue(failed)
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage(stage)

    const alert = await screen.findByRole('alert')
    expect(within(alert).getByText(/Runtime state needs review/)).toBeVisible()
    fireEvent.click(within(alert).getByRole('button', { name: 'OK' }))
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: stage })).toBeDisabled()
    expect(screen.getByText(/Reconciliation or a workflow reset may be required/)).toBeVisible()
    expect(api.prepareManualRust).not.toHaveBeenCalled()
    expect(api.applyManualRust).not.toHaveBeenCalled()
  })

  it('loads and refreshes Oxide versions only on explicit operator requests', async () => {
    api.getManualUpdateState.mockResolvedValue(oxideReady())
    api.getManualOxideVersions.mockResolvedValueOnce([publishedOxide, unavailableOxide])
      .mockResolvedValueOnce([])
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Oxide')

    expect(api.getManualOxideVersions).not.toHaveBeenCalled()
    await waitFor(() => expect(screen.getByRole('button', { name: 'Load Versions' })).toBeEnabled())
    expect(screen.getByRole('button', { name: 'Apply Oxide' })).toBeDisabled()
    fireEvent.click(screen.getByRole('button', { name: 'Load Versions' }))

    expect(await screen.findByRole('radio', { name: 'Select Oxide oxide-2.0.7899' })).toBeEnabled()
    expect(screen.getByText('2026-11-01')).toBeVisible()
    expect(screen.getByText('26150001 (declared, not tested)')).toBeVisible()
    const unavailable = screen.getByRole('radio', { name: 'Select Oxide oxide-not-linux' })
    expect(unavailable).toBeDisabled()
    const row = unavailable.closest('tr') as HTMLTableRowElement
    expect(within(row).getAllByText('Unknown')).toHaveLength(2)
    expect(within(row).getByText('Unavailable')).toBeVisible()
    expect(within(row).getByText('Yes')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Apply Oxide' })).toBeDisabled()

    fireEvent.click(screen.getByRole('radio', { name: 'Select Oxide oxide-2.0.7899' }))
    expect(screen.getByRole('button', { name: 'Apply Oxide' })).toBeEnabled()
    fireEvent.click(screen.getByRole('button', { name: 'Refresh' }))
    expect(await screen.findByText('No Oxide versions were returned.')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Apply Oxide' })).toBeDisabled()
    expect(api.getManualOxideVersions).toHaveBeenCalledTimes(2)
    expect(api.applyManualOxide).not.toHaveBeenCalled()
  })

  it('shows a catalog error and permits operator-controlled refresh without inventing versions', async () => {
    api.getManualUpdateState.mockResolvedValue(oxideReady())
    api.getManualOxideVersions.mockRejectedValueOnce(new Error('Catalog unavailable'))
      .mockResolvedValueOnce([publishedOxide])
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Oxide')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Load Versions' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Load Versions' }))

    const alert = await screen.findByRole('alert')
    expect(within(alert).getByText('Catalog unavailable')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Apply Oxide' })).toBeDisabled()
    fireEvent.click(screen.getByRole('button', { name: 'Load Versions' }))
    expect(await screen.findByRole('radio', { name: 'Select Oxide oxide-2.0.7899' })).toBeEnabled()
    expect(screen.queryByText('Catalog unavailable')).not.toBeInTheDocument()
  })

  it('submits exact selected tagName and follows a successful ApplyOxide without automatic navigation', async () => {
    const queued = state({
      ...oxideReady(), status: 'RunningOperation',
      operationHistory: [{ ...operation('Queued'), id: 'operation-4', type: 'ApplyOxide' }],
    })
    const completed = state({
      ...createReady(),
      operationHistory: [{ ...operation('Completed'), id: 'operation-4', type: 'ApplyOxide',
        progress: 100, step: 'VerifyingAndRetainingArchive', logs: ['Verified Oxide Draft'] }],
    })
    api.getManualUpdateState.mockResolvedValueOnce(oxideReady()).mockResolvedValueOnce(queued)
      .mockResolvedValue(completed)
    api.getManualOxideVersions.mockResolvedValue([publishedOxide])
    api.getManualUpdateOperation.mockResolvedValue({
      ...operation('Completed'), id: 'operation-4', type: 'ApplyOxide',
      progress: 100, step: 'VerifyingAndRetainingArchive', logs: ['Verified Oxide Draft'],
    })
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Oxide')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Load Versions' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Load Versions' }))
    fireEvent.click(await screen.findByRole('radio', { name: 'Select Oxide oxide-2.0.7899' }))
    fireEvent.click(screen.getByRole('button', { name: 'Apply Oxide' }))

    await waitFor(() => expect(api.getManualServerStatus).toHaveBeenCalledTimes(1))
    await waitFor(() => expect(api.applyManualOxide).toHaveBeenCalledWith('oxide-2.0.7899'))
    expect(await screen.findByText('Verified Oxide Draft')).toBeVisible()
    expect(screen.getByText('oxide-draft.zip')).toBeVisible()
    expect(screen.getByText('Applied and Draft retained by Control')).toBeVisible()
    const stages = screen.getByRole('navigation', { name: 'Manual Update stages' })
    expect(within(stages).getByText('Oxide').closest('button')).toHaveAttribute('data-state', 'completed')
    expect(within(stages).getByText('Create Release').closest('button')).toHaveAttribute('data-state', 'next')
    expect(screen.getByRole('heading', { name: 'Oxide' })).toBeVisible()
    expect(api.publishManualRelease).not.toHaveBeenCalled()
  })

  it('does not submit ApplyOxide while the server is running', async () => {
    api.getManualUpdateState.mockResolvedValue(oxideReady())
    api.getManualOxideVersions.mockResolvedValue([publishedOxide])
    api.getManualServerStatus.mockResolvedValue({ isRunning: true, isReady: true })
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Oxide')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Load Versions' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Load Versions' }))
    fireEvent.click(await screen.findByRole('radio', { name: 'Select Oxide oxide-2.0.7899' }))
    fireEvent.click(screen.getByRole('button', { name: 'Apply Oxide' }))

    const alert = await screen.findByRole('alert')
    expect(within(alert).getByText(/Stop the game server before Apply Oxide/)).toBeVisible()
    expect(api.applyManualOxide).not.toHaveBeenCalled()
  })

  it('requires confirmation, then shows only the server-confirmed published Release ID', async () => {
    const queued = state({
      ...createReady(), status: 'RunningOperation',
      operationHistory: [{ ...operation('Queued'), id: 'operation-5', type: 'PublishRelease' }],
    })
    const completed = state({
      ...createReady(), currentStage: 'CreateRelease', status: 'Completed',
      completedStages: ['Source', 'UpdateRust', 'ApplyRust', 'Oxide', 'CreateRelease'],
      stageResults: {
        ...createReady().stageResults, publishRelease: { releaseId: 'published-rust-oxide' },
      },
      operationHistory: [{ ...operation('Completed'), id: 'operation-5',
        type: 'PublishRelease', step: 'VerifyingPublication', progress: 100,
        logs: ['Published three independent assets'] }],
    })
    api.getManualUpdateState.mockResolvedValueOnce(createReady()).mockResolvedValueOnce(queued)
      .mockResolvedValue(completed)
    api.getManualUpdateOperation.mockResolvedValue({
      ...operation('Completed'), id: 'operation-5', type: 'PublishRelease',
      step: 'VerifyingPublication', progress: 100, logs: ['Published three independent assets'],
    })
    api.getManualServerStatus.mockResolvedValue({ isRunning: true, isReady: true })
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Create Release')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Create Release' })).toBeEnabled())
    expect(screen.getByText('rust.zip · oxide.zip · manifest.json')).toBeVisible()
    expect(screen.getByText('Not published')).toBeVisible()
    fireEvent.click(screen.getByRole('button', { name: 'Create Release' }))
    expect(screen.getByRole('group', { name: 'Confirm Create Release' })).toBeVisible()
    expect(api.publishManualRelease).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('button', { name: 'Confirm Publish' }))

    await waitFor(() => expect(api.publishManualRelease).toHaveBeenCalledTimes(1))
    expect(await screen.findByText('Published three independent assets')).toBeVisible()
    expect(await screen.findByText('published-rust-oxide')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Create Release' })).toBeDisabled()
    // One read-only server status load belongs to the testing section;
    // PublishRelease itself does not perform a stopped-server preflight.
    expect(api.getManualServerStatus).not.toHaveBeenCalled()
    expect(screen.getByRole('heading', { name: 'Create Release' })).toBeVisible()
  })

  it('does not fabricate a Release ID or retry after failed publication', async () => {
    const queued = state({
      ...createReady(), status: 'RunningOperation',
      operationHistory: [{ ...operation('Queued'), id: 'operation-5', type: 'PublishRelease' }],
    })
    const failed = state({
      ...createReady(), status: 'Failed',
      lastError: { code: 'PARTIAL_PUBLICATION', message: 'GitHub upload failed' },
      operationHistory: [{ ...operation('Failed'), id: 'operation-5',
        type: 'PublishRelease', progress: null,
        errorDetails: { code: 'PARTIAL_PUBLICATION', message: 'GitHub upload failed' },
        logs: ['Rust Draft preserved', 'Oxide Draft preserved'] }],
    })
    api.getManualUpdateState.mockResolvedValueOnce(createReady()).mockResolvedValueOnce(queued)
      .mockResolvedValue(failed)
    api.getManualUpdateOperation.mockResolvedValue(failed.operationHistory[0])
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Create Release')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Create Release' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Create Release' }))
    fireEvent.click(screen.getByRole('button', { name: 'Confirm Publish' }))

    const alert = await screen.findByRole('alert')
    expect(within(alert).getByText(/GitHub upload failed/)).toBeVisible()
    expect(screen.getByText('Not published')).toBeVisible()
    expect(screen.getByText('draft-rust.zip')).toBeVisible()
    expect(screen.getByText('oxide-draft.zip')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Create Release' })).toBeDisabled()
    expect(api.publishManualRelease).toHaveBeenCalledTimes(1)
    fireEvent.click(within(alert).getByRole('button', { name: 'OK' }))
    expect(screen.getByText(/Reconciliation or a workflow reset may be required/)).toBeVisible()
    expect(api.publishManualRelease).toHaveBeenCalledTimes(1)
  })

  it.each([
    { stage: 'Oxide', type: 'ApplyOxide', id: 'operation-4', progress: 'Apply Oxide progress' },
    { stage: 'Create Release', type: 'PublishRelease', id: 'operation-5', progress: 'Create Release progress' },
  ])('restores active $stage operation from persisted history after reload', async ({ stage, type, id, progress }) => {
    const base = stage === 'Oxide' ? oxideReady() : createReady()
    const running = state({
      ...base, status: 'RunningOperation',
      operationHistory: [{ ...operation('Running'), type, id, progress: 43,
        step: 'PersistedStep', logs: ['Resumed saved operation'] }],
    })
    api.getManualUpdateState.mockResolvedValue(running)
    api.getManualUpdateOperation.mockResolvedValue(running.operationHistory[0])
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage(stage)

    await waitFor(() => expect(api.getManualUpdateOperation).toHaveBeenCalledWith(id))
    expect(await screen.findByText('Resumed saved operation')).toBeVisible()
    expect(screen.getByRole('progressbar', { name: progress })).toHaveAttribute('value', '43')
    expect(api.getManualOxideVersions).not.toHaveBeenCalled()
    expect(api.applyManualOxide).not.toHaveBeenCalled()
    expect(api.publishManualRelease).not.toHaveBeenCalled()
  })

  it('keeps cached workflow visible but blocks mutations after failed refresh until revalidated', async () => {
    api.getManualUpdateState.mockResolvedValueOnce(updateReady())
      .mockRejectedValueOnce(new Error('Control state unavailable'))
      .mockResolvedValue(updateReady())
    const { rerender } = render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Update Rust')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Update Rust' })).toBeEnabled())

    rerender(<ManualUpdatePanel active={false} onOpenReleaseApply={vi.fn()} />)
    rerender(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    const alert = await screen.findByRole('alert')
    expect(within(alert).getByText('Control state unavailable')).toBeVisible()
    expect(screen.getByText('rust-1')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Update Rust' })).toBeDisabled()
    fireEvent.click(screen.getByRole('button', { name: 'Update Rust' }))
    expect(api.prepareManualRust).not.toHaveBeenCalled()

    fireEvent.click(screen.getByRole('button', { name: 'Refresh Workflow' }))
    await waitFor(() => expect(screen.getByRole('button', { name: 'Update Rust' })).toBeEnabled())
    expect(screen.queryByText('Control state unavailable')).not.toBeInTheDocument()
  })

  it('tracks an accepted operation even if refreshing the workflow fails', async () => {
    api.getManualUpdateState.mockResolvedValueOnce(updateReady())
      .mockRejectedValueOnce(new Error('Workflow read failed after acceptance'))
    const running = {
      ...operation('Running'), type: 'PrepareRust', id: 'operation-2',
      step: 'CreatingRustDraft', logs: ['Draft archive in progress'],
    }
    api.getManualUpdateOperation.mockResolvedValue(running)
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Update Rust')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Update Rust' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Update Rust' }))

    await waitFor(() => expect(api.prepareManualRust).toHaveBeenCalledTimes(1))
    await waitFor(() => expect(api.getManualUpdateOperation).toHaveBeenCalledWith('operation-2'))
    expect(await screen.findByText('Draft archive in progress')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Preparing…' })).toBeDisabled()
    expect(screen.getByText('Workflow read failed after acceptance')).toBeVisible()
    expect(api.prepareManualRust).toHaveBeenCalledTimes(1)
  })

  it('keeps Apply Rust errors on Apply Rust rather than leaking them to Source', async () => {
    api.getManualUpdateState.mockResolvedValue(applyReady())
    api.getManualServerStatus.mockResolvedValue({ isRunning: true, isReady: true })
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Apply Rust')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Apply Rust' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Apply Rust' }))
    const applyError = await screen.findByRole('alert')
    expect(within(applyError).getByText(/Stop the game server before Apply Rust/)).toBeVisible()

    pickStage('Source')
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    pickStage('Apply Rust')
    expect(within(screen.getByRole('alert')).getByText(/Stop the game server before Apply Rust/)).toBeVisible()
  })

  it('does not show a persisted Apply Rust failure as a Source failure', async () => {
    const failed = state({
      ...applyReady(), status: 'Failed',
      lastError: { code: 'RUST_ERROR', message: 'Apply Rust verification failed' },
      operationHistory: [{ ...operation('Failed'), id: 'operation-3', type: 'ApplyRust',
        errorDetails: { code: 'RUST_ERROR', message: 'Apply Rust verification failed' } }],
    })
    api.getManualUpdateState.mockResolvedValue(failed)
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Apply Rust')
    const alert = await screen.findByRole('alert')
    expect(within(alert).getByText(/Apply Rust verification failed/)).toBeVisible()
    pickStage('Source')
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('confirms Discard, installs only the backend response and preserves installed Runtime files', async () => {
    api.getManualUpdateState.mockResolvedValue(updateReady())
    const replacement = state({ workflowId: 'workflow-after-discard' })
    api.discardManualPreparation.mockResolvedValue(replacement)
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Update Rust')
    const discard = await screen.findByRole('button', { name: 'Discard preparation' })
    await waitFor(() => expect(discard).toBeEnabled())

    fireEvent.click(discard)
    const dialog = screen.getByRole('dialog', { name: 'Confirm Discard preparation' })
    expect(within(dialog).getByText(/Installed Runtime files are not rolled back/)).toBeVisible()
    expect(api.discardManualPreparation).not.toHaveBeenCalled()
    fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm Discard' }))

    await waitFor(() => expect(api.discardManualPreparation).toHaveBeenCalledTimes(1))
    expect(await screen.findByText('Workflow: Idle')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Discard preparation' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Update Rust' })).toBeDisabled()
    expect(api.checkManualUpdateSource).not.toHaveBeenCalled()
  })

  it('keeps the durable workflow on Discard 409 and directs Runtime recovery to Release Apply', async () => {
    api.getManualUpdateState.mockResolvedValue(applyReady())
    api.discardManualPreparation.mockRejectedValue(new HttpError({
      method: 'POST', url: '/api/releases/management/discard',
      status: 409, statusText: 'Conflict',
      problemDetails: { title: 'Runtime modified', detail: 'Rust files changed' },
    }))
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Apply Rust')

    const discard = await screen.findByRole('button', { name: 'Discard preparation' })
    await waitFor(() => expect(discard).toBeEnabled())
    fireEvent.click(discard)
    fireEvent.click(within(screen.getByRole('dialog', { name: 'Confirm Discard preparation' }))
      .getByRole('button', { name: 'Confirm Discard' }))
    const alert = await screen.findByRole('alert')
    expect(within(alert).getByText(/Control rejected Discard \(409\)/)).toBeVisible()
    expect(within(alert).getByText(/restore a published pair through Release Apply/)).toBeVisible()
    expect(screen.getByText('Workflow: WaitingForOperator')).toBeVisible()
    pickStage('Update Rust')
    expect(screen.getByText('draft-rust.zip')).toBeVisible()
    expect(api.discardManualPreparation).toHaveBeenCalledTimes(1)
  })

  it('disables Discard during an active persisted operation and never exposes server Start/Stop', async () => {
    api.getManualUpdateState.mockResolvedValue({
      ...updateReady(), status: 'RunningOperation',
      operationHistory: [{ ...operation('Running'), type: 'PrepareRust', id: 'operation-2' }],
    })
    api.getManualUpdateOperation.mockResolvedValue({
      ...operation('Running'), type: 'PrepareRust', id: 'operation-2',
    })
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    await waitFor(() => expect(api.getManualUpdateOperation).toHaveBeenCalledWith('operation-2'))
    expect(screen.getByRole('button', { name: 'Discard preparation' })).toBeDisabled()
    expect(screen.queryByRole('region', { name: 'Server testing' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Start Server' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Stop Server' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Refresh Server Status' })).not.toBeInTheDocument()
    expect(api.getManualServerStatus).not.toHaveBeenCalled()
    expect(serverApi.startServer).not.toHaveBeenCalled()
    expect(serverApi.stopServer).not.toHaveBeenCalled()
  })

  it('reloads authoritative workflow after returning to the Manual tab without Check State', async () => {
    api.getManualUpdateState.mockResolvedValueOnce(applyReady()).mockResolvedValueOnce(state())
    const { rerender } = render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Apply Rust')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Apply Rust' })).toBeEnabled())
    rerender(<ManualUpdatePanel active={false} onOpenReleaseApply={vi.fn()} />)
    rerender(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    await waitFor(() => expect(api.getManualUpdateState).toHaveBeenCalledTimes(2))
    expect(await screen.findByText('Workflow: Idle')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Apply Rust' })).toBeDisabled()
    expect(screen.getByRole('heading', { name: 'Apply Rust' })).toBeVisible()
    expect(api.checkManualUpdateSource).not.toHaveBeenCalled()
  })

  it('clears obsolete stage errors after Control confirms a successful Manual Discard', async () => {
    api.getManualUpdateState.mockResolvedValue(updateReady())
    api.prepareManualRust.mockRejectedValue(new Error('Former SteamCMD failure'))
    api.discardManualPreparation.mockResolvedValue(state())
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Update Rust')

    const prepare = await screen.findByRole('button', { name: 'Update Rust' })
    await waitFor(() => expect(prepare).toBeEnabled())
    fireEvent.click(prepare)
    expect(await screen.findByRole('alert')).toHaveTextContent('Former SteamCMD failure')
    const discard = screen.getByRole('button', { name: 'Discard preparation' })
    fireEvent.click(discard)
    fireEvent.click(within(screen.getByRole('dialog', { name: 'Confirm Discard preparation' }))
      .getByRole('button', { name: 'Confirm Discard' }))
    await waitFor(() => expect(api.discardManualPreparation).toHaveBeenCalledOnce())
    expect(await screen.findByText('Workflow: Idle')).toBeVisible()
    expect(screen.queryByText('Former SteamCMD failure')).not.toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(api.prepareManualRust).toHaveBeenCalledTimes(1)
  })

  it('enables the next step when Control reports Source as currentStage but already completed', async () => {
    const sourceComplete = state({
      status: 'WaitingForOperator', currentStage: 'Source', completedStages: ['Source'],
      sourceRelease: cleanSource,
      operationHistory: [{ ...operation('Completed'), progress: 100,
        logs: ['Source archive verified by Control'] }],
    })
    api.getManualUpdateState.mockResolvedValue(sourceComplete)
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    const stages = screen.getByRole('navigation', { name: 'Manual Update stages' })
    await waitFor(() => expect(within(stages).getByText('Source').closest('button'))
      .toHaveAttribute('data-state', 'completed'))
    expect(within(stages).getByText('Update Rust').closest('button')).toHaveAttribute('data-state', 'next')
    expect(within(stages).getByText('Apply Rust').closest('button')).toHaveAttribute('data-state', 'pending')
    expect(within(stages).getByText('Oxide').closest('button')).toHaveAttribute('data-state', 'pending')
    expect(within(stages).getByText('Create Release').closest('button')).toHaveAttribute('data-state', 'pending')
    expect(screen.getByRole('heading', { name: 'Source' })).toBeVisible()
    expect(api.prepareManualRust).not.toHaveBeenCalled()
    pickStage('Update Rust')
    expect(screen.getByRole('heading', { name: 'Update Rust' })).toBeVisible()
    expect(screen.getByRole('button', { name: 'Update Rust' })).toBeEnabled()
    expect(api.prepareManualRust).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('button', { name: 'Update Rust' }))
    await waitFor(() => expect(api.prepareManualRust).toHaveBeenCalledWith('steamCMD'))
  })

  it('keeps stage and Discard confirmation in the left column and monitoring on the right', async () => {
    api.getManualUpdateState.mockResolvedValue(updateReady())
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    await waitFor(() => expect(screen.getByRole('button', { name: 'Discard preparation' })).toBeEnabled())
    const workspace = screen.getByLabelText('Manual Update columns')
    const left = screen.getByLabelText('Selected stage and actions')
    const right = screen.getByLabelText('Operation monitoring')
    expect(workspace).toContainElement(left)
    expect(workspace).toContainElement(right)
    expect(left.className).toContain('stageColumn')
    expect(right.className).toContain('monitorColumn')
    pickStage('Update Rust')
    expect(within(left).getByRole('heading', { name: 'Update Rust' })).toBeVisible()
    expect(within(right).getByRole('heading', { name: 'Operation State / Progress' })).toBeVisible()
    expect(within(right).getByRole('heading', { name: 'Operation Details / Error' })).toBeVisible()
    fireEvent.click(within(left).getByRole('button', { name: 'Discard preparation' }))
    expect(within(left).getByRole('dialog', { name: 'Confirm Discard preparation' })).toBeVisible()
    expect(within(right).queryByRole('dialog', { name: 'Confirm Discard preparation' }))
      .not.toBeInTheDocument()
    expect(screen.queryByRole('complementary', { name: 'Current operation' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Minimize' })).not.toBeInTheDocument()
    expect(serverApi.startServer).not.toHaveBeenCalled()
    expect(serverApi.stopServer).not.toHaveBeenCalled()
  })

  it('shows a single real progress bar, real operation ID, step and logs in the right column', async () => {
    api.getManualUpdateState.mockResolvedValue({
      ...updateReady(), status: 'RunningOperation',
      operationHistory: [{ ...operation('Running'), type: 'PrepareRust', id: 'operation-2',
        step: 'CreatingRustDraft', progress: 47, description: 'Building Rust Draft',
        logs: ['SteamCMD completed', 'Draft checksum verified'] }],
    })
    api.getManualUpdateOperation.mockResolvedValue({
      ...operation('Running'), type: 'PrepareRust', id: 'operation-2',
      step: 'CreatingRustDraft', progress: 47, description: 'Building Rust Draft',
      logs: ['SteamCMD completed', 'Draft checksum verified'],
    })
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    const right = screen.getByLabelText('Operation monitoring')
    await waitFor(() => expect(api.getManualUpdateOperation).toHaveBeenCalledWith('operation-2'))
    expect(within(right).getByText('operation-2')).toBeVisible()
    expect(within(right).getByText('CreatingRustDraft')).toBeVisible()
    expect(within(right).getByText('Running')).toBeVisible()
    expect(within(right).getByText(/SteamCMD completed/)).toBeVisible()
    expect(within(right).getByText(/Draft checksum verified/)).toBeVisible()
    expect(within(right).getByRole('progressbar', { name: 'Rust preparation progress' }))
      .toHaveAttribute('value', '47')
    expect(screen.getAllByRole('progressbar')).toHaveLength(1)
    pickStage('Source')
    expect(within(right).getByText('Building Rust Draft')).toBeVisible()
    expect(within(right).getByText('CreatingRustDraft')).toBeVisible()
  })

  it('restores the initial workflow and ongoing polling under React StrictMode', async () => {
    const saved = {
      ...updateReady(), status: 'RunningOperation',
      operationHistory: [{ ...operation('Running'), type: 'PrepareRust', id: 'operation-2',
        progress: null, logs: ['Rust prepare restored'] }],
    }
    api.getManualUpdateState.mockResolvedValue(saved)
    api.getManualUpdateOperation.mockResolvedValue(saved.operationHistory[0])
    render(<StrictMode><ManualUpdatePanel active={false} onOpenReleaseApply={vi.fn()} /></StrictMode>)
    await waitFor(() => expect(api.getManualUpdateState).toHaveBeenCalledTimes(2))
    await waitFor(() => expect(api.getManualUpdateOperation).toHaveBeenCalledWith('operation-2'))
    const right = screen.getByLabelText('Operation monitoring')
    expect(await within(right).findByText('Rust prepare restored')).toBeVisible()
    expect(within(right).getByRole('progressbar', { name: 'Rust preparation in progress' }))
      .not.toHaveAttribute('value')
    expect(api.prepareManualRust).not.toHaveBeenCalled()
  })

  it('shows Source checkpoints and the exact active milestone alongside the real progress', async () => {
    const running = { ...operation('Running'), step: 'CheckingCleanArchive' }
    api.getManualUpdateState.mockResolvedValue(state({
      status: 'RunningOperation', operationHistory: [running],
    }))
    api.getManualUpdateOperation.mockResolvedValue(running)
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    const monitor = screen.getByLabelText('Operation monitoring')
    await waitFor(() => expect(api.getManualUpdateOperation).toHaveBeenCalledWith('operation-1'))
    const milestones = within(monitor).getByRole('list', { name: 'Manual Update milestones' })
    expect(within(milestones).getAllByRole('listitem')).toHaveLength(2)
    expect(within(milestones).getByText('Validate applied Release').closest('li'))
      .toHaveAttribute('data-state', 'completed')
    expect(within(milestones).getByText('Verify clean Rust archive').closest('li'))
      .toHaveAttribute('data-state', 'working')
    expect(within(monitor).getByRole('progressbar', { name: 'Check State progress' }))
      .toHaveAttribute('value', '70')
  })

  it('shows 100% and checked publication milestones after Control reports Completed at 99%', async () => {
    const completed = { ...operation('Completed'), type: 'PublishRelease', id: 'operation-5',
      step: 'VerifyingPublication', progress: 99 }
    api.getManualUpdateState.mockResolvedValue(state({
      ...createReady(), status: 'Completed', currentStage: 'CreateRelease',
      completedStages: ['Source', 'UpdateRust', 'ApplyRust', 'Oxide', 'CreateRelease'],
      operationHistory: [completed],
    }))
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Create Release')
    const monitor = screen.getByLabelText('Operation monitoring')
    const milestones = await within(monitor).findByRole('list', { name: 'Manual Update milestones' })
    expect(within(milestones).getAllByRole('listitem')).toHaveLength(5)
    await waitFor(() => expect(within(milestones).getAllByRole('listitem').every(item =>
      item.getAttribute('data-state') === 'completed')).toBe(true))
    expect(within(monitor).getByRole('progressbar', { name: 'Create Release progress' }))
      .toHaveAttribute('value', '100')
    expect(within(monitor).getByText('100% · Completed')).toBeVisible()
  })

  it('highlights the entire selected Oxide version row and ignores unavailable rows', async () => {
    api.getManualUpdateState.mockResolvedValue(oxideReady())
    api.getManualOxideVersions.mockResolvedValue([publishedOxide, unavailableOxide])
    render(<ManualUpdatePanel active onOpenReleaseApply={vi.fn()} />)
    pickStage('Oxide')
    await waitFor(() => expect(screen.getByRole('button', { name: 'Load Versions' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Load Versions' }))
    const version = await screen.findByText('oxide-2.0.7899')
    fireEvent.click(version)
    const selectedRow = version.closest('tr')
    expect(selectedRow).toHaveAttribute('aria-selected', 'true')
    expect(selectedRow?.className).toContain('selectedVersionRow')
    expect(screen.getByRole('radio', { name: 'Select Oxide oxide-2.0.7899' })).toBeChecked()
    const unavailable = screen.getByText('oxide-not-linux').closest('tr')
    expect(unavailable).toHaveAttribute('aria-selected', 'false')
    fireEvent.click(within(unavailable!).getByText('Unavailable'))
    expect(selectedRow).toHaveAttribute('aria-selected', 'true')
  })

})
