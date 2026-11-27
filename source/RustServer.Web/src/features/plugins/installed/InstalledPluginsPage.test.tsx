import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { createMemoryRouter, RouterProvider } from 'react-router-dom'

import { HttpError, type GetRuntimePluginsResponse, type PluginDetailsDto } from '../../../shared/api'
import { InstalledPluginsPage } from './InstalledPluginsPage'
import type { InstalledPluginsApi } from './api'

const zone = { name: 'ZoneManager', path: 'oxide/plugins/ZoneManager.cs', state: 'enabled', installedVersion: '3.1.14' }
const old = { name: 'OldPlugin', path: 'oxide/plugins/OldPlugin.cs', state: 'disabled', installedVersion: null }
const conflict = { name: 'Legacy', path: 'oxide/plugins/Legacy.cs', state: 'conflict', installedVersion: null }

function scenario(plugins: GetRuntimePluginsResponse['plugins'] = [zone, old, conflict]) {
  const list = vi.fn<InstalledPluginsApi['list']>().mockResolvedValue({ plugins })
  const setEnabled = vi.fn<InstalledPluginsApi['setEnabled']>().mockResolvedValue({
    path: zone.path, state: 'disabled', rcon: 'commandSent', operationId: null,
  })
  const resolveCatalog = vi.fn<InstalledPluginsApi['resolveCatalog']>().mockResolvedValue({ matches: {} })
  const getCatalogPlugin = vi.fn<InstalledPluginsApi['getCatalogPlugin']>()
  const uploadScript = vi.fn<InstalledPluginsApi['uploadScript']>().mockResolvedValue({ path: zone.path, state: 'enabled', changed: true, operationId: 'op-1' })
  const uploadArchive = vi.fn<InstalledPluginsApi['uploadArchive']>().mockResolvedValue({
    path: zone.path, storedArchive: 'uploaded-archives/ZoneManager.zip',
    fileName: 'ZoneManager-release.zip', bytes: 128, changed: true, operationId: 'zip-op',
  })
  return { list, setEnabled, resolveCatalog, getCatalogPlugin, uploadScript, uploadArchive }
}

describe('InstalledPluginsPage', () => {
  it('resolves script identity and accepts a matching C# replacement file', async () => {
    const api = scenario([zone, old])
    api.resolveCatalog.mockResolvedValue({ matches: { ZoneManager: 'catalog-1' } })
    api.getCatalogPlugin.mockResolvedValue({
      id: 'catalog-1',
      name: 'Zone Manager',
      scriptName: 'ZoneManager',
      author: 'Plugin Author',
      currentKnownVersion: '3.2.0',
      icon: { id: 'icon-1', accessUrl: '/api/icons/original', thumbnailAccessUrl: '/api/icons/thumb', contentType: 'image/png' },
    } as PluginDetailsDto)

    render(<InstalledPluginsPage api={api} />)
    const open = await screen.findByRole('button', { name: 'Open Zone Manager details' })
    expect(open).toBeEnabled()
    expect(screen.queryByRole('link', { name: 'Zone Manager' })).not.toBeInTheDocument()
    expect(screen.getByText('by Plugin Author')).toBeVisible()
    // Runtime identity is shown independently from the matched Catalog title.
    expect(screen.getByLabelText('Script file: ZoneManager.cs')).toBeVisible()
    expect(screen.getByLabelText('Script file: OldPlugin.cs')).toBeVisible()
    expect(screen.getByText('3.1.14')).toBeVisible()
    expect(screen.getByText('3.2.0')).toBeVisible()
    expect(screen.getByLabelText('Update available')).toBeVisible()
    expect(screen.getByText('Not found')).toBeVisible()
    expect(api.resolveCatalog).toHaveBeenCalledWith(['ZoneManager', 'OldPlugin'], expect.any(AbortSignal))

    fireEvent.click(screen.getByRole('button', { name: 'Update ZoneManager' }))
    expect(screen.getByRole('dialog')).toBeVisible()
    const picker = screen.getByLabelText('Plugin package') as HTMLInputElement
    const file = new File(['[Info("Zone Manager", "Author", "3.2.0")]'], 'ZoneManager.cs', { type: 'text/plain' })
    fireEvent.change(picker, { target: { files: [file] } })
    expect(screen.getByText('Selected: ZoneManager.cs')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Upload File' })).toBeEnabled()
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(api.setEnabled).not.toHaveBeenCalled()
  })

  it('opens a matched catalog card in Installed and closes without changing route, search or filter', async () => {
    const api = scenario([zone, old])
    const plugin = {
      id: 'catalog-1',
      name: 'Zone Manager',
      scriptName: 'ZoneManager',
      slug: 'zone-manager',
      author: 'Plugin Author',
      icon: null,
      description: null,
      sourceDescription: null,
      notes: null,
      price: null,
      currency: null,
      tags: [],
      folders: [],
      sources: [],
      media: [],
      currentKnownVersion: '3.2.0',
      shortDescription: '',
      lastPublishedDate: null,
      lastCheckedDate: '0001-01-01',
      updatedAt: '2026-10-25T18:00:00Z',
      createdAt: '2026-10-25T18:00:00Z',
      iconMediaId: null,
    } satisfies PluginDetailsDto
    api.resolveCatalog.mockResolvedValue({ matches: { ZoneManager: plugin.id } })
    api.getCatalogPlugin.mockResolvedValue(plugin)

    const router = createMemoryRouter([{
      path: '/plugins/installed',
      element: <InstalledPluginsPage api={api} getCatalogSites={async () => []} />,
    }], { initialEntries: ['/plugins/installed?from=installed'] })
    render(<RouterProvider router={router} />)

    fireEvent.change(screen.getByRole('searchbox', { name: 'Search' }), {
      target: { value: 'zone' },
    })
    fireEvent.click(await screen.findByRole('button', { name: 'Open Zone Manager details' }))
    expect(await screen.findByRole('button', { name: /Back to Installed/ })).toBeVisible()
    expect(router.state.location.pathname).toBe('/plugins/installed')
    expect(router.state.location.search).toBe('?from=installed')
    expect(screen.queryByRole('table')).not.toBeInTheDocument()
    expect(await screen.findByLabelText('Script file: ZoneManager.cs')).toBeVisible()
    expect(screen.getByText('Script file')).toBeVisible()

    fireEvent.click(screen.getByRole('button', { name: /Back to Installed/ }))
    expect(screen.getByRole('searchbox', { name: 'Search' })).toHaveValue('zone')
    // The matched identity must remain visible immediately when returning,
    // even while Catalog metadata is being refreshed asynchronously.
    expect(screen.getByRole('button', { name: 'Open Zone Manager details' })).toBeVisible()
    expect(screen.queryByText('OldPlugin')).not.toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/plugins/installed')
    expect(api.list).toHaveBeenCalledTimes(1)
  })

  it('offers a matching C# drag-and-drop upload and rejects other formats', async () => {
    const api = scenario([zone])
    render(<InstalledPluginsPage api={api} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Upload / Change ZoneManager' }))
    expect(screen.getByText('Drop a .cs or .zip file here')).toBeVisible()
    const file = new File(['example'], 'ZoneManager.cs')
    const drop = screen.getByText('Drop a .cs or .zip file here').parentElement!
    fireEvent.drop(drop, { dataTransfer: { files: [file] } })
    expect(screen.getByText('Selected: ZoneManager.cs')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Upload File' })).toBeEnabled()
    expect(api.setEnabled).not.toHaveBeenCalled()
    fireEvent.drop(drop, { dataTransfer: { files: [new File(['bad'], 'readme.txt')] } })
    expect(screen.getByRole('alert')).toHaveTextContent('Choose a ZIP archive or a .cs file with exactly the installed script name')
  })

  it('accepts C# scripts larger than 2 MiB and rejects those over 20 MiB', async () => {
    const api = scenario([zone])
    render(<InstalledPluginsPage api={api} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Upload / Change ZoneManager' }))
    const picker = screen.getByLabelText('Plugin package')

    const withinLimit = new File(['script'], 'ZoneManager.cs')
    Object.defineProperty(withinLimit, 'size', { value: 3 * 1024 * 1024 })
    fireEvent.change(picker, { target: { files: [withinLimit] } })
    expect(screen.getByText('Selected: ZoneManager.cs')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Upload File' })).toBeEnabled()

    const tooLarge = new File(['script'], 'ZoneManager.cs')
    Object.defineProperty(tooLarge, 'size', { value: 20 * 1024 * 1024 + 1 })
    fireEvent.change(picker, { target: { files: [tooLarge] } })
    expect(screen.getByRole('alert')).toHaveTextContent('no larger than 20 MiB')
    expect(screen.getByRole('button', { name: 'Upload File' })).toBeDisabled()
    expect(api.uploadScript).not.toHaveBeenCalled()
  })

  it('uploads a matching script, shows confirmation, and reloads observed Runtime versions', async () => {
    const api = scenario([zone])
    render(<InstalledPluginsPage api={api} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Upload / Change ZoneManager' }))
    const file = new File(['[Info("Zone Manager", "Author", "3.2.0")]'], 'ZoneManager.cs')
    fireEvent.change(screen.getByLabelText('Plugin package'), { target: { files: [file] } })
    fireEvent.click(screen.getByRole('button', { name: 'Upload File' }))
    await waitFor(() => expect(api.uploadScript).toHaveBeenCalledWith(zone.path, file))
    expect(await screen.findByRole('status')).toHaveTextContent('Review Runtime Changes')
    expect(api.list).toHaveBeenCalledTimes(2)
    fireEvent.click(screen.getByRole('button', { name: 'Done' }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  it('shows a failed upload and retains the file for an explicit retry', async () => {
    const api = scenario([zone])
    api.uploadScript.mockRejectedValue(new Error('Request rejected'))
    render(<InstalledPluginsPage api={api} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Upload / Change ZoneManager' }))
    const file = new File(['script'], 'ZoneManager.cs')
    fireEvent.change(screen.getByLabelText('Plugin package'), { target: { files: [file] } })
    fireEvent.click(screen.getByRole('button', { name: 'Upload File' }))
    expect(await screen.findByRole('alert')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Upload File' })).toBeEnabled()
  })

  it('accepts a ZIP archive without reloading Runtime or calling script replacement', async () => {
    const api = scenario([zone])
    render(<InstalledPluginsPage api={api} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Upload / Change ZoneManager' }))
    const zip = new File([new Uint8Array([0x50, 0x4b, 0x03, 0x04])], 'ZoneManager-release.zip', { type: 'application/zip' })
    fireEvent.change(screen.getByLabelText('Plugin package'), { target: { files: [zip] } })
    expect(screen.getByRole('button', { name: 'Upload File' })).toBeEnabled()
    fireEvent.click(screen.getByRole('button', { name: 'Upload File' }))
    await waitFor(() => expect(api.uploadArchive).toHaveBeenCalledWith(zone.path, zip))
    expect(await screen.findByRole('status')).toHaveTextContent('No extraction, Git commit or installed plugin update')
    expect(api.uploadScript).not.toHaveBeenCalled()
    expect(api.list).toHaveBeenCalledTimes(1)
  })

  it('keeps runtime state controls available when the Catalog lookup fails', async () => {
    const api = scenario([zone])
    api.resolveCatalog.mockRejectedValue(new Error('Catalog offline'))
    render(<InstalledPluginsPage api={api} />)
    expect(await screen.findByText(/Catalog matching is unavailable/)).toBeVisible()
    expect(screen.getByRole('button', { name: 'Disable ZoneManager' })).toBeEnabled()
    expect(screen.getByText('Not found')).toBeVisible()
  })

  it('lists physical states independently from Baseline and filters by name or state', async () => {
    const api = scenario()
    render(<InstalledPluginsPage api={api} />)

    expect(await screen.findByText('ZoneManager')).toBeVisible()
    expect(screen.getByText('OldPlugin')).toBeVisible()
    expect(screen.getByText('Legacy')).toBeVisible()
    expect(screen.getByText('3 installed · 1 enabled · 1 disabled · 1 conflicts')).toBeVisible()
    expect(screen.queryByRole('button', { name: 'Enable Legacy' })).not.toBeInTheDocument()
    expect(screen.getByText('Resolve file conflict')).toBeVisible()
    const stateCells = screen.getAllByRole('row').slice(1).map(row => within(row).getAllByRole('cell')[2])
    expect(within(stateCells[2]).getByText('Conflict')).toBeVisible()
    const enabledButton = within(stateCells[0]).getByRole('button', { name: 'Disable ZoneManager' })
    const disabledButton = within(stateCells[1]).getByRole('button', { name: 'Enable OldPlugin' })
    expect(enabledButton).toHaveTextContent('Enabled')
    expect(enabledButton.querySelector('[data-state-icon]')).toHaveAttribute('data-state-icon', 'enabled')
    expect(disabledButton).toHaveTextContent('Disabled')
    expect(disabledButton.querySelector('[data-state-icon]')).toHaveAttribute('data-state-icon', 'disabled')
    expect(api.list).toHaveBeenCalledTimes(1)

    fireEvent.change(screen.getByRole('combobox', { name: 'State' }), {
      target: { value: 'disabled' },
    })
    expect(screen.getByText('OldPlugin')).toBeVisible()
    expect(screen.queryByText('ZoneManager')).not.toBeInTheDocument()

    fireEvent.change(screen.getByRole('combobox', { name: 'State' }), {
      target: { value: 'all' },
    })
    fireEvent.change(screen.getByRole('searchbox', { name: 'Search' }), {
      target: { value: 'zOnEmAnAgEr' },
    })
    expect(screen.getByText('ZoneManager')).toBeVisible()
    expect(screen.queryByText('OldPlugin')).not.toBeInTheDocument()
  })

  it('does not optimistically toggle and blocks duplicate row submissions', async () => {
    let complete!: (response: Awaited<ReturnType<InstalledPluginsApi['setEnabled']>>) => void
    const api = scenario([zone])
    api.setEnabled.mockImplementationOnce(() => new Promise(resolve => { complete = resolve }))
    api.list.mockResolvedValueOnce({ plugins: [zone] }).mockResolvedValueOnce({
      plugins: [{ ...zone, state: 'disabled' }],
    })

    render(<InstalledPluginsPage api={api} />)
    const button = await screen.findByRole('button', { name: 'Disable ZoneManager' })
    expect(button).toHaveTextContent('Enabled')
    fireEvent.click(button)

    expect(button).toHaveTextContent('Disabling…')
    expect(screen.getByRole('button', { name: 'Disabling ZoneManager' })).toBeDisabled()
    expect(button).toHaveAttribute('aria-busy', 'true')
    expect(button.querySelector('[data-state-icon]')).toHaveAttribute('data-state-icon', 'processing')
    fireEvent.click(screen.getByRole('button', { name: 'Disabling ZoneManager' }))
    expect(api.setEnabled).toHaveBeenCalledTimes(1)
    expect(api.setEnabled).toHaveBeenCalledWith({
      path: 'oxide/plugins/ZoneManager.cs', enabled: false,
    })

    complete({ path: zone.path, state: 'disabled', rcon: 'commandSent', operationId: null })
    expect(await screen.findByRole('button', { name: 'Enable ZoneManager' })).toHaveTextContent('Disabled')
    expect(api.list).toHaveBeenCalledTimes(2)
    expect(screen.getByRole('button', { name: 'Enable ZoneManager' })).toHaveAttribute('aria-busy', 'false')
  })

  it('shows Enabling with a progress icon until the backend state is refreshed', async () => {
    let complete!: (response: Awaited<ReturnType<InstalledPluginsApi['setEnabled']>>) => void
    const api = scenario([old])
    api.setEnabled.mockImplementationOnce(() => new Promise(resolve => { complete = resolve }))
    api.list.mockResolvedValueOnce({ plugins: [old] }).mockResolvedValueOnce({
      plugins: [{ ...old, state: 'enabled' }],
    })

    render(<InstalledPluginsPage api={api} />)
    const button = await screen.findByRole('button', { name: 'Enable OldPlugin' })
    expect(button).toHaveTextContent('Disabled')
    fireEvent.click(button)

    expect(screen.getByRole('button', { name: 'Enabling OldPlugin' })).toBeDisabled()
    expect(button).toHaveTextContent('Enabling…')
    expect(button.querySelector('[data-state-icon]')).toHaveAttribute('data-state-icon', 'processing')
    expect(api.setEnabled).toHaveBeenCalledWith({ path: old.path, enabled: true })

    complete({ path: old.path, state: 'enabled', rcon: 'commandSent', operationId: null })
    const refreshed = await screen.findByRole('button', { name: 'Disable OldPlugin' })
    await waitFor(() => expect(refreshed).toBeEnabled())
    expect(refreshed).toHaveTextContent('Enabled')
    expect(refreshed.querySelector('[data-state-icon]')).toHaveAttribute('data-state-icon', 'enabled')
  })

  it('shows a 502 load failure and physical Enabled state after mandatory refresh', async () => {
    const disabled = { ...zone, state: 'disabled' }
    const api = scenario([disabled])
    api.list.mockResolvedValueOnce({ plugins: [disabled] })
      .mockResolvedValueOnce({ plugins: [zone] })
    api.setEnabled.mockRejectedValueOnce(new HttpError({
      method: 'PUT', url: '/plugins-api/api/runtime/plugins/state',
      status: 502, statusText: 'Bad Gateway',
      responseBody: {
        code: 'RconLoadFailed',
        message: 'Oxide rejected the load command.',
        details: {
          path: zone.path, state: 'enabled', rcon: 'failed',
          operationId: 'operation-1', compensationSucceeded: null,
        },
      },
    }))

    render(<InstalledPluginsPage api={api} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Enable ZoneManager' }))

    expect(await screen.findByText(/RconLoadFailed: Oxide rejected/)).toBeVisible()
    expect(screen.getByText(/Physical file state reported: Enabled/)).toBeVisible()
    expect(await screen.findByRole('button', { name: 'Disable ZoneManager' })).toBeEnabled()
    expect(screen.getByRole('button', { name: 'Disable ZoneManager' })).toHaveTextContent('Enabled')
    expect(api.list).toHaveBeenCalledTimes(2)
  })

  it('keeps actions blocked when a post-mutation refresh fails and reports backend placement', async () => {
    const api = scenario([old])
    api.list.mockResolvedValueOnce({ plugins: [old] }).mockRejectedValueOnce(new Error('Offline'))
    api.setEnabled.mockRejectedValueOnce(new HttpError({
      method: 'PUT', url: '/plugins-api/api/runtime/plugins/state',
      status: 502, statusText: 'Bad Gateway',
      responseBody: {
        code: 'RconLoadFailed', message: 'Load failed.',
        details: { state: 'enabled' },
      },
    }))

    render(<InstalledPluginsPage api={api} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Enable OldPlugin' }))
    expect(await screen.findByText(/Physical file state reported: Enabled/)).toBeVisible()
    expect(await screen.findByText(/Could not refresh installed plugins: Offline/)).toBeVisible()
    expect(screen.getByRole('button', { name: 'Disable OldPlugin' })).toHaveTextContent('Enabled')
    expect(screen.getByRole('button', { name: 'Disable OldPlugin' })).toBeDisabled()
  })

  it('handles initial list failures and retries without touching deployment', async () => {
    const api = scenario([])
    api.list.mockRejectedValueOnce(new Error('Runtime unavailable'))
      .mockResolvedValueOnce({ plugins: [] })
    render(<InstalledPluginsPage api={api} />)

    expect(await screen.findByText(/Could not refresh installed plugins: Runtime unavailable/)).toBeVisible()
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }))
    expect(await screen.findByText('No installed C# plugins found.')).toBeVisible()
    expect(api.list).toHaveBeenCalledTimes(2)
    expect(api.setEnabled).not.toHaveBeenCalled()
  })

  it('refreshes on demand, without selecting an environment or baseline', async () => {
    const api = scenario([])
    render(<InstalledPluginsPage api={api} />)
    expect(await screen.findByText('No installed C# plugins found.')).toBeVisible()
    fireEvent.click(screen.getByRole('button', { name: /Refresh/ }))
    await waitFor(() => expect(api.list).toHaveBeenCalledTimes(2))
  })
})
