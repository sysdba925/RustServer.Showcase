import { afterEach, describe, expect, it, vi } from 'vitest'

import { resolvePluginCatalogScripts } from './plugin-catalog-client'

afterEach(() => vi.unstubAllGlobals())

describe('Catalog ScriptName resolution', () => {
  it('posts one read-only batch of script identities to the published endpoint', async () => {
    const signal = new AbortController().signal
    const matches = { ZoneManager: 'catalog-1' }
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      json: async () => ({ matches }),
    })
    vi.stubGlobal('fetch', fetchMock)

    expect(await resolvePluginCatalogScripts({ scriptNames: ['ZoneManager', 'Unknown'] }, signal))
      .toEqual({ matches })
    expect(fetchMock).toHaveBeenCalledWith('/plugin-catalog-api/api/plugins/resolve', {
      method: 'POST',
      signal,
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ scriptNames: ['ZoneManager', 'Unknown'] }),
    })
  })
})
