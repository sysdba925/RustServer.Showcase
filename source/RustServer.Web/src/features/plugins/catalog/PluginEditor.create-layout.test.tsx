import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'

import type { PluginDetailsDto } from '../../../shared/api'
import { pluginCatalogApi } from './api'
import { PluginEditor } from './PluginEditor'

const createdPlugin = {
  id: 'created-1', name: 'Activity Rewards', slug: 'activity-rewards',
  scriptName: 'ActivityRewards', shortDescription: '', description: 'Activity rewards',
  author: 'Plugin author', notes: 'Notes', sourceDescription: '**Configuration**',
  price: '5.00', currency: 'USD', currentKnownVersion: '1.2.3',
  lastPublishedDate: null, lastCheckedDate: '0001-01-01',
  createdAt: '2026-10-25T10:00:00Z', updatedAt: '2026-10-25T10:00:00Z',
  icon: null, iconMediaId: null, tags: [], folders: [], sources: [], media: [],
} satisfies PluginDetailsDto

afterEach(() => vi.unstubAllGlobals())
function mockOptions(): void {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => [] }))
}

describe('Add Plugin shared Details/Edit layout', () => {
  it('keeps the shared toolbar, hero, sections, and all Create fields', async () => {
    mockOptions()
    const onCancel = vi.fn()
    render(<PluginEditor onCancel={onCancel} onComplete={vi.fn()} />)

    const toolbar = screen.getByTestId('edit-plugin-toolbar')
    expect(within(toolbar).getByRole('button', { name: /Back to catalog/ })).toBeVisible()
    expect(within(toolbar).getByRole('button', { name: 'Cancel' })).toBeVisible()
    expect(within(toolbar).getByRole('button', { name: 'Create plugin' })).toBeVisible()
    const hero = screen.getByTestId('edit-plugin-hero')
    expect(within(hero).getByText('Add plugin')).toBeVisible()
    for (const label of ['Name *', 'Author', 'Script name']) {
      expect(within(hero).getByRole('textbox', { name: label })).toBeVisible()
    }
    expect(within(hero).getByLabelText('Select plugin icon')).toHaveAttribute('type', 'file')
    for (const title of ['Library', 'Overview', 'Notes', 'Media gallery']) {
      expect(screen.getByRole('heading', { name: title })).toBeVisible()
    }
    for (const label of ['Plugin URL', 'Source label', 'Major', 'Minor', 'Patch', 'Price',
      'Description', 'Source description Markdown', 'Notes']) {
      expect(screen.getByRole('textbox', { name: label })).toBeVisible()
    }
    expect(screen.getByRole('combobox', { name: 'Site' })).toBeVisible()
    expect(screen.getByRole('combobox', { name: 'Currency' })).toBeVisible()
    expect(screen.getByText(/Last published date:/)).toBeVisible()
    expect(screen.getByRole('group', { name: 'Tags' })).toBeVisible()
    expect(screen.getByRole('group', { name: 'Folders' })).toBeVisible()
    expect(screen.getByRole('button', { name: 'Preview' })).toBeVisible()
    expect(screen.getByRole('button', { name: 'Expand' })).toBeVisible()
    expect(screen.queryByText('Technical details')).not.toBeInTheDocument()
    fireEvent.click(within(toolbar).getByRole('button', { name: /Back to catalog/ }))
    expect(onCancel).toHaveBeenCalledTimes(1)
  })

  it('preserves Create payload, optional script generation and source manipulation', async () => {
    mockOptions()
    const createPlugin = vi.fn().mockResolvedValue(createdPlugin)
    const onComplete = vi.fn()
    render(<PluginEditor api={{ ...pluginCatalogApi, createPlugin }} onCancel={vi.fn()} onComplete={onComplete} />)
    const textChanges: Record<string, string> = {
      'Name *': 'Activity Rewards',
      Author: 'Plugin author',
      Description: 'Activity rewards',
      Notes: 'Notes',
      'Source description Markdown': '**Configuration**',
      'Plugin URL': 'https://example.com/plugin',
      'Source label': 'Plugin page',
      Major: '1', Minor: '2', Patch: '3', Price: '5.00',
    }
    for (const [label, value] of Object.entries(textChanges)) {
      fireEvent.change(screen.getByRole('textbox', { name: label }), { target: { value } })
    }
    fireEvent.change(screen.getByRole('combobox', { name: 'Currency' }), { target: { value: 'USD' } })
    fireEvent.click(screen.getByRole('button', { name: /Add source/ }))
    expect(screen.getAllByRole('textbox', { name: 'Plugin URL' })).toHaveLength(2)
    fireEvent.click(screen.getByRole('button', { name: 'Remove source 2' }))
    expect(screen.getAllByRole('textbox', { name: 'Plugin URL' })).toHaveLength(1)
    await waitFor(() => expect(screen.getByRole('button', { name: 'Create plugin' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Create plugin' }))
    await waitFor(() => expect(createPlugin).toHaveBeenCalledTimes(1))
    expect(createPlugin).toHaveBeenCalledWith(expect.objectContaining({
      name: 'Activity Rewards', author: 'Plugin author',
      description: 'Activity rewards', notes: 'Notes',
      sourceDescription: '**Configuration**', price: '5.00', currency: 'USD',
      currentKnownVersion: '1.2.3',
      sources: [{ url: 'https://example.com/plugin', siteId: null, label: 'Plugin page' }],
      tagIds: [], folderIds: [],
    }))
    expect(createPlugin.mock.calls[0][0]).not.toHaveProperty('scriptName')
    expect(onComplete).toHaveBeenCalledWith(createdPlugin)
  })
})
