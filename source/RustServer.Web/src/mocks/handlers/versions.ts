import { http, HttpResponse } from 'msw'
import { rustVersionRunning, rustVersionStopped, oxideVersionCurrent, oxideVersionStopped } from '../../features/control-plane/fixtures/control-plane-scenarios'
import { runtime } from '../runtime'

export const versionsHandlers = [
  http.get('/versions-api/api/versions/rust', () =>
    HttpResponse.json(runtime.sessionId ? rustVersionRunning : rustVersionStopped)),
  http.get('/versions-api/api/versions/oxide', () =>
    HttpResponse.json(runtime.sessionId ? oxideVersionCurrent : oxideVersionStopped)),
]
