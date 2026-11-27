import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, render, screen, waitFor } from '@testing-library/react'

import type { PluginDetailsDto } from '../../../shared/api'
import { pluginCatalogApi } from './api'
import { PluginEditor } from './PluginEditor'

const plugin: PluginDetailsDto = {
  id: 'catalog-1',
  name: 'Activity Rewards',
  scriptName: 'ActivityRewards',
  slug: 'activity-rewards',
  shortDescription: '',
  description: null,
  author: 'IllaKa',
  notes: null,
  sourceDescription: null,
  price: null,
  currency: null,
  tags: [],
  folders: [],
  currentKnownVersion: '0.1.8',
  lastPublishedDate: null,
  lastCheckedDate: '0001-01-01',
  createdAt: '2026-10-20T12:00:00Z',
  updatedAt: '2026-10-20T12:00:00Z',
  icon: null,
  iconMediaId: null,
  sources: [],
  media: [],
}

afterEach(() => vi.unstubAllGlobals())

function mockOptions(): void {
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue({
    ok: true,
    json: async () => [],
  }))
}

describe('PluginEditor ScriptName', () => {
  it('edits only the basename and never persists the decorative .cs suffix', async () => {
    mockOptions()
    const updatePlugin = vi.fn().mockImplementation(async (_id: string, request: { scriptName?: string }) =>
      ({ ...plugin, scriptName: request.scriptName ?? null }))
    const onComplete = vi.fn()
    render(<PluginEditor
      plugin={plugin}
      api={{ ...pluginCatalogApi, updatePlugin }}
      onCancel={vi.fn()}
      onComplete={onComplete}
    />)

    const input = screen.getByRole('textbox', { name: 'Script name' })
    expect(input).toHaveValue('ActivityRewards')
    expect(screen.getByText('.cs')).toBeVisible()
    fireEvent.change(input, { target: { value: 'ActivityReward' } })
    await waitFor(() => expect(screen.getByRole('button', { name: 'Save changes' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Save changes' }))
    await waitFor(() => expect(updatePlugin).toHaveBeenCalledTimes(1))
    expect(updatePlugin).toHaveBeenCalledWith('catalog-1', expect.objectContaining({ scriptName: 'ActivityReward' }))
    expect(onComplete).toHaveBeenCalledWith(expect.objectContaining({ scriptName: 'ActivityReward' }))
  })

  it('lets the backend generate a ScriptName on Create when the field is empty', async () => {
    mockOptions()
    const createPlugin = vi.fn().mockResolvedValue(plugin)
    render(<PluginEditor api={{ ...pluginCatalogApi, createPlugin }} onCancel={vi.fn()} onComplete={vi.fn()} />)
    fireEvent.change(screen.getByRole('textbox', { name: 'Name *' }), { target: { value: 'Activity Rewards' } })
    await waitFor(() => expect(screen.getByRole('button', { name: 'Create plugin' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Create plugin' }))
    await waitFor(() => expect(createPlugin).toHaveBeenCalledTimes(1))
    expect(createPlugin.mock.calls[0][0]).not.toHaveProperty('scriptName')
  })

  it('rejects a pasted .cs extension before submitting the Catalog update', async () => {
    mockOptions()
    const updatePlugin = vi.fn().mockResolvedValue(plugin)
    render(<PluginEditor plugin={plugin} api={{ ...pluginCatalogApi, updatePlugin }} onCancel={vi.fn()} onComplete={vi.fn()} />)
    fireEvent.change(screen.getByRole('textbox', { name: 'Script name' }), { target: { value: 'ActivityRewards.cs' } })
    await waitFor(() => expect(screen.getByRole('button', { name: 'Save changes' })).toBeEnabled())
    fireEvent.click(screen.getByRole('button', { name: 'Save changes' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Script name must not contain a path or file extension')
    expect(updatePlugin).not.toHaveBeenCalled()
  })
})
