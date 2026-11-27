import type { PluginDetailsDto, SiteDto, TagDto } from '../../shared/api/plugin-catalog-types'

const collections = [
  { folder: 'Economy', entries: [
    ["Market Ledger","Tracks vending turnover by settlement."],
    ["Trade Receipts","Sends a receipt after each player trade."],
    ["Scrap Exchange","Lists exchange rates at staffed outposts."],
    ["Auction Bell","Announces the final minute of an auction."],
    ["Vendor Routes","Maps travelling merchants and their next stops."],
    ["Rental Desk","Manages time-limited access to rented stalls."],
    ["Bounty Board","Publishes player-funded contracts."],
    ["Price History","Plots recent shop prices by item."],
    ["Stock Watch","Flags vending machines with empty shelves."],
    ["Delivery Crates","Assigns parcels to courier runs."],
    ["Fishing Orders","Posts rotating catch requests at the docks."],
    ["Payment Notes","Labels transfers in the server ledger."],
  ] },
  { folder: 'Building', entries: [
    ["Cupboard Ledger","Shows upkeep costs per building."],
    ["Door Schedule","Opens shared doors during visiting hours."],
    ["Power Budget","Compares circuit demand against battery capacity."],
    ["Pipe Inspector","Finds disconnected industrial pipes."],
    ["Paint Locker","Stores sign palettes for builders."],
    ["Lift Stops","Names floors in player-built towers."],
    ["Garden Grid","Previews planter layouts and water usage."],
    ["Wire Labels","Adds readable names to circuit branches."],
    ["Gate Intercom","Sends a visitor message to base occupants."],
    ["Base Survey","Measures foundations inside cupboard range."],
    ["Quarry Meter","Reports fuel usage across mining quarries."],
    ["Workshop Queue","Displays craft orders on a shared workbench."],
  ] },
  { folder: 'Events', entries: [
    ["Harbor Rally","Times boat races around harbour buoys."],
    ["Lantern Hunt","Hides collectible lanterns after sunset."],
    ["Cargo Signals","Broadcasts scheduled cargo ship arrivals."],
    ["Arena Draft","Balances entrants across arena teams."],
    ["Convoy Dispatch","Schedules escorted supply deliveries."],
    ["Puzzle Relay","Chains monument puzzle checkpoints."],
    ["Salvage Derby","Scores recovered items in a timed dive."],
    ["Crate Beacon","Marks public event rewards until collected."],
    ["Snow Trials","Tracks checkpoint times on alpine courses."],
    ["Night Patrol","Creates rotating night watch assignments."],
    ["Festival Tokens","Awards tokens for community challenges."],
    ["Finish Line","Records personal bests on marked courses."],
  ] },
  { folder: 'Community', entries: [
    ["Campfire Chat","Limits nearby chat to a campfire circle."],
    ["Welcome Book","Shows new arrivals a server handbook."],
    ["Clan Calendar","Schedules shared clan activities."],
    ["Mail Pouch","Stores offline messages for returning players."],
    ["Radio Channels","Names team radio frequencies."],
    ["Village Noticeboard","Pins short messages at settlements."],
    ["Mentor Queue","Pairs first-time players with volunteers."],
    ["Language Rooms","Routes optional chat into language channels."],
    ["Quiet Hours","Mutes routine announcements overnight."],
    ["Trust List","Shows a player's shared access grants."],
    ["Map Postcards","Shares landmarks with a short note."],
    ["Help Desk","Tracks unanswered player questions."],
  ] },
  { folder: 'World', entries: [
    ["Tide Almanac","Lists coastal fishing windows."],
    ["Weather Station","Reports local rain and wind."],
    ["Monument Atlas","Indexes landmarks by map grid."],
    ["Trail Markers","Saves waypoints along hiking paths."],
    ["Spawn Survey","Highlights congested spawn beaches."],
    ["Cave Compass","Names junctions in explored caves."],
    ["Road Repairs","Marks damaged roadside props."],
    ["River Gauge","Records conditions at river crossings."],
    ["Biome Notes","Attaches field observations to biomes."],
    ["Ore Census","Counts sampled ore nodes by grid."],
    ["Wildlife Tracks","Logs recent animal sightings."],
    ["Wipe Almanac","Displays the community wipe timetable."],
  ] },
  { folder: 'Administration', entries: [
    ["Shift Journal","Collects moderation handover notes."],
    ["Report Inbox","Groups incoming reports by incident."],
    ["Spectator Log","Records staff observation sessions."],
    ["Incident Clock","Shows elapsed time on open incidents."],
    ["Queue Monitor","Summarizes peak join queue lengths."],
    ["Role Review","Lists groups due for access review."],
    ["Rule Cards","Shows contextual reminders to players."],
    ["Appeal Desk","Sorts requests for a second review."],
    ["Session Notes","Attaches staff notes to a play session."],
    ["Audit Shelf","Indexes recent administrative actions."],
    ["Cleanup Preview","Counts abandoned items before cleanup."],
    ["Restart Notice","Schedules countdown reminders."],
  ] },
  { folder: 'Survival', entries: [
    ["Seed Vault","Catalogs viable crop genetics."],
    ["Fuel Gauge","Estimates remaining furnace burn time."],
    ["Dive Planner","Estimates oxygen for diving routes."],
    ["Caravan Packs","Lists supplies for group expeditions."],
    ["Pantry Labels","Labels stored food by recipe."],
    ["Cold Front","Warns travellers of cold exposure."],
    ["Repair Bench Notes","Lists materials for pending repairs."],
    ["Boat Moorings","Names mooring spots along the coast."],
    ["Flight Log","Records minicopter sorties and fuel stops."],
    ["Medic Satchel","Tracks field hospital supply levels."],
    ["Furnace Batches","Plans ore splits for smelting runs."],
    ["Water Rations","Calculates water for farm shifts."],
  ] },
]

function id(series: number, index: number) {
  return `a000000${series}-0000-4000-8000-${String(index + 1).padStart(12, '0')}`
}

export const folders = collections.map(({ folder: name }, i) => ({ id: id(1, i), name }))
export const tags: TagDto[] = ['Community', 'Staff pick', 'Purchased', 'Watchlist', 'Experimental'].map((name, i) => ({
  id: id(2, i), name, color: ['#6688AD', '#B38E55', '#618B73', '#9C718C', '#897BC1'][i],
}))
export const sites: SiteDto[] = ['Community Workshop', 'Field Notes', 'Northern Forge'].map((name, i) => ({
  id: id(3, i), name, baseUrl: `https://example.org/${['workshop', 'notes', 'forge'][i]}`,
}))
const authors = ['Copper Finch', 'Harbor Studio', 'Juniper Labs', 'Rowan Vale', 'North Pier', 'Ember Works']

export const catalog: PluginDetailsDto[] = collections.flatMap(({ entries }, group) =>
  entries.map(([name, description], slot) => {
    const i = group * 12 + slot
    const slug = name.toLowerCase().replaceAll(' ', '-')
    const site = sites[(group + slot) % sites.length]
    const day = `2026-10-${String(1 + i % 28).padStart(2, '0')}`
    return {
      id: id(4, i), name, slug, scriptName: name.replaceAll(' ', ''), description,
      shortDescription: description, author: authors[(group + slot) % authors.length],
      sourceDescription: `## ${name}\n\n${description}`,
      notes: slot % 3 === 0 ? 'Reviewed for the community server rotation.' : null,
      price: i % 4 === 0 ? 9.95 : null, currency: i % 4 === 0 ? 'USD' : null,
      folders: [folders[group]], tags: [tags[i % tags.length], tags[(i + 2) % tags.length]],
      currentKnownVersion: `${1 + group % 3}.${slot + 1}.2`,
      lastPublishedDate: day, lastCheckedDate: i % 9 === 0 ? '0001-01-01' : '2026-11-01',
      createdAt: '2026-08-01T12:00:00Z', updatedAt: day + 'T12:00:00Z',
      sources: [{ id: id(5, i), siteId: site.id, label: site.name, url: site.baseUrl + '/' + slug }],
      icon: null, iconMediaId: null, media: [],
    }
  }),
).sort((a, b) => a.name.localeCompare(b.name, 'en'))
