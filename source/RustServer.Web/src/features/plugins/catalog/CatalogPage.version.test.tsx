import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { MemoryRouter } from 'react-router-dom'

import { HttpError, type PluginSummaryDto, type PluginVersionDto } from '../../../shared/api'
import { CatalogPage } from './CatalogPage'
import type { PluginCatalogApi } from './api'

const plugin: PluginSummaryDto = {
  id: 'plugin-1',
  name: 'Market Assistant',
  scriptName: 'TestPlugin',
  slug: 'market-assistant',
  shortDescription: '',
  description: null,
  author: null,
  notes: null,
  sourceDescription: null,
  price: null,
  currency: null,
  tags: [],
  folders: [],
  currentKnownVersion: '1.0.0',
  lastPublishedDate: null,
  lastCheckedDate: '0001-01-01',
  updatedAt: '2026-10-21T10:00:00Z',
  icon: null,
  sources: [],
}

function renderCatalog(refreshPluginVersion: PluginCatalogApi['refreshPluginVersion'], initialCheckedDate = plugin.lastCheckedDate) {
  const listPlugins = vi.fn().mockResolvedValue({
    items: [{ ...plugin, lastCheckedDate: initialCheckedDate }],
    page: 1,
    pageSize: 12,
    totalItems: 1,
    totalPages: 1,
  })

  render(<MemoryRouter><CatalogPage
    api={{ listPlugins, refreshPluginVersion }}
    getSites={async () => []}
    getTags={async () => []}
    getFolders={async () => []}
  /></MemoryRouter>)

  return { listPlugins }
}

describe('Catalog version refresh', () => {
  it('shows the current version and updates it in the same table row after a successful refresh', async () => {
    const refreshVersion = vi.fn().mockResolvedValue({
      pluginId: plugin.id,
      sourceId: 'source-1',
      previousVersion: '1.0.0',
      latestVersion: '1.1.0',
      publishedDate: '2026-10-21',
      lastCheckedDate: '2026-10-22',
      status: 'updated',
    } satisfies PluginVersionDto)
    const { listPlugins } = renderCatalog(refreshVersion)

    const button = await screen.findByRole('button', { name: 'Check version of Market Assistant' })
    expect(screen.getByText('1.0.0')).toBeVisible()
    expect(screen.getByText('Last Check: Never')).toBeVisible()
    fireEvent.click(button)

    await waitFor(() => expect(refreshVersion).toHaveBeenCalledWith('plugin-1'))
    expect(await screen.findByText('1.1.0')).toBeVisible()
    expect(screen.getByRole('status')).toHaveTextContent('Updated')
    expect(screen.getByText('2026-10-21')).toBeVisible()
    expect(screen.getByText('Last Check: 2026-10-22')).toBeVisible()
    expect(listPlugins).toHaveBeenCalledTimes(1)
  })

  it('does not falsely report a change when the backend returns unchanged', async () => {
    renderCatalog(async pluginId => ({
      pluginId,
      sourceId: 'source-1',
      previousVersion: '1.0.0',
      latestVersion: '1.0.0',
      publishedDate: null,
      lastCheckedDate: '2026-10-22',
      status: 'unchanged',
    }))

    fireEvent.click(await screen.findByRole('button', { name: 'Check version of Market Assistant' }))
    expect(await screen.findByRole('status')).toHaveTextContent('Up to date')
    expect(screen.getByText('1.0.0')).toBeVisible()
    expect(screen.getByText('Last Check: 2026-10-22')).toBeVisible()
  })

  it('shows the published 422 validation message without changing the version', async () => {
    renderCatalog(async () => {
      throw new HttpError({
        method: 'POST',
        url: '/api/plugins/plugin-1/version/refresh',
        status: 422,
        statusText: 'Unprocessable Entity',
        problemDetails: { status: 422, detail: 'Плагин не найден на Codefling. Проверьте название и URL источника.' },
      })
    })

    fireEvent.click(await screen.findByRole('button', { name: 'Check version of Market Assistant' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Плагин не найден на Codefling.')
    expect(screen.getByText('1.0.0')).toBeVisible()
  })

  it('shows Never after a failed refresh without losing the error', async () => {
    const { listPlugins } = renderCatalog(async () => {
      throw new HttpError({
        method: 'POST',
        url: '/api/plugins/plugin-1/version/refresh',
        status: 503,
        statusText: 'Service Unavailable',
      })
    }, '2026-10-22')

    expect(await screen.findByText('Last Check: 2026-10-22')).toBeVisible()
    fireEvent.click(screen.getByRole('button', { name: 'Check version of Market Assistant' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Version provider unavailable')
    expect(screen.getByText('Last Check: Never')).toBeVisible()
    expect(screen.getByText('1.0.0')).toBeVisible()
    expect(listPlugins).toHaveBeenCalledTimes(1)
  })

  it('shows provider unavailability when the refresh endpoint returns 503', async () => {
    renderCatalog(async () => {
      throw new HttpError({
        method: 'POST', url: '/api/plugins/plugin-1/version/refresh',
        status: 503, statusText: 'Service Unavailable',
      })
    })

    fireEvent.click(await screen.findByRole('button', { name: 'Check version of Market Assistant' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Version provider unavailable')
  })
})
