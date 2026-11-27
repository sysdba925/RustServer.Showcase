import type { Meta, StoryObj } from '@storybook/react-vite'
import { MemoryRouter } from 'react-router-dom'
import { HttpError, type PluginSummaryDto } from '../../../shared/api'
import { CatalogPage } from './CatalogPage'
import type { PluginCatalogApi } from './api'

const testPlugin: PluginSummaryDto = {
  id: 'test-plugin',
  name: 'Market Assistant',
  scriptName: 'TestPlugin',
  slug: 'market-assistant',
  shortDescription: 'Version refresh preview without a backend',
  description: null,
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
  updatedAt: '2026-10-21T10:00:00Z',
  icon: null,
  sources: [{ id: 'test-source', siteId: null, url: 'https://codefling.com/plugins/test', label: 'Codefling' }],
}

const listPlugins: PluginCatalogApi['listPlugins'] = async () => ({
  items: [{ ...testPlugin }],
  page: 1,
  pageSize: 12,
  totalItems: 1,
  totalPages: 1,
})

const sharedArgs = {
  getSites: async () => [],
  getTags: async () => [],
  getFolders: async () => [],
}

const meta = {
  title: 'Plugin Catalog/List',
  component: CatalogPage,
  decorators: [Story => <MemoryRouter><Story /></MemoryRouter>],
} satisfies Meta<typeof CatalogPage>

export default meta
type Story = StoryObj<typeof meta>

export const Updated: Story = {
  args: {
    ...sharedArgs,
    api: {
      listPlugins,
      refreshPluginVersion: async pluginId => ({
        pluginId,
        sourceId: 'test-source',
        previousVersion: '1.0.0',
        latestVersion: '1.1.0',
        publishedDate: '2026-10-21',
        lastCheckedDate: '2026-10-22',
        status: 'updated',
      }),
    },
  },
}

export const Unchanged: Story = {
  args: {
    ...sharedArgs,
    api: {
      listPlugins,
      refreshPluginVersion: async pluginId => ({
        pluginId,
        sourceId: 'test-source',
        previousVersion: '1.0.0',
        latestVersion: '1.0.0',
        publishedDate: null,
        lastCheckedDate: '2026-10-22',
        status: 'unchanged',
      }),
    },
  },
}

export const ProviderUnavailable: Story = {
  args: {
    ...sharedArgs,
    api: {
      listPlugins,
      refreshPluginVersion: async () => {
        throw new HttpError({
          method: 'POST', url: '/plugin-catalog-api/api/plugins/test-plugin/version/refresh',
          status: 503, statusText: 'Service Unavailable',
        })
      },
    },
  },
}

export const SourceNotFound: Story = {
  args: {
    ...sharedArgs,
    api: {
      listPlugins,
      refreshPluginVersion: async () => {
        throw new HttpError({
          method: 'POST', url: '/plugin-catalog-api/api/plugins/test-plugin/version/refresh',
          status: 422, statusText: 'Unprocessable Entity',
          problemDetails: {
            status: 422,
            detail: 'Плагин не найден на Codefling. Проверьте название и URL источника.',
          },
        })
      },
    },
  },
}
