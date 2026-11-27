import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { createMemoryRouter, RouterProvider } from 'react-router-dom'
import { describe, expect, it, vi } from 'vitest'

import type { PluginDetailsDto, PluginSummaryDto, SiteDto } from '../../../shared/api'
import { CatalogPage } from './CatalogPage'
import { PluginDetailsPage } from './PluginDetailsPage'
import type { PluginCatalogApi } from './api'

const plugin: PluginDetailsDto = {
  id: 'plugin-1',
  name: 'Custom Item Definitions',
  scriptName: 'TestPlugin',
  slug: 'custom-item-definitions',
  shortDescription: 'Demo',
  description: null,
  author: null,
  notes: null,
  sourceDescription: null,
  price: null,
  currency: null,
  tags: [],
  folders: [],
  currentKnownVersion: '2.5.4',
  lastPublishedDate: '2026-08-04',
  lastCheckedDate: '0001-01-01',
  updatedAt: '2026-10-21T10:00:00Z',
  createdAt: '2026-10-01T10:00:00Z',
  icon: null,
  iconMediaId: null,
  sources: [],
  media: [],
}

const sites: SiteDto[] = [{ id: 'site-1', name: 'Codefling', baseUrl: 'https://codefling.com' }]

describe('Catalog navigation', () => {
  it('restores page, search, filter and layout after opening plugin details', async () => {
    const listPlugins = vi.fn<PluginCatalogApi['listPlugins']>().mockImplementation(async query => ({
      items: [plugin as PluginSummaryDto],
      page: query.page ?? 1,
      pageSize: 12,
      totalItems: 60,
      totalPages: 5,
    }))
    const router = createMemoryRouter([
      {
        path: '/plugins/catalog',
        element: <CatalogPage
          api={{ listPlugins }}
          getSites={async () => sites}
          getTags={async () => []}
          getFolders={async () => []}
        />,
      },
      {
        path: '/plugins/catalog/:pluginId',
        element: <PluginDetailsPage
          api={{ getPlugin: async () => plugin }}
          getSites={async () => sites}
        />,
      },
    ], {
      initialEntries: ['/plugins/catalog?page=4&search=Custom&siteId=site-1&layout=cards'],
    })

    render(<RouterProvider router={router} />)

    expect(await screen.findByRole('button', { name: 'Open Custom Item Definitions' })).toBeVisible()
    expect(listPlugins).toHaveBeenCalledWith(
      expect.objectContaining({ page: 4, search: 'Custom', siteId: 'site-1' }),
      expect.any(AbortSignal),
    )

    fireEvent.click(screen.getByRole('button', { name: 'Next' }))
    await waitFor(() => expect(listPlugins).toHaveBeenCalledWith(
      expect.objectContaining({ page: 5, search: 'Custom', siteId: 'site-1' }),
      expect.any(AbortSignal),
    ))
    expect(await screen.findByRole('button', { name: 'Open Custom Item Definitions' })).toBeVisible()

    fireEvent.click(screen.getByRole('button', { name: 'Open Custom Item Definitions' }))
    expect(await screen.findByLabelText('Script file: TestPlugin.cs')).toBeVisible()
    expect(screen.getByText('Script file')).toBeVisible()
    expect(screen.getByRole('link', { name: /Back to catalog/ })).toHaveAttribute(
      'href',
      '/plugins/catalog?page=5&search=Custom&siteId=site-1&layout=cards',
    )

    fireEvent.click(screen.getByRole('link', { name: /Back to catalog/ }))
    expect(await screen.findByRole('button', { name: 'Open Custom Item Definitions' })).toBeVisible()
    expect(screen.getByText('Page 5 of 5')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Cards' })).toHaveAttribute('aria-pressed', 'true')
    expect(screen.getByRole('searchbox', { name: 'Search' })).toHaveValue('Custom')
    expect(screen.getByRole('combobox', { name: 'Site' })).toHaveValue('site-1')
    expect(listPlugins).toHaveBeenLastCalledWith(
      expect.objectContaining({ page: 5, search: 'Custom', siteId: 'site-1' }),
      expect.any(AbortSignal),
    )
  })
})
