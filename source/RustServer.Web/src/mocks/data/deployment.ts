import type {
  BaselineResponse, GetPluginsOperationResponse, OperationSyncResponse, SourcePreviewResponse,
  RuntimeDiffChangeResponse, TargetSourceRequest,
} from '../../shared/api/plugins-types'
import { installedPlugins } from './plugins'

type Files = Record<string, string>
type Repo = 'plugins' | 'configs'
type Branch = { files: Files; heads: Record<Repo, string> }
export const repos = ['plugins', 'configs'] as const
const script = 'oxide/plugins/TradeReceipts.cs'
const config = 'oxide/config/TradeReceipts.json'
const legacy = 'oxide/config/OldReceipts.json'
const sampleScript = 'oxide/plugins/MockRuntimeSample.cs'
const sampleConfig = 'oxide/config/MockRuntimeSample.json'
const scriptText = (version: string) => `[Info("Trade Receipts", "Harbor Studio", "${version}")]\nclass TradeReceipts : RustPlugin { }\n`
const settings = (days: number) => JSON.stringify({ retentionDays: days, currency: 'scrap' }, null, 2)
const initialFiles: Files = { [script]: scriptText('1.2.0'), [config]: settings(7), [legacy]: '{}' }
const heads = (n: number) => ({ plugins: (2*n).toString(16).padEnd(40, 'a'), configs: (2*n+1).toString(16).padEnd(40, 'b') })
const versions = ['2.1.0', '2.0.0']
const branches: Record<string, Branch> = {
  develop: { files: { ...initialFiles }, heads: heads(3) },
  'release/2.1.0': { files: { [script]: scriptText('1.3.0'), [config]: settings(30) }, heads: heads(2) },
  'release/2.0.0': { files: { [script]: scriptText('1.1.0'), [config]: settings(3) }, heads: heads(1) },
}
const now = () => new Date().toISOString()
let environment = 'staging'
let branch = 'develop'
let baseline: BaselineResponse = { environment, source: 'development', release: null,
  pluginsCommit: branches.develop.heads.plugins, configsCommit: branches.develop.heads.configs, appliedAt: now() }
let baseFiles = { ...initialFiles }
let files: Files = { [script]: scriptText('1.2.1'), [config]: settings(14), 'oxide/config/AuctionBell.json': '{"announce":true}' }
let local = { ...branches.develop.heads }
let lastFetchAt = baseline.appliedAt
let nextRemoteRevision = true
const tradeReceipts = { ...installedPlugins.find(p => p.path === script)! }
const history: GetPluginsOperationResponse[] = []
export class DeploymentError extends Error {
  readonly status: number
  readonly code: string
  constructor(status: number, code: string, message: string) {
    super(message)
    this.status = status
    this.code = code
  }
}
function reject(status: number, code: string, message: string): never { throw new DeploymentError(status, code, message) }
function changes(from: Files, to: Files): RuntimeDiffChangeResponse[] {
  return [...new Set([...Object.keys(from), ...Object.keys(to)])].sort()
    .filter(path => from[path] !== to[path]).map(path => ({
      path, repository: path.startsWith('oxide/plugins/') ? 'plugins' : 'configs',
      change: !(path in from) ? 'added' : !(path in to) ? 'deleted' : 'modified',
    }))
}
function counts(rows: RuntimeDiffChangeResponse[]) {
  const count = (kind: string) => rows.filter(r => r.change === kind).length
  return { added: count('added'), modified: count('modified'), deleted: count('deleted') }
}
function git(repo: Repo) {
  const remoteHead = branches[branch].heads[repo]
  return { configured: true, localBranch: branch, remoteBranch: 'origin/' + branch, localHead: local[repo],
    remoteHead, workspace: 'clean', relation: local[repo] === remoteHead ? 'equal' : 'behind', diagnostic: null }
}
function report(type: string, steps: string[], previousBaseline = baseline, rows: RuntimeDiffChangeResponse[] = [], sync: OperationSyncResponse | null = null) {
  const operationId = crypto.randomUUID()
  const at = now()
  history.unshift(structuredClone({ operationId, type, startedAt: at, completedAt: at, status: 'succeeded',
    currentPhase: 'completed', source: { type: baseline.source, release: baseline.release },
    steps: steps.map(name => ({ name, status: 'completed' })), failure: null,
    rollback: { status: 'notAttempted', message: null }, counts: counts(rows), changes: rows, sync,
    previousBaseline, finalBaseline: baseline, finalGitState: repos.map(repository => ({
      repository, branch, head: local[repository], relation: git(repository).relation, diagnostic: null,
    })) }))
  return { operationId }
}
function fetchRefs(simulateIncomingCommit = false) {
  lastFetchAt = now()
  if (simulateIncomingCommit && nextRemoteRevision) {
    // One upstream configuration commit arrives during the demo.
    branches.develop.files[config] = settings(21)
    branches.develop.heads.configs = heads(4).configs
    nextRemoteRevision = false
  }
}
function target(request: TargetSourceRequest) {
  if (request.source === 'development' && !request.release) {
    if (environment === 'production') reject(409, 'SourceNotAllowed', 'Production requires a release.')
    return 'develop'
  }
  if (request.source !== 'release' || !request.release) reject(400, 'InvalidSource', 'Choose a source.')
  if (!versions.includes(request.release)) reject(409, 'TargetSourceUnavailable', 'Release is unavailable.')
  return 'release/' + request.release
}
function reflectRuntime() {
  for (const template of [tradeReceipts, { name: 'MockRuntimeSample', path: sampleScript, state: 'enabled', installedVersion: '1.0.0' }]) {
    const index = installedPlugins.findIndex(p => p.path === template.path)
    if (!(template.path in files)) {
      if (index !== -1) installedPlugins.splice(index, 1)
      continue
    }
    const plugin = index === -1 ? { ...template } : installedPlugins[index]
    plugin.installedVersion = files[template.path].match(/"([\d.]+)"\)\]/)?.[1] ?? null
    if (index === -1) installedPlugins.push(plugin)
  }
  installedPlugins.sort((a, b) => a.name.localeCompare(b.name, 'en'))
}
function generateRuntimeChanges() {
  files = { ...baseFiles }
  for (const path of Object.keys(baseFiles)) {
    const choice = Math.floor(Math.random() * 3)
    if (choice === 1) {
      files[path] = path.startsWith('oxide/plugins/')
        ? `${baseFiles[path]}\n// Mock runtime change ${Math.random()}\n`
        : JSON.stringify({ mockRuntimeChange: Math.random(), enabled: true }, null, 2)
    } else if (choice === 2) delete files[path]
  }
  for (const [path, content] of [
    [sampleScript, scriptText('1.0.0').replaceAll('TradeReceipts', 'MockRuntimeSample')],
    [sampleConfig, JSON.stringify({ enabled: true, intervalSeconds: 60 }, null, 2)],
  ]) {
    if (!(path in baseFiles) && Math.random() < 0.5) files[path] = content
  }
  reflectRuntime()
}
function copyPath(from: Files, to: Files, path: string) {
  if (path in from) to[path] = from[path]
  else delete to[path]
}
export const deployment = {
  environment: () => ({ environment, systemState: 'ready' }),
  baseline: () => ({ status: 'ready', baseline }),
  git: () => ({ gitStatus: 'ready', plugins: git('plugins'), configs: git('configs'), lastFetchAt }),
  releases: () => ({ releases: versions.map(version => {
    const name = 'release/' + version
    const head = branches[name].heads
    return { version, branch: name, status: 'complete', current: baseline.release === version,
      matchesBaseline: baseline.release === version ? baseline.pluginsCommit === head.plugins && baseline.configsCommit === head.configs : null,
      pluginsHead: head.plugins, configsHead: head.configs }
  }) }),
  setEnvironment(value: string) {
    if (!['staging', 'production'].includes(value)) reject(400, 'InvalidEnvironment', 'Unknown environment.')
    environment = value
    return { environment }
  },
  fetch() { fetchRefs(true); return report('fetchGit', ['fetchPlugins', 'fetchConfigs']) },
  sync(repo: Repo) {
    if (!repos.includes(repo)) reject(400, 'InvalidRepository', 'Choose a repository.')
    fetchRefs()
    const initialRelation = git(repo).relation
    local[repo] = branches[branch].heads[repo]
    return report('gitSync', ['fetch', 'synchronize'], baseline, [], { repository: repo, initialRelation,
      behavior: initialRelation === 'behind' ? 'fastForward' : 'none', manualInterventionRequired: false })
  },
  diff: () => ({ status: 'ready', changes: changes(baseFiles, files) }),
  refreshDiff() { generateRuntimeChanges(); return deployment.diff() },
  content(repository: string | null, path: string | null) {
    const row = changes(baseFiles, files).find(r => r.repository === repository && r.path === path)
    if (!row) reject(404, 'RuntimeDiffEntryNotFound', 'This file has no current diff.')
    const side = (snapshot: Files) => ({ kind: row.path in snapshot ? 'text' : 'missing', text: snapshot[row.path] ?? null })
    return { status: 'ready', content: { ...row, baseline: side(baseFiles), runtime: side(files) } }
  },
  preview(request: TargetSourceRequest): SourcePreviewResponse {
    const dest = branches[target(request)]
    const rows = changes(files, dest.files)
    return { environment, currentSource: { type: baseline.source, release: baseline.release }, currentSourceDiagnostic: null,
      baseline, targetSource: { type: request.source!, release: request.release ?? null },
      targetGit: { pluginsHead: dest.heads.plugins, configsHead: dest.heads.configs }, changes: rows, counts: counts(rows) }
  },
  apply(request: TargetSourceRequest) {
    const name = target(request)
    fetchRefs()
    const dest = branches[name]
    const rows = changes(files, dest.files)
    const previous = baseline
    branch = name
    local = { ...dest.heads }
    baseline = { environment, source: request.source!, release: request.release ?? null, pluginsCommit: local.plugins,
      configsCommit: local.configs, appliedAt: now() }
    baseFiles = { ...dest.files }
    files = { ...baseFiles }
    reflectRuntime()
    return report('applySource', ['fetchPlugins', 'fetchConfigs', 'applyRuntime'], previous, rows)
  },
  edit(commit: boolean, selection: {repository: string; path: string}[] | null, message?: string) {
    if (commit && environment !== 'staging') reject(409, 'CommitNotAllowedInProduction', 'Commit requires Staging.')
    if (commit && !message?.trim()) reject(400, 'InvalidCommitMessage', 'Enter a commit message.')
    const diff = changes(baseFiles, files)
    const rows = selection === null ? diff : diff.filter(row => selection.some(s => s.repository === row.repository && s.path === row.path))
    if ((selection !== null && (!rows.length || rows.length !== selection.length)) || (commit && !selection))
      reject(400, 'InvalidRuntimeSelection', 'Select current runtime changes.')
    const previous = baseline
    if (commit) {
      fetchRefs()
      const affected = repos.filter(repo => rows.some(r => r.repository === repo))
      for (const repo of affected) {
        const sha = repo === 'plugins' ? baseline.pluginsCommit : baseline.configsCommit
        if (branches[branch].heads[repo] !== sha) reject(409, 'GitSourceChangedSinceBaseline', 'Source advanced. Preview and apply it first.')
      }
      for (const row of rows) {
        copyPath(files, baseFiles, row.path)
        copyPath(files, branches[branch].files, row.path)
      }
      for (const repo of affected) {
        const head = crypto.randomUUID().replaceAll('-', '').padEnd(40, '0')
        local[repo] = branches[branch].heads[repo] = head
        baseline = { ...baseline, [repo === 'plugins' ? 'pluginsCommit' : 'configsCommit']: head, appliedAt: now() }
      }
    } else {
      for (const row of rows) copyPath(baseFiles, files, row.path)
      reflectRuntime()
    }
    return report(commit ? 'commitRuntime' : 'revertRuntime', commit ? ['commit', 'push', 'saveBaseline'] : ['restoreRuntime'], previous, rows)
  },
  history(limit: number, cursor: string | null) {
    const start = cursor ? history.findIndex(r => r.operationId === cursor) + 1 : 0
    if ((cursor && !start) || !Number.isInteger(limit) || limit < 1 || limit > 200) reject(400, 'InvalidOperationHistoryQuery', 'Invalid page.')
    const rows = history.slice(start, start + limit)
    return { items: rows.map(({ operationId, type, status, startedAt, completedAt, changes }) =>
      ({ operationId, type, status, startedAt, completedAt, changedFiles: changes.length })),
      nextCursor: start + rows.length < history.length ? rows.at(-1)!.operationId : null }
  },
  operation(id: string) {
    return history.find(r => r.operationId === id) ?? reject(404, 'OperationNotFound', 'Unknown operation.')
  },
  recordToggle: () => report('setPluginState', ['setPluginState']).operationId,
}
report('fetchGit', ['fetchPlugins', 'fetchConfigs'])
