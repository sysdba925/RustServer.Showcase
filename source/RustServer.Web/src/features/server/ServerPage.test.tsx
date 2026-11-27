import { fireEvent, render, screen, within } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { MemoryRouter, Route, Routes } from 'react-router-dom'

import { ControlPlaneContext, type ControlPlaneContextValue } from '../control-plane/ControlPlaneContext'
import { createControlPlaneContextValue } from '../control-plane/fixtures/create-control-plane-context-value'
import { controlPlaneScenarios, startupCompleted } from '../control-plane/fixtures/control-plane-scenarios'
import { deriveActionAvailability, type ControlPlaneInput } from '../control-plane/model'
import { ServerConfigurationPage } from './ServerConfigurationPage'
import { ServerOperationsPage } from './ServerOperationsPage'
import { ServerPage } from './ServerPage'
import { ServerRuntimePage } from './ServerRuntimePage'

function renderServer(section: 'configuration' | 'runtime' | 'operations', overrides: Partial<ControlPlaneContextValue> = {}) {
  render(
    <MemoryRouter initialEntries={[`/server/${section}`]}>
      <ControlPlaneContext.Provider value={createControlPlaneContextValue(overrides)}>
        <Routes>
          <Route path="/server" element={<ServerPage />}>
            <Route path="configuration" element={<ServerConfigurationPage />} />
            <Route path="runtime" element={<ServerRuntimePage />} />
            <Route path="operations" element={<ServerOperationsPage />} />
          </Route>
        </Routes>
      </ControlPlaneContext.Provider>
    </MemoryRouter>,
  )
}

function freshInstallInput(): ControlPlaneInput {
  const stopped = controlPlaneScenarios.stopped
  return {
    ...stopped,
    rustVersions: {
      status: 'available',
      data: { ...stopped.rustVersions.data, installedBuildId: null, updateAvailable: true },
    },
    oxideVersions: {
      status: 'available',
      data: { ...stopped.oxideVersions.data, installedVersion: null, updateAvailable: true },
    },
  }
}

describe('Server subpages', () => {
  it('shows server readiness, startup milestones, and read-only version information in Runtime', () => {
    renderServer('runtime', {
      startupSnapshot: { status: 'available', data: startupCompleted },
    })

    expect(screen.getByRole('heading', { name: 'Server' })).toBeVisible()
    const indicators = screen.getByLabelText('Server readiness indicators')
    expect(within(indicators).getByText('Container Running')).toBeVisible()
    expect(within(indicators).getByText('Rust Ready')).toBeVisible()
    expect(within(indicators).getByText('Available')).toBeVisible()
    expect(screen.getByText('Startup Tracking')).toBeVisible()
    expect(screen.getByText('Steam server connection')).toBeVisible()
    expect(screen.getByRole('article', { name: 'Rust version information' })).toHaveTextContent(/Installed\s*12345678/)
    expect(screen.getByRole('article', { name: 'Oxide version information' })).toHaveTextContent(/Installed\s*2\.0\.7726/)
    expect(screen.getByText('Running metadata')).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Lifecycle controls' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^(Start|Stop|Restart|Install Rust|Install Oxide)$/ })).not.toBeInTheDocument()
  })

  it('does not allow Rust or Oxide updates from Runtime even when available', () => {
    const state = controlPlaneScenarios['rust-update-available']
    renderServer('runtime', {
      serverStatus: state.serverStatus,
      rustVersions: state.rustVersions,
      oxideVersions: state.oxideVersions,
      actionAvailability: deriveActionAvailability(state),
    })

    expect(screen.getByRole('article', { name: 'Rust version information' })).toHaveTextContent('Update available')
    expect(screen.queryByRole('button', { name: /Update to/ })).not.toBeInTheDocument()
  })

  it('preserves desired/effective configuration editing on Configuration', () => {
    const save = vi.fn()
    renderServer('configuration', { saveConfiguration: save })

    expect(screen.getByText('NEXT START / RESTART')).toBeVisible()
    expect(screen.getByLabelText(/^Hostname/)).toBeInTheDocument()
    expect(screen.getByLabelText(/^Description/)).toBeInTheDocument()
    expect(screen.getByLabelText(/^Seed/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Stop' })).not.toBeInTheDocument()

    fireEvent.change(screen.getByLabelText(/^Seed/), { target: { value: '24680' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save configuration' }))
    expect(save).toHaveBeenCalledOnce()
  })

  it('places lifecycle controls and Network Access in Operations', () => {
    const stop = vi.fn()
    const restart = vi.fn()
    renderServer('operations', { stop, restart })

    const bar = screen.getByRole('region', { name: 'Lifecycle controls' })
    expect(within(bar).getByRole('button', { name: 'Start' })).toBeDisabled()
    expect(within(bar).getByRole('button', { name: 'Stop' })).toBeEnabled()
    expect(within(bar).getByRole('button', { name: 'Restart' })).toBeEnabled()
    expect(within(bar).getByRole('button', { name: /Network Access/i })).toBeInTheDocument()
    expect(screen.queryByLabelText('Server readiness indicators')).not.toBeInTheDocument()

    fireEvent.click(within(bar).getByRole('button', { name: 'Stop' }))
    fireEvent.click(within(bar).getByRole('button', { name: 'Restart' }))
    expect(stop).toHaveBeenCalledOnce()
    expect(restart).toHaveBeenCalledOnce()
  })

  it('displays lifecycle request errors beside the Operations controls', () => {
    renderServer('operations', { lifecycleError: 'The server could not be stopped.' })
    expect(screen.getByRole('alert')).toHaveTextContent('The server could not be stopped.')
  })

  it('allows updates only from Operations and keeps the same update callback', () => {
    const state = controlPlaneScenarios['rust-update-available']
    const requestRustUpdate = vi.fn()
    renderServer('operations', {
      serverStatus: state.serverStatus,
      rustVersions: state.rustVersions,
      oxideVersions: state.oxideVersions,
      actionAvailability: deriveActionAvailability(state),
      requestRustUpdate,
    })

    const rust = screen.getByRole('article', { name: 'Rust version information' })
    const update = within(rust).getByRole('button', { name: 'Update to 12345678' })
    expect(update).toBeEnabled()
    fireEvent.click(update)
    expect(requestRustUpdate).toHaveBeenCalledOnce()
  })

  it('keeps Rust first-install ordering and operation feedback in Operations', () => {
    const fresh = freshInstallInput()
    const requestRustUpdate = vi.fn()
    const operationId = 'f1ccbe0c-a923-4a38-8f3d-9c0f58b4c0d4'
    renderServer('operations', {
      serverStatus: fresh.serverStatus,
      rustVersions: fresh.rustVersions,
      oxideVersions: fresh.oxideVersions,
      actionAvailability: deriveActionAvailability(fresh),
      requestRustUpdate,
      acceptedOperation: { id: operationId, status: 'Pending', target: 'rust' },
      operationDetail: { status: 'loading' },
    })

    expect(screen.getByRole('button', { name: 'Install Rust' })).toBeEnabled()
    expect(screen.getByRole('button', { name: 'Install Oxide' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Start' })).toBeDisabled()
    expect(screen.getByRole('article', { name: 'Operation activity' })).toHaveTextContent(operationId)
    expect(screen.getByText('Waiting for authoritative operation detail.')).toBeVisible()
    fireEvent.click(screen.getByRole('button', { name: 'Install Rust' }))
    expect(requestRustUpdate).toHaveBeenCalledOnce()
  })

  it('keeps unknown startup availability distinct from a confirmed connection', () => {
    renderServer('runtime', {
      startupSnapshot: { status: 'unavailable', message: 'Startup telemetry unavailable.' },
    })
    expect(screen.getByText('Availability Unknown')).toBeVisible()
    expect(screen.getByText('Startup telemetry unavailable.')).toBeVisible()
  })

  it('does not report an inconsistent server state as Rust Ready', () => {
    const inconsistent = controlPlaneScenarios['inconsistent-status']
    renderServer('runtime', {
      serverStatus: inconsistent.serverStatus,
      rustVersions: inconsistent.rustVersions,
      oxideVersions: inconsistent.oxideVersions,
      actionAvailability: deriveActionAvailability(inconsistent),
      startupSnapshot: { status: 'available', data: startupCompleted },
    })
    expect(screen.getByText('Rust Unknown')).toBeVisible()
    expect(screen.getByText('Not Available')).toBeVisible()
    expect(screen.getByText('Server reported an invalid running and ready combination.')).toBeVisible()
  })
})
