// The rest of the Field Toolkit on the web: Checklists, Kit tracker, Radio & comms and Location. Checklist templates
// and the radio reference come from the server (the Toolkit's own content files, kept for offline use); what you
// fill in is kept on this phone.

import { app } from './app.js';
import { getJson } from './api.js';
import * as C from './coords.js';
import { h, add, set, note, button, heading, toast, copy, row, segmented } from './ui.js';
import { sendMyLocation } from './alerts.js';

const read = (k, d) => { try { return JSON.parse(localStorage.getItem(k) ?? 'null') ?? d; } catch { return d; } };
const write = (k, v) => { try { localStorage.setItem(k, JSON.stringify(v)); } catch { toast('This phone’s storage is full or blocked: not saved.'); } };
const uid = () => (crypto.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random().toString(16).slice(2)}`);
const stamp = (ms) => new Date(ms).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' });
const today = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };

async function share(title, text) {
  if (navigator.share) {
    try { await navigator.share({ title, text }); return; } catch (e) { if (e.name === 'AbortError') return; }
  }
  copy(text, 'Copied – paste it into a message or email');
}

let content = null;
async function loadContent() {
  content ??= await getJson('/api/toolkit');
  return content;
}

/** Renders once the toolkit content is loaded (first use needs the server; afterwards it's kept offline). */
function needContent(body, draw) {
  if (content) return draw(content);
  add(body, note('Loading…', 'muted'));
  loadContent().then(() => app.panel.refresh()).catch((e) => set(body, note(`Couldn’t load from the server: ${e.message}`, 'warn')));
}

// ------------------------------------------------------------------ Checklists

const RUNS = 'fieldmap.checklists.runs';
const loadRuns = () => read(RUNS, []);
const saveRuns = (r) => write(RUNS, r.slice(-60));

export function checklistsView() {
  return {
    tab: null, title: 'Checklists', full: true,
    render(body) {
      needContent(body, (c) => {
        const runs = loadRuns();
        const open = runs.filter((r) => !r.finished).reverse();
        const done = runs.filter((r) => r.finished).reverse().slice(0, 15);
        add(body,
          open.length ? h('div', {}, heading('In progress'), open.map(runRow)) : null,
          heading('Start a checklist'),
          c.checklists.length ? c.checklists.map((t) => row({
            title: t.name, detail: `${t.category} · ${t.lines.filter((l) => !l.heading).length} checks`, badge: '✓', color: '#5c940d',
            onClick: () => startRun(t)
          })) : note('No checklist templates on this server.', 'muted'),
          done.length ? h('div', {}, heading('Finished'), done.map(runRow)) : null,
          note('Checklists are kept on this phone. Share a finished one to send it to your supervisor.', 'muted'));
      });
    }
  };
}

function runRow(r) {
  const total = r.lines.filter((l) => !l.heading).length, ticked = r.checked.length;
  return row({
    title: `${r.name}${r.reference ? ` – ${r.reference}` : ''}`,
    detail: `${r.finished ? `Finished ${stamp(r.finished)}` : `Started ${stamp(r.started)}`} · ${ticked}/${total}${r.by ? ` · ${r.by}` : ''}`,
    badge: r.finished ? '✓' : `${Math.round((ticked / Math.max(1, total)) * 100)}%`, color: r.finished ? '#1f7a3a' : '#a86a00',
    onClick: () => app.panel.show(runView(r.id), { push: true })
  });
}

function startRun(t) {
  const reference = t.referencePrompt ? prompt(`${t.referencePrompt}:`, '') : '';
  if (reference === null) return;
  const run = { id: uid(), templateId: t.id, name: t.name, reference: reference.trim(), by: app.settings.teamName || '', started: Date.now(), lines: t.lines, checked: [], notes: '' };
  saveRuns([...loadRuns(), run]);
  app.panel.show(runView(run.id), { push: true });
}

function runText(r) {
  const lines = [`${r.name}${r.reference ? ` – ${r.reference}` : ''}`, `Started ${stamp(r.started)}${r.finished ? `, finished ${stamp(r.finished)}` : ' (not finished)'}${r.by ? `, by ${r.by}` : ''}`, ''];
  r.lines.forEach((l, i) => lines.push(l.heading ? `\n${l.text.toUpperCase()}` : `${r.checked.includes(i) ? '[x]' : '[ ]'} ${l.text}`));
  if (r.notes) lines.push('', `Notes: ${r.notes}`);
  return lines.join('\n');
}

function runView(id) {
  const change = (fn) => { const runs = loadRuns(); const r = runs.find((x) => x.id === id); if (r) { fn(r); saveRuns(runs); } return r; };
  return {
    tab: null, title: 'Checklist', full: true,
    render(body) {
      const r = loadRuns().find((x) => x.id === id);
      if (!r) return add(body, note('This checklist was deleted.', 'muted'));
      const total = r.lines.filter((l) => !l.heading).length;
      const bar = h('div', { class: 'progress' }, h('i', { style: { width: `${(r.checked.length / Math.max(1, total)) * 100}%` } }));
      const count = h('p', { class: 'note muted' }, `${r.checked.length} of ${total} checked`);
      const by = h('input', { class: 'tool-input', type: 'text', value: r.by, placeholder: 'Checked by', 'aria-label': 'Checked by' });
      by.addEventListener('change', () => change((x) => { x.by = by.value.trim(); }));
      const notes = h('textarea', { class: 'tool-input', rows: 3, placeholder: 'Notes, defects, actions', 'aria-label': 'Notes' }, r.notes);
      notes.addEventListener('change', () => change((x) => { x.notes = notes.value; }));
      add(body,
        h('h3', { class: 'sub' }, `${r.name}${r.reference ? ` – ${r.reference}` : ''}`),
        note(r.finished ? `Finished ${stamp(r.finished)}` : `Started ${stamp(r.started)}`, 'muted'),
        bar, count, by,
        r.lines.map((l, i) => {
          if (l.heading) return h('div', { class: 'check-head' }, l.text);
          const box = h('input', { type: 'checkbox', checked: r.checked.includes(i), disabled: !!r.finished });
          const line = h('label', { class: `check-line${r.checked.includes(i) ? ' done' : ''}` }, box, h('span', {}, l.text));
          box.addEventListener('change', () => {
            const x = change((y) => { y.checked = box.checked ? [...new Set([...y.checked, i])] : y.checked.filter((n) => n !== i); });
            line.classList.toggle('done', box.checked);
            bar.firstChild.style.width = `${(x.checked.length / Math.max(1, total)) * 100}%`;
            count.textContent = `${x.checked.length} of ${total} checked`;
          });
          return line;
        }),
        heading('Notes'), notes,
        h('div', { class: 'actions' },
          r.finished ? null : button('Finish', () => {
            const x = loadRuns().find((y) => y.id === id);
            const missing = x.lines.filter((l, i) => !l.heading && !x.checked.includes(i)).length;
            if (missing && !confirm(`${missing} item${missing === 1 ? ' is' : 's are'} not checked. Finish anyway?`)) return;
            change((y) => { y.finished = Date.now(); y.notes = notes.value; y.by = by.value.trim(); });
            app.panel.refresh();
          }, 'primary'),
          button('Share', () => share(r.name, runText(loadRuns().find((y) => y.id === id))), '', 'share'),
          button('Delete', () => { if (confirm('Delete this checklist?')) { saveRuns(loadRuns().filter((y) => y.id !== id)); app.panel.back(); } }, 'danger', 'trash')));
    }
  };
}

// ------------------------------------------------------------------ Kit tracker

const KIT = 'fieldmap.kit.items';
const CATEGORIES = ['Medical kit', 'Medication', 'AED / defibrillator', 'Oxygen', 'Fire extinguisher', 'Vehicle', 'PPE', 'Other'];
const loadKit = () => read(KIT, []);
const saveKit = (k) => write(KIT, k);

const daysLeft = (i) => (i.expires ? Math.round((new Date(`${i.expires}T00:00`) - new Date(`${today()}T00:00`)) / 86400000) : null);
const kitStatus = (i) => { const d = daysLeft(i); return d === null ? 'none' : d < 0 ? 'expired' : d <= Math.max(0, i.warnDays ?? 30) ? 'soon' : 'ok'; };
const ORDER = { expired: 0, soon: 1, ok: 2, none: 3 };

export function kitSummary() {
  const items = loadKit();
  return { expired: items.filter((i) => kitStatus(i) === 'expired').length, soon: items.filter((i) => kitStatus(i) === 'soon').length };
}

function kitLabel(i) {
  const d = daysLeft(i), s = kitStatus(i);
  if (s === 'none') return 'No date';
  if (s === 'expired') return `Expired ${-d} day${d === -1 ? '' : 's'} ago`;
  return d === 0 ? 'Expires today' : `${d} day${d === 1 ? '' : 's'} left`;
}

export function kitView() {
  return {
    tab: null, title: 'Kit tracker', full: true,
    render(body) {
      const items = loadKit().sort((a, b) => ORDER[kitStatus(a)] - ORDER[kitStatus(b)] || (a.expires ?? '9999').localeCompare(b.expires ?? '9999') || a.name.localeCompare(b.name));
      const s = kitSummary();
      add(body,
        items.length ? note(s.expired || s.soon ? `${s.expired} expired · ${s.soon} due soon · ${items.length} items` : `All ${items.length} items in date.`, s.expired ? 'warn' : 'muted') : null,
        h('div', { class: 'actions' }, button('Add an item', () => app.panel.show(kitEditView(null), { push: true }), 'primary'),
          items.length ? button('Share list', () => share('Kit tracker', kitText(items)), '', 'share') : null,
          items.length ? button('Download CSV', () => download('kit.csv', kitCsv(items), 'text/csv'), '', 'download') : null),
        items.length ? items.map((i) => h('button', { class: 'row', type: 'button', onclick: () => app.panel.show(kitEditView(i.id), { push: true }) },
          h('span', { class: 'row-text' },
            h('span', { class: 'row-title' }, i.name),
            h('span', { class: 'row-detail' }, [i.category, i.location, i.identifier, i.expires ? `expires ${i.expires}` : ''].filter(Boolean).join(' · '))),
          h('span', { class: `status-chip ${kitStatus(i)}` }, kitLabel(i))))
          : note('Track expiry and service dates for medical kits, medication, AED pads, oxygen and extinguishers. Items are kept on this phone; the home screen shows how many are expired or due.', 'muted'));
    }
  };
}

function kitEditView(id) {
  return {
    tab: null, title: id ? 'Kit item' : 'Add kit item', full: true,
    render(body) {
      const item = loadKit().find((i) => i.id === id) ?? { id: uid(), name: '', category: CATEGORIES[0], location: '', identifier: '', expires: '', warnDays: 30, lastChecked: '', notes: '' };
      const f = {};
      const field = (key, label, input) => { f[key] = input; return h('label', { class: 'tfield' }, h('span', {}, label), input); };
      const cat = h('select', {}, CATEGORIES.map((c) => h('option', { value: c, selected: c === item.category }, c)));
      add(body,
        field('name', 'Name', h('input', { type: 'text', value: item.name, placeholder: 'e.g. Trauma kit – Unit 3' })),
        field('category', 'Category', cat),
        field('location', 'Kept in', h('input', { type: 'text', value: item.location, placeholder: 'Vehicle, bag, station' })),
        field('identifier', 'Serial / lot / asset no.', h('input', { type: 'text', value: item.identifier })),
        field('expires', 'Expiry or next service date', h('input', { type: 'date', value: item.expires ?? '' })),
        field('warnDays', 'Warn this many days before', h('input', { type: 'number', min: 0, max: 365, value: item.warnDays ?? 30 })),
        field('lastChecked', 'Last checked', h('input', { type: 'date', value: item.lastChecked ?? '' })),
        field('notes', 'Notes', h('textarea', { rows: 3 }, item.notes ?? '')),
        h('div', { class: 'actions' },
          button('Save', () => {
            const name = f.name.value.trim();
            if (!name) return toast('Give the item a name.');
            const next = { ...item, name, category: f.category.value, location: f.location.value.trim(), identifier: f.identifier.value.trim(), expires: f.expires.value, warnDays: Math.max(0, parseInt(f.warnDays.value, 10) || 0), lastChecked: f.lastChecked.value, notes: f.notes.value };
            saveKit([...loadKit().filter((i) => i.id !== item.id), next]);
            app.panel.back();
          }, 'primary'),
          id ? button('Checked today', () => { f.lastChecked.value = today(); }, '') : null,
          id ? button('Delete', () => { if (confirm(`Delete “${item.name}”?`)) { saveKit(loadKit().filter((i) => i.id !== id)); app.panel.back(); } }, 'danger', 'trash') : null));
    }
  };
}

const kitText = (items) => ['Kit tracker – ' + today(), ...items.map((i) => `${i.name}${i.location ? ` (${i.location})` : ''}: ${kitLabel(i)}${i.expires ? ` – ${i.expires}` : ''}`)].join('\n');
const csvCell = (v) => `"${String(v ?? '').replace(/"/g, '""')}"`;
const kitCsv = (items) => ['Name,Category,Location,Identifier,Expires,Status,Last checked,Notes', ...items.map((i) => [i.name, i.category, i.location, i.identifier, i.expires, kitLabel(i), i.lastChecked, i.notes].map(csvCell).join(','))].join('\r\n');

export function download(name, text, type) {
  const url = URL.createObjectURL(new Blob([text], { type }));
  const a = h('a', { href: url, download: name });
  document.body.append(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 5000);
}

// ------------------------------------------------------------------ Radio & comms

const PHONETIC = [['A', 'Alfa'], ['B', 'Bravo'], ['C', 'Charlie'], ['D', 'Delta'], ['E', 'Echo'], ['F', 'Foxtrot'], ['G', 'Golf'], ['H', 'Hotel'], ['I', 'India'], ['J', 'Juliett'], ['K', 'Kilo'], ['L', 'Lima'], ['M', 'Mike'], ['N', 'November'], ['O', 'Oscar'], ['P', 'Papa'], ['Q', 'Quebec'], ['R', 'Romeo'], ['S', 'Sierra'], ['T', 'Tango'], ['U', 'Uniform'], ['V', 'Victor'], ['W', 'Whiskey'], ['X', 'X-ray'], ['Y', 'Yankee'], ['Z', 'Zulu'],
  ['0', 'Zero'], ['1', 'One'], ['2', 'Two'], ['3', 'Tree'], ['4', 'Fower'], ['5', 'Fife'], ['6', 'Six'], ['7', 'Seven'], ['8', 'Ait'], ['9', 'Niner']];
const LOG = 'fieldmap.radio.log';
let radioTab = 'phonetic';

export function radioView() {
  return {
    tab: null, title: 'Radio & comms', full: true,
    render(body) {
      add(body, segmented([{ id: 'phonetic', label: 'Phonetic' }, { id: 'prowords', label: 'Prowords' }, { id: 'formats', label: 'Formats' }, { id: 'log', label: 'Log' }], radioTab, (id) => { radioTab = id; app.panel.refresh(); }));
      if (radioTab === 'phonetic') return phonetic(body);
      if (radioTab === 'log') return radioLog(body);
      needContent(body, (c) => {
        const r = c.radio;
        if (!r) return add(body, note('No radio reference on this server.', 'muted'));
        if (radioTab === 'prowords') {
          const groups = [...new Set(r.prowords.map((p) => p.group))];
          add(body, groups.map((g) => h('div', {}, heading(g), h('table', { class: 'ref' }, r.prowords.filter((p) => p.group === g).map((p) => h('tr', {}, h('td', {}, p.word), h('td', {}, p.meaning)))))),
            r.tips?.length ? h('div', {}, heading('Good practice'), h('ul', {}, r.tips.map((t) => h('li', {}, t)))) : null,
            note(r.source, 'muted'));
        } else {
          add(body, r.formats.map((f) => formatCard(f)), note('Fill in what you know, then read it out or send it.', 'muted'));
        }
      });
    }
  };
}

function phonetic(body) {
  const input = h('input', { class: 'tool-input', type: 'text', placeholder: 'Type a call sign, plate or name to spell it', autocapitalize: 'characters', autocomplete: 'off', 'aria-label': 'Text to spell' });
  const out = h('p', { class: 'note', style: { fontSize: '18px', fontWeight: '600' } });
  const map = new Map(PHONETIC);
  input.addEventListener('input', () => { out.textContent = [...input.value.toUpperCase()].map((ch) => (ch === ' ' ? '/' : map.get(ch) ?? ch)).join(' '); });
  add(body, input, out, h('table', { class: 'ref' }, PHONETIC.map(([k, v]) => h('tr', {}, h('td', {}, k), h('td', {}, v)))));
}

function formatCard(f) {
  const inputs = f.lines.map((l) => h('input', { class: 'tool-input', type: 'text', placeholder: l.meaning, 'aria-label': l.meaning }));
  const text = () => [f.name.split('–')[0].trim(), ...f.lines.map((l, i) => `${l.key} – ${inputs[i].value.trim() || '…'}`)].join('\n');
  return h('div', { class: 'card' },
    h('h4', {}, f.name), f.source ? note(f.source, 'muted') : null,
    f.lines.map((l, i) => h('label', { class: 'tfield' }, h('span', {}, h('b', { style: { color: 'var(--text)' } }, l.key), ` – ${l.meaning}`), inputs[i])),
    h('div', { class: 'actions' }, button('Share', () => share(f.name, text()), 'primary', 'share'), button('Copy', () => copy(text()), '', 'copy'),
      button('Add to log', () => { addLog({ text: text().replace(/\n/g, ' / ') }); toast('Added to the radio log'); })));
}

const loadLog = () => read(LOG, []);
function addLog(e) { write(LOG, [...loadLog(), { t: Date.now(), from: '', to: '', ...e }].slice(-500)); }

function radioLog(body) {
  const log = loadLog();
  const from = h('input', { class: 'tool-input', type: 'text', placeholder: 'From', 'aria-label': 'From' });
  const to = h('input', { class: 'tool-input', type: 'text', placeholder: 'To', 'aria-label': 'To' });
  const text = h('textarea', { class: 'tool-input', rows: 2, placeholder: 'Message', 'aria-label': 'Message' });
  const time = (t) => new Date(t).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
  const logText = () => ['Radio log', ...loadLog().map((e) => `${new Date(e.t).toLocaleString([], { dateStyle: 'short', timeStyle: 'short' })}  ${e.from || '?'} → ${e.to || '?'}: ${e.text}`)].join('\n');
  add(body,
    h('div', { style: { display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '6px', marginTop: '10px' } }, from, to), h('div', { style: { marginTop: '6px' } }, text),
    h('div', { class: 'actions' },
      button('Log it', () => { if (!text.value.trim()) return toast('Type the message first.'); addLog({ from: from.value.trim(), to: to.value.trim(), text: text.value.trim() }); app.panel.refresh(); }, 'primary'),
      log.length ? button('Share log', () => share('Radio log', logText()), '', 'share') : null,
      log.length ? button('Clear', () => { if (confirm('Clear the whole radio log on this phone?')) { write(LOG, []); app.panel.refresh(); } }, 'danger', 'trash') : null),
    log.length ? h('table', { class: 'ref' }, h('tr', {}, h('th', {}, 'Time'), h('th', {}, 'From → To'), h('th', {}, 'Message')),
      [...log].reverse().map((e) => h('tr', {}, h('td', { class: 'mono' }, time(e.t)), h('td', {}, `${e.from || '?'} → ${e.to || '?'}`), h('td', {}, e.text))))
      : note('Log messages sent and received, with the time. Kept on this phone.', 'muted'));
}

// ------------------------------------------------------------------ Location

const POINTS = 'fieldmap.location.points';

export function locationView() {
  return {
    tab: null, title: 'Location', full: true,
    render(body) {
      const live = h('div', {});
      const draw = () => {
        const p = app.pos;
        if (!p) return set(live, note('Waiting for GPS… Allow location for this site if asked, and go outside or near a window for a better fix.', 'warn'));
        const age = Math.round((Date.now() - p.time) / 1000);
        const f = C.all(p.lat, p.lon);
        set(live,
          h('div', { class: 'card' },
            h('div', { class: 'card-row' },
              h('span', { class: `status-chip ${p.acc <= 20 ? 'ok' : p.acc <= 100 ? 'soon' : 'expired'}` }, `±${Math.round(p.acc)} m`),
              h('span', { class: 'row-detail' }, age < 5 ? 'Live' : `${age} s ago`),
              p.speed > 0.5 ? h('span', { class: 'row-detail' }, `${Math.round(p.speed * 3.6)} km/h${p.heading != null ? ` ${C.compass(p.heading)}` : ''}`) : null),
            h('table', { class: 'ref' }, C.FORMATS.map((x) => h('tr', {}, h('td', {}, x.label), h('td', { class: 'mono' }, f[x.id]),
              h('td', {}, h('button', { class: 'btn small', type: 'button', onclick: () => copy(f[x.id], `${x.label} copied`) }, 'Copy')))))));
      };
      const points = read(POINTS, []);
      add(body, live,
        h('div', { class: 'actions' },
          button('Send my location', () => sendMyLocation(), 'primary', 'share'),
          button('Save this point', () => {
            if (!app.pos) return toast('No GPS fix yet.');
            const name = prompt('Name for this point:', `Point ${points.length + 1}`);
            if (name === null) return;
            write(POINTS, [...read(POINTS, []), { id: uid(), name: name.trim() || 'Point', lat: app.pos.lat, lon: app.pos.lon, acc: app.pos.acc, t: Date.now() }]);
            app.panel.refresh();
          }, '', 'pin'),
          button('Show on the map', () => import('./home.js').then((m) => { m.openTool('map'); if (app.pos) import('./app.js').then((a) => a.focus(app.pos.lat, app.pos.lon, 16)); }), '')),
        points.length ? h('div', {}, heading('Saved points'), [...points].reverse().map((pt) => h('div', { class: 'card' },
          h('h4', {}, pt.name),
          note(`${C.decimal(pt.lat, pt.lon)} · MGRS ${C.mgrs(pt.lat, pt.lon)} · ±${Math.round(pt.acc)} m · ${stamp(pt.t)}`, 'muted'),
          h('div', { class: 'actions small' },
            button('Share', () => share(pt.name, C.dispatchText(pt.name, pt.lat, pt.lon)), 'small', 'share'),
            button('On the map', () => import('./home.js').then((m) => { m.openTool('map'); import('./app.js').then((a) => a.select(pt.lat, pt.lon)); }), 'small'),
            button('Delete', () => { if (confirm(`Delete “${pt.name}”?`)) { write(POINTS, read(POINTS, []).filter((x) => x.id !== pt.id)); app.panel.refresh(); } }, 'danger small'))))) : null,
        note('To find coordinates someone gave you (MGRS, UTM, DMS…), type them in the map’s search.', 'muted'));
      draw();
      const tick = setInterval(() => { if (!live.isConnected) clearInterval(tick); else draw(); }, 2000);
    }
  };
}
