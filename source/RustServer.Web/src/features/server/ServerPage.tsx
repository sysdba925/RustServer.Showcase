import { Outlet } from 'react-router-dom'
import styles from './ServerPage.module.css'

/** Shared Server layout. All subpages consume the same authoritative ControlPlaneProvider. */
export function ServerPage() {
  return (
    <div className={styles.page}>
      <header className={styles.pageHeader}>
        <h1>Server</h1>
      </header>
      <Outlet />
    </div>
  )
}
