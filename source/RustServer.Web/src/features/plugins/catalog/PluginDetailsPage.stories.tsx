import type { Meta, StoryObj } from '@storybook/react-vite'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { PluginDetailsPage } from './PluginDetailsPage'
import type { PluginDetailsDto } from '../../../shared/api'

const meta = {
  title: 'Plugin Catalog/Plugin details',
  component: PluginDetailsPage,
  decorators: [
    Story => (
      <MemoryRouter initialEntries={['/plugins/catalog/test-plugin']}>
        <Routes>
          <Route path="/plugins/catalog/:pluginId" element={<Story />} />
        </Routes>
      </MemoryRouter>
    ),
  ],
} satisfies Meta<typeof PluginDetailsPage>

export default meta

type Story = StoryObj<typeof meta>

const testPlugin: PluginDetailsDto = {
  id: 'test-plugin',
  name: 'Test Plugin',
  scriptName: 'TestPlugin',
  slug: 'test-plugin',
  shortDescription: 'Test description',
  description: 'Plugin for learning React',
  author: 'Demo',
  notes: null,
  sourceDescription: null,
  price: null,
  currency: null,
  tags: [],
  folders: [],
  currentKnownVersion: '1.0.0',
  lastPublishedDate: null,
  lastCheckedDate: '0001-01-01',
  createdAt: '2026-10-01T10:00:00Z',
  updatedAt: '2026-10-01T10:00:00Z',
  icon: null,
  iconMediaId: null,
  sources: [],
  media: [],
}

export const Demo: Story = {
  args: {
    getSites: async () => [],
    api: { getPlugin: async () => testPlugin },
  },
}
