// Timers: stopwatches (tourniquet applied, seizure started) and countdowns (cool a burn for 20 minutes), with an
// optional reminder every N minutes – the Field Toolkit's Timers tool. Times are absolute, so a timer keeps counting
// while the page is closed; the first aid guide's timers ("Tourniquet applied") are the same list. Alerts sound and
// vibrate while Field Toolkit is open (a web page can't wake the phone when it's closed).

import { app } from './app.js';
import { h, add, set, note, button, heading, toast } from './ui.js';

const KEY = 'fieldmap.firstaid.timers'; // shared with the first aid guide
const PKEY = 'fieldmap.timer.presets';
const DEFAULT_PRESETS = [
  { name: 'Tourniquet', remind: 30 },
  { name: 'CPR', remind: 2 },
  { name: 'Road closure', remind: 15 },
  { name: 'Crew on duty', remind: 60 }
];

const read = (k, d) => { try { return JSON.parse(localStorage.getItem(k) ?? 'null') ?? d; } catch { return d; } };
const write = (k, v) => { try { localStorage.setItem(k, JSON.stringify(v)); } catch { /* storage blocked */ } };

// { id, label, mode: 'stopwatch'|'countdown', minutes (countdown), start (ms), remind (min), pausedAt?, pausedMs, alerted, reminders, ack }
const load = () => read(KEY, []).map((t) => ({ pausedMs: 0, remind: 0, reminders: 0, ...t }));
const saveAll = (list) => write(KEY, list);

export function addTimer({ label, mode = 'stopwatch', minutes = 0, remind = 0, start = Date.now() }) {
  const list = load();
  list.push({ id: Date.now() + Math.random(), label, mode, minutes, remind, start, pausedMs: 0, reminders: 0 });
  saveAll(list);
  toast(`${label} – ${mode === 'countdown' ? `${minutes} min countdown` : 'timer'} started`);
}

const elapsed = (t, now = Date.now()) => (t.pausedAt ?? now) - t.start - (t.pausedMs || 0);
const left = (t, now) => t.minutes * 60000 - elapsed(t, now);

export function timerSummary() {
  const list = load();
  return { running: list.filter((t) => !t.pausedAt).length, alarms: list.filter((t) => t.ringing).length };
}

const clock = (ms) => {
  const neg = ms < 0, s = Math.floor(Math.abs(ms) / 1000);
  const hh = Math.floor(s / 3600), mm = Math.floor((s % 3600) / 60), ss = s % 60;
  return `${neg ? '−' : ''}${hh ? `${hh}:` : ''}${String(mm).padStart(hh ? 2 : 1, '0')}:${String(ss).padStart(2, '0')}`;
};
const at = (ms) => new Date(ms).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });

// ------------------------------------------------------------------ alerts (checked every second while open)

let audio;
function beep(times = 3) {
  try {
    audio ??= new (window.AudioContext || window.webkitAudioContext)();
    audio.resume();
    for (let i = 0; i < times; i++) {
      const t0 = audio.currentTime + i * 0.35, o = audio.createOscillator(), g = audio.createGain();
      o.frequency.value = 880;
      g.gain.setValueAtTime(0.0001, t0);
      g.gain.exponentialRampToValueAtTime(0.6, t0 + 0.01);
      g.gain.exponentialRampToValueAtTime(0.0001, t0 + 0.25);
      o.connect(g).connect(audio.destination);
      o.start(t0); o.stop(t0 + 0.3);
    }
  } catch { /* no sound on this phone */ }
  navigator.vibrate?.([400, 150, 400, 150, 400]);
}

let alertTimer;
export function startTimerAlerts() {
  clearInterval(alertTimer);
  alertTimer = setInterval(checkAlerts, 1000);
}

function checkAlerts() {
  const list = load();
  let changed = false;
  const now = Date.now();
  for (const t of list) {
    if (t.pausedAt) continue;
    if (t.mode === 'countdown' && !t.alerted && left(t, now) <= 0) {
      t.alerted = true; t.ringing = true; changed = true;
      beep(5); toast(`⏰ ${t.label}: time’s up`, 8000);
    } else if (t.mode === 'stopwatch' && t.remind > 0) {
      const due = Math.floor(elapsed(t, now) / (t.remind * 60000));
      if (due > (t.reminders || 0)) {
        t.reminders = due; t.ringing = true; changed = true;
        beep(3); toast(`⏰ ${t.label}: ${clock(elapsed(t, now))} since ${at(t.start)}`, 8000);
      }
    }
  }
  if (changed) {
    saveAll(list);
    if (app.panel.current?.timers) app.panel.refresh();
  }
}

// ------------------------------------------------------------------ the page

export function timersView() {
  return {
    tab: null, title: 'Timers', full: true, timers: true,
    render(body) {
      const list = load();
      const presets = read(PKEY, DEFAULT_PRESETS);
      const live = h('div', {});
      const draw = () => {
        const now = Date.now(), items = load();
        set(live, items.length ? items.map((t) => timerCard(t, now)) : note('No timers running. Start one below.', 'muted'));
      };

      const label = h('input', { class: 'tool-input', type: 'text', placeholder: 'What is it for? (e.g. Tourniquet, patient 2)', 'aria-label': 'Timer name' });
      const name = (fallback) => label.value.trim() || fallback;
      add(body,
        live,
        heading('Start a timer'),
        label,
        h('div', { class: 'actions' },
          button('Stopwatch', () => { addTimer({ label: name('Stopwatch') }); label.value = ''; app.panel.refresh(); }, 'primary'),
          button('Started earlier…', () => {
            const ago = Number(prompt('How many minutes ago did it start?', '5'));
            if (!Number.isFinite(ago) || ago < 0) return;
            addTimer({ label: name('Stopwatch'), start: Date.now() - ago * 60000 }); label.value = ''; app.panel.refresh();
          })),
        h('div', { class: 'actions small' }, [1, 2, 5, 10, 15, 20, 30].map((m) =>
          button(`${m} min`, () => { addTimer({ label: name(`${m} min countdown`), mode: 'countdown', minutes: m }); label.value = ''; app.panel.refresh(); }, 'small'))),
        heading('Quick timers'),
        h('div', { class: 'actions small' }, presets.map((p) =>
          button(p.remind ? `${p.name} (every ${p.remind} min)` : p.name, () => { addTimer({ label: p.name, remind: p.remind || 0 }); app.panel.refresh(); }, 'small')),
          button('Edit…', () => editPresets(presets), 'small')),
        note('Alerts sound and vibrate while Field Toolkit is open on screen. Times are kept if you close it, so reopen it to check. Turn on More → Keep screen on for long timers.', 'muted'));
      draw();
      const tick = setInterval(() => { if (!live.isConnected) clearInterval(tick); else draw(); }, 1000);
    }
  };
}

function update(id, fn) {
  const list = load();
  const t = list.find((x) => x.id === id);
  if (!t) return;
  fn(t, list);
  saveAll(list.filter((x) => !x.removed));
  app.panel.refresh();
}

function timerCard(t, now) {
  const countdown = t.mode === 'countdown';
  const ms = countdown ? left(t, now) : elapsed(t, now);
  const done = countdown && ms <= 0;
  return h('div', { class: `card${t.ringing ? ' alarm' : ''}` },
    h('div', { class: 'card-row' },
      h('div', { class: 'grow' },
        h('h4', {}, t.label),
        h('div', { class: 'row-detail' }, countdown ? `${t.minutes} min countdown · ends ${at(t.start + t.pausedMs + t.minutes * 60000)}` : `Started ${at(t.start)}${t.remind ? ` · reminder every ${t.remind} min` : ''}`, t.pausedAt ? ' · PAUSED' : '')),
      h('div', { class: 'big-clock', style: { color: done ? 'var(--danger)' : '' } }, done ? `+${clock(-ms)}` : clock(ms))),
    h('div', { class: 'actions small' },
      t.ringing ? button('Got it', () => update(t.id, (x) => { x.ringing = false; }), 'primary small') : null,
      button(t.pausedAt ? 'Resume' : 'Pause', () => update(t.id, (x) => {
        if (x.pausedAt) { x.pausedMs += Date.now() - x.pausedAt; delete x.pausedAt; } else x.pausedAt = Date.now();
      }), 'small'),
      button('Copy', () => navigator.clipboard?.writeText(`${t.label}: ${countdown ? `${t.minutes} min countdown` : `started ${at(t.start)}`} – ${done ? 'time up' : clock(ms)}`).then(() => toast('Copied')), 'small'),
      button('Stop', () => { if (confirm(`Stop the “${t.label}” timer?`)) update(t.id, (x) => { x.removed = true; }); }, 'danger small')));
}

function editPresets(presets) {
  const text = prompt('Quick timers, one per line as “Name | remind every N minutes” (the number is optional):',
    presets.map((p) => (p.remind ? `${p.name} | ${p.remind}` : p.name)).join('\n'));
  if (text == null) return;
  // prompt() is one line on some phones: commas separate entries too.
  const list = text.split(/\n|,/).map((l) => l.trim()).filter(Boolean).map((l) => {
    const [n, r] = l.split('|').map((x) => x.trim());
    return { name: n, remind: Math.max(0, parseInt(r, 10) || 0) };
  });
  write(PKEY, list.length ? list : DEFAULT_PRESETS);
  app.panel.refresh();
}
