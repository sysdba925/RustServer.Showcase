import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'

import type { PermissionsPreview } from '../../../shared/api/control-types'
import { HttpError } from '../../../shared/api/request-json'
import { ServerPermissionsPanel } from './ServerPermissionsPanel'

const synced: PermissionsPreview = {
  status: 'inSync', previewVersion: 'v1:current', desiredCount: 1, currentCount: 1,
  entries: [{ userId: '1', userName: 'admin', steamId64: '76561198123456789', desiredRole: 'owner', currentRole: 'owner', action: 'none' }], issues: [],
}
const pending: PermissionsPreview = {
  ...synced, status: 'changesPending', previewVersion: 'v1:pending',
  entries: [{ ...synced.entries[0], currentRole: null, action: 'add' }],
}
const result = { added: 1, removed: 0, updated: 0, unchanged: 0 }
function apiFor(preview = synced) {
  return { get: vi.fn().mockResolvedValue(preview), apply: vi.fn().mockResolvedValue(result) }
}
function deferred<T>() {
  let resolve!: (value: T) => void
  const promise = new Promise<T>(done => { resolve = done })
  return { promise, resolve }
}
function failure(code: string, status = 409) {
  return new HttpError({ method: 'POST', url: '/control-api/api/server/permissions/apply', status, statusText: 'Failure', problemDetails: { code, detail: 'Backend detail.', status } })
}
afterEach(() => vi.restoreAllMocks())

describe('ServerPermissionsPanel', () => {
  it('automatically loads with a spinner and disables requests until completion', async () => {
    const request = deferred<PermissionsPreview>()
    const api = apiFor()
    api.get.mockReturnValue(request.promise)
    render(<ServerPermissionsPanel api={api} />)
    expect(screen.getByText('Loading permissions...')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Loading...' })).toBeDisabled()
    expect(api.get).toHaveBeenCalledTimes(1)
    await act(async () => request.resolve(synced))
    expect(screen.getByText('In Sync')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Refresh' })).toBeEnabled()
  })

  it('transitions Refresh → Apply → Refresh, posts the token directly and rereads after success', async () => {
    const api = apiFor()
    api.get.mockResolvedValueOnce(synced).mockResolvedValueOnce(pending).mockResolvedValueOnce(synced)
    const applying = deferred<typeof result>()
    api.apply.mockReturnValue(applying.promise)
    render(<ServerPermissionsPanel api={api} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Refresh' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Apply Changes' }))
    expect(api.get).toHaveBeenCalledTimes(2)
    expect(api.apply).toHaveBeenCalledExactlyOnceWith({ previewVersion: 'v1:pending' }, expect.any(AbortSignal))
    const button = screen.getByRole('button', { name: 'Applying...' })
    expect(button).toBeDisabled()
    fireEvent.click(button)
    expect(api.apply).toHaveBeenCalledTimes(1)
    await act(async () => applying.resolve(result))
    expect(await screen.findByRole('button', { name: 'Refresh' })).toBeEnabled()
    expect(api.get).toHaveBeenCalledTimes(3)
    expect(screen.getByText(/Apply result — Added: 1/)).toHaveTextContent('Removed: 0 · Updated: 0 · Unchanged: 0')
    expect(screen.getAllByRole('button')).toHaveLength(1)
  })

  it('shows role updates, Rust-only entries, full IDs and missing-Steam issues without Apply', async () => {
    const api = apiFor({ ...pending, status: 'blocked', previewVersion: null, entries: [
      ...synced.entries,
      { steamId64: '76561198123456790', userName: 'mod', desiredRole: 'moderator', currentRole: 'owner', action: 'update' },
      { steamId64: '76561198123456791', userName: null, userId: null, desiredRole: null, currentRole: 'moderator', action: 'remove' },
    ], issues: [{ code: 'missingSteamId', message: 'Link a Steam account.', userName: 'unlinked-admin', userId: 'missing' }] })
    render(<ServerPermissionsPanel api={api} />)
    await screen.findByRole('button', { name: 'Refresh' })
    expect(screen.getByText('Blocked')).toBeVisible()
    const table = screen.getByRole('table')
    expect(within(table).getByText('admin')).toBeVisible()
    expect(within(table).getAllByText('Owner')).toHaveLength(3)
    expect(within(table).getAllByText('Moderator')).toHaveLength(2)
    expect(within(table).getByText('Update')).toBeVisible()
    expect(within(table).getByText('Rust-only user')).toBeVisible()
    expect(within(table).getByText('76561198123456791')).toBeVisible()
    expect(screen.getByRole('alert')).toHaveTextContent('unlinked-admin: Link a Steam account. (missingSteamId)')
    expect(table.compareDocumentPosition(screen.getByRole('alert')) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  })

  it('confirms removals and does nothing when cancelled', async () => {
    const api = apiFor({ ...pending, entries: [{ ...synced.entries[0], desiredRole: null, action: 'remove' }] })
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true)
    render(<ServerPermissionsPanel api={api} />)
    const button = await screen.findByRole('button', { name: 'Apply Changes' })
    fireEvent.click(button)
    expect(confirm).toHaveBeenCalledWith(expect.stringContaining('76561198123456789'))
    expect(api.apply).not.toHaveBeenCalled()
    fireEvent.click(button)
    await waitFor(() => expect(api.apply).toHaveBeenCalledTimes(1))
    expect(api.get).toHaveBeenCalledTimes(2)
  })

  it('renders a GET error below the table and recovers through Refresh', async () => {
    const api = apiFor()
    api.get.mockRejectedValueOnce(new Error('Control offline.'))
    render(<ServerPermissionsPanel api={api} />)
    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('Control offline.')
    expect(screen.getByText('Unavailable')).toBeVisible()
    const button = screen.getByRole('button', { name: 'Refresh' })
    expect(alert.compareDocumentPosition(button) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    fireEvent.click(button)
    await screen.findByText('In Sync')
  })

  it.each([
    [new Error('Network failure'), 'current state is unverified'],
    [failure('permissionsPreviewStale'), 'preview is out of date'],
    [failure('permissionsRconPartialFailure', 502), 'may have been partially applied'],
    [failure('permissionsBlocked'), 'Backend detail.'],
  ])('returns to Refresh after POST failure: %s', async (error, expected) => {
    const api = apiFor(pending)
    api.apply.mockRejectedValue(error)
    render(<ServerPermissionsPanel api={api} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Apply Changes' }))
    expect(await screen.findByRole('alert')).toHaveTextContent(expected)
    expect(screen.getByRole('button', { name: 'Refresh' })).toBeEnabled()
    expect(screen.queryByText('In Sync')).not.toBeInTheDocument()
    expect(api.get).toHaveBeenCalledTimes(1)
  })

  it('retains the apply result but does not claim In Sync when the follow-up GET fails', async () => {
    const api = apiFor(pending)
    api.get.mockResolvedValueOnce(pending).mockRejectedValueOnce(new Error('Read failed'))
    render(<ServerPermissionsPanel api={api} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Apply Changes' }))
    await screen.findByRole('alert')
    expect(screen.getByText(/Apply result/)).toBeVisible()
    expect(screen.getByText('Unavailable')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Refresh' })).toBeEnabled()
  })

  it.each([null, undefined, '', '   '])('cannot apply without a valid preview token (%s)', async previewVersion => {
    render(<ServerPermissionsPanel api={apiFor({ ...pending, previewVersion })} />)
    await screen.findByRole('button', { name: 'Refresh' })
    expect(screen.getByRole('alert')).toHaveTextContent('no valid version')
  })

  it('aborts pending reads on unmount', () => {
    const api = apiFor()
    api.get.mockReturnValue(new Promise(() => {}))
    const { unmount } = render(<ServerPermissionsPanel api={api} />)
    const signal = api.get.mock.calls[0][0] as AbortSignal
    unmount()
    expect(signal.aborted).toBe(true)
  })
})
