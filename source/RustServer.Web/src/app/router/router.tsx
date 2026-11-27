import { createBrowserRouter, Navigate } from 'react-router-dom'
import type { RouteObject } from 'react-router-dom'

import { OverviewPage } from '../../features/overview/OverviewPage'
import { CatalogPage } from '../../features/plugins/catalog/CatalogPage'
import { PluginDetailsPage } from '../../features/plugins/catalog/PluginDetailsPage'
import { PluginsPage } from '../../features/plugins/PluginsPage'
import { InstalledPluginsPage } from '../../features/plugins/installed/InstalledPluginsPage'
import { ServerPage } from '../../features/server/ServerPage'
import { ServerConfigurationPage } from '../../features/server/ServerConfigurationPage'
import { ServerOperationsPage } from '../../features/server/ServerOperationsPage'
import { ServerRuntimePage } from '../../features/server/ServerRuntimePage'
import { WorldPage } from '../../features/world/WorldPage'
import { AppLayout } from '../layout/AppLayout'
import { UpdateManagementPage } from '../../features/update-management/UpdateManagementPage'
import { NotFoundPage } from './NotFoundPage'

export const dashboardBasename = import.meta.env.MODE === 'demo' ? '/' : '/dashboard'

export const routes: RouteObject[] = [
  { path: '/server/update-management', element: <UpdateManagementPage /> },
  {
    path: '/',
    element: <AppLayout />,
    children: [
      {
        index: true,
        element: <OverviewPage />,
      },
      {
        path: 'server',
        element: <ServerPage />,
        children: [
          { index: true, element: <Navigate to="runtime" replace /> },
          { path: 'configuration', element: <ServerConfigurationPage /> },
          { path: 'runtime', element: <ServerRuntimePage /> },
          { path: 'operations', element: <ServerOperationsPage /> },
        ],
      },
      {
        path: 'world',
        element: <WorldPage />,
      },
      {
        path: 'plugins',
        element: <PluginsPage />,
      },
      {
        path: 'plugins/installed',
        element: <InstalledPluginsPage />,
      },
      {
        path: 'plugins/catalog',
        element: <CatalogPage />,
      },
      {
        path: 'plugins/catalog/:pluginId',
        element: <PluginDetailsPage />,
      },
      {
        path: '*',
        element: <NotFoundPage />,
      },
    ],
  },
]

export const router = createBrowserRouter(routes, { basename: dashboardBasename })
