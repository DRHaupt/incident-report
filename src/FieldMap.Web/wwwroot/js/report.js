// Incident reports on the phone: the same report forms as Incident Report Manager on Windows (served by the server
// from its form catalogue), filled in here, kept on this phone as drafts, then shared, emailed or printed / saved as
// PDF. Values are stored the way the Windows app stores them (dates yyyy-MM-dd, times HH:mm, lists "; "-separated).

import { app } from './app.js';
import { getJson } from './api.js';
import * as C from './coords.js';
import { h, add, set, note, button, heading, toast, copy, row, segmented } from './ui.js';

const KEY = 'fieldmap.reports';
const SKEY = 'fieldmap.report.settings';
const read = (k, d) => { try { return JSON.parse(localStorage.getItem(k) ?? 'null') ?? d; } catch { return d; } };
const write = (k, v) => {
  try { localStorage.setItem(k, JSON.stringify(v)); return true; } catch { toast('This phone’s storage is full: the report wasn’t saved. Share or delete old reports.', 6000); return false; }
};
const loadReports = () => read(KEY, []);
const saveReports = (list) => write(KEY, list);
const settings = () => ({ prefix: 'IR', organisation: '', name: '', ...read(SKEY, {}) });

const pad = (n, w = 2) => String(n).padStart(w, '0');
const isoDate = (d = new Date()) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
const isoTime = (d = new Date()) => `${pad(d.getHours())}:${pad(d.getMinutes())}`;
const stamp = (ms) => new Date(ms).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' });

let forms = null;
async function loadForms() {
  if (forms) return forms;
  const d = await getJson('/api/report/forms');
  forms = { list: d.forms, byCode: new Map(d.forms.map((f) => [f.code, f])) };
  return forms;
}
const formOf = (code) => forms?.byCode.get(code);

export function reportCounts() {
  const list = loadReports();
  return { drafts: list.filter((r) => r.status === 'Draft').length, total: list.length };
}

function nextNumber(prefix) {
  const stem = `${prefix || 'IR'}-${new Date().getFullYear()}-`;
  const max = loadReports().filter((r) => r.number.startsWith(stem)).reduce((m, r) => Math.max(m, parseInt(r.number.slice(stem.length), 10) || 0), 0);
  return `${stem}${pad(max + 1, 5)}`;
}

/** Shows `draw` once the forms are loaded (first use needs the server; afterwards they're kept for offline use). */
function needForms(body, draw) {
  if (forms) return draw();
  add(body, note('Loading the report forms…', 'muted'));
  loadForms().then(() => app.panel.refresh()).catch((e) => set(body, note(`Couldn’t load the report forms: ${e.message}`, 'warn')));
}

// ------------------------------------------------------------------ list

let filter = 'all';

export function reportView() {
  return {
    tab: null, title: 'Incident reports', full: true,
    render(body) {
      needForms(body, () => {
        const all = loadReports().sort((a, b) => b.modified - a.modified);
        const shown = all.filter((r) => filter === 'all' || (filter === 'drafts' ? r.status === 'Draft' : r.status !== 'Draft'));
        add(body,
          h('div', { class: 'actions' }, button('New report', () => app.panel.show(pickFormView(), { push: true }), 'primary'),
            button('Settings', () => app.panel.show(reportSettingsView(), { push: true }))),
          all.length ? segmented([{ id: 'all', label: `All (${all.length})` }, { id: 'drafts', label: `Drafts (${all.filter((r) => r.status === 'Draft').length})` }, { id: 'done', label: 'Submitted' }], filter, (id) => { filter = id; app.panel.refresh(); }) : null,
          shown.length ? shown.map((r) => h('button', { class: 'row', type: 'button', onclick: () => app.panel.show(editorView(r.id), { push: true }) },
            h('span', { class: 'row-text' },
              h('span', { class: 'row-title' }, r.values.title || '(no title yet)'),
              h('span', { class: 'row-detail' }, `${r.number} · ${formOf(r.formCode)?.name ?? r.formCode} · ${stamp(r.modified)}`)),
            h('span', { class: `status-chip ${r.status}` }, r.status)))
            : note(all.length ? 'None here.' : 'No reports on this phone yet. Tap New report and choose a form: the same forms as Incident Report Manager on Windows.', 'muted'),
          note('Reports are kept on this phone until you delete them. Share, email or print each one (Print can save a PDF) to hand it in.', 'muted'));
      });
    }
  };
}

function reportSettingsView() {
  return {
    tab: null, title: 'Report settings', full: true,
    render(body) {
      const s = settings();
      const name = h('input', { type: 'text', value: s.name || app.settings.teamName || '', autocomplete: 'name' });
      const org = h('input', { type: 'text', value: s.organisation });
      const prefix = h('input', { type: 'text', value: s.prefix, maxlength: 8, autocapitalize: 'characters' });
      add(body,
        h('label', { class: 'tfield' }, h('span', {}, 'Your name (filled in as “Reported by”)'), name),
        h('label', { class: 'tfield' }, h('span', {}, 'Organisation (printed at the top)'), org),
        h('label', { class: 'tfield' }, h('span', {}, 'Report number prefix'), prefix),
        note('Numbers are PREFIX-YEAR-00001 on this phone. Give each phone its own prefix (e.g. U3 for Unit 3) so numbers from different phones don’t clash.', 'muted'),
        h('div', { class: 'actions' }, button('Save', () => {
          write(SKEY, { name: name.value.trim(), organisation: org.value.trim(), prefix: prefix.value.trim().toUpperCase().replace(/[^A-Z0-9]/g, '') || 'IR' });
          app.panel.back();
        }, 'primary')));
    }
  };
}

// ------------------------------------------------------------------ choose a form

function pickFormView() {
  return {
    tab: null, title: 'Choose a form', full: true,
    render(body) {
      const input = h('input', { type: 'search', class: 'search-input', placeholder: 'Search forms: injury, vehicle, near miss…', autocomplete: 'off', 'aria-label': 'Search forms' });
      const list = h('div', { class: 'list' });
      const draw = () => {
        const q = input.value.trim().toLowerCase();
        const hits = forms.list.filter((f) => !q || `${f.name} ${f.category} ${f.description} ${f.code}`.toLowerCase().includes(q));
        const cats = [...new Set(hits.map((f) => f.category))];
        set(list, hits.length ? cats.map((c) => h('div', {}, heading(c), hits.filter((f) => f.category === c).map((f) => row({
          title: f.name, detail: f.description, right: f.code, onClick: () => createReport(f)
        })))) : note('No form matches. Try “General Incident Report”.', 'muted'));
      };
      input.addEventListener('input', draw);
      add(body, h('div', { class: 'search-box' }, input), list);
      draw();
    }
  };
}

function createReport(form) {
  const s = settings();
  const now = new Date();
  const values = { incident_date: isoDate(now), incident_time: isoTime(now), date_reported: isoDate(now) };
  if (s.name || app.settings.teamName) values.reporter_name = s.name || app.settings.teamName;
  const r = { id: crypto.randomUUID ? crypto.randomUUID() : String(Date.now()), number: nextNumber(s.prefix), formCode: form.code, status: 'Draft', created: Date.now(), modified: Date.now(), values, drawn: {} };
  if (!saveReports([...loadReports(), r])) return;
  app.panel.back();
  app.panel.show(editorView(r.id), { push: true });
}

// ------------------------------------------------------------------ the form

function editorView(id) {
  let timer;
  return {
    tab: null, title: 'Report', full: true,
    dispose: () => clearTimeout(timer),
    render(body) {
      needForms(body, () => {
        const r = loadReports().find((x) => x.id === id);
        if (!r) return add(body, note('This report was deleted.', 'muted'));
        const form = formOf(r.formCode);
        if (!form) return add(body, note(`This server doesn’t have form ${r.formCode} any more.`, 'warn'));
        const locked = r.status !== 'Draft';
        const status = h('p', { class: 'note muted' });
        const showSaved = () => { status.textContent = `${r.number} · ${r.status} · saved ${new Date(r.modified).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}`; };
        const persist = () => {
          r.modified = Date.now();
          const list = loadReports();
          const i = list.findIndex((x) => x.id === id);
          if (i >= 0) list[i] = r; else list.push(r);
          if (saveReports(list)) showSaved();
        };
        const changed = () => { clearTimeout(timer); timer = setTimeout(persist, 400); };
        const fieldEls = new Map();

        add(body,
          h('h3', { class: 'sub' }, form.name),
          note(form.description, 'muted'),
          status,
          locked ? note(`This report is marked ${r.status}. Reopen it to change anything.`, 'warn') : null,
          form.sections.map((s) => h('section', {}, heading(s.title), s.fields.map((f) => {
            const el = fieldEditor(f, r, changed, locked);
            fieldEls.set(f.key, el);
            return el;
          }))),
          h('div', { class: 'actions' },
            locked
              ? button('Reopen as draft', () => { r.status = 'Draft'; persist(); app.panel.refresh(); })
              : button('Mark as submitted', () => {
                persist();
                const missing = form.sections.flatMap((s) => s.fields).filter((f) => f.required && !String(r.values[f.key] ?? '').trim());
                fieldEls.forEach((el, key) => el.classList.toggle('invalid', missing.some((f) => f.key === key)));
                if (missing.length) {
                  fieldEls.get(missing[0].key)?.scrollIntoView({ behavior: 'smooth', block: 'center' });
                  return toast(`${missing.length} required field${missing.length === 1 ? '' : 's'} still empty (marked in red).`, 4000);
                }
                r.status = 'Submitted'; persist(); app.panel.refresh();
                toast('Marked as submitted. Share, email or print it to hand it in.');
              }, 'primary'),
            button('Share', () => shareReport(r, form), '', 'share'),
            button('Email', () => emailReport(r, form)),
            button('Print / PDF', () => printReport(r, form), '', 'file'),
            button('Delete', () => {
              if (!confirm(`Delete report ${r.number}? This can’t be undone.`)) return;
              saveReports(loadReports().filter((x) => x.id !== id));
              app.panel.back();
            }, 'danger', 'trash')));
        showSaved();
      });
    }
  };
}

const toDateTimeLocal = (v) => (v ? v.replace(' ', 'T') : '');
const fromDateTimeLocal = (v) => (v ? v.replace('T', ' ').slice(0, 16) : '');

function fieldEditor(f, r, changed, locked) {
  const v = r.values[f.key] ?? '';
  const setValue = (val) => { if (val) r.values[f.key] = val; else delete r.values[f.key]; changed(); };
  const label = h('span', {}, f.label, f.required ? h('b', {}, ' *') : null);
  const wrap = (input, extra) => h('label', { class: 'tfield' }, label, input, f.hint ? h('small', { class: 'row-detail' }, f.hint) : null, extra);
  const simple = (type, attrs = {}, get = (el) => el.value.trim(), put = (x) => x) => {
    const el = h('input', { type, value: put(v), disabled: locked, ...attrs });
    el.addEventListener('input', () => setValue(get(el)));
    return el;
  };

  switch (f.type) {
    case 'MultiLine': {
      const el = h('textarea', { rows: 4, disabled: locked }, v);
      el.addEventListener('input', () => setValue(el.value.trim()));
      return wrap(el);
    }
    case 'Number': return wrap(simple('text', { inputmode: 'decimal' }));
    case 'Date': return wrap(simple('date'));
    case 'Time': return wrap(simple('time'));
    case 'DateTime': return wrap(simple('datetime-local', {}, (el) => fromDateTimeLocal(el.value), toDateTimeLocal));
    case 'Phone': return wrap(simple('tel', { autocomplete: 'tel' }));
    case 'Email': return wrap(simple('email', { autocomplete: 'email', autocapitalize: 'off' }));
    case 'Choice': {
      const el = h('select', { disabled: locked }, h('option', { value: '' }, '—'), (f.options ?? []).map((o) => h('option', { value: o, selected: o === v }, o)));
      el.addEventListener('change', () => setValue(el.value));
      return wrap(el);
    }
    case 'YesNo': case 'MultiChoice': {
      const multi = f.type === 'MultiChoice';
      const opts = multi ? f.options ?? [] : ['Yes', 'No', 'Unknown'];
      const chosen = new Set(multi ? v.split(';').map((x) => x.trim()).filter(Boolean) : [v]);
      const name = `f-${f.key}-${Math.random().toString(36).slice(2, 7)}`;
      const box = h('div', { class: 'choices', role: multi ? 'group' : 'radiogroup' }, opts.map((o) => {
        const input = h('input', { type: multi ? 'checkbox' : 'radio', name, value: o, checked: chosen.has(o), disabled: locked });
        input.addEventListener('change', () => {
          if (multi) setValue([...box.querySelectorAll('input:checked')].map((x) => x.value).join('; '));
          else setValue(input.value);
        });
        return h('label', {}, input, o);
      }));
      // A label wrapping several inputs would toggle the first one on any tap: use a div.
      return h('div', { class: 'tfield' }, label, box);
    }
    case 'CheckBox': {
      const input = h('input', { type: 'checkbox', checked: v === 'Yes', disabled: locked });
      input.addEventListener('change', () => setValue(input.checked ? 'Yes' : ''));
      return h('label', { class: 'check-line' }, input, h('span', {}, f.label));
    }
    case 'Signature': return signatureField(f, r, changed, locked, label);
    case 'ReportLink': {
      const listId = `rl-${f.key}`;
      const el = simple('text', { list: listId, placeholder: 'Report number, e.g. IR-2026-00001' });
      return wrap(el, h('datalist', { id: listId }, loadReports().filter((x) => x.id !== r.id).map((x) => h('option', { value: x.number }, x.values.title || ''))));
    }
    default: {
      const el = simple('text');
      if (f.key === 'location' && !locked) {
        const here = button('Use my location', () => {
          if (!app.pos) return toast('No GPS fix yet.');
          el.value = `${C.decimal(app.pos.lat, app.pos.lon)} (MGRS ${C.mgrs(app.pos.lat, app.pos.lon)}, ±${Math.round(app.pos.acc)} m)`;
          setValue(el.value);
        }, 'small', 'pin');
        return wrap(el, h('div', { class: 'actions small' }, here));
      }
      return wrap(el);
    }
  }
}

/** The Windows app stores a signature as the typed name; the phone also keeps a drawn signature for printing. */
function signatureField(f, r, changed, locked, label) {
  r.drawn ??= {};
  const name = h('input', { type: 'text', value: r.values[f.key] ?? '', placeholder: 'Type full name', disabled: locked });
  name.addEventListener('input', () => { if (name.value.trim()) r.values[f.key] = name.value.trim(); else delete r.values[f.key]; changed(); });
  const area = h('div', {});
  const draw = () => {
    if (r.drawn[f.key]) {
      set(area, h('img', { class: 'sig-img', src: r.drawn[f.key], alt: 'Signature' }),
        locked ? null : h('div', { class: 'actions small' }, button('Clear signature', () => { delete r.drawn[f.key]; changed(); draw(); }, 'small')));
      return;
    }
    if (locked) return set(area);
    const canvas = h('canvas', { class: 'sig-pad', 'aria-label': 'Sign here with your finger' });
    let ctx, drawing = false, any = false;
    const pos = (e) => { const b = canvas.getBoundingClientRect(); return [e.clientX - b.left, e.clientY - b.top]; };
    requestAnimationFrame(() => {
      const ratio = window.devicePixelRatio || 1;
      canvas.width = canvas.clientWidth * ratio; canvas.height = canvas.clientHeight * ratio;
      ctx = canvas.getContext('2d'); ctx.scale(ratio, ratio);
      ctx.lineWidth = 2.2; ctx.lineCap = 'round'; ctx.lineJoin = 'round'; ctx.strokeStyle = '#111';
    });
    canvas.addEventListener('pointerdown', (e) => { drawing = true; any = true; canvas.setPointerCapture(e.pointerId); ctx.beginPath(); ctx.moveTo(...pos(e)); });
    canvas.addEventListener('pointermove', (e) => { if (!drawing) return; ctx.lineTo(...pos(e)); ctx.stroke(); });
    const end = () => { drawing = false; };
    canvas.addEventListener('pointerup', end);
    canvas.addEventListener('pointercancel', end);
    set(area, canvas, h('div', { class: 'actions small' },
      button('Keep signature', () => {
        if (!any) return toast('Sign in the box first.');
        // A small grey-scale PNG: enough to print, small enough to keep many reports on the phone.
        const out = document.createElement('canvas');
        out.width = 480; out.height = Math.round(480 * canvas.height / canvas.width);
        out.getContext('2d').drawImage(canvas, 0, 0, out.width, out.height);
        r.drawn[f.key] = out.toDataURL('image/png');
        changed(); draw();
      }, 'small primary'),
      button('Clear', () => { ctx.clearRect(0, 0, canvas.width, canvas.height); any = false; }, 'small')));
  };
  draw();
  return h('div', { class: 'tfield' }, label, name, h('small', { class: 'row-detail' }, 'Type the name, and sign below if you can.'), area);
}

// ------------------------------------------------------------------ hand it in: share, email, print

function display(f, raw) {
  if (!raw) return '';
  if (f.type === 'Date') { const d = new Date(`${raw}T00:00`); return isNaN(d) ? raw : d.toLocaleDateString(); }
  if (f.type === 'DateTime') { const d = new Date(raw.replace(' ', 'T')); return isNaN(d) ? raw : d.toLocaleString([], { dateStyle: 'short', timeStyle: 'short' }); }
  return raw;
}

function reportText(r, form) {
  const s = settings();
  const lines = [s.organisation, `${form.name} – ${r.number}`, `Status: ${r.status} · last changed ${stamp(r.modified)}`].filter(Boolean);
  for (const sec of form.sections) {
    const filled = sec.fields.filter((f) => r.values[f.key]);
    if (!filled.length) continue;
    lines.push('', sec.title.toUpperCase());
    for (const f of filled) lines.push(`${f.label}: ${display(f, r.values[f.key])}${f.type === 'Signature' && r.drawn?.[f.key] ? ' (signed)' : ''}`);
  }
  return lines.join('\n');
}

async function shareReport(r, form) {
  const text = reportText(r, form);
  if (navigator.share) {
    try { await navigator.share({ title: `${form.name} ${r.number}`, text }); return; } catch (e) { if (e.name === 'AbortError') return; }
  }
  copy(text, 'Report copied – paste it into an email or message');
}

function emailReport(r, form) {
  const subject = `${form.name} ${r.number}${r.values.title ? ` – ${r.values.title}` : ''}`;
  let text = reportText(r, form);
  if (text.length > 1800) { copy(text, 'The report is long: it was copied. Paste it into the email.'); text = '(Paste the report here.)'; }
  location.href = `mailto:?subject=${encodeURIComponent(subject)}&body=${encodeURIComponent(text)}`;
}

const esc = (s) => String(s ?? '').replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));

function printReport(r, form) {
  const s = settings();
  const sections = form.sections.map((sec) => {
    const rows = sec.fields.map((f) => {
      let val = esc(display(f, r.values[f.key]));
      if (f.type === 'Signature' && r.drawn?.[f.key]) val += `<br><img src="${r.drawn[f.key]}" alt="" style="max-height:70px">`;
      return `<tr><th>${esc(f.label)}${f.required ? ' *' : ''}</th><td>${val || '&nbsp;'}</td></tr>`;
    }).join('');
    return `<h2>${esc(sec.title)}</h2><table>${rows}</table>`;
  }).join('');
  const html = `<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>${esc(r.number)}</title>
<style>body{font:13px/1.4 -apple-system,Segoe UI,Roboto,sans-serif;color:#000;margin:24px}h1{font-size:20px;margin:0}h2{font-size:14px;margin:18px 0 4px;padding:4px 6px;background:#eee}
table{width:100%;border-collapse:collapse}th,td{border:1px solid #bbb;padding:5px 6px;text-align:left;vertical-align:top}th{width:38%;font-weight:600;background:#fafafa}
.meta{color:#444;margin:4px 0 12px}.bar{position:sticky;top:0;background:#fff;padding:8px 0;margin-bottom:8px}.bar button{font:inherit;padding:10px 16px}@media print{.bar{display:none}}</style></head>
<body><div class="bar"><button onclick="print()">Print / Save as PDF</button></div>
${s.organisation ? `<div>${esc(s.organisation)}</div>` : ''}<h1>${esc(form.name)}</h1>
<div class="meta">Report No. <b>${esc(r.number)}</b> · Form ${esc(form.code)} · ${esc(r.status)} · last changed ${esc(stamp(r.modified))}</div>${sections}
<p class="meta">Made with Field Toolkit on a phone.</p></body></html>`;
  const w = window.open('', '_blank');
  if (!w) {
    // Pop-ups blocked (or the installed app): download the page instead.
    const url = URL.createObjectURL(new Blob([html], { type: 'text/html' }));
    const a = h('a', { href: url, download: `${r.number}.html` });
    document.body.append(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 5000);
    return toast('Saved the report as a web page: open it and print.');
  }
  w.document.write(html);
  w.document.close();
  setTimeout(() => { try { w.focus(); w.print(); } catch { /* the page has its own Print button */ } }, 400);
}
