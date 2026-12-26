// The Alerts page: everything happening around you in one list, nearest and most serious first.
// - Emergencies: team SOS and APRS stations reporting an emergency.
// - Live hazards fetched by the server: evacuation orders and alerts, weather warnings, wildfires, DriveBC /
//   Alberta 511 road events (the same data as the map's Live hazards layers).
// - APRS bulletins and announcements (BLN…, NWS…) from stations in the area.
// New evacuation orders, serious weather warnings and bulletins inside your distance buzz and show a notice while
// Field Toolkit is open.

import { app, save, focus, select } from './app.js';
import * as C from './coords.js';
import { getJson } from './api.js';
import { h, add, set, note, heading, toast, segmented, button } from './ui.js';
import { LIVE_KINDS, openLiveItem } from './live.js';
import { updateAprsAlerts, activeAlerts } from './alerts.js';

const POLL_MS = 60000;
const RADII = [25, 50, 100, 250, 0]; // km; 0 = everything
const aprs = { enabled: false, bulletins: [], emergencies: [], state: null, error: null, loaded: false };
let timer = null;
let filter = 'all';

const radius = () => app.settings.alertRadius ?? 100;
const notifyOn = () => app.settings.alertNotify !== false;

// ------------------------------------------------------------------ APRS alerts (polled whether or not the layer is on)

export function startAlertList() {
  aprs.enabled = !!app.info?.aprs;
  document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible') pollAprs(); });
  pollAprs();
  setInterval(checkNew, 30000);
  setTimeout(checkNew, 8000);
}

async function pollAprs() {
  clearTimeout(timer);
  if (!aprs.enabled || document.visibilityState === 'hidden') return;
  try {
    const d = await getJson('/api/aprs/alerts');
    if (!d?.enabled) { aprs.enabled = false; return; }
    aprs.bulletins = d.bulletins ?? [];
    aprs.emergencies = d.emergencies ?? [];
    aprs.state = d.state;
    aprs.error = null;
    aprs.loaded = true;
    // Emergency banners even when the APRS layer is off (the layer's own poll sends the same stations).
    if (app.settings.showAprs === false) updateAprsAlerts(aprs.emergencies);
    if (app.panel.current?.alertList) app.panel.refresh();
    checkNew();
  } catch (e) {
    if (e.name !== 'AuthRequired') aprs.error = e.message;
  }
  timer = setTimeout(pollAprs, POLL_MS);
}

// ------------------------------------------------------------------ distance to a feature

const here = () => (app.pos ? [app.pos.lon, app.pos.lat] : null);

function eachRing(g, fn) {
  if (g.type === 'Polygon') fn(g.coordinates);
  else if (g.type === 'MultiPolygon') g.coordinates.forEach(fn);
}

function inside(pt, rings) {
  // Outer ring in, holes out (even-odd over all rings).
  let inPoly = false;
  for (const ring of rings) {
    for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
      const [xi, yi] = ring[i], [xj, yj] = ring[j];
      if ((yi > pt[1]) !== (yj > pt[1]) && pt[0] < ((xj - xi) * (pt[1] - yi)) / (yj - yi) + xi) inPoly = !inPoly;
    }
  }
  return inPoly;
}

function coordsOf(g, out = []) {
  if (!g) return out;
  if (g.type === 'Point') out.push(g.coordinates);
  else if (g.type === 'MultiPoint' || g.type === 'LineString') out.push(...g.coordinates);
  else if (g.type === 'MultiLineString' || g.type === 'Polygon') g.coordinates.forEach((c) => out.push(...c));
  else if (g.type === 'MultiPolygon') g.coordinates.forEach((p) => p.forEach((c) => out.push(...c)));
  else if (g.type === 'GeometryCollection') g.geometries.forEach((x) => coordsOf(x, out));
  return out;
}

/** { km, at: [lon, lat] of the nearest point, inside } from `pt` to the feature; km null without a position. */
function measure(f, pt) {
  const pts = coordsOf(f.geometry);
  if (!pts.length) return { km: null, at: null, inside: false };
  if (!pt) return { km: null, at: pts[0], inside: false };
  let isIn = false;
  eachRing(f.geometry, (rings) => { if (!isIn && inside(pt, rings)) isIn = true; });
  if (isIn) return { km: 0, at: pt, inside: true };
  // Nearest vertex: shapes are simplified to about 25 m, close enough for "how far".
  let best = Infinity, at = pts[0];
  for (const c of pts) {
    const d = C.distance(pt, c);
    if (d < best) { best = d; at = c; }
  }
  return { km: best / 1000, at, inside: false };
}

// ------------------------------------------------------------------ ranking

const sev = (p) => String(p.severity ?? '').toLowerCase();

/** 0 = most serious. Out fires and minor road work sort last. */
function rank(p) {
  const s = sev(p);
  switch (p.kind) {
    case 'evacuation': return s === 'order' ? 0 : 1;
    case 'weather': return s === 'red' ? 1 : s === 'orange' ? 2 : 3;
    case 'road': return ['major', 'full closure'].includes(s) ? 2 : 4;
    case 'fire': return s === 'out' ? 6 : 3;
    default: return 5;
  }
}

/** Serious enough to notify about when new: evacuation orders and alerts, red and orange weather warnings. */
const urgent = (p) => (p.kind === 'evacuation') || (p.kind === 'weather' && ['red', 'orange'].includes(sev(p)));

function liveItems() {
  const pt = here() ?? centre();
  return (app.live?.data?.features ?? []).map((f) => ({ f, p: f.properties, ...measure(f, pt), r: rank(f.properties) }));
}

const centre = () => { const c = app.map?.getCenter(); return c ? [c.lng, c.lat] : null; };
const within = (km) => radius() === 0 || km == null || km <= radius();
const away = (pt, at, km, isIn) => {
  if (isIn) return 'You are inside this area';
  if (km == null || !pt) return '';
  return `${C.formatDistance(km * 1000)} ${C.compass(C.bearing(pt, at))}`;
};
const when = (iso) => (iso ? new Date(iso).toLocaleString([], { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' }) : '');
const ago = (s) => (s < 90 ? 'just now' : s < 3600 ? `${Math.round(s / 60)} min ago` : s < 86400 ? `${Math.round(s / 3600)} h ago` : `${Math.round(s / 86400)} d ago`);

// ------------------------------------------------------------------ home tile badge and notifications

/** For the home tile: urgent items within your distance (and emergencies anywhere). */
export function alertCounts() {
  const items = liveItems().filter((x) => within(x.km));
  const em = activeAlerts().team.length + aprs.emergencies.length;
  const orders = items.filter((x) => x.p.kind === 'evacuation' && sev(x.p) === 'order').length;
  const urgentCount = items.filter((x) => urgent(x.p)).length;
  return { emergencies: em, orders, urgent: urgentCount + em, total: items.filter((x) => x.r < 6).length };
}

const SEEN = 'fieldmap.alerts.seen';
let seen = null;
function checkNew() {
  if (!notifyOn()) return;
  const keys = new Map();
  for (const x of liveItems()) if (urgent(x.p) && within(x.km)) keys.set(`live:${x.p.id}:${x.p.severity}`, x.p.title || LIVE_KINDS[x.p.kind]?.label);
  for (const b of aprs.bulletins) keys.set(`bln:${b.from}:${b.to}:${b.text}`, `APRS ${b.to} from ${b.from}: ${b.text}`);
  if (seen === null) {
    // First check after opening: everything already there counts as seen, so a reload doesn't buzz.
    try { seen = new Set(JSON.parse(localStorage.getItem(SEEN) ?? '[]')); } catch { seen = new Set(); }
    if (seen.size === 0) { keys.forEach((_, k) => seen.add(k)); persist(); return; }
  }
  const fresh = [...keys].filter(([k]) => !seen.has(k));
  if (!fresh.length) return;
  fresh.forEach(([k]) => seen.add(k));
  persist();
  navigator.vibrate?.([300, 120, 300]);
  toast(fresh.length === 1 ? `New alert: ${fresh[0][1]}` : `${fresh.length} new alerts – open Alerts`, 7000);
}
function persist() {
  try { localStorage.setItem(SEEN, JSON.stringify([...seen].slice(-800))); } catch { /* storage full */ }
}

// ------------------------------------------------------------------ the page

const FILTERS = [
  { id: 'all', label: 'All' },
  { id: 'evacuation', label: 'Evacuations' },
  { id: 'weather', label: 'Weather' },
  { id: 'fire', label: 'Fires' },
  { id: 'road', label: 'Roads' },
  { id: 'aprs', label: 'APRS' }
];

const SHORT = { evacuation: 'Evacuation', weather: 'Weather alert', fire: 'Wildfire', road: 'Road event' };
const COLORS = { evacuation: '#e03131', weather: '#fab005', fire: '#e8590c', road: '#f76707', aprs: '#7048e8' };
function badgeColor(p) {
  const s = sev(p);
  if (p.kind === 'evacuation') return s === 'order' ? '#e03131' : '#f59f00';
  if (p.kind === 'weather') return s === 'red' ? '#e03131' : s === 'orange' ? '#fd7e14' : s === 'yellow' ? '#fab005' : '#868e96';
  if (p.kind === 'fire') return s === 'out' ? '#868e96' : '#e8590c';
  return COLORS[p.kind] ?? '#868e96';
}

/** Leaves the Alerts page for the map, centred on a point. */
async function toMap(lat, lon) {
  const home = await import('./home.js');
  home.openTool('map');
  focus(lat, lon, 13);
}

function itemRow(x, pt) {
  const p = x.p, k = LIVE_KINDS[p.kind];
  const desc = (p.description ?? '').replace(/\s+/g, ' ').trim();
  return h('button', {
    class: `row alert-row${x.r === 0 ? ' alert-top' : ''}${x.r >= 6 ? ' alert-faint' : ''}`, type: 'button',
    onclick: async () => {
      const [lon, lat] = x.at ?? [0, 0];
      await toMap(lat, lon);
      openLiveItem(p.id, x.at);
    }
  },
  h('span', { class: 'badge', style: { background: badgeColor(p) } }, '!'),
  h('span', { class: 'row-text' },
    h('span', { class: 'row-title' }, p.title || k?.label || 'Alert'),
    h('span', { class: 'row-detail' }, [`${SHORT[p.kind] ?? k?.label ?? p.kind}${p.severity ? ` · ${p.severity}` : ''}`, away(pt, x.at, x.km, x.inside), p.updated ? `updated ${when(p.updated)}` : ''].filter(Boolean).join(' · ')),
    desc ? h('span', { class: 'row-detail alert-desc' }, desc.length > 160 ? `${desc.slice(0, 157)}…` : desc) : null));
}

function bulletinRow(b, pt) {
  const km = pt ? C.distance(pt, [b.lon, b.lat]) / 1000 : null;
  return h('button', { class: 'row alert-row', type: 'button', onclick: async () => { await toMap(b.lat, b.lon); select(b.lat, b.lon); } },
    h('span', { class: 'badge', style: { background: COLORS.aprs } }, b.to.startsWith('NWS') ? 'W' : 'B'),
    h('span', { class: 'row-text' },
      h('span', { class: 'row-title' }, b.text),
      h('span', { class: 'row-detail' }, [`${b.to} from ${b.from}`, km != null ? `${C.formatDistance(km * 1000)} ${C.compass(C.bearing(pt, [b.lon, b.lat]))}` : '', ago(b.ageSeconds), b.count > 1 ? `sent ${b.count}×` : ''].filter(Boolean).join(' · '))));
}

function emergencyCards(pt) {
  const { team, aprs: aprsEm } = activeAlerts();
  const list = [
    ...team.map((a) => ({ title: `SOS – ${a.name}`, detail: a.message, lat: a.lat, lon: a.lon, age: a.ageSeconds })),
    ...(aprsEm.length ? aprsEm : aprs.emergencies).map((s) => ({ title: `APRS EMERGENCY – ${s.key}`, detail: [s.micE, s.status, s.comment].filter(Boolean).join(' · '), lat: s.lat, lon: s.lon, age: s.ageSeconds }))
  ];
  if (!list.length) return null;
  return h('div', {}, heading('Emergencies'), list.map((e) => h('div', { class: 'card alarm' },
    h('h4', {}, e.title),
    note([e.detail, pt ? `${C.formatDistance(C.distance(pt, [e.lon, e.lat]))} ${C.compass(C.bearing(pt, [e.lon, e.lat]))}` : '', e.age != null ? ago(e.age) : ''].filter(Boolean).join(' · ')),
    h('div', { class: 'actions small' }, button('Show on the map', async () => { await toMap(e.lat, e.lon); select(e.lat, e.lon); }, 'primary small')))));
}

export function alertListView() {
  return {
    tab: null, title: 'Alerts', full: true, alertList: true,
    render(body) {
      const liveOn = !!app.live?.enabled, aprsOn = aprs.enabled;
      if (!liveOn && !aprsOn && !activeAlerts().team.length)
        return add(body, note('This server has no alert feeds turned on. Live hazards (DriveBC, Alberta 511, wildfires, evacuations, weather) are on by default; APRS needs "AprsIs": { "Enabled": true } in the server settings.', 'warn'));
      const pt = here() ?? centre();
      const items = liveItems().filter((x) => within(x.km)).sort((a, b) => a.r - b.r || (a.km ?? 1e9) - (b.km ?? 1e9));
      const shown = filter === 'all' ? items.filter((x) => x.r < 6) : filter === 'aprs' ? [] : items.filter((x) => x.p.kind === filter);
      const bulletins = aprs.bulletins.filter((b) => !pt || within(C.distance(pt, [b.lon, b.lat]) / 1000));
      const counts = Object.fromEntries(FILTERS.map((f) => [f.id, f.id === 'all' ? items.filter((x) => x.r < 6).length + bulletins.length : f.id === 'aprs' ? bulletins.length : items.filter((x) => x.p.kind === f.id).length]));

      add(body,
        emergencyCards(pt),
        note(app.pos ? `Within ${radius() ? `${radius()} km of you` : 'the whole area'}, most serious first.` : `No GPS fix: distances are from the middle of the map${radius() ? `, within ${radius()} km` : ''}.`, 'muted'),
        segmented(RADII.map((r) => ({ id: String(r), label: r ? `${r} km` : 'All' })), String(radius()), (id) => { app.settings.alertRadius = Number(id); save(); app.panel.refresh(); }),
        h('div', { class: 'chip-row' }, FILTERS.map((f) => h('button', {
          class: `chip${filter === f.id ? ' on' : ''}`, type: 'button', 'aria-pressed': String(filter === f.id),
          onclick: () => { filter = f.id; app.panel.refresh(); }
        }, `${f.label} ${counts[f.id] ?? 0}`))),
        filter !== 'aprs' ? h('div', { class: 'list' }, shown.length ? shown.map((x) => itemRow(x, pt))
          : note(liveOn ? (filter === 'fire' ? 'No wildfires within this distance.' : 'Nothing within this distance right now.') : 'Live hazards are turned off on this server.', 'muted')) : null,
        filter === 'fire' && items.some((x) => x.r >= 6) ? note(`${items.filter((x) => x.r >= 6).length} fires that are out are listed last.`, 'muted') : null,
        filter === 'all' || filter === 'aprs' ? h('div', {},
          heading('APRS bulletins'),
          !aprsOn ? note('APRS is off on this server.', 'muted')
            : !aprs.loaded ? note('Loading…', 'muted')
              : bulletins.length ? h('div', { class: 'list' }, bulletins.map((b) => bulletinRow(b, pt)))
                : note(`No bulletins from stations within this distance in the last day${aprs.state && aprs.state !== 'connected' ? ` (APRS-IS: ${aprs.state})` : ''}.`, 'muted')) : null,
        h('div', { class: 'actions' },
          button(notifyOn() ? 'Notify me: on' : 'Notify me: off', () => { app.settings.alertNotify = !notifyOn(); save(); app.panel.refresh(); }, notifyOn() ? 'primary' : ''),
          button('Refresh', () => { pollAprs(); app.panel.refresh(); })),
        note('Notify me: new evacuation orders and alerts, red and orange weather warnings and APRS bulletins within your distance buzz and show a notice while Field Toolkit is open.', 'muted'),
        heading('Sources'),
        (app.live?.feeds ?? []).map((f) => note(`${f.name}: ${f.needsKey ? 'needs a key on the server' : f.fetched ? `${f.live ? 'live' : 'last copy'}, ${when(f.fetched)}` : 'not available yet'}${f.error ? ` (${f.error})` : ''}`, 'muted')),
        aprsOn ? note(`APRS-IS (receive only): ${aprs.state ?? '…'}${aprs.error ? ` (${aprs.error})` : ''}`, 'muted') : null,
        note('Fetched by the Field Map server. Confirm closures, fires and evacuations with dispatch or the issuing agency.', 'muted'));
    }
  };
}
