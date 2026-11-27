import { Fragment, useState, type PropsWithChildren } from 'react'
import { NavLink, Outlet, useLocation } from 'react-router-dom'

import { ControlPlaneProvider } from '../../features/control-plane/ControlPlaneProvider'
import styles from './AppLayout.module.css'

const navigationItems = [
  { icon: '▦', label: 'Overview', to: '/' },
  { icon: '▣', label: 'Server', to: '/server' },
  { icon: '◈', label: 'World', to: '/world' },
] as const

const serverPages = [
  { label: 'Configuration', to: '/server/configuration' },
  { label: 'Runtime', to: '/server/runtime' },
  { label: 'Operations', to: '/server/operations' },
] as const

const pluginPages = [
  { label: 'Installed', to: '/plugins/installed', end: true },
  { label: 'Deployment', to: '/plugins', end: true },
  { label: 'Catalog', to: '/plugins/catalog', end: false },
] as const

/** Visual application shell, kept separate from route and data composition. */
export function AppLayoutFrame({ children }: PropsWithChildren) {
  const [logoUnavailable, setLogoUnavailable] = useState(false)
  const [pluginsExpanded, setPluginsExpanded] = useState(true)
  const [serverExpanded, setServerExpanded] = useState(true)
  const location = useLocation()
  const serverActive = location.pathname === '/server' ||
    location.pathname.startsWith('/server/')
  const pluginsActive = location.pathname === '/plugins' ||
    location.pathname.startsWith('/plugins/')

  return (
    <div className={styles.application}>
      <header className={styles.header}>
        <div className={styles.logoSlot}>
          <span className={styles.logoTile}>
            {logoUnavailable ? (
              <span aria-label="Rust game logo unavailable" role="img">R</span>
            ) : (
              <img
                alt="Rust game logo"
                className={styles.logoImage}
                height={34}
                onError={() => setLogoUnavailable(true)}
                src="https://rust.facepunch.com/favicon.ico"
                width={34}
              />
            )}
          </span>
        </div>
        <p className={styles.productIdentity}>RUSTSERVER</p>
        <span className={styles.productContext}>/ Control Panel</span>
      </header>

      <div className={styles.body}>
        <aside className={styles.sidebar}>
          <nav aria-label="Primary navigation" className={styles.navigation}>
            <p className={styles.navigationLabel}>Platform</p>
            {navigationItems.map(item => (
              item.label === 'Server' ? (
                <Fragment key={item.to}>
                  <button
                    aria-controls="server-sidebar-pages"
                    aria-expanded={serverExpanded}
                    className={[
                      styles.navigationLink,
                      styles.navigationGroupButton,
                      serverActive ? styles.navigationGroupActive : '',
                    ].filter(Boolean).join(' ')}
                    onClick={() => setServerExpanded(value => !value)}
                    type="button"
                  >
                    <span aria-hidden="true" className={styles.navigationIcon}>{item.icon}</span>
                    Server
                    <span aria-hidden="true" className={styles.expandIcon}>{serverExpanded ? '▾' : '▸'}</span>
                  </button>
                  {serverExpanded && (
                    <div className={styles.subPages} id="server-sidebar-pages">
                      {serverPages.map(page => (
                        <NavLink
                          className={({ isActive }) =>
                            isActive
                              ? [styles.subPage, styles.subPageActive].join(' ')
                              : styles.subPage
                          }
                          key={page.to}
                          to={page.to}
                        >
                          {page.label}
                        </NavLink>
                      ))}
                    </div>
                  )}
                </Fragment>
              ) : (
                <NavLink
                  className={({ isActive }) =>
                    isActive
                      ? [styles.navigationLink, styles.navigationLinkActive].join(' ')
                      : styles.navigationLink
                  }
                  end
                  key={item.to}
                  to={item.to}
                >
                  <span aria-hidden="true" className={styles.navigationIcon}>{item.icon}</span>
                  {item.label}
                </NavLink>
              )
            ))}
            <button
              aria-controls="plugins-sidebar-pages"
              aria-expanded={pluginsExpanded}
              className={[
                styles.navigationLink,
                styles.navigationGroupButton,
                pluginsActive ? styles.navigationGroupActive : '',
              ].filter(Boolean).join(' ')}
              onClick={() => setPluginsExpanded(value => !value)}
              type="button"
            >
              <span aria-hidden="true" className={styles.navigationIcon}>⬡</span>
              Plugins
              <span aria-hidden="true" className={styles.expandIcon}>{pluginsExpanded ? '▾' : '▸'}</span>
            </button>
            {pluginsExpanded && (
              <div className={styles.subPages} id="plugins-sidebar-pages">
                {pluginPages.map(item => (
                  <NavLink
                    className={({ isActive }) =>
                      isActive
                        ? [styles.subPage, styles.subPageActive].join(' ')
                        : styles.subPage
                    }
                    end={item.end}
                    key={item.to}
                    to={item.to}
                  >
                    {item.label}
                  </NavLink>
                ))}
              </div>
            )}
          </nav>
        </aside>

        <main className={styles.mainContent}>{children}</main>
      </div>
    </div>
  )
}

export function AppLayout() {
  return (
    <AppLayoutFrame>
      <ControlPlaneProvider>
        <Outlet />
      </ControlPlaneProvider>
    </AppLayoutFrame>
  )
}
