// ServiceBook for Windows – screens and navigation.
import { Catalog, Library, VinDecoder, Keys, dataBase } from './lib.js';
import { Garage, Settings, ServiceLog, Bookmarks, today, makeBackup, restoreBackup } from './store.js';
import { h, clear, icon, iconButton, spinner, message, toast, dialog, mb } from './ui.js';
import { SearchIndex } from './search.js';

const host = window.sbHost;
const S = {}; // app-wide singletons: catalog, library, vin, garage, services, bookmarks, settings, info, packs

// Offline packs: { installed: {repo: bytes}, jobs: {repo: {bytes,total,phase}}, errors: {repo: msg} }
const packWatchers = new Set();
const onPacks = (fn) => { packWatchers.add(fn); view.addEventListener('detach', () => packWatchers.delete(fn), { once: true }); };
const isOffline = (m) => !!(S.packs.installed[m.repo]);
function startDownload(m) {
  host.packs.download(m.repo, m.bytes);
  toast(`Downloading ${m.name} (about ${mb(m.bytes)}). You can keep using ServiceBook.`);
}
/** "Download for offline" / progress / "Available offline" button for one model. */
function packButton(m) {
  const el = h('span.pack-btn');
  const draw = () => {
    const job = S.packs.jobs[m.repo];
    if (job) {
      const pct = job.total ? Math.min(99, Math.round((job.bytes / job.total) * 100)) : 0;
      clear(el, h('button.btn.small', { type: 'button', title: 'Cancel download', onclick: () => host.packs.cancel(m.repo) },
        job.phase === 'unpacking' ? 'Unpacking…' : `Downloading ${pct}%`, ' ✕'));
    } else if (isOffline(m)) {
      clear(el, h('span.badge.ok', icon('check'), 'Available offline'));
    } else {
      clear(el, h('button.btn.small', { type: 'button', onclick: () => startDownload(m) }, icon('download'), `Download for offline (${mb(m.bytes)})`));
    }
  };
  draw();
  onPacks(draw);
  return el;
}

// -------------------------------------------------------------------- router --
// #/                     home
// #/vin/<VIN>            decode a VIN and pick the version
// #/model/<ldp>          pick a version by engine/body/gearbox
// #/car/<ldp>/<key>?fct=<leaf>&doc=<ref>   the car's systems, documents and the open document
const view = document.getElementById('view');
const bar = document.getElementById('bar');
let current = null; // { name, ldp, key, screen } – the car screen updates in place

function parseHash() {
  const raw = location.hash.replace(/^#\/?/, '');
  const [pathPart, query = ''] = raw.split('?');
  const parts = pathPart.split('/').filter(Boolean).map(decodeURIComponent);
  return { parts, q: new URLSearchParams(query) };
}
export function go(path, replace = false) {
  const url = `#/${path}`;
  if (replace) history.replaceState(null, '', url); else location.hash = url;
  if (replace) route();
}
const back = () => (history.length > 1 ? history.back() : go(''));

function route() {
  const { parts, q } = parseHash();
  const [name = '', a, b] = parts;
  if (name === 'car' && current && current.name === 'car' && current.ldp === a && current.key === b) {
    current.screen.update(q);
    return;
  }
  view.dispatchEvent(new Event('detach')); // let the old screen clean up
  current = null;
  window.scrollTo(0, 0);
  if (name === 'vin') return vinScreen(a || '');
  if (name === 'model') return modelScreen(a);
  if (name === 'downloads') return downloadsScreen();
  if (name === 'history') return historyScreen(a);
  if (name === 'job') return jobScreen(a, b || 'new');
  if (name === 'car') {
    current = { name: 'car', ldp: a, key: b, screen: carScreen(a, Keys.fromFile(b)) };
    current.screen.update(q);
    return;
  }
  return homeScreen();
}

/** The top bar: back button, title, subtitle and actions. */
function setBar({ title, subtitle, backTo = true, actions = [] }) {
  clear(bar,
    backTo ? iconButton('back', 'Back', () => (typeof backTo === 'function' ? backTo() : back())) : h('span.logo', icon('car')),
    h('div.titles', h('h1', title), subtitle ? h('div.subtitle', subtitle) : null),
    h('div.actions', actions, menuButton()));
  document.title = title === 'ServiceBook' ? 'ServiceBook' : `${title} – ServiceBook`;
}

function menuButton() {
  const wrap = h('div.menu-wrap');
  const btn = iconButton('more', 'More', () => {
    if (wrap.querySelector('.menu')) return closeMenu();
    const item = (label, fn) => h('button.menu-item', { type: 'button', onclick: () => { closeMenu(); fn(); } }, label);
    const menu = h('div.menu', { role: 'menu' },
      item('Back up…', backUp),
      item('Restore from backup…', restore),
      item('Check for updates', checkUpdates),
      h('button.menu-item.menu-check', { type: 'button', role: 'menuitemcheckbox', 'aria-checked': String(S.background), onclick: toggleBackground },
        h('span.menu-tick', S.background ? icon('check') : null), 'Start with Windows'),
      item('About ServiceBook', about));
    wrap.appendChild(menu);
    setTimeout(() => document.addEventListener('click', closeMenu, { once: true }), 0);
  });
  const closeMenu = () => { const m = wrap.querySelector('.menu'); if (m) m.remove(); };
  wrap.appendChild(btn);
  return wrap;
}

async function toggleBackground() {
  S.background = await host.background.set(!S.background);
  toast(S.background
    ? 'ServiceBook will start with Windows, hidden in the system tray, so service reminders always arrive. Closing the window keeps it in the tray.'
    : 'ServiceBook won’t start with Windows any more, and closing the window quits it. Reminders only appear while it’s open.', 7000);
}

async function about() {
  await dialog({
    title: 'ServiceBook',
    body: h('div',
      h('p', `Version ${S.info.version}`),
      h('p', 'Citroën workshop documentation in English: repair procedures, parts diagrams and labour times, with VIN search.'),
      h('p.small', 'Unofficial and non-commercial. The documentation belongs to Citroën / Stellantis and is read from the community backup.')),
  });
}

// ------------------------------------------------------------------- updates --
const banner = document.getElementById('banner');
let manualCheck = false;
function showUpdate(s) {
  if (s.state === 'ready') {
    clear(banner,
      h('span', `ServiceBook ${s.version} is ready to install.`),
      h('button.btn.primary', { type: 'button', onclick: () => host.update.install() }, 'Restart and update'),
      h('button.btn', { type: 'button', onclick: () => clear(banner) }, 'Later'));
  } else if (s.state === 'downloading' && manualCheck) {
    clear(banner, h('span', `Downloading ServiceBook ${s.version || ''}… ${s.percent || 0}%`));
  } else if (manualCheck && s.state === 'none') {
    manualCheck = false; clear(banner); toast(`You’re up to date (version ${S.info.version}).`);
  } else if (manualCheck && s.state === 'error') {
    manualCheck = false; clear(banner); toast(`Couldn’t check for updates: ${s.message}`);
  }
}
async function checkUpdates() {
  const s = await host.update.state();
  if (s.state === 'dev') return toast('Updates are checked in the installed app.');
  if (s.state === 'ready') return showUpdate(s);
  manualCheck = true;
  toast('Checking for updates…', 2000);
  await host.update.check();
}

// ---------------------------------------------------------------------- home --
function homeScreen() {
  setBar({ title: 'ServiceBook', subtitle: 'Citroën workshop documentation', backTo: false,
    actions: [h('button.btn.small', { type: 'button', onclick: () => go('downloads') }, icon('download'), 'Offline downloads')] });
  const vinInput = h('input.field.vin-input', {
    type: 'text', placeholder: 'e.g. VF73A9HC8EJ825012', maxlength: 24, spellcheck: 'false', autocomplete: 'off',
    'aria-label': 'VIN', value: S.settings.get('lastVin', ''),
    oninput: (e) => { e.target.value = e.target.value.toUpperCase().replace(/[^A-Z0-9]/g, '').slice(0, 17); },
    onkeydown: (e) => { if (e.key === 'Enter') find(); },
  });
  const find = () => {
    const v = vinInput.value.trim();
    if (!v) return vinInput.focus();
    S.settings.set('lastVin', v);
    go(`vin/${encodeURIComponent(v)}`);
  };

  const garage = h('section.garage');
  const drawGarage = () => {
    const cars = S.garage.cars;
    clear(garage, cars.length ? [h('h2', 'My garage'), h('div.car-grid', cars.map(carCard))] : null);
  };
  drawGarage();
  const unsub = S.garage.subscribe(drawGarage);
  const unsub2 = S.services.subscribe(drawGarage);
  const unsub3 = S.bookmarks.subscribe(drawGarage);
  view.addEventListener('detach', () => { unsub(); unsub2(); unsub3(); }, { once: true });

  clear(view, h('div.page',
    h('section.hero',
      h('h2', 'Find your car by VIN'),
      h('p.muted', 'It’s on your V5C logbook, at the bottom of the windscreen and on the driver’s door pillar.'),
      h('div.vin-row', vinInput, h('button.btn.primary', { type: 'button', onclick: find }, 'Find my car'))),
    garage,
    S.catalog.groups.map((g) => h('section',
      h('h2', g.name),
      h('div.model-grid', g.models.map((m) => h('button.model', { type: 'button', onclick: () => go(`model/${m.ldp}`) },
        h('span.model-name', m.name),
        h('span.model-meta', isOffline(m) ? h('span.offline', icon('check'), 'Offline') : null, `${m.documents.toLocaleString()} documents`)))))),
  ));
  setTimeout(() => vinInput.focus(), 0);
}

function carCard(car) {
  const open = () => go(`car/${car.ldp}/${Keys.toFile(car.variantKey)}`);
  return h('div.car-card', { tabindex: 0, role: 'button', onclick: open, onkeydown: (e) => { if (e.key === 'Enter') open(); } },
    h('div.car-icon', icon('car')),
    h('div.car-text',
      h('div.car-name', car.name),
      h('div.car-sub', [car.variantLabel, car.year].filter(Boolean).join(' · ')),
      h('div.car-vin', car.vin),
      dueBadge(S.services.due(car.vin)),
      bookmarkCount(S.bookmarks.forVariant(car.ldp, car.variantKey).length),
      h('button.link', { type: 'button', onclick: (e) => { e.stopPropagation(); go(`history/${encodeURIComponent(car.vin)}`); } }, 'Service history')),
    h('div.car-actions', { onclick: (e) => e.stopPropagation() },
      iconButton('edit', 'Rename', async () => {
        const name = await dialog({ title: 'Rename car', input: { value: car.name, label: 'Name' }, buttons: [{ label: 'Cancel', value: null }, { label: 'Save', value: true, primary: true }] });
        if (name && name.trim()) S.garage.rename(car.vin, name.trim());
      }),
      iconButton('trash', 'Remove from My garage', async () => {
        const ok = await dialog({ title: `Remove ${car.name}?`, body: 'It’s only removed from My garage – its service history is kept, and comes back if you add the car again with its VIN.', buttons: [{ label: 'Cancel', value: false }, { label: 'Remove', value: true, primary: true }] });
        if (ok) S.garage.remove(car.vin);
      })));
}

function bookmarkCount(n) {
  return n ? h('div.car-marks', icon('star'), `${n} bookmark${n === 1 ? '' : 's'}`) : null;
}

// ------------------------------------------------------------------ bookmarks --
/** Asks for an optional note. Resolves with { note } to save, 'remove', or null if cancelled. */
async function bookmarkDialog(existing, title, what) {
  const r = await dialog({
    title: existing ? 'Bookmark' : `Bookmark this ${what}`,
    body: title,
    input: { value: existing ? existing.note || '' : '', label: 'Note (optional)', placeholder: 'Note (optional) – e.g. Torque 25 Nm, done March 2027' },
    buttons: existing
      ? [{ label: 'Remove bookmark', value: 'remove' }, { label: 'Cancel', value: null }, { label: 'Save', value: true, primary: true }]
      : [{ label: 'Cancel', value: null }, { label: 'Bookmark', value: true, primary: true }],
  });
  if (r === null || r === undefined) return null;
  if (r === 'remove') return 'remove';
  return { note: String(r).trim() };
}
/** Star button: filled when bookmarked; opens the note dialog. */
function starButton({ ldp, variantKey, kind, ref, title, detail }) {
  const existing = S.bookmarks.find(ldp, variantKey, kind, ref);
  const what = kind === 'system' ? 'system' : 'document';
  return h(`button.icon-btn.star${existing ? '.on' : ''}`, {
    type: 'button', title: existing ? 'Bookmarked – edit note or remove' : `Bookmark this ${what}`,
    'aria-label': existing ? 'Bookmarked – edit note or remove' : `Bookmark this ${what}`, 'aria-pressed': String(!!existing),
    onclick: async () => {
      const r = await bookmarkDialog(existing, title, what);
      if (r === 'remove') { if (existing) await S.bookmarks.remove(existing.id); toast('Bookmark removed.', 2000); }
      else if (r) { await S.bookmarks.put({ ldp, variantKey, kind, ref, title, detail: detail || '', note: r.note }); toast(existing ? 'Bookmark saved.' : 'Bookmarked.', 2000); }
    },
  }, icon('star'));
}

// ----------------------------------------------------------------------- VIN --
async function vinScreen(raw) {
  const r = S.vin.decode(raw);
  setBar({ title: 'Your car', subtitle: r.vin, backTo: () => go('') });
  const page = h('div.page.narrow');
  clear(view, page);
  if (r.error) {
    clear(page, message(r.error, h('button.btn', { type: 'button', onclick: () => go('') }, 'Try again')));
    return;
  }
  const chips = h('div.chips', h('span.chip', 'Citroën'), r.year ? h('span.chip', `Model year ${r.year}`) : null);
  const body = h('div');
  clear(page, chips, body);

  const pickModel = (ldp) => variantChooser(ldp);
  const choices = r.models.map((l) => S.catalog.byLdp(l)).filter(Boolean);
  if (choices.length === 1) return pickModel(choices[0].ldp);
  if (choices.length > 1) {
    clear(body, h('h2', 'Which one is it?'), h('div.choice-list', choices.map((m) => h('button.choice', { type: 'button', onclick: () => pickModel(m.ldp) }, m.name, icon('arrow')))));
  } else {
    clear(body,
      h('p', `We couldn’t tell the model from this VIN (code “${r.modelCode}”). Pick it:`),
      h('div.model-grid', S.catalog.models.map((m) => h('button.model', { type: 'button', onclick: () => pickModel(m.ldp) }, h('span.model-name', m.name)))));
  }

  async function variantChooser(ldp) {
    clear(body, spinner());
    let info;
    try { info = await S.library.model(ldp); } catch (e) { clear(body, message(e.message)); return; }
    const eng = info.engineSelector;
    const matched = eng ? S.vin.matchEngines(r.engineTokens, eng.values) : [];
    const variants = info.variants.filter((v) => !eng || !matched.length || matched.includes(v.selections[eng.id]));
    const hints = S.vin.bodyHints[ldp] || {};
    const allValues = info.selectors.flatMap((s) => s.values);
    let save = true;
    chips.append(h('span.chip', info.model.name));
    if (matched.length === 1) chips.append(h('span.chip', eng.values.find((v) => v.code === matched[0]).label));

    const open = (v) => {
      if (save) {
        const existing = S.garage.byVin(r.vin);
        S.garage.put({ vin: r.vin, name: existing ? existing.name : info.model.name, ldp, variantKey: v.key, variantLabel: v.label, year: r.year });
      }
      go(`car/${ldp}/${Keys.toFile(v.key)}`);
    };
    clear(body,
      eng && !matched.length ? h('p', `Engine code “${r.engineCode}” isn’t in our list yet, so pick your version:`)
        : variants.length > 1 ? h('p', 'Nearly there – the VIN doesn’t say which of these it is:') : null,
      h('label.check', h('input', { type: 'checkbox', checked: true, onchange: (e) => { save = e.target.checked; } }), 'Save to My garage'),
      h('div.choice-list', variants.map((v) => {
        const label = Object.entries(v.selections)
          .filter(([k]) => !matched.length || k !== (eng && eng.id))
          .map(([, code]) => hints[code] || (allValues.find((x) => x.code === code) || {}).label || code)
          .join(' · ') || v.label;
        return h('button.choice', { type: 'button', onclick: () => open(v) },
          h('span', h('span.choice-title', label), matched.length ? h('span.choice-sub', v.label) : null), icon('arrow'));
      })));
    if (variants.length === 1 && !(eng && !matched.length)) {
      // Only one version fits – still show it, so the user sees what was found and can untick "save".
      body.querySelector('.choice').focus();
    }
  }
}

// --------------------------------------------------------------------- model --
async function modelScreen(ldp) {
  const model = S.catalog.byLdp(ldp);
  setBar({ title: model ? model.name : ldp, subtitle: 'Choose your version', actions: model ? [packButton(model)] : [] });
  const page = h('div.page.narrow');
  clear(view, h('div.page', spinner()));
  let info;
  try { info = await S.library.model(ldp); } catch (e) { clear(view, message(e.message)); return; }
  // Nothing to choose (one version, e.g. the AX): go straight to the car.
  if (info.variants.length === 1 && !info.selectors.some((s) => s.values.length > 1)) {
    go(`car/${ldp}/${Keys.toFile(info.variants[0].key)}`, true);
    return;
  }
  const picks = {};
  const list = h('div.choice-list');
  const count = h('div.count');
  const filters = h('div.filters');
  const draw = () => {
    const shown = info.variants.filter((v) => Object.entries(picks).every(([s, c]) => v.selections[s] === c));
    count.textContent = `${shown.length} version${shown.length === 1 ? '' : 's'}`;
    clear(filters, info.selectors.map((s) => h('div.filter',
      h('div.filter-title', s.title),
      h('div.chips', s.values.map((v) => h(`button.chip.toggle${picks[s.id] === v.code ? '.on' : ''}`, {
        type: 'button', 'aria-pressed': String(picks[s.id] === v.code),
        onclick: () => { if (picks[s.id] === v.code) delete picks[s.id]; else picks[s.id] = v.code; draw(); },
      }, v.label))))));
    clear(list, shown.map((v) => h('button.choice', { type: 'button', onclick: () => go(`car/${ldp}/${Keys.toFile(v.key)}`) }, h('span.choice-title', v.label), icon('arrow'))));
  };
  draw();
  clear(view, clear(page, filters, count, list));
}

// ----------------------------------------------------------------------- car --
/** Three panes: systems tree | documents in the chosen system | the open document. */
function carScreen(ldp, key) {
  const model = S.catalog.byLdp(ldp);
  const car = S.garage.cars.find((c) => c.ldp === ldp && c.variantKey === key);
  const keyFile = Keys.toFile(key);
  const tree = h('nav.pane.tree', { 'aria-label': 'Systems' }, spinner());
  const docs = h('section.pane.docs', { 'aria-label': 'Documents' }, message('Pick a system on the left to see its documents.'));
  const docTitle = h('div.doc-title', '');
  const docTools = h('div.doc-tools');
  const frame = h('iframe.doc-frame', { title: 'Document', src: 'shared/renderer/doc.html' });
  const placeholder = message('Pick a document to read it here.');
  const reader = h('section.pane.reader', { 'aria-label': 'Document' }, h('div.doc-head', docTitle, docTools), placeholder, frame);
  frame.style.display = 'none';
  clear(view, h('div.car-layout', tree, docs, reader));

  let data = null;
  let state = { fct: null, doc: null };
  let frameReady = false;
  let pendingShow = null;
  let loadedDoc = null;

  const nav = (patch) => {
    const next = { ...state, ...patch };
    const q = new URLSearchParams();
    if (next.fct) q.set('fct', next.fct);
    if (next.doc) q.set('doc', next.doc);
    const qs = q.toString();
    go(`car/${ldp}/${keyFile}${qs ? `?${qs}` : ''}`);
  };

  // Messages from the document page (shared/renderer/host.js).
  const onMessage = (e) => {
    if (e.source !== frame.contentWindow || !e.data || !e.data.sb) return;
    const m = e.data.sb;
    if (m.type === 'ready') {
      frameReady = true;
      if (pendingShow) { frame.contentWindow.SB.show(pendingShow); pendingShow = null; }
      if (pendingParts) { const q = pendingParts; pendingParts = null; askParts(q); }
    }
    else if (m.type === 'partsResults') drawParts(m);
    else if (m.type === 'loaded') { loadedDoc = { ref: m.ref, title: m.title, nature: m.nature }; drawDocHead(); }
    else if (m.type === 'openDoc' && m.ref) nav({ doc: m.ref });
    else if (m.type === 'openUrl' && /^https:\/\//.test(m.url || '')) host.openExternal(m.url); // shop search, in the browser
    else if (m.type === 'error') { loadedDoc = { ref: m.ref, title: 'Not available' }; drawDocHead(); }
  };
  window.addEventListener('message', onMessage);
  view.addEventListener('detach', () => window.removeEventListener('message', onMessage), { once: true });

  const dark = () => matchMedia('(prefers-color-scheme: dark)').matches;
  let pendingHighlight = null; // { ref, rep } – a part chosen in the parts search, to highlight on its diagram
  function showDoc(ref) {
    const o = { base: dataBase(model.repo), ldp, variant: key, ref, lang: 'en_GB', theme: dark() ? 'dark' : 'light' };
    if (pendingHighlight && pendingHighlight.ref === ref) { o.highlight = pendingHighlight.rep; pendingHighlight = null; }
    placeholder.style.display = 'none';
    frame.style.display = '';
    loadedDoc = null;
    drawDocHead();
    if (frameReady && frame.contentWindow && frame.contentWindow.SB) frame.contentWindow.SB.show(o); else pendingShow = o;
  }

  function drawDocHead() {
    const ref = state.doc;
    clear(docTitle, ref ? h('div', h('div.doc-name', loadedDoc ? loadedDoc.title : 'Loading…'), loadedDoc && loadedDoc.nature ? h('div.doc-nature', loadedDoc.nature) : null) : null);
    const logCar = S.garage.cars.find((c) => c.ldp === ldp && c.variantKey === key) || S.garage.cars.find((c) => c.ldp === ldp);
    clear(docTools, ref ? [
      loadedDoc && loadedDoc.title !== 'Not available'
        ? starButton({ ldp, variantKey: key, kind: 'doc', ref, title: loadedDoc.title || ref, detail: loadedDoc.nature || '' }) : null,
      logCar ? h('button.btn.small', { type: 'button', title: `Add this job to ${logCar.name}’s service history`, onclick: () => {
        jobDraft = { ldp, variantKey: key, ref, title: (loadedDoc && loadedDoc.title) || ref };
        go(`job/${encodeURIComponent(logCar.vin)}/new`);
      } }, icon('wrench'), 'Log this job') : null,
      iconButton('print', 'Print', async () => {
        toast('Preparing the print preview…', 2500);
        try { await host.printDoc({ base: dataBase(model.repo), ldp, variant: key, ref, title: loadedDoc && loadedDoc.title }); }
        catch (e) { toast(`Couldn’t print: ${e.message}`); }
      }),
      iconButton('pdf', 'Save as PDF', async () => {
        toast('Making the PDF…', 2500);
        try {
          const f = await host.savePdf({ base: dataBase(model.repo), ldp, variant: key, ref, title: loadedDoc && loadedDoc.title });
          if (f) toast('PDF saved.');
        } catch (e) { toast(`Couldn’t save the PDF: ${e.message}`); }
      }),
    ] : null);
  }

  // ---- systems tree
  const hasDocs = (d) => (data.leaves[d.id] || []).length > 0 || d.children.some(hasDocs);
  const leavesUnder = (d) => d.children.flatMap((c) => (c.children.length ? leavesUnder(c) : [c])).filter((x) => (data.leaves[x.id] || []).length);
  const expanded = new Map(); // group → open/closed chosen by the user
  const packEl = packButton(model);
  function drawTree() {
    const items = [];
    data.domains.filter(hasDocs).forEach((top, ti) => {
      items.push(h('div.tree-top', top.label));
      top.children.filter(hasDocs).forEach((mid, mi) => {
        const k = `${ti}/${mi}`;
        const leafHere = (data.leaves[mid.id] || []).length > 0 && !mid.children.length;
        const isOpen = expanded.has(k) ? expanded.get(k) : (!leafHere && leavesUnder(mid).some((l) => l.id === state.fct));
        if (leafHere) {
          items.push(h(`button.tree-item${state.fct === mid.id ? '.on' : ''}`, { type: 'button', onclick: () => nav({ fct: mid.id, doc: null }) }, mid.label));
        } else {
          items.push(h('button.tree-item.group', {
            type: 'button', 'aria-expanded': String(isOpen),
            onclick: () => { expanded.set(k, !isOpen); drawTree(); },
          }, icon(isOpen ? 'chevronDown' : 'chevronRight'), mid.label));
          if (isOpen) {
            leavesUnder(mid).forEach((leaf) => items.push(h(`button.tree-item.leaf${state.fct === leaf.id ? '.on' : ''}`, {
              type: 'button', onclick: () => nav({ fct: leaf.id, doc: null }),
            }, leaf.label, h('span.tree-count', countLine(data.leaves[leaf.id])))));
          }
        }
      });
    });
    const marks = S.bookmarks.forVariant(ldp, key);
    const markItems = marks.length ? [
      h('div.tree-top', 'Bookmarks'),
      marks.map((b) => h('div.mark-row',
        h(`button.tree-item.mark${(b.kind === 'doc' ? state.doc : state.fct) === b.ref ? '.on' : ''}`, {
          type: 'button', title: b.kind === 'system' ? 'Open this system' : 'Open this document',
          onclick: () => (b.kind === 'system' ? nav({ fct: b.ref, doc: null }) : nav({ doc: b.ref })),
        },
          h('span.mark-title', icon(b.kind === 'system' ? 'folder' : 'pdf'), b.title),
          b.detail ? h('span.mark-sub', b.detail) : null,
          b.note ? h('span.mark-note', b.note) : null),
        iconButton('edit', 'Edit note or remove', async () => {
          const r = await bookmarkDialog(b, b.title, b.kind === 'system' ? 'system' : 'document');
          if (r === 'remove') await S.bookmarks.remove(b.id);
          else if (r) await S.bookmarks.put({ ...b, note: r.note });
        }))),
    ] : [];
    const scroll = tree.scrollTop;
    clear(tree, h('div.tree-head',
      h('button.btn.small', { type: 'button', onclick: () => go(`model/${ldp}`) }, 'Change version'),
      packEl,
    ), markItems, items);
    tree.scrollTop = scroll;
  }
  const countLine = (types) => (types || []).map((t) => `${t.label} ${t.refs.length}`).join(' · ');

  // ---- search (this car's documents only)
  const searchBox = h('input.field.search-input', {
    type: 'search', placeholder: 'Search – e.g. timing belt, oil filter, 9804746880', 'aria-label': 'Search this car: documents, parts or part numbers',
    oninput: () => { clearTimeout(searchTimer); searchTimer = setTimeout(runSearch, 200); drawRecent(); },
    onkeydown: (e) => {
      if (e.key === 'Escape') { searchBox.value = ''; runSearch(); drawRecent(); }
      if (e.key === 'Enter') remember(searchBox.value);
    },
  });
  const docsBody = h('div.docs-body');
  // Recent searches for this car: shown while the box is empty; saved on Enter or when a result is opened.
  const historyKey = `${ldp}|${keyFile}`;
  const recentEl = h('div.recent');
  const history = () => (S.settings.get('searchHistory', {})[historyKey] || []);
  const saveHistory = (list) => S.settings.set('searchHistory', { ...S.settings.get('searchHistory', {}), [historyKey]: list });
  function remember(q) {
    q = String(q || '').trim();
    if (q.length < 2) return;
    saveHistory([q, ...history().filter((x) => x.toLowerCase() !== q.toLowerCase())].slice(0, 10));
  }
  function drawRecent() {
    const list = history();
    if (searchBox.value.trim() || !list.length) { clear(recentEl); return; }
    clear(recentEl,
      h('div.recent-head', h('span', 'Recent searches'), h('button.link', { type: 'button', onclick: () => { saveHistory([]); drawRecent(); } }, 'Clear')),
      h('div.recent-list', list.map((q) => h('span.recent-item',
        h('button.recent-q', { type: 'button', title: `Search for “${q}”`, onclick: () => { searchBox.value = q; remember(q); runSearch(); drawRecent(); } }, icon('history'), q),
        h('button.recent-x', { type: 'button', title: `Remove “${q}”`, 'aria-label': `Remove ${q}`, onclick: () => { saveHistory(history().filter((x) => x !== q)); drawRecent(); } }, '×')))));
  }
  clear(docs, h('div.search-bar', icon('search'), searchBox), recentEl, docsBody);
  drawRecent();
  let searchTimer = null;
  let indexP = null;
  let allowed = null;
  let searching = false;
  // Parts: names → part numbers, and part numbers → diagrams (built by the document page from this
  // car's parts diagrams; the first search indexes them, later ones are instant).
  const partsEl = h('div.parts-results');
  const docResEl = h('div');
  let pendingParts = null;
  let partRefs = null;
  function askParts(q) {
    if (!partRefs) {
      const set = new Set();
      Object.values(data.leaves).forEach((types) => types.forEach((t) => { if (String(t.typDoc) === '1') t.refs.forEach((r) => set.add(r)); }));
      partRefs = [...set];
    }
    if (!partRefs.length) { clear(partsEl); return; }
    if (!frame.isConnected) return; // left this car
    if (!frameReady || !frame.contentWindow || !frame.contentWindow.SB) { pendingParts = q; return; }
    frame.contentWindow.SB.findParts({ base: dataBase(model.repo), ldp, variant: key, refs: partRefs, query: q, limit: 60, lang: 'en_GB' });
  }
  const copyText = async (text) => {
    try { await navigator.clipboard.writeText(text); toast(`Copied ${text}`, 1800); } catch { toast('Couldn’t copy'); }
  };
  function drawParts(m) {
    if (!searching || m.query !== searchBox.value.trim()) return;
    const progress = !m.done ? h('div.parts-progress', h('span.spin'), `Indexing the parts on this car’s diagrams… ${m.indexed} of ${m.total}`)
      : m.failed ? h('div.parts-progress', `${m.failed} diagram${m.failed === 1 ? '' : 's'} couldn’t be read (no internet?) – results may be incomplete.`) : null;
    if (!m.results.length && m.done && !m.failed) { clear(partsEl); return; }
    clear(partsEl,
      h('div.result-head', `Part numbers${m.results.length ? ` (${m.results.length}${m.results.length >= 60 ? '+' : ''})` : ''}`),
      progress,
      m.results.map((r) => h('button.part-hit', { type: 'button', onclick: () => {
        remember(searchBox.value);
        pendingHighlight = { ref: r.r, rep: r.p };
        if (state.doc === r.r) { showDoc(r.r); markDoc(); } else nav({ doc: r.r });
      } },
        h('span.part-hit-name', r.n || 'Part', r.q ? h('span.part-hit-qty', ` × ${r.q}`) : null),
        h('span.part-hit-pns', r.pn.map((pn, i) => h('span.part-pn', {
          title: 'Click to copy', onclick: (e) => { e.stopPropagation(); copyText(pn); },
        }, (r.rp.includes(pn) && i > 0 ? 'replaced by ' : '') + pn))),
        r.d ? h('span.part-hit-sub', r.d) : null,
        h('span.part-hit-where', `No. ${r.p} on ${r.t}`))));
  }

  async function runSearch() {
    if (!searchBox.isConnected) return; // the screen was left while typing paused
    const q = searchBox.value.trim();
    if (!q) { searching = false; drawDocs(); return; }
    searching = true;
    if (!docsBody.contains(partsEl)) clear(docsBody, partsEl, docResEl);
    askParts(q);
    if (!indexP) {
      indexP = fetch(S.library.url(ldp, `search/en_GB/${ldp}.json`)).then((r) => {
        if (!r.ok) throw new Error(r.status === 503 ? 'Search needs an internet connection, or download this model for offline use.' : `Search isn’t available (${r.status}).`);
        return r.json();
      }).then((j) => new SearchIndex(j));
      indexP.catch(() => { indexP = null; });
    }
    if (!allowed) { allowed = new Set(); Object.values(data.leaves).forEach((types) => types.forEach((t) => t.refs.forEach((r) => allowed.add(r)))); }
    clear(docResEl, spinner('Searching…'));
    let hits;
    try { hits = (await indexP).search(q, allowed, 150); } catch (e) { clear(docResEl, message(e.message)); return; }
    if (searchBox.value.trim() !== q) return; // typing moved on
    if (!hits.length) { clear(docResEl, h('p.muted.no-docs', `No documents mention “${q}”.`)); return; }
    const dict = await S.library.dict(ldp);
    const order = [...new Set(hits.map((x) => x.typDoc))]; // section with the best match first
    clear(docResEl, order.map((typ) => {
      const group = hits.filter((x) => x.typDoc === typ);
      return [
        h('div.result-head', `${S.library.typeLabel(dict, typ)} (${group.length})`),
        group.map((x) => h(`button.doc-item${state.doc === x.ref ? '.on' : ''}`, { type: 'button', 'data-ref': x.ref, onclick: () => { remember(searchBox.value); nav({ doc: x.ref }); } },
          h('span.doc-item-title', x.title), h('span.doc-item-ref', x.ref))),
      ];
    }));
  }

  // ---- document list (tabs per type)
  let tab = 0;
  let docsFor = null;
  async function drawDocs() {
    if (searching) return;
    const types = state.fct ? data.leaves[state.fct] || [] : [];
    if (!state.fct) { clear(docsBody, message('Pick a system on the left, or search above – for documents, part names or part numbers.')); docsFor = null; return; }
    if (!types.length) { clear(docsBody, message('No documents here.')); return; }
    if (docsFor !== state.fct) { tab = 0; docsFor = state.fct; }
    const t = types[Math.min(tab, types.length - 1)];
    const list = h('div.doc-list', spinner());
    const sysName = findLabel(data.domains, state.fct) || '';
    clear(docsBody,
      h('div.system-head', h('span.system-name', sysName),
        starButton({ ldp, variantKey: key, kind: 'system', ref: state.fct, title: sysName, detail: systemPath(data.domains, state.fct) })),
      h('div.tabs', { role: 'tablist' }, types.map((x, i) => h(`button.tab${x === t ? '.on' : ''}`, {
        type: 'button', role: 'tab', 'aria-selected': String(x === t), onclick: () => { tab = i; drawDocs(); },
      }, `${x.label} (${x.refs.length})`))),
      list);
    const sums = await S.library.summaries(ldp, t.refs);
    if (docsFor !== state.fct || types[Math.min(tab, types.length - 1)] !== t) return;
    clear(list, sums.map((d) => h(`button.doc-item${state.doc === d.ref ? '.on' : ''}`, { type: 'button', 'data-ref': d.ref, onclick: () => nav({ doc: d.ref }) },
      h('span.doc-item-title', d.title),
      d.nature ? h('span.doc-item-sub', d.nature) : null,
      h('span.doc-item-ref', d.refDisplay))));
  }
  const markDoc = () => docs.querySelectorAll('.doc-item').forEach((b) => b.classList.toggle('on', b.dataset.ref === state.doc));
  // Redraw stars and the Bookmarks list when bookmarks change.
  const unsubMarks = S.bookmarks.subscribe(() => {
    if (!data) return;
    drawTree();
    drawDocHead();
    const head = docsBody.querySelector('.system-head');
    if (head && state.fct) {
      const name = findLabel(data.domains, state.fct) || '';
      head.replaceChildren(h('span.system-name', name),
        starButton({ ldp, variantKey: key, kind: 'system', ref: state.fct, title: name, detail: systemPath(data.domains, state.fct) }));
    }
  });
  view.addEventListener('detach', unsubMarks, { once: true });

  setBar({ title: car ? car.name : model ? model.name : ldp, subtitle: '…' });
  const ready = S.library.variant(ldp, key).then((d) => {
    data = d;
    setBar({
      title: car ? car.name : model.name,
      subtitle: [car && car.name !== model.name ? model.name : null, d.label].filter(Boolean).join(' · '),
      backTo: () => go(''),
    });
    drawTree();
    drawDocs();
  }).catch((e) => { clear(tree, message(e.message)); clear(docsBody); });

  return {
    async update(q) {
      await ready;
      if (!data) return;
      const next = { fct: q.get('fct'), doc: q.get('doc') };
      const fctChanged = next.fct !== state.fct;
      const docChanged = next.doc !== state.doc;
      state = next;
      if (fctChanged) {
        drawTree();
        if (searching && state.fct) { searchBox.value = ''; searching = false; }
        drawDocs();
      } else markDoc();
      if (docChanged) {
        if (state.doc) showDoc(state.doc);
        else { frame.style.display = 'none'; placeholder.style.display = ''; loadedDoc = null; drawDocHead(); }
      }
    },
  };
}

/** A system's name in the tree, and where it sits ("Mechanical › Engine"). */
function findLabel(ds, id) {
  for (const d of ds) { if (d.id === id) return d.label; const x = findLabel(d.children, id); if (x) return x; }
  return null;
}
function systemPath(ds, id) {
  const walk = (list, trail) => {
    for (const d of list) {
      if (d.id === id) return trail;
      const r = walk(d.children || [], [...trail, d.label]);
      if (r) return r;
    }
    return null;
  };
  return (walk(ds, []) || []).join(' › ');
}

// ----------------------------------------------------------- service history --
let jobDraft = null; // a document waiting to be attached to the next new job ("Log this job")
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const fmtDate = (iso) => { const [y, m, d] = iso.split('-').map(Number); return `${d} ${MONTHS[m - 1]} ${y}`; };
const fmtMiles = (n) => `${Number(n).toLocaleString('en-GB')} miles`;
const addMonths = (iso, n) => {
  const [y, m, d] = iso.split('-').map(Number);
  const t = new Date(y, m - 1 + n, 1);
  const last = new Date(t.getFullYear(), t.getMonth() + 1, 0).getDate();
  t.setDate(Math.min(d, last));
  return `${t.getFullYear()}-${String(t.getMonth() + 1).padStart(2, '0')}-${String(t.getDate()).padStart(2, '0')}`;
};
const SOON_DAYS = 14;

function dueText(due) {
  const parts = [];
  if (due.date) {
    parts.push(due.days < 0 ? `overdue since ${fmtDate(due.date)}` : due.days === 0 ? 'due today'
      : due.days <= 60 ? `due ${fmtDate(due.date)} (in ${due.days} day${due.days === 1 ? '' : 's'})` : `due ${fmtDate(due.date)}`);
  }
  if (due.mileage) parts.push(`${due.date ? 'or at' : 'due at'} ${fmtMiles(due.mileage)}`);
  return parts.join(' ');
}
const dueLevel = (due) => (due.days != null && due.days < 0 ? 'overdue' : due.days != null && due.days <= SOON_DAYS ? 'soon' : 'later');
function dueBadge(due) {
  return due ? h(`div.due.${dueLevel(due)}`, `Service ${dueText(due)}`) : null;
}

function historyScreen(vin) {
  const car = S.garage.byVin(vin);
  setBar({ title: car ? car.name : vin, subtitle: 'Service history', backTo: () => go(''),
    actions: [h('button.btn.primary.small', { type: 'button', onclick: () => { jobDraft = null; go(`job/${encodeURIComponent(vin)}/new`); } }, icon('plus'), 'Add job')] });
  const page = h('div.page.narrow');
  const draw = () => {
    const list = S.services.forCar(vin);
    const due = S.services.due(vin);
    const last = S.services.lastMileage(vin);
    clear(page,
      h('section.next-card',
        h('h2', 'Next service'),
        due ? [h(`div.due-big.${dueLevel(due)}`, cap1(dueText(due))), h('p.small', `Set by “${due.from.title}” on ${fmtDate(due.from.date)}.`)]
          : h('p.muted', 'Not set. When you log a job, add when the next service is due and ServiceBook will remind you.'),
        last ? h('p.small', `Last recorded mileage: ${fmtMiles(last)}`) : null),
      list.length ? h('div.job-list', list.map((r) => h('button.job', { type: 'button', onclick: () => go(`job/${encodeURIComponent(vin)}/${r.id}`) },
        h('div.job-date', fmtDate(r.date)),
        h('div.job-text',
          h('div.job-title', r.title),
          h('div.job-sub', [r.mileage ? fmtMiles(r.mileage) : null, r.cost || null, r.doc ? 'procedure attached' : null].filter(Boolean).join(' · ')),
          r.notes ? h('div.job-notes', r.notes) : null))))
        : h('p.muted.empty', 'No jobs yet. Click Add job to record a service, MOT or repair – or click Log this job on any repair procedure.'));
  };
  draw();
  const unsub = S.services.subscribe(draw);
  view.addEventListener('detach', unsub, { once: true });
  clear(view, page);
}
const cap1 = (s) => s.charAt(0).toUpperCase() + s.slice(1);

const COMMON_JOBS = ['Full service', 'Interim service', 'Oil & filter change', 'MOT', 'Brake pads', 'Tyres', 'Timing belt', 'Battery'];

function jobScreen(vin, id) {
  const car = S.garage.byVin(vin);
  const existing = id === 'new' ? null : S.services.get(id);
  const doc = existing ? existing.doc || null : jobDraft;
  jobDraft = null;
  setBar({ title: existing ? 'Edit job' : 'Add job', subtitle: car ? car.name : vin, backTo: () => go(`history/${encodeURIComponent(vin)}`, true) });

  const field = (label, input, hint) => h('label.form-field', h('span.form-label', label), input, hint ? h('span.form-hint', hint) : null);
  const digits = (e) => { e.target.value = e.target.value.replace(/[^0-9]/g, '').slice(0, 7); };
  const title = h('input.field', { type: 'text', value: existing ? existing.title : doc ? doc.title : '', placeholder: 'e.g. Full service' });
  const date = h('input.field', { type: 'date', value: existing ? existing.date : today(), max: '2100-12-31' });
  const mileage = h('input.field', { type: 'text', inputmode: 'numeric', value: existing && existing.mileage ? existing.mileage : '', oninput: (e) => { digits(e); drawMileChips(); } });
  const cost = h('input.field', { type: 'text', value: existing ? existing.cost || '' : '', placeholder: '£' });
  const notes = h('textarea.field', { rows: 4, placeholder: 'Parts used, garage, oil grade…' }, existing ? existing.notes || '' : '');
  const nextDate = h('input.field', { type: 'date', value: existing ? existing.nextDate || '' : '' });
  const nextMileage = h('input.field', { type: 'text', inputmode: 'numeric', value: existing && existing.nextMileage ? existing.nextMileage : '', oninput: digits });
  const last = S.services.lastMileage(vin);
  const mileChips = h('div.chips');
  const drawMileChips = () => {
    const m = Number(mileage.value);
    clear(mileChips, m ? [6000, 10000, 12500, 20000].map((add) => h('button.chip.toggle', { type: 'button', onclick: () => { nextMileage.value = m + add; } }, `+${add.toLocaleString('en-GB')}`)) : null);
  };
  drawMileChips();

  const save = async () => {
    if (!date.value) { toast('Pick the date the job was done.'); date.focus(); return; }
    const r = {
      id: existing ? existing.id : crypto.randomUUID(),
      vin,
      date: date.value,
      title: title.value.trim() || 'Service',
    };
    if (Number(mileage.value)) r.mileage = Number(mileage.value);
    if (notes.value.trim()) r.notes = notes.value.trim();
    if (cost.value.trim()) r.cost = cost.value.trim();
    if (nextDate.value) r.nextDate = nextDate.value;
    if (Number(nextMileage.value)) r.nextMileage = Number(nextMileage.value);
    if (doc) r.doc = doc;
    await S.services.put(r);
    toast(existing ? 'Job saved.' : 'Job added to the service history.');
    go(`history/${encodeURIComponent(vin)}`, true);
    checkReminders();
  };
  const del = async () => {
    const ok = await dialog({ title: 'Delete this job?', body: `“${existing.title}” on ${fmtDate(existing.date)} will be removed from the service history.`, buttons: [{ label: 'Cancel', value: false }, { label: 'Delete', value: true, primary: true }] });
    if (!ok) return;
    await S.services.remove(existing.id);
    go(`history/${encodeURIComponent(vin)}`, true);
  };

  clear(view, h('div.page.narrow', h('form.job-form', { onsubmit: (e) => { e.preventDefault(); save(); } },
    field('What was done', title),
    !existing && !doc ? h('div.chips', COMMON_JOBS.map((j) => h('button.chip.toggle', { type: 'button', onclick: () => { title.value = j; } }, j))) : null,
    h('div.form-row',
      field('Date', date),
      field('Mileage', mileage, last ? `Last recorded: ${fmtMiles(last)}` : null),
      field('Cost', cost)),
    field('Notes', notes),
    doc ? h('div.doc-link', h('div', h('div.form-label', 'Procedure followed'), h('div', doc.title)),
      h('button.btn.small', { type: 'button', onclick: () => go(`car/${doc.ldp}/${Keys.toFile(doc.variantKey)}?doc=${encodeURIComponent(doc.ref)}`) }, 'Open')) : null,
    h('h2.form-section', 'Next service'),
    h('p.small', 'Optional. ServiceBook reminds you two weeks before the date, and on the day.'),
    h('div.form-row',
      h('div.form-field', h('span.form-label', 'Due on'), nextDate,
        h('div.chips', [[6, 'In 6 months'], [12, 'In 1 year'], [24, 'In 2 years']].map(([n, l]) =>
          h('button.chip.toggle', { type: 'button', onclick: () => { nextDate.value = addMonths(date.value || today(), n); } }, l)),
          h('button.chip.toggle', { type: 'button', onclick: () => { nextDate.value = ''; } }, 'Clear'))),
      h('div.form-field', h('span.form-label', 'Or at mileage'), nextMileage, mileChips)),
    h('div.form-buttons',
      existing ? h('button.btn', { type: 'button', onclick: del }, icon('trash'), 'Delete') : null,
      h('span.spacer'),
      h('button.btn', { type: 'button', onclick: () => go(`history/${encodeURIComponent(vin)}`, true) }, 'Cancel'),
      h('button.btn.primary', { type: 'submit' }, 'Save')))));
  title.focus();
}

// ------------------------------------------------------------------ reminders --
// While ServiceBook is open (checked at start and every few hours): a Windows notification two weeks
// before a car's next service date, and again on the day. Each is shown once.
async function checkReminders() {
  const sent = new Set(S.settings.get('remindersSent', []));
  let changed = false;
  for (const car of S.garage.cars) {
    const due = S.services.due(car.vin);
    if (!due || due.days == null || due.days > SOON_DAYS) continue;
    const stage = due.days <= 0 ? 'due' : 'soon';
    const tag = `${due.from.id}:${stage}`;
    if (sent.has(tag)) continue;
    const ok = await host.notify(car.name, `Service ${dueText(due)}`);
    if (ok) { sent.add(tag); changed = true; }
  }
  if (changed) S.settings.set('remindersSent', [...sent]);
}

// -------------------------------------------------------------------- backup --
async function backUp() {
  try {
    const f = await host.backup.save(makeBackup(S.garage, S.services, S.info.version, S.bookmarks), `ServiceBook-backup-${today()}.json`);
    if (f) toast('Backup saved.');
  } catch (e) { toast(`Backup failed: ${e.message}`); }
}
async function restore() {
  try {
    const json = await host.backup.open();
    if (!json) return;
    const r = await restoreBackup(json, S.garage, S.services, S.bookmarks);
    toast(r.cars || r.jobs || r.bookmarks
      ? `Restored ${r.cars} car${r.cars === 1 ? '' : 's'} (${r.newCars} new), ${r.jobs} service job${r.jobs === 1 ? '' : 's'} (${r.newJobs} new)`
        + (r.bookmarks ? ` and ${r.bookmarks} bookmark${r.bookmarks === 1 ? '' : 's'} (${r.newBookmarks} new).` : '.')
      : 'That backup is empty.', 6000);
    route();
  } catch (e) { toast(`Couldn’t restore: ${e.message}`); }
}

// ----------------------------------------------------------------- downloads --
function downloadsScreen() {
  setBar({ title: 'Offline downloads', subtitle: 'Keep whole models on this PC, to use with no internet', actions: [
    h('button.btn.small', { type: 'button', onclick: () => host.packs.openFolder() }, icon('folder'), 'Open folder'),
  ] });
  const list = h('div.dl-list');
  const summary = h('p.muted');
  const draw = () => {
    const inst = S.packs.installed;
    const used = Object.values(inst).reduce((a, b) => a + b, 0);
    summary.textContent = Object.keys(inst).length
      ? `${Object.keys(inst).length} model${Object.keys(inst).length === 1 ? '' : 's'} downloaded, using ${mb(used)}.`
      : 'Nothing downloaded yet. A downloaded model works with no internet, and keeps working even if the online backup disappears.';
    const mine = new Set(S.garage.cars.map((c) => c.ldp));
    const models = [...S.catalog.models].sort((a, b) =>
      (isOffline(b) - isOffline(a)) || (!!S.packs.jobs[b.repo] - !!S.packs.jobs[a.repo]) || (mine.has(b.ldp) - mine.has(a.ldp)) || a.name.localeCompare(b.name));
    clear(list, models.map((m) => {
      const job = S.packs.jobs[m.repo];
      const err = S.packs.errors[m.repo];
      const pct = job && job.total ? Math.min(100, (job.bytes / job.total) * 100) : 0;
      return h('div.dl-row',
        h('div.dl-text',
          h('div.dl-name', m.name, mine.has(m.ldp) ? h('span.chip.small', 'In My garage') : null),
          h('div.dl-sub', isOffline(m) ? `Downloaded · ${mb(inst[m.repo])}` : job ? (job.phase === 'unpacking' ? 'Unpacking…' : `${mb(job.bytes)} of about ${mb(job.total)}`) : `About ${mb(m.bytes)} · ${m.documents.toLocaleString()} documents`),
          err ? h('div.dl-error', `Download failed: ${err}`) : null,
          job ? h('div.progress', h('div.progress-bar', { style: { width: `${job.phase === 'unpacking' ? 100 : pct}%` } })) : null),
        h('div.dl-actions',
          job ? h('button.btn', { type: 'button', onclick: () => host.packs.cancel(m.repo) }, 'Cancel')
            : isOffline(m) ? [
              h('button.btn', { type: 'button', onclick: () => startDownload(m), title: 'Download again to get the latest copy' }, 'Update'),
              h('button.btn', { type: 'button', onclick: async () => {
                const ok = await dialog({ title: `Delete ${m.name}?`, body: `This frees ${mb(inst[m.repo])}. You can still read it online, or download it again.`, buttons: [{ label: 'Cancel', value: false }, { label: 'Delete', value: true, primary: true }] });
                if (ok) host.packs.remove(m.repo);
              } }, 'Delete')]
              : h('button.btn.primary', { type: 'button', onclick: () => startDownload(m) }, 'Download')));
    }));
  };
  draw();
  onPacks(draw);
  clear(view, h('div.page.narrow', summary, list));
}

// --------------------------------------------------------------------- start --
async function start() {
  try {
    const [catalog, vin, garage, services, settings, info, packs, bookmarks] = await Promise.all([
      Catalog.load(), VinDecoder.load(), new Garage().load(), new ServiceLog().load(), new Settings().load(), host.info(), host.packs.state(),
      new Bookmarks().load(),
    ]);
    Object.assign(S, { catalog, vin, garage, services, settings, info, packs, bookmarks, library: new Library(catalog), background: await host.background.get() });
  } catch (e) {
    clear(view, message(`ServiceBook couldn’t start: ${e.message}`));
    return;
  }
  let lastInstalled = JSON.stringify(Object.keys(S.packs.installed).sort());
  host.packs.onState((st) => {
    const prevErrors = S.packs.errors || {};
    S.packs = st;
    packWatchers.forEach((fn) => fn(st));
    const nowInstalled = JSON.stringify(Object.keys(st.installed).sort());
    if (nowInstalled !== lastInstalled) {
      const added = Object.keys(st.installed).filter((r) => !JSON.parse(lastInstalled).includes(r));
      lastInstalled = nowInstalled;
      added.forEach((r) => { const m = S.catalog.models.find((x) => x.repo === r); if (m) toast(`${m.name} is downloaded and works offline.`); });
    }
    Object.entries(st.errors).forEach(([r, e]) => { if (prevErrors[r] !== e) { const m = S.catalog.models.find((x) => x.repo === r); toast(`Download of ${m ? m.name : r} failed: ${e}`); } });
  });
  host.update.onState(showUpdate);
  host.update.state().then(showUpdate);
  window.addEventListener('hashchange', route);
  route();
  setTimeout(checkReminders, 3000);
  setInterval(checkReminders, 4 * 60 * 60 * 1000);
}

start();

export { S };
