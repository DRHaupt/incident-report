// Opening hours worked out on the server (FieldMap.Core OpeningHours) as weekly periods in minutes from Monday
// 00:00; open or closed is decided here with this phone's clock, which is in the same time zone as the place.

const WEEK = 7 * 1440;
const DAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];

const minuteOfWeek = (d) => ((d.getDay() + 6) % 7) * 1440 + d.getHours() * 60 + d.getMinutes();

export function isOpen(hours, now = new Date()) {
  if (!hours) return null;
  if (hours.always) return true;
  const m = minuteOfWeek(now);
  return hours.week.some(([a, b]) => a <= m && m < b);
}

/** Minutes until it next opens or closes, or null when that never changes. */
function nextChange(hours, now) {
  if (hours.always || !hours.week.length) return null;
  const m = minuteOfWeek(now);
  const two = [...hours.week, ...hours.week.map(([a, b]) => [a + WEEK, b + WEEK])].sort((x, y) => x[0] - y[0]);
  const merged = [];
  for (const r of two) {
    const last = merged[merged.length - 1];
    if (last && r[0] <= last[1]) last[1] = Math.max(last[1], r[1]);
    else merged.push([...r]);
  }
  for (const [a, b] of merged) {
    if (a <= m && m < b) return b - m;
    if (a > m) return a - m;
  }
  return null;
}

const hhmm = (d) => `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`;

/** "Open 24/7", "Open now · closes 17:00", "Closed now · opens Mon 08:00" (same wording as Field Map on PCs). */
export function describe(hours, now = new Date()) {
  if (!hours) return '';
  if (hours.always) return 'Open 24/7';
  if (!hours.week.length) return 'Closed (listed as never open)';
  const open = isOpen(hours, now);
  const mins = nextChange(hours, now);
  if (mins == null) return open ? 'Open now' : 'Closed now';
  const at = new Date(now.getTime() + mins * 60000);
  const tomorrow = new Date(now); tomorrow.setDate(now.getDate() + 1);
  const when = mins <= 60 ? `in ${Math.max(1, Math.round(mins))} min`
    : at.toDateString() === now.toDateString() ? hhmm(at)
    : at.toDateString() === tomorrow.toDateString() ? `tomorrow ${hhmm(at)}`
    : `${DAYS[(at.getDay() + 6) % 7]} ${hhmm(at)}`;
  return open ? `Open now · closes ${when}` : `Closed now · opens ${when}`;
}
