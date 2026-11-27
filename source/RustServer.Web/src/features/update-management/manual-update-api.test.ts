import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  applyManualOxide, applyManualRust, checkManualUpdateSource, discardManualPreparation, getManualOxideVersions,
  getManualServerStatus, getManualUpdateOperation, getManualUpdateState,
  prepareManualRust, publishManualRelease,
} from './manual-update-api'

afterEach(() => vi.unstubAllGlobals())

describe('Manual Update Control HTTP contract', () => {
  it('reads durable workflow and operation through their published GET endpoints', async () => {
    const fetch = vi.fn().mockResolvedValue({
      ok: true, status: 200, json: async () => ({ workflowId: 'saved' }),
    })
    vi.stubGlobal('fetch', fetch)
    await getManualUpdateState()
    await getManualUpdateOperation('operation-id')
    expect(fetch).toHaveBeenNthCalledWith(1, expect.stringMatching(/\/api\/releases\/management\/state$/),
      expect.objectContaining({ method: 'GET' }))
    expect(fetch).toHaveBeenNthCalledWith(2, expect.stringMatching(/\/api\/operations\/operation-id$/),
      expect.objectContaining({ method: 'GET' }))
  })

  it('queues only CheckSource with the empty OpenAPI request body', async () => {
    const fetch = vi.fn().mockResolvedValue({
      ok: true, status: 202, json: async () => ({ operationId: 'op', workflowId: 'wf' }),
    })
    vi.stubGlobal('fetch', fetch)
    expect(await checkManualUpdateSource()).toEqual({ operationId: 'op', workflowId: 'wf' })
    expect(fetch).toHaveBeenCalledWith(expect.stringMatching(/\/api\/releases\/management\/source\/check$/),
      expect.objectContaining({
        method: 'POST',
        body: '{}',
        headers: { 'Content-Type': 'application/json' },
      }))
  })
  it.each(['steamCMD', 'keepCurrent'] as const)(
    'submits the exact %s preparation mode',
    async mode => {
      const fetch = vi.fn().mockResolvedValue({
        ok: true, status: 202, json: async () => ({ operationId: 'op', workflowId: 'wf' }),
      })
      vi.stubGlobal('fetch', fetch)
      expect(await prepareManualRust(mode)).toEqual({ operationId: 'op', workflowId: 'wf' })
      expect(fetch).toHaveBeenCalledWith(
        expect.stringMatching(/\/api\/releases\/management\/rust\/prepare$/),
        expect.objectContaining({
          method: 'POST',
          body: JSON.stringify({ mode }),
          headers: { 'Content-Type': 'application/json' },
        }),
      )
    },
  )

  it('submits Apply Rust with an empty JSON request body and reads stopped status separately', async () => {
    const fetch = vi.fn().mockResolvedValue({
      ok: true, status: 202, json: async () => ({ isRunning: false, isReady: false }),
    })
    vi.stubGlobal('fetch', fetch)
    await getManualServerStatus()
    await applyManualRust()
    expect(fetch).toHaveBeenNthCalledWith(1, expect.stringMatching(/\/api\/server\/status$/),
      expect.objectContaining({ method: 'GET' }))
    expect(fetch).toHaveBeenNthCalledWith(2,
      expect.stringMatching(/\/api\/releases\/management\/rust\/apply$/),
      expect.objectContaining({
        method: 'POST',
        body: '{}',
        headers: { 'Content-Type': 'application/json' },
      }))
  })

  it('loads Oxide versions only through the explicit GET request', async () => {
    const versions = [{ tagName: '2.0.7840', linuxArchiveAvailable: true }]
    const fetch = vi.fn().mockResolvedValue({
      ok: true, status: 200, json: async () => versions,
    })
    vi.stubGlobal('fetch', fetch)
    expect(await getManualOxideVersions()).toEqual(versions)
    expect(fetch).toHaveBeenCalledWith(
      expect.stringMatching(/\/api\/releases\/management\/oxide\/versions$/),
      expect.objectContaining({ method: 'GET' }),
    )
  })

  it('applies the exact selected tagName and publishes with an empty request', async () => {
    const fetch = vi.fn().mockResolvedValue({
      ok: true, status: 202, json: async () => ({ operationId: 'op', workflowId: 'wf' }),
    })
    vi.stubGlobal('fetch', fetch)
    await applyManualOxide('2.0.7840+release')
    await publishManualRelease()
    expect(fetch).toHaveBeenNthCalledWith(1,
      expect.stringMatching(/\/api\/releases\/management\/oxide\/apply$/),
      expect.objectContaining({
        method: 'POST',
        body: JSON.stringify({ oxideVersionId: '2.0.7840+release' }),
        headers: { 'Content-Type': 'application/json' },
      }),
    )
    expect(fetch).toHaveBeenNthCalledWith(2,
      expect.stringMatching(/\/api\/releases\/management\/publish$/),
      expect.objectContaining({
        method: 'POST', body: '{}', headers: { 'Content-Type': 'application/json' },
      }),
    )
  })

  it('discards Manual preparation via a bodyless POST and uses the returned workflow', async () => {
    const replacement = { workflowId: 'new-workflow', status: 'Idle', currentStage: 'Source',
      completedStages: [], operationHistory: [], drafts: {}, stageResults: {} }
    const fetch = vi.fn().mockResolvedValue({
      ok: true, status: 200, json: async () => replacement,
    })
    vi.stubGlobal('fetch', fetch)
    expect(await discardManualPreparation()).toEqual(replacement)
    expect(fetch).toHaveBeenCalledWith(
      expect.stringMatching(/\/api\/releases\/management\/discard$/),
      expect.objectContaining({ method: 'POST' }),
    )
    expect(fetch.mock.calls[0][1]).not.toHaveProperty('body')
  })

})
