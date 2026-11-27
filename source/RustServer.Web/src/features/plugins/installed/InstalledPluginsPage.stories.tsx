import type { Meta, StoryObj } from '@storybook/react-vite'

import { InstalledPluginsPage } from './InstalledPluginsPage'

const meta = {
  title: 'Plugins/Installed',
  component: InstalledPluginsPage,
} satisfies Meta<typeof InstalledPluginsPage>

export default meta
type Story = StoryObj<typeof meta>

export const States: Story = {
  args: {
    api: {
      list: async () => ({
        plugins: [
          { name: 'ZoneManager', path: 'oxide/plugins/ZoneManager.cs', state: 'enabled', installedVersion: '3.1.14' },
          { name: 'BetterLoot', path: 'oxide/plugins/BetterLoot.cs', state: 'disabled', installedVersion: null },
          { name: 'Legacy', path: 'oxide/plugins/Legacy.cs', state: 'conflict', installedVersion: null },
        ],
      }),
      resolveCatalog: async () => ({ matches: {} }),
      getCatalogPlugin: async () => { throw new Error('No catalog match') },
      setEnabled: async request => ({
        path: request.path ?? '',
        state: request.enabled ? 'enabled' : 'disabled',
        rcon: 'commandSent',
        operationId: null,
      }),
      uploadScript: async path => ({
        path, state: 'enabled', changed: true, operationId: 'storybook-upload',
      }),
      uploadArchive: async (path, file) => ({
        path, storedArchive: 'uploaded-archives/ZoneManager.zip',
        fileName: file.name, bytes: file.size, changed: true, operationId: 'storybook-zip',
      }),
    },
  },
}
