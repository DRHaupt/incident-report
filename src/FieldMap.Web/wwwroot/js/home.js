// The home screen: every Field Toolkit tool as a tile, like the Toolkit launcher on Windows. A tool opens as a full
// page (the panel at full size, with a Home button); the map is one of the tools. The address keeps the open tool
// (#hazmat, #report…), so a bookmark or a Home Screen icon can open one directly.

import { app, save } from './app.js';
import { native, serverBase } from './native.js';
import { h, add, set, note, button, toast } from './ui.js';
import { hazmatView } from './hazmat.js';
import { firstAidView, cprView, loadFirstAid } from './firstaid.js';
import { teamView } from './team.js';
import { reportView, reportCounts } from './report.js';
import { timersView, timerSummary, startTimerAlerts } from './timers.js';
import { alertListView, alertCounts } from './alertlist.js';
import { checklistsView, kitView, kitSummary, radioView, locationView } from './toolkit.js';

const S = (d) => `<svg viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">${d}</svg>`;
const ICON = {
  map: S('<path d="m9 4-6 2v14l6-2 6 2 6-2V4l-6 2-6-2z"/><path d="M9 4v14M15 6v14"/>'),
  hazmat: S('<path d="M12 2.5 21.5 12 12 21.5 2.5 12z"/><path d="M12 8v5M12 16v.5"/>'),
  firstaid: S('<rect x="3" y="6" width="18" height="14" rx="2"/><path d="M9 6V4h6v2M12 10v6M9 13h6"/>'),
  cpr: S('<path d="M12 20s-7-4.4-7-10a4 4 0 0 1 7-2.6A4 4 0 0 1 19 10c0 5.6-7 10-7 10z"/><path d="M3 12h4l2-3 3 6 2-3h7"/>'),
  report: S('<path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z"/><path d="M14 3v5h5M9 13h6M9 17h4"/>'),
  timers: S('<circle cx="12" cy="13" r="8"/><path d="M12 9v4l2.5 2.5M9 2h6M12 2v3"/>'),
  checklists: S('<path d="M9 6h11M9 12h11M9 18h11"/><path d="m3.5 6 1.5 1.5L7.5 5M3.5 12l1.5 1.5L7.5 11M3.5 18l1.5 1.5L7.5 17"/>'),
  kit: S('<rect x="3" y="7" width="18" height="13" rx="2"/><path d="M8 7V5a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v2M3 12h18"/>'),
  radio: S('<rect x="5" y="8" width="14" height="13" rx="2"/><path d="M9 8 15 3M9 13h6M9 17h2"/><circle cx="15" cy="17" r="1"/>'),
  alerts: S('<path d="M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z"/><path d="M12 9v4M12 17h.01"/>'),
  location: S('<circle cx="12" cy="12" r="3.5"/><path d="M12 2v3M12 19v3M2 12h3M19 12h3"/><circle cx="12" cy="12" r="7.5"/>'),
  team: S('<circle cx="9" cy="8" r="3"/><circle cx="17" cy="9" r="2.5"/><path d="M3 20a6 6 0 0 1 12 0M14 20a4.5 4.5 0 0 1 7-3.7"/>')
};

/** A view that needs the first-aid guide loaded before it can draw. */
function withFirstAid(make) {
  let inner = null;
  return {
    tab: null, title: 'CPR helper', full: true,
    dispose: () => inner?.dispose?.(),
    render(body) {
      if (inner) return inner.render(body);
      add(body, note('Loading the first aid guide…', 'muted'));
      loadFirstAid().then(() => { inner = make(); app.panel.refresh(); }).catch((e) => set(body, note(e.message, 'warn')));
    }
  };
}

export const TOOLS = [
  { id: 'map', title: 'Map', detail: 'Search, nearest, directions, layers', color: '#1c7ed6' },
  { id: 'alerts', title: 'Alerts', detail: 'Evacuations, weather, fires, roads, APRS', color: '#d9480f', view: alertListView, badge: () => { const c = alertCounts(); return c.urgent ? { text: c.urgent, label: `${c.urgent} urgent` } : c.total ? { text: c.total, cls: 'warn', label: `${c.total} nearby` } : null; } },
  { id: 'hazmat', title: 'Hazmat', detail: 'UN number, placard, ERG guide and zones', color: '#e67700', view: hazmatView },
  { id: 'firstaid', title: 'First aid', detail: 'Step-by-step help by what’s happening', color: '#2b8a3e', view: firstAidView },
  { id: 'cpr', title: 'CPR helper', detail: 'Metronome, counter, 30:2 prompts', color: '#c92a2a', view: () => withFirstAid(() => cprView('adult')) },
  { id: 'report', title: 'Incident report', detail: 'Fill in, sign and send a report', color: '#5f3dc4', view: reportView, badge: () => { const c = reportCounts(); return c.drafts ? { text: c.drafts, cls: 'warn', label: `${c.drafts} draft` } : null; } },
  { id: 'timers', title: 'Timers', detail: 'Stopwatches, countdowns, reminders', color: '#0b7285', view: timersView, badge: () => { const n = timerSummary().running; return n ? { text: n, cls: 'warn', label: `${n} running` } : null; } },
  { id: 'checklists', title: 'Checklists', detail: 'Pre-trip, kit and handover checks', color: '#5c940d', view: checklistsView },
  { id: 'kit', title: 'Kit tracker', detail: 'Expiry dates for kit and extinguishers', color: '#862e9c', view: kitView, badge: () => { const k = kitSummary(); return k.expired ? { text: k.expired, label: `${k.expired} expired` } : k.soon ? { text: k.soon, cls: 'warn', label: `${k.soon} due soon` } : null; } },
  { id: 'radio', title: 'Radio & comms', detail: 'Phonetics, prowords, METHANE, log', color: '#364fc7', view: radioView },
  { id: 'location', title: 'Location', detail: 'My position in every format, send it', color: '#1971c2', view: locationView },
  { id: 'team', title: 'Team', detail: 'Units on the map and shared pins', color: '#495057', view: teamView, when: () => app.team?.available }
];

const homeEl = () => document.getElementById('home');
export const homeVisible = () => !homeEl().hidden;

export function showHome() {
  if (app.panel.isOpen) app.panel.close();
  document.body.classList.remove('tool-open');
  document.body.classList.add('home-open');
  renderHome();
  homeEl().hidden = false;
  homeEl().scrollTop = 0;
  setRoute('');
}

function hideHome() {
  homeEl().hidden = true;
  document.body.classList.remove('home-open');
}

/** Opens a tool by id: the map, or a tool page. */
export function openTool(id) {
  const tool = TOOLS.find((t) => t.id === id);
  if (!tool) return;
  hideHome();
  if (!tool.view) {
    if (document.body.classList.contains('tool-open') && app.panel.isOpen) app.panel.close();
    document.body.classList.remove('tool-open');
    setRoute('map');
    app.map?.resize();
    return;
  }
  const view = tool.view();
  view.home = true;
  document.body.classList.add('tool-open');
  app.panel.show(view, { full: true });
  setRoute(tool.id);
}

function setRoute(id) {
  const hash = id ? `#${id}` : '';
  if (location.hash !== hash) history.replaceState(null, '', location.pathname + location.search + hash);
}

function tile(t) {
  const b = t.badge?.();
  return h('button', { class: 'tile', type: 'button', onclick: () => openTool(t.id), 'aria-label': `${t.title}${b ? ` (${b.label})` : ''}` },
    h('span', { class: 'tile-icon', style: { background: t.color }, html: ICON[t.id] }),
    h('span', { class: 'tile-title' }, t.title),
    h('span', { class: 'tile-detail' }, t.detail),
    b ? h('span', { class: `tile-badge ${b.cls ?? ''}` }, String(b.text)) : null);
}

export function renderHome() {
  const el = homeEl();
  const sample = app.info?.regions?.some((r) => r.isSample);
  set(el, h('div', { class: 'home-inner' },
    h('div', { class: 'home-head' },
      h('img', { src: 'icons/icon-192.png', alt: '' }),
      h('div', {}, h('h1', {}, 'Field Toolkit'),
        h('p', {}, app.info ? `${app.info.regions.map((r) => r.name).join(', ') || 'No map data'}${app.info.dataDate ? ` · data ${app.info.dataDate}` : ''}` : 'Offline: using what this phone has kept'))),
    sample ? note('The map has SAMPLE DATA only (a fictitious region).', 'warn home-alert') : null,
    h('div', { class: 'home-grid' }, TOOLS.filter((t) => !t.when || t.when()).map(tile)),
    h('div', { class: 'home-foot' },
      button(app.settings.startHome ? 'Open on the map instead' : 'Always open here', () => {
        app.settings.startHome = !app.settings.startHome; save(); renderHome();
        toast(app.settings.startHome ? 'Field Toolkit opens on this screen.' : 'Field Toolkit opens on the map.');
      }, 'small'),
      button('Manage shared files', () => window.open((native ? serverBase().replace(/\/$/, '') + '/' : '') + 'manage.html', '_blank', 'noopener'), 'small')),
    note('Emergency? Call 911 first. Facility details and guidance can be out of date: confirm with dispatch.', 'muted')));
}

/** At start-up: the tool named in the address, else the home screen (unless this phone prefers the map). */
export function initHome() {
  app.panel.onHome = showHome;
  app.panel.onClose = () => document.body.classList.remove('tool-open');
  document.getElementById('btn-home').addEventListener('click', showHome);
  startTimerAlerts();
  const id = location.hash.replace(/^#/, '');
  if (TOOLS.some((t) => t.id === id)) openTool(id);
  else if (app.settings.startHome) showHome();
  // Badges (timers, kit) change while the home screen is open.
  setInterval(() => { if (homeVisible() && document.visibilityState === 'visible') renderHome(); }, 15000);
}

/** Android Back: from a tool page to the home screen; from the map to the home screen. False = leave the app. */
export function homeBack() {
  if (homeVisible()) return false;
  if (app.panel.isOpen && app.panel.stack[0]?.home && app.panel.stack.length <= 1) { showHome(); return true; }
  if (!app.panel.isOpen) { showHome(); return true; }
  return null; // not ours: the panel handles it
}
