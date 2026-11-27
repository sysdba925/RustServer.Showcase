import { environment } from '../../shared/config/environment'
import { getJson } from '../../shared/api/get-json'
import { postJsonWithBody } from '../../shared/api/post-json'
import { requestNoContent, fetchApi, HttpError } from '../../shared/api/request-json'

const url = (path: string) => environment.controlApiBaseUrl.replace(/\/+$/, '') + path

export interface ReleaseSummary { id: string; name: string }
export interface ReleaseArchive { fileName: string; sha256: string; sizeBytes: number }
export interface ReleasePackage { releaseId: string; rustBuildId: string; oxideVersion: string; rustArchive: ReleaseArchive; oxideArchive: ReleaseArchive }
export type ReleaseStage = 'selected' | 'downloaded' | 'extracted' | 'rustApplied' | 'oxideApplied' | 'verified' | 'completed'
export type ReleaseExecution = 'ready' | 'running' | 'failed'
export interface ReleaseSession { id: string; release: ReleasePackage; stage: ReleaseStage; execution: ReleaseExecution; error: string | null; requiresReconciliation: boolean }
export type ReleaseMode = 'normal' | 'advanced'
export type ApplyTaskStatus = 'pending' | 'running' | 'succeeded' | 'failed'
export interface ApplyAccepted { operationId: string; attemptId: string; status: string }
export interface ApplyTask { operationId: string; attemptId: string; releaseId: string; mode: ReleaseMode; selectFirst: boolean; replaceExisting: boolean; status: ApplyTaskStatus; createdAt: string; startedAt: string | null; finishedAt: string | null; error: string | null }

export const listReleases = (signal?: AbortSignal) => getJson<ReleaseSummary[]>(url('/api/releases'), signal)
export const getRelease = (id: string, signal?: AbortSignal) => getJson<ReleasePackage>(url('/api/releases/' + encodeURIComponent(id)), signal)
export async function getApplyState(signal?: AbortSignal): Promise<ReleaseSession | null> {
  const address = url('/api/releases/apply/state')
  const response = await fetchApi(address, { signal })
  if (response.status === 204) return null
  if (!response.ok) throw new HttpError({ method: 'GET', url: address, status: response.status, statusText: response.statusText })
  return await response.json() as ReleaseSession
}
export const getApplyTask = (id: string, signal?: AbortSignal) => getJson<ApplyTask>(url('/api/releases/apply/operations/' + encodeURIComponent(id)), signal)
export const queueApply = (id: string, mode: ReleaseMode, attemptId?: string, replaceExisting = false) =>
  postJsonWithBody<ApplyAccepted, { mode: ReleaseMode; attemptId?: string; replaceExisting: boolean }>(
    url('/api/releases/' + encodeURIComponent(id) + '/apply'),
    { mode, ...(attemptId ? { attemptId } : {}), replaceExisting },
  )
export const resetApply = () => requestNoContent('POST', url('/api/releases/apply/reset'))
