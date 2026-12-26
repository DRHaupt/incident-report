// The Manage page: upload and remove the files this server shares with phones and PCs (AED lists, cell coverage,
// repeaters, event files). Needs the access code (like the map) and then the admin password. Big files go up in
// pieces, because Cloudflare's tunnel refuses a request over 100 MB.

const root = document.getElementById('app');
const signout = document.getElementById('signout');
let status = null;
let polling = null;
const uploads = new Map(); // kind → { name, sent, total } while one is going up

function h(tag, props = {}, ...children) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(props ?? {})) {
    if (v == null || v === false) continue;
    if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else if (k === 'class') el.className = v;
    else el.setAttribute(k, v === true ? '' : v);
  }
  for (const c of children.flat()) if (c != null && c !== false) el.append(c instanceof Node ? c : String(c));
  return el;
}

const size = (b) => b >= 1e9 ? `${(b / 1e9).toFixed(1)} GB` : b >= 1e6 ? `${(b / 1e6).toFixed(1)} MB` : `${Math.max(1, Math.round(b / 1e3))} KB`;
const n = (count, one, many = one + 's') => `${count.toLocaleString()} ${count === 1 ? one : many}`;
const when = (s) => s ? new Date(s).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' }) : '';

async function call(method, url, body, raw) {
  // A request that never finishes (a dropped connection, a proxy holding it) shows as an error instead of
  // "Sending…" for ever. Upload pieces get longer: 16 MB on a slow phone connection takes a while.
  const abort = new AbortController();
  const limit = setTimeout(() => abort.abort(), raw ? 180000 : 30000);
  let res;
  try {
    // A file piece is read into memory first: Safari can stall sending a slice of a file picked from iCloud Drive.
    const payload = raw ? await raw.arrayBuffer() : body !== undefined ? JSON.stringify(body) : undefined;
    res = await fetch(url, {
      method, credentials: 'same-origin', signal: abort.signal,
      headers: raw ? { 'Content-Type': 'application/octet-stream' } : body !== undefined ? { 'Content-Type': 'application/json' } : {},
      body: payload
    });
  } catch (e) {
    const err = new Error(e.name === 'AbortError' ? 'No answer from the server (timed out). Check the connection and try again.' : `Couldn’t reach the server (${e.message}).`);
    err.status = 0;
    throw err;
  } finally {
    clearTimeout(limit);
  }
  let data = null;
  try { data = await res.json(); } catch { /* not JSON */ }
  if (!res.ok) {
    const err = new Error(data?.error && data.error !== 'code' && data.error !== 'admin' ? data.error : `The server said ${res.status}.`);
    err.status = res.status;
    err.code = data?.error;
    throw err;
  }
  return data;
}

async function load() {
  try {
    status = await call('GET', '/api/admin/status');
  } catch (e) {
    if (e.status === 401) return showAccessCode();
    root.replaceChildren(h('p', { class: 'err' }, `Can’t reach the server: ${e.message}`));
    return;
  }
  signout.hidden = !status.signedIn;
  if (!status.enabled) {
    root.replaceChildren(h('div', { class: 'card' }, h('h2', {}, 'The Manage page is turned off'),
      h('p', {}, 'Set an admin password on the server to use it: add "AdminCode": "your password" to the FieldMap section of /etc/fieldmap-web/appsettings.json, then run sudo systemctl restart fieldmap-web.'),
      h('p', { class: 'muted' }, 'Use a different password from the access code phones use: anyone with the admin password can change what every phone and PC sees.')));
    return;
  }
  if (!status.signedIn) return showSignIn();
  render();
  schedulePoll();
}

function signInForm(title, text, placeholder, submit) {
  const input = h('input', { type: 'password', placeholder, autocomplete: 'current-password' });
  const msg = h('p', { class: 'err', hidden: true });
  const go = async () => {
    msg.hidden = true;
    try { await submit(input.value); load(); } catch (e) { msg.textContent = e.message; msg.hidden = false; }
  };
  input.addEventListener('keydown', (e) => { if (e.key === 'Enter') go(); });
  root.replaceChildren(h('div', { class: 'card signin' }, h('h2', {}, title), h('p', { class: 'muted' }, text), input, msg,
    h('div', { class: 'row' }, h('button', { class: 'primary', type: 'button', onclick: go }, 'Sign in'))));
  setTimeout(() => input.focus(), 50);
}

const showAccessCode = () => signInForm('Field Map server', 'Enter the access code for this server (the one phones use).', 'Access code',
  (code) => call('POST', '/api/login', { code }));

const showSignIn = () => signInForm('Admin password', 'Uploading or removing shared files needs the admin password set on the server (AdminCode).', 'Admin password',
  (code) => call('POST', '/api/admin/login', { code }));

signout.addEventListener('click', async () => { await call('POST', '/api/admin/logout').catch(() => {}); load(); });

// ------------------------------------------------------------------ the page

function render() {
  const lib = status.library;
  const busy = status.busy;
  root.replaceChildren(
    h('p', { class: 'muted' }, 'Everything here is shared: phones see it on the map, and Field Map on PCs downloads it when “Use files from the shared data server” is turned on (Map data window). Changes go one at a time; the log at the bottom shows what happened.'),
    healthEl, aedCard(lib), coverageCard(lib), repeaterCard(lib), eventCard(lib), rebuildCard(lib, busy), jobsCard());
  if (!healthTimer) loadHealth();
}

// ------------------------------------------------------------------ server status

// One card, kept across re-renders and refreshed on its own every 30 seconds.
const healthEl = h('div', { class: 'card status-card' }, h('h2', {}, 'Server status'), h('p', { class: 'muted' }, 'Checking…'));
let healthTimer = null;
let healthOpen = { feeds: false, problems: false };
const LEVEL = { ok: 'Working', warn: 'Check', bad: 'Problem', off: 'Off' };

async function loadHealth() {
  clearTimeout(healthTimer);
  try {
    showHealth(await call('GET', '/api/admin/health'));
  } catch (e) {
    if (e.status === 401 || e.status === 403) { healthTimer = null; return; }
    healthEl.replaceChildren(h('h2', {}, 'Server status'), h('p', { class: 'err' }, `Couldn’t read the status: ${e.message}`));
  }
  healthTimer = setTimeout(loadHealth, document.visibilityState === 'hidden' ? 120000 : 30000);
}
document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible' && healthTimer) loadHealth(); });

function dot(level) {
  return h('span', { class: `dot lvl-${level}`, title: LEVEL[level] ?? level, 'aria-label': LEVEL[level] ?? level });
}

function toggleList(key, label, items) {
  const d = h('details', { open: healthOpen[key] || undefined }, h('summary', {}, label), items);
  d.addEventListener('toggle', () => { healthOpen[key] = d.open; });
  return d;
}

function showHealth(s) {
  const summary = s.overall === 'ok' ? 'Everything is working.' : s.overall === 'warn' ? 'Working, with something to check.' : 'Something needs attention.';
  const rows = s.parts.map((p) => h('li', {}, dot(p.level),
    h('div', { class: 'grow' }, h('strong', {}, p.name), ' – ', p.text, p.detail ? h('div', { class: 'muted' }, p.detail) : null)));
  healthEl.replaceChildren(
    h('h2', {}, dot(s.overall), ' Server status'),
    h('p', { class: 'muted' }, `${summary} Checked ${new Date(s.checkedUtc).toLocaleTimeString([], { timeStyle: 'short' })}.`),
    h('ul', { class: 'items status' }, rows),
    s.feeds.length ? toggleList('feeds', `Live feeds (${s.feeds.length})`,
      h('ul', { class: 'items status' }, s.feeds.map((f) => h('li', {}, dot(f.level), h('div', { class: 'grow' }, h('strong', {}, f.name), ' – ', f.text))))) : null,
    toggleList('problems', `Latest warnings and errors (${s.problems.length})`, s.problems.length
      ? h('ul', { class: 'items status' }, s.problems.map((p) => h('li', {}, dot(p.level === 'error' ? 'bad' : 'warn'),
        h('div', { class: 'grow' }, h('span', { class: 'muted' }, `${when(p.time)} · ${p.source}`), h('div', {}, p.message)))))
      : h('p', { class: 'muted' }, 'None since the server started.')),
    h('div', { class: 'row' }, h('button', { type: 'button', onclick: loadHealth }, 'Check again')));
}

function itemList(items, line) {
  if (!items.length) return h('p', { class: 'muted' }, 'None yet.');
  return h('ul', { class: 'items' }, items.map(line));
}

function removeButton(kind, id, what) {
  return h('button', {
    class: 'danger', type: 'button', title: `Remove ${what}`,
    onclick: async () => {
      if (!confirm(`Remove ${what} from the server? Phones and PCs stop showing it.`)) return;
      try { await call('DELETE', `/api/admin/shared/${kind}/${id}`); await refresh(); } catch (e) { alert(e.message); }
    }
  }, 'Remove');
}

// Safari on iPhone and iPad greys out files whose type it doesn't know (.kml, .kmz, .geojson, .gpx) when the picker is
// limited to a list of types, so there the picker allows any file; the server checks the type anyway.
const iOS = /iPad|iPhone|iPod/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);

function uploadControls(kind, accept, options = () => ({}), extra = []) {
  const input = h('input', { type: 'file', accept: iOS ? null : accept, hidden: true });
  const up = uploads.get(kind);
  const progress = up ? h('div', {}, h('progress', { max: up.total, value: up.sent }), h('p', { class: 'muted' }, `Sending ${up.name}: ${size(up.sent)} of ${size(up.total)}`)) : null;
  input.addEventListener('change', async () => {
    const file = input.files?.[0];
    if (file) await upload(kind, file, options());
  });
  return h('div', {}, ...extra,
    h('div', { class: 'row' }, h('button', { class: 'primary', type: 'button', disabled: !!up, onclick: () => input.click() }, up ? 'Uploading…' : 'Upload a file'), input),
    progress);
}

function aedCard(lib) {
  const source = h('input', { type: 'text', placeholder: 'e.g. City of Calgary AEDs (optional; the file name otherwise)' });
  return h('section', { class: 'card' },
    h('h2', {}, 'AED lists'),
    h('p', { class: 'muted' }, 'CSV, Excel (.xlsx), GeoJSON, KML or GPX. Sites listed by street address are placed with this server’s address search (shown as approximate); the ones that can’t be placed are listed for checking. Uploading a file with the same name replaces it.'),
    itemList(lib.aed, (a) => h('li', {},
      h('div', { class: 'grow' }, h('strong', {}, a.name), h('div', { class: 'muted' }, `${n(a.sites, 'site')} · ${a.file} · ${when(a.updated)}`),
        a.notPlaced ? h('div', { class: 'muted' }, `${n(a.notPlaced, 'site')} couldn’t be placed: `,
          h('a', { href: `/api/admin/not-placed/${encodeURIComponent(a.notPlacedFile)}`, download: a.notPlacedFile }, 'download the list')) : null),
      removeButton('aed', a.id, `the AED list “${a.name}”`))),
    uploadControls('aed', '.csv,.xlsx,.geojson,.json,.kml,.kmz,.gpx', () => ({ source: source.value.trim() }),
      [h('label', {}, 'Name shown for these AEDs'), source]),
    lib.aed.length ? h('p', { class: 'muted' }, 'Phones see AED changes after “Rebuild map data” below (or the nightly update). PCs get them at their next check.') : null);
}

function coverageCard(lib) {
  const c = lib.coverage;
  return h('section', { class: 'card' },
    h('h2', {}, 'Cell coverage'),
    h('p', { class: 'muted' }, 'Carrier coverage maps as KML, KMZ or GeoJSON (for example the ISED / CRTC national coverage files). All the files below are combined into one layer, clipped to the installed regions. Large files take a few minutes to build.'),
    c.built ? h('p', {}, h('strong', {}, 'Layer: '), `${c.description || 'built'} · ${size(c.bytes)} · ${when(c.updated)}`) : h('p', { class: 'muted' }, 'No coverage layer yet.'),
    itemList(c.sources, (s) => h('li', {},
      h('div', { class: 'grow' }, h('strong', {}, s.file), h('div', { class: 'muted' }, `${size(s.bytes)} · ${when(s.updated)}`)),
      removeButton('coverage-source', s.id, `the coverage file “${s.file}”`))),
    c.built && !c.sources.length ? h('div', { class: 'row' }, removeButton('coverage', 'coverage', 'the cell coverage layer')) : null,
    uploadControls('coverage', '.kml,.kmz,.geojson,.json'));
}

function repeaterCard(lib) {
  const type = h('select', {}, h('option', { value: 'own' }, 'Our repeaters'), h('option', { value: 'event' }, 'Event repeaters'), h('option', { value: 'amateur' }, 'Amateur (our own list)'));
  return h('section', { class: 'card' },
    h('h2', {}, 'Repeaters'),
    h('p', { class: 'muted' }, 'A CSV with name, frequency, offset or input, tone and latitude/longitude (or a town name), or a repeaters.json copied from Field Map on a PC. RepeaterBook exports can’t be shared from a server (their terms): import those on each PC instead.'),
    itemList(lib.repeaters, (g) => h('li', {},
      h('div', { class: 'grow' }, h('strong', {}, g.name), h('div', { class: 'muted' }, `${n(g.count, 'repeater')} · ${g.kinds}`)),
      removeButton('repeaters', g.id, `the ${g.count} repeaters from “${g.name}”`))),
    uploadControls('repeaters', '.csv,.txt,.json', () => ({ type: type.value }), [h('label', {}, 'These are'), type]));
}

function eventCard(lib) {
  return h('section', { class: 'card' },
    h('h2', {}, 'Event files'),
    h('p', { class: 'muted' }, 'KML, KMZ, GPX, GeoJSON or CSV: first-aid posts, routes, areas. Phones list them under Layers; PCs add them as layers.'),
    itemList(lib.events, (e) => h('li', {},
      h('div', { class: 'grow' }, h('strong', {}, e.name), h('div', { class: 'muted' }, `${e.summary} · ${e.file} · ${size(e.bytes)}`)),
      removeButton('events', e.id, `the event file “${e.file}”`))),
    uploadControls('events', '.kml,.kmz,.gpx,.geojson,.json,.csv'));
}

function rebuildCard(lib, busy) {
  const can = lib.regions.filter((r) => r.canRebuild);
  return h('section', { class: 'card' },
    h('h2', {}, 'Rebuild map data'),
    h('p', { class: 'muted' }, `Rebuilds ${can.length ? can.map((r) => r.name).join(', ') : 'the installed regions'} from the downloads already on the server, so phones see AED changes now instead of after the nightly update. Takes a few minutes per region; phones keep using the current data until it’s done.`),
    lib.regions.some((r) => !r.canRebuild) ? h('p', { class: 'warn' }, `Not possible here for ${lib.regions.filter((r) => !r.canRebuild).map((r) => r.name).join(', ')} (its downloads aren’t on this server); the nightly update will include the changes.`) : null,
    h('div', { class: 'row' }, h('button', {
      type: 'button', disabled: busy || !can.length,
      onclick: async () => { try { await call('POST', '/api/admin/rebuild'); await refresh(); } catch (e) { alert(e.message); } }
    }, busy ? 'Working…' : 'Rebuild map data now')));
}

function jobsCard() {
  return h('section', { class: 'card' },
    h('h2', {}, 'Recent changes'),
    !status.jobs.length ? h('p', { class: 'muted' }, 'Nothing yet.') : h('ul', { class: 'items jobs' }, status.jobs.map((j) => h('li', {},
      h('div', {}, h('span', { class: `state ${j.state}` }, j.state), ' ', h('strong', {}, j.title), ' ', h('span', { class: 'muted' }, when(j.finished ?? j.queued))),
      j.log.length ? h('div', { class: 'log' }, j.log.join('\n')) : null))));
}

// ------------------------------------------------------------------ uploads and refresh

async function upload(kind, file, options) {
  const chunk = status.chunkBytes;
  if (file.size > status.maxUploadMb * 1024 * 1024) return alert(`Files up to ${status.maxUploadMb.toLocaleString()} MB can be uploaded.`);
  const id = [...crypto.getRandomValues(new Uint8Array(16))].map((b) => b.toString(16).padStart(2, '0')).join('');
  const total = Math.max(1, Math.ceil(file.size / chunk));
  const extra = new URLSearchParams(Object.entries(options).filter(([, v]) => v));
  const state = { name: file.name, sent: 0, total: file.size };
  uploads.set(kind, state);
  render();
  try {
    for (let i = 0; i < total; i++) {
      const piece = file.slice(i * chunk, Math.min(file.size, (i + 1) * chunk));
      const url = `/api/admin/upload?id=${id}&index=${i}&total=${total}&kind=${kind}&name=${encodeURIComponent(file.name)}${extra.size ? '&' + extra : ''}`;
      for (let attempt = 1; ; attempt++) {
        try { await call('POST', url, undefined, piece); break; }
        catch (e) {
          if (attempt >= 3 || (e.status && e.status < 500 && e.status !== 408)) throw e; // status 0: no answer, try again
          await new Promise((r) => setTimeout(r, 1500 * attempt));
        }
      }
      state.sent = Math.min(file.size, (i + 1) * chunk);
      render();
    }
  } catch (e) {
    alert(`${file.name} wasn’t uploaded: ${e.message}`);
  } finally {
    uploads.delete(kind);
    await refresh();
  }
}

async function refresh() {
  try {
    status = await call('GET', '/api/admin/status');
  } catch (e) {
    if (e.status === 401 || e.status === 403) return load();
    return;
  }
  if (!status.signedIn) return load();
  render();
  schedulePoll();
}

function schedulePoll() {
  clearTimeout(polling);
  if (status?.busy) polling = setTimeout(refresh, 1500);
}

load();
