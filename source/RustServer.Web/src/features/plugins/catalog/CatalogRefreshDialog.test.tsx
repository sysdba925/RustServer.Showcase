import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import type { CatalogRefreshPlan, CatalogRefreshReport } from '../../../shared/api'
import { previewPluginCatalogRefresh, runPluginCatalogRefresh } from '../../../shared/api'
import { CatalogRefreshDialog } from './CatalogRefreshDialog'

vi.mock('../../../shared/api', async importOriginal => {
  const original = await importOriginal<typeof import('../../../shared/api')>()
  return {
    ...original,
    previewPluginCatalogRefresh: vi.fn(),
    runPluginCatalogRefresh: vi.fn(),
  }
})

const preview = vi.mocked(previewPluginCatalogRefresh)
const refresh = vi.mocked(runPluginCatalogRefresh)

const plan: CatalogRefreshPlan = {
  totalPlugins: 4,
  sites: [
    {
      siteKey: 'codefling.com',
      supportsBulk: true,
      plugins: [
        {
          pluginId: 'plugin-a', name: 'Activity Rewards', currentKnownVersion: '1.0.0',
          lastCheckedDate: '0001-01-01', sourceId: 'source-a',
          sourceUrl: 'https://codefling.com/plugins/activity-rewards',
          supported: true, bulkSupported: true,
        },
        {
          pluginId: 'plugin-b', name: 'Unsupported Customization', currentKnownVersion: '2.0.0',
          lastCheckedDate: '0001-01-01', sourceId: 'source-b',
          sourceUrl: 'https://codefling.com/customizations/example',
          supported: false, bulkSupported: false,
        },
      ],
    },
    {
      siteKey: 'lone.design',
      supportsBulk: false,
      plugins: [{
        pluginId: 'plugin-c', name: 'Lone NPC', currentKnownVersion: '3.0.0',
        lastCheckedDate: '2026-10-22', sourceId: 'source-c',
        sourceUrl: 'https://lone.design/product/lone-npc',
        supported: true, bulkSupported: false,
      }],
    },
    {
      siteKey: 'example.com',
      supportsBulk: false,
      plugins: [{
        pluginId: 'plugin-d', name: 'Unknown Source', currentKnownVersion: null,
        lastCheckedDate: '0001-01-01', sourceId: 'source-d',
        sourceUrl: 'https://example.com/unknown',
        supported: false, bulkSupported: false,
      }],
    },
  ],
}

beforeAll(() => {
  // jsdom does not implement showModal/close; emulate the visible open state.
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
})

beforeEach(() => {
  vi.clearAllMocks()
  preview.mockResolvedValue(plan)
})

describe('Catalog refresh dialog', () => {
  it('switches among wrapped-site tabs, retains choices, and disables unsupported strategies', async () => {
    render(<CatalogRefreshDialog onClose={vi.fn()} onComplete={vi.fn()} />)

    const codefling = await screen.findByRole('button', { name: /codefling\.com 2/i })
    const lone = screen.getByRole('button', { name: /lone\.design 1/i })
    const unknown = screen.getByRole('button', { name: /example\.com 1/i })

    expect(codefling).toHaveAttribute('aria-pressed', 'true')
    expect(screen.getByText('Activity Rewards')).toBeVisible()
    expect(screen.queryByText('Lone NPC')).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Open source for Activity Rewards' }))
      .toHaveAttribute('href', 'https://codefling.com/plugins/activity-rewards')

    const codeflingModes = within(screen.getByRole('group', { name: 'codefling.com update method' }))
    expect(codeflingModes.getByRole('button', { name: 'Bulk API' })).toHaveAttribute('aria-pressed', 'true')
    fireEvent.click(codeflingModes.getByRole('button', { name: 'Individual' }))
    const codeflingInterval = screen.getByRole('spinbutton', { name: 'codefling.com interval (ms)' })
    fireEvent.change(codeflingInterval, { target: { value: '2500' } })

    fireEvent.click(lone)
    expect(screen.getByText('Lone NPC')).toBeVisible()
    expect(screen.queryByText('Activity Rewards')).not.toBeInTheDocument()
    const loneModes = within(screen.getByRole('group', { name: 'lone.design update method' }))
    expect(loneModes.getByRole('button', { name: 'Bulk API' })).toBeDisabled()
    expect(loneModes.getByRole('button', { name: 'Individual' })).toHaveAttribute('aria-pressed', 'true')
    expect(loneModes.getByRole('button', { name: 'Skip' })).not.toBeDisabled()

    fireEvent.click(unknown)
    const unknownModes = within(screen.getByRole('group', { name: 'example.com update method' }))
    expect(unknownModes.getByRole('button', { name: 'Bulk API' })).toBeDisabled()
    expect(unknownModes.getByRole('button', { name: 'Individual' })).toBeDisabled()
    expect(unknownModes.getByRole('button', { name: 'Skip' })).toHaveAttribute('aria-pressed', 'true')

    fireEvent.click(codefling)
    expect(screen.getByRole('spinbutton', { name: 'codefling.com interval (ms)' })).toHaveValue(2500)
    fireEvent.click(screen.getByRole('button', { name: /Unsupported 2/i }))
    expect(screen.getByRole('heading', { name: 'Unsupported updaters' })).toBeVisible()
    expect(screen.getByText('Unknown Source')).toBeVisible()
  })

  it('submits all site strategies in one request and displays each site result', async () => {
    const report: CatalogRefreshReport = {
      total: 4, updated: 1, unchanged: 1, failed: 0, skipped: 2,
      results: [
        { pluginId: 'plugin-a', name: 'Activity Rewards', siteKey: 'codefling.com', status: 'updated', detail: null },
        { pluginId: 'plugin-b', name: 'Unsupported Customization', siteKey: 'codefling.com', status: 'skipped', detail: 'Unsupported' },
        { pluginId: 'plugin-c', name: 'Lone NPC', siteKey: 'lone.design', status: 'unchanged', detail: null },
        { pluginId: 'plugin-d', name: 'Unknown Source', siteKey: 'example.com', status: 'skipped', detail: 'Unsupported' },
      ],
    }
    let finishRefresh!: (value: CatalogRefreshReport) => void
    refresh.mockImplementation(() => new Promise<CatalogRefreshReport>(resolve => { finishRefresh = resolve }))
    const onComplete = vi.fn()
    render(<CatalogRefreshDialog onClose={vi.fn()} onComplete={onComplete} />)

    fireEvent.click(await screen.findByRole('button', { name: /lone\.design 1/i }))
    fireEvent.click(within(screen.getByRole('group', { name: 'lone.design update method' }))
      .getByRole('button', { name: 'Skip' }))
    fireEvent.click(screen.getByRole('button', { name: 'Refresh selected' }))

    expect(screen.getByRole('button', { name: /lone\.design 1/i })).toBeDisabled()
    expect(screen.getByRole('button', { name: /codefling\.com 2/i })).toBeDisabled()
    expect(screen.getByRole('button', { name: /Unsupported 2/i })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Close dialog' })).toBeDisabled()
    expect(within(screen.getByRole('group', { name: 'lone.design update method' }))
      .getByRole('button', { name: 'Skip' })).toBeDisabled()
    expect(screen.getByText('Elapsed: 00:00')).toBeVisible()
    const pendingProgress = screen.getByRole('progressbar', { name: 'Catalog refresh progress' })
    expect(pendingProgress).not.toHaveAttribute('aria-valuenow')

    await waitFor(() => expect(refresh).toHaveBeenCalledWith({
      sites: [
        { siteKey: 'codefling.com', mode: 'bulk', intervalMs: 1000 },
        { siteKey: 'lone.design', mode: 'skip', intervalMs: 1000 },
        { siteKey: 'example.com', mode: 'skip', intervalMs: 1000 },
      ],
    }))
    finishRefresh(report)
    await waitFor(() => expect(onComplete).toHaveBeenCalledTimes(1))
    expect(screen.getByRole('status')).toHaveTextContent('2 skipped')
    expect(screen.getByRole('progressbar')).toHaveAttribute('aria-valuenow', '4')
    expect(screen.getByRole('progressbar')).toHaveAttribute('aria-valuemax', '4')
    expect(screen.getByRole('button', { name: /codefling\.com 2/i })).toBeEnabled()
    expect(screen.getByText('Lone NPC')).toBeVisible()
    expect(screen.getByText('unchanged')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Done' })).toBeEnabled()
    expect(screen.getByRole('button', { name: 'Refresh selected' })).toBeDisabled()
  })
})
