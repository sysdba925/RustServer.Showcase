import { http, HttpResponse } from 'msw'
import { setupWorker } from 'msw/browser'
import { controlHandlers } from './handlers/control'
import { versionsHandlers } from './handlers/versions'
import { installedHandlers } from './handlers/plugins'
import { pluginCatalogHandlers } from './handlers/plugin-catalog'
import { deploymentHandlers } from './handlers/deployment'

export function startMocks() {
  // Reject every remaining API request locally, including non-GET methods.
  const denyUnknownApi = http.all(
    /^https?:\/\/[^/]+\/(?:[^/?]+-api|api)(?:\/|\?|$)/,
    () => HttpResponse.error(),
  )
  return setupWorker(...controlHandlers, ...versionsHandlers, ...installedHandlers, ...pluginCatalogHandlers, ...deploymentHandlers, denyUnknownApi)
    .start({ onUnhandledRequest: 'bypass' })
}
