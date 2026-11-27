import { afterEach, expect, it, vi } from 'vitest'
import { applyServerPermissions, getServerPermissions } from './control-client'
import { HttpError } from './request-json'

afterEach(() => vi.unstubAllGlobals())

it('uses only Control and posts exactly the reviewed previewVersion', async () => {
  const preview = { status: 'inSync', desiredCount: 0, currentCount: 0, entries: [], issues: [] }
  const result = { added: 1, removed: 2, updated: 3, unchanged: 4 }
  const fetch = vi.fn().mockResolvedValueOnce(Response.json(preview)).mockResolvedValueOnce(Response.json(result))
  vi.stubGlobal('fetch', fetch)
  const signal = new AbortController().signal
  await expect(getServerPermissions(signal)).resolves.toEqual(preview)
  await expect(applyServerPermissions({ previewVersion: 'v1:exact-token' }, signal)).resolves.toEqual(result)
  expect(fetch).toHaveBeenNthCalledWith(1, '/control-api/api/server/permissions', { method: 'GET', signal })
  expect(fetch).toHaveBeenNthCalledWith(2, '/control-api/api/server/permissions/apply', {
    method: 'POST', signal, headers: { 'Content-Type': 'application/json' }, body: '{"previewVersion":"v1:exact-token"}',
  })
})

it('preserves the backend ProblemDetails code and detail', async () => {
  const problem = { status: 409, code: 'permissionsPreviewStale', detail: 'Read the latest preview.' }
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(Response.json(problem, { status: 409 })))
  await expect(applyServerPermissions({ previewVersion: 'v1:old' })).rejects.toMatchObject({
    name: 'HttpError', status: 409, problemDetails: problem,
  } satisfies Partial<HttpError>)
})
