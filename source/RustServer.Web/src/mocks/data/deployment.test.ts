import { afterEach, describe, expect, it, vi } from 'vitest'
import { setupServer } from 'msw/node'

async function freshMock() {
  vi.resetModules()
  const [{ deployment }, { installedPlugins }] = await Promise.all([
    import('./deployment'), import('./plugins'),
  ])
  return { deployment, installedPlugins }
}

afterEach(() => vi.restoreAllMocks())

describe('mock runtime diff', () => {
  it('keeps a generated snapshot consistent across content, preview and selective revert', async () => {
    const { deployment, installedPlugins } = await freshMock()
    vi.spyOn(Math, 'random').mockReturnValue(0.4)
    const generated = deployment.refreshDiff()
    expect(generated.changes).toEqual(expect.arrayContaining([
      expect.objectContaining({ repository: 'plugins', change: 'modified' }),
      expect.objectContaining({ repository: 'plugins', change: 'added' }),
      expect.objectContaining({ repository: 'configs', change: 'modified' }),
      expect.objectContaining({ repository: 'configs', change: 'added' }),
    ]))
    expect(deployment.diff()).toEqual(generated)
    for (const row of generated.changes) {
      const { content } = deployment.content(row.repository, row.path)
      expect(content).toMatchObject(row)
      expect(content.runtime.kind).toBe('text')
      expect(content.baseline.kind).toBe(row.change === 'added' ? 'missing' : 'text')
      expect(content.runtime.text).not.toBe(content.baseline.text)
    }
    expect(installedPlugins.some(p => p.path === 'oxide/plugins/MockRuntimeSample.cs')).toBe(true)
    const preview = deployment.preview({ source: 'development', release: null })
    expect(preview.changes).toHaveLength(generated.changes.length)
    const selected = generated.changes[0]
    const operation = deployment.edit(false, [selected])
    expect(deployment.operation(operation.operationId).changes).toEqual([selected])
    expect(deployment.diff().changes).toEqual(generated.changes.slice(1))
    expect(() => deployment.content(selected.repository, selected.path)).toThrow()
  })

  it('generates deleted files and can generate an empty diff', async () => {
    const { deployment, installedPlugins } = await freshMock()
    const random = vi.spyOn(Math, 'random').mockReturnValue(0.99)
    const deleted = deployment.refreshDiff().changes
    expect(deleted).toEqual(expect.arrayContaining([
      expect.objectContaining({ repository: 'plugins', change: 'deleted' }),
      expect.objectContaining({ repository: 'configs', change: 'deleted' }),
    ]))
    for (const row of deleted) {
      expect(deployment.content(row.repository, row.path).content.runtime).toEqual({ kind: 'missing', text: null })
    }
    expect(installedPlugins.some(p => p.path === 'oxide/plugins/TradeReceipts.cs')).toBe(false)
    random.mockReturnValueOnce(0).mockReturnValueOnce(0).mockReturnValueOnce(0)
      .mockReturnValueOnce(0.99).mockReturnValueOnce(0.99)
    expect(deployment.refreshDiff().changes).toEqual([])
    expect(installedPlugins.some(p => p.path === 'oxide/plugins/TradeReceipts.cs')).toBe(true)
  })

  it('serves the generated snapshot through the existing HTTP handlers', async () => {
    vi.resetModules()
    const { deploymentHandlers } = await import('../handlers/deployment')
    const server = setupServer(...deploymentHandlers)
    server.listen({ onUnhandledRequest: 'error' })
    try {
      vi.spyOn(Math, 'random').mockReturnValue(0.4)
      const url = `${window.location.origin}/plugins-api/api/runtime/diff`
      const response = await fetch(url)
      const diff = await response.json()
      expect(response.status).toBe(200)
      expect(diff.changes.length).toBeGreaterThan(0)
      const row = diff.changes[0]
      const query = new URLSearchParams({ repository: row.repository, path: row.path })
      const content = await (await fetch(`${url}/content?${query}`)).json()
      expect(content.content).toMatchObject(row)
      expect(await (await fetch(`${url}/content?${query}`)).json()).toEqual(content)
      vi.mocked(Math.random).mockReturnValue(0.99)
      const next = await (await fetch(url)).json()
      expect(next).not.toEqual(diff)
    } finally {
      server.close()
    }
  })
})
