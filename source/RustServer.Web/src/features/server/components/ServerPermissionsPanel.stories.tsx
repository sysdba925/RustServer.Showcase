import type { Meta, StoryObj } from '@storybook/react-vite'
import { fn } from 'storybook/test'

import type { PermissionsPreview } from '../../../shared/api/control-types'
import { HttpError } from '../../../shared/api/request-json'
import { ServerPermissionsPanel } from './ServerPermissionsPanel'

const preview: PermissionsPreview = {
  status: 'changesPending', previewVersion: 'v1:storybook', desiredCount: 2, currentCount: 2,
  entries: [
    { userId: 'admin', userName: 'admin', steamId64: '76561198123456789', desiredRole: 'owner', currentRole: 'owner', action: 'none' },
    { userId: 'mod', userName: 'moderator', steamId64: '76561198123456790', desiredRole: 'moderator', currentRole: null, action: 'add' },
    { userId: null, userName: null, steamId64: '76561198123456791', desiredRole: null, currentRole: 'moderator', action: 'remove' },
  ], issues: [],
}
const result = { added: 1, removed: 1, updated: 0, unchanged: 1 }
const synced: PermissionsPreview = { ...preview, status: 'inSync', entries: preview.entries.filter(entry => entry.desiredRole).map(entry => ({ ...entry, currentRole: entry.desiredRole, action: 'none' })) }
const meta = { title: 'Server/Panels/Permissions', component: ServerPermissionsPanel } satisfies Meta<typeof ServerPermissionsPanel>
export default meta
type Story = StoryObj<typeof meta>

export const ChangesPending: Story = { args: { api: { get: fn().mockResolvedValue(preview), apply: fn().mockResolvedValue(result) } } }
export const InSync: Story = { args: { api: { get: fn().mockResolvedValue(synced), apply: fn().mockResolvedValue(result) } } }
export const ApplyAndRefresh: Story = {
  render: () => {
    let applied = false
    const api = { get: async () => applied ? synced : preview, apply: async () => { applied = true; return result } }
    return <ServerPermissionsPanel api={api} />
  },
}
export const Loading: Story = { args: { api: { get: () => new Promise(() => {}), apply: fn() } } }
export const Blocked: Story = { args: { api: { get: fn().mockResolvedValue({ ...preview, status: 'blocked', previewVersion: null, issues: [{ code: 'missingSteamId', userId: '2', userName: 'unlinked-admin', message: 'Link a Steam account before applying permissions.' }] }), apply: fn() } } }
export const Unavailable: Story = { args: { api: { get: fn().mockRejectedValue(new Error('Control could not reach Auth.')), apply: fn() } } }
export const PartialFailure: Story = { args: { api: { get: fn().mockResolvedValue(preview), apply: fn().mockRejectedValue(new HttpError({ method: 'POST', url: '/api/server/permissions/apply', status: 502, statusText: 'Bad Gateway', problemDetails: { code: 'permissionsRconPartialFailure', detail: 'RCON disconnected before verification.' } })) } } }
