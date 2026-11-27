import { afterEach, describe, expect, it, vi } from 'vitest'

import { getInstalledRuntimePlugins, setRuntimePluginEnabled } from './plugins-client'
import { HttpError } from './request-json'

afterEach(() => vi.unstubAllGlobals())

describe('Installed Runtime plugin client', () => {
  it('reads only the published Runtime plugin list endpoint', async () => {
    const signal = new AbortController().signal
    const payload = { plugins: [{ name: 'ZoneManager', path: 'oxide/plugins/ZoneManager.cs', state: 'enabled', installedVersion: '3.1.14' }] }
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true, json: async () => payload,
    })
    vi.stubGlobal('fetch', fetchMock)

    expect(await getInstalledRuntimePlugins(signal)).toEqual(payload)
    expect(fetchMock).toHaveBeenCalledWith('/plugins-api/api/runtime/plugins', {
      method: 'GET', signal,
    })
  })

  it('sends logical .cs path and boolean Enabled in the published PUT', async () => {
    const signal = new AbortController().signal
    const payload = { path: 'oxide/plugins/ZoneManager.cs', state: 'disabled', rcon: 'commandSent', operationId: null }
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true, json: async () => payload,
    })
    vi.stubGlobal('fetch', fetchMock)

    expect(await setRuntimePluginEnabled({ path: payload.path, enabled: false }, signal)).toEqual(payload)
    expect(fetchMock).toHaveBeenCalledWith('/plugins-api/api/runtime/plugins/state', {
      method: 'PUT', signal,
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ path: payload.path, enabled: false }),
    })
  })

  it('preserves error details for partial HTTP 502 failures', async () => {
    const body = {
      code: 'RconLoadFailed', message: 'Load failed',
      details: { path: 'oxide/plugins/ZoneManager.cs', state: 'enabled', rcon: 'failed', operationId: 'id-1', compensationSucceeded: null },
    }
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(body), {
      status: 502, headers: { 'Content-Type': 'application/json' },
    })))

    try {
      await setRuntimePluginEnabled({ path: 'oxide/plugins/ZoneManager.cs', enabled: true })
      throw new Error('Expected a failed request')
    } catch (error: unknown) {
      expect(error).toBeInstanceOf(HttpError)
      expect((error as HttpError).status).toBe(502)
      expect((error as HttpError).responseBody).toEqual(body)
    }
  })
})
