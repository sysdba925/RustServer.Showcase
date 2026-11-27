import type {
  ActionAvailability,
  LifecycleAction,
} from '../../control-plane/model'
import styles from '../ServerPage.module.css'
import { NetworkAccessPanel } from './NetworkAccessPanel'

interface ServerLifecycleBarProps {
  actionAvailability: ActionAvailability
  mutationsBlocked: boolean
  pendingLifecycleAction: LifecycleAction | null
  onStart: () => void
  onStop: () => void
  onRestart: () => void
}

const workingText: Record<LifecycleAction, string> = {
  start: 'Starting...',
  stop: 'Stopping...',
  restart: 'Restarting...',
}

export function ServerLifecycleBar({
  actionAvailability,
  mutationsBlocked,
  pendingLifecycleAction,
  onStart,
  onStop,
  onRestart,
}: ServerLifecycleBarProps) {
  const actions = [
    { action: 'start' as const, label: 'Start', enabled: actionAvailability.start, run: onStart },
    { action: 'stop' as const, label: 'Stop', enabled: actionAvailability.stop, run: onStop },
    { action: 'restart' as const, label: 'Restart', enabled: actionAvailability.restart, run: onRestart },
  ]

  return (
    <section aria-label="Lifecycle controls" className={styles.commandBar}>
      <div className={styles.lifecycleButtons}>
        {actions.map(({ action, label, enabled, run }) => {
          const working = pendingLifecycleAction === action
          return (
            <button
              aria-busy={working}
              className={`${styles.lifecycleButton} ${styles[action]} ${working ? styles.working : ''}`}
              disabled={mutationsBlocked || !enabled}
              key={action}
              onClick={run}
              type="button"
            >
              {working ? (
                <span aria-hidden="true" className={styles.spinner} />
              ) : (
                <svg aria-hidden="true" className={styles.lifecycleIcon} viewBox="0 0 20 20">
                  {action === 'start' ? (
                    <path d="M4 2.5 17 10 4 17.5Z" fill="currentColor" />
                  ) : action === 'stop' ? (
                    <rect x="3" y="3" width="14" height="14" fill="currentColor" />
                  ) : (
                    <path d="M16 7V3m0 4h-4m4 0a7 7 0 1 0 1 6" fill="none" stroke="currentColor" strokeLinecap="round" strokeLinejoin="round" strokeWidth="2" />
                  )}
                </svg>
              )}
              {working ? workingText[action] : label}
            </button>
          )
        })}
      </div>
      <NetworkAccessPanel />
    </section>
  )
}
