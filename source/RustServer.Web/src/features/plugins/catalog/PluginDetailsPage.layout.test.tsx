import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'

import type { PluginDetailsDto, SiteDto } from '../../../shared/api'
import { PluginDetailsPage } from './PluginDetailsPage'
import { formatCatalogDate, formatCatalogTimestamp } from './catalogDates'

const plugin: PluginDetailsDto = {
  id: 'plugin-1',
  name: 'Activity Rewards',
  slug: 'activity-rewards',
  scriptName: 'ActivityRewards',
  shortDescription: '',
  description: 'Rewards players for activity',
  sourceDescription: '**Reward configuration**',
  author: 'IllaKa',
  notes: 'Personal note',
  price: '3.99',
  currency: 'USD',
  currentKnownVersion: '0.1.8',
  lastPublishedDate: '2025-12-09',
  lastCheckedDate: '0001-01-01',
  createdAt: '2026-10-22T00:13:00Z',
  updatedAt: '2026-10-22T00:13:00Z',
  icon: null,
  iconMediaId: null,
  tags: [],
  folders: [],
  sources: [{ id: 'source-1', url: 'https://codefling.com/plugins/activity-rewards', label: 'Activity Rewards', siteId: 'site-1' }],
  media: [],
}
const sites: SiteDto[] = [{ id: 'site-1', name: 'Codefling.com', baseUrl: 'https://codefling.com' }]

afterEach(() => vi.unstubAllGlobals())

function mount(details: PluginDetailsDto = plugin) {
  render(<MemoryRouter initialEntries={['/plugins/catalog/plugin-1']}>
    <Routes><Route path="/plugins/catalog/:pluginId" element={<PluginDetailsPage
      api={{ getPlugin: async () => details }}
      getSites={async () => sites}
    />} /></Routes>
  </MemoryRouter>)
}

describe('Catalog Details and Edit layout', () => {
  it('shows all View sections, readable sources, date-only publication and technical metadata', async () => {
    mount()
    expect(await screen.findByRole('heading', { name: 'Activity Rewards' })).toBeVisible()
    expect(screen.getByRole('heading', { name: 'Library' })).toBeVisible()
    expect(screen.getByRole('heading', { name: 'Overview' })).toBeVisible()
    expect(screen.getByRole('heading', { name: 'Notes' })).toBeVisible()
    expect(screen.getByRole('heading', { name: 'Media gallery' })).toBeVisible()
    expect(screen.getByRole('link', { name: /Activity Rewards/ })).toHaveAttribute('href', plugin.sources[0].url)
    expect(screen.getByText('09.12.2025')).toBeVisible()
    expect(screen.getByText('Personal note')).toBeVisible()
    expect(screen.getByText('Reward configuration')).toBeVisible()
    fireEvent.click(screen.getByText('Technical details'))
    expect(screen.getByText('activity-rewards')).toBeVisible()
    expect(screen.getByRole('button', { name: /Delete plugin/ })).toBeVisible()
  })

  it('keeps editing all existing fields on the matching Library/Overview layout', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => [] }))
    mount()
    fireEvent.click(await screen.findByRole('button', { name: /Edit plugin/ }))
    expect(screen.getByRole('heading', { name: 'Library' })).toBeVisible()
    expect(screen.getByRole('heading', { name: 'Overview' })).toBeVisible()
    // All Edit identity controls must share one anchored hero, not float in
    // different sections of the page.
    const hero = screen.getByTestId('edit-plugin-hero')
    expect(within(hero).getByRole('textbox', { name: 'Name *' })).toHaveValue('Activity Rewards')
    expect(within(hero).getByRole('textbox', { name: 'Author' })).toHaveValue('IllaKa')
    expect(within(hero).getByRole('textbox', { name: 'Script name' })).toHaveValue('ActivityRewards')
    expect(within(hero).getByLabelText('Select plugin icon')).toHaveAttribute('type', 'file')
    expect(within(hero).getByText('Change icon')).toBeVisible()
    const toolbar = screen.getByTestId('edit-plugin-toolbar')
    expect(within(toolbar).getByRole('button', { name: /Back to catalog/ })).toBeVisible()
    expect(within(toolbar).getByRole('button', { name: 'Cancel' })).toBeVisible()
    expect(within(toolbar).getByRole('button', { name: 'Save changes' })).toBeVisible()
    expect(screen.getByRole('textbox', { name: 'Plugin URL' })).toHaveValue(plugin.sources[0].url)
    expect(screen.getByRole('textbox', { name: 'Source label' })).toHaveValue('Activity Rewards')
    expect(screen.getByRole('textbox', { name: 'Description' })).toHaveValue(plugin.description)
    expect(screen.getByRole('textbox', { name: 'Source description Markdown' })).toHaveValue(plugin.sourceDescription)
    expect(screen.getByRole('textbox', { name: 'Notes' })).toHaveValue(plugin.notes)
    expect(screen.getByRole('button', { name: /Add source/ })).toBeVisible()
    expect(screen.getByRole('button', { name: 'Preview' })).toBeVisible()
    expect(screen.getByRole('button', { name: 'Expand' })).toBeVisible()
    await waitFor(() => expect(screen.getByRole('button', { name: 'Save changes' })).toBeEnabled())
  })
})

describe('Catalog Details toolbar and Library hierarchy', () => {
  it('aligns Back/Edit in one toolbar, prioritizes version and avoids repeating the site label', async () => {
    mount({ ...plugin, sources: [{ ...plugin.sources[0], label: 'Codefling.com' }] })
    expect(await screen.findByRole('heading', { name: 'Activity Rewards' })).toBeVisible()
    const toolbar = screen.getByTestId('plugin-details-toolbar')
    expect(within(toolbar).getByRole('link', { name: /Back to catalog/ })).toBeVisible()
    expect(within(toolbar).getByRole('button', { name: /Edit plugin/ })).toBeVisible()
    expect(screen.getAllByText('Codefling.com')).toHaveLength(1)
    expect(screen.getByRole('link', { name: plugin.sources[0].url })).toHaveAttribute('href', plugin.sources[0].url)
    expect(screen.getByText('0.1.8')).toBeVisible()
    expect(screen.getByText('$3.99')).toBeVisible()
  })
})

describe('Catalog date presentation', () => {
  it('keeps date-only values as calendar dates', () => {
    expect(formatCatalogDate('2025-12-09')).toBe('09.12.2025')
    expect(formatCatalogDate(null)).toBe('—')
  })
  it('places time first in timestamp fields', () => {
    expect(formatCatalogTimestamp('2026-10-22T00:13:00Z')).toMatch(/^\d{2}:\d{2} 22\.10\.2026$/)
  })
})
