/** Display only: Catalog API dates stay ISO YYYY-MM-DD, timestamps stay ISO instants. */
export function formatCatalogDate(value: string | null): string {
  if (!value) return '—'
  const parts = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value)
  return parts ? parts[3] + '.' + parts[2] + '.' + parts[1] : value
}

export function formatCatalogTimestamp(value: string | null): string {
  if (!value) return '—'
  const date = new Date(value)
  if (Number.isNaN(date.valueOf())) return value
  const fields = new Intl.DateTimeFormat('en-GB', {
    hour: '2-digit', minute: '2-digit', day: '2-digit', month: '2-digit', year: 'numeric',
    hourCycle: 'h23',
  }).formatToParts(date)
  const get = (key: Intl.DateTimeFormatPartTypes) => fields.find(part => part.type === key)?.value ?? ''
  return get('hour') + ':' + get('minute') + ' ' + get('day') + '.' + get('month') + '.' + get('year')
}
