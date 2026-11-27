import type { RuntimePluginResponse } from '../../shared/api/plugins-types'

// Runtime owns the installed version and file state. Catalog joins these names through resolve.
const scripts = [
  ['MarketLedger', '1.1.2'],
  ['TradeReceipts', '1.2.1'],
  ['ScrapExchange', '1.3.2'],
  ['AuctionBell', '1.4.1'],
  ['VendorRoutes', '1.5.2'],
  ['CupboardLedger', '2.1.2'],
  ['DoorSchedule', '2.2.1'],
  ['PowerBudget', '2.3.2'],
  ['PipeInspector', '2.4.1'],
  ['PaintLocker', '2.5.2'],
  ['HarborRally', '3.1.2'],
  ['LanternHunt', '3.2.1'],
  ['CargoSignals', '3.3.2'],
  ['ArenaDraft', '3.4.1'],
  ['ConvoyDispatch', '3.5.2'],
  ['CampfireChat', '1.1.2'],
  ['WelcomeBook', '1.2.1'],
  ['ClanCalendar', '1.3.2'],
  ['MailPouch', '1.4.1'],
  ['RadioChannels', '1.5.2'],
  ['TideAlmanac', '2.1.2'],
  ['WeatherStation', '2.2.1'],
  ['MonumentAtlas', '2.3.2'],
  ['TrailMarkers', '2.4.1'],
  ['SpawnSurvey', '2.5.2'],
  ['ShiftJournal', '3.1.2'],
  ['ReportInbox', '3.2.1'],
  ['SpectatorLog', '3.3.2'],
  ['IncidentClock', '3.4.1'],
  ['QueueMonitor', '3.5.2'],
  ['SeedVault', '1.1.2'],
  ['FuelGauge', '1.2.1'],
  ['DivePlanner', '1.3.2'],
  ['CaravanPacks', '1.4.1'],
  ['PantryLabels', '1.5.2'],
]

export const installedPlugins: RuntimePluginResponse[] = scripts.map(([name, version], i) => {
  const state = i % 13 === 0 ? 'conflict' : i % 4 === 0 ? 'disabled' : 'enabled'
  return { name, path: `oxide/plugins/${name}.cs`, state,
    installedVersion: state === 'conflict' || i % 11 === 0 ? null : version }
}).sort((a, b) => a.name.localeCompare(b.name, 'en'))
