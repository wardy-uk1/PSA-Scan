// Tiny DOM helpers – no framework needed for an app this size.

/** h('div.card#id', { onclick, class, ... }, children...) */
export function h(sel, props, ...kids) {
  if (props == null || typeof props !== 'object' || props instanceof Node || Array.isArray(props)) { kids.unshift(props); props = {}; }
  const [tagPart, ...rest] = sel.split(/(?=[.#])/);
  const el = document.createElement(tagPart || 'div');
  for (const r of rest) {
    if (r[0] === '.') el.classList.add(r.slice(1));
    else if (r[0] === '#') el.id = r.slice(1);
  }
  for (const [k, v] of Object.entries(props)) {
    if (v == null || v === false) continue;
    if (k.startsWith('on') && typeof v === 'function') el.addEventListener(k.slice(2).toLowerCase(), v);
    else if (k === 'class') String(v).split(/\s+/).filter(Boolean).forEach((c) => el.classList.add(c));
    else if (k === 'style' && typeof v === 'object') Object.assign(el.style, v);
    else if (k === 'value') el.value = v;
    else if (k === 'checked') el.checked = !!v;
    else if (k === 'html') el.innerHTML = v;
    else el.setAttribute(k, v === true ? '' : v);
  }
  append(el, kids);
  return el;
}

function append(el, kids) {
  for (const k of kids.flat(Infinity)) {
    if (k == null || k === false || k === true) continue;
    el.appendChild(k instanceof Node ? k : document.createTextNode(String(k)));
  }
}

export function clear(el, ...kids) { el.replaceChildren(); append(el, kids); return el; }

/** Simple line icons (24×24, stroke = currentColor). */
const ICONS = {
  back: 'M15 18l-6-6 6-6',
  arrow: 'M9 6l6 6-6 6',
  search: 'M11 4a7 7 0 1 1 0 14 7 7 0 0 1 0-14zM20 20l-4-4',
  car: 'M5 16h14M6 16l1.5-5h9L18 16M5 16v3M19 16v3M7.5 11l1-3h7l1 3M8 13.5h.01M16 13.5h.01',
  print: 'M7 9V3h10v6M7 18H4v-7h16v7h-3M7 14h10v7H7z',
  pdf: 'M14 3H6v18h12V7zM14 3v4h4M9 13h6M9 17h6',
  more: 'M12 6h.01M12 12h.01M12 18h.01',
  close: 'M6 6l12 12M18 6L6 18',
  download: 'M12 4v11M7 10l5 5 5-5M5 20h14',
  check: 'M5 12l5 5 9-10',
  edit: 'M4 20h4L19 9l-4-4L4 16zM14 6l4 4',
  trash: 'M5 7h14M10 7V4h4v3M7 7l1 13h8l1-13',
  folder: 'M3 6h6l2 2h10v11H3z',
  chevronDown: 'M6 9l6 6 6-6',
  chevronRight: 'M9 6l6 6-6 6',
  refresh: 'M20 12a8 8 0 1 1-2.3-5.7M20 4v5h-5',
  info: 'M12 8h.01M11 12h1v5h1M12 3a9 9 0 1 1 0 18 9 9 0 0 1 0-18z',
  wrench: 'M14.5 6.5a4 4 0 0 0 5 5L12 19a2.1 2.1 0 0 1-3-3l7.5-7.5zM14.5 6.5l3-3a4 4 0 0 0-5 5',
  plus: 'M12 5v14M5 12h14',
  history: 'M4 12a8 8 0 1 0 2.3-5.7M4 4v4h4M12 8v4l3 2',
  star: 'M12 3.5l2.6 5.3 5.9.9-4.3 4.1 1 5.8-5.2-2.7-5.2 2.7 1-5.8-4.3-4.1 5.9-.9z',
};
export function icon(name, label) {
  const ns = 'http://www.w3.org/2000/svg';
  const svg = document.createElementNS(ns, 'svg');
  svg.setAttribute('viewBox', '0 0 24 24');
  svg.setAttribute('class', 'icon');
  svg.setAttribute('aria-hidden', label ? 'false' : 'true');
  if (label) svg.setAttribute('aria-label', label);
  const p = document.createElementNS(ns, 'path');
  p.setAttribute('d', ICONS[name] || '');
  svg.appendChild(p);
  return svg;
}

export function iconButton(name, label, onclick, extra = {}) {
  return h('button.icon-btn', { type: 'button', title: label, 'aria-label': label, onclick, ...extra }, icon(name));
}

export function spinner(text = 'Loading…') { return h('div.loading', h('span.spin'), text); }
export function message(text, ...extra) { return h('div.message', h('p', text), ...extra); }

/** Shows a small notice at the bottom of the window. */
export function toast(text, ms = 4000) {
  document.querySelectorAll('.toast').forEach((old) => old.remove());
  const t = h('div.toast', { role: 'status' }, text);
  document.body.appendChild(t);
  requestAnimationFrame(() => t.classList.add('show'));
  setTimeout(() => { t.classList.remove('show'); setTimeout(() => t.remove(), 300); }, ms);
}

/** A modal dialog. Resolves with the value of the button pressed (or null). */
export function dialog({ title, body, buttons = [{ label: 'OK', value: true, primary: true }], input }) {
  return new Promise((resolve) => {
    let field = null;
    const close = (v) => { back.remove(); resolve(v); };
    if (input) field = h('input.field', { type: 'text', value: input.value || '', placeholder: input.placeholder || '', maxlength: input.maxlength || 500, 'aria-label': input.label || title });
    const box = h('div.dialog', { role: 'dialog', 'aria-modal': 'true', 'aria-label': title },
      h('h2', title),
      body ? (body instanceof Node ? body : h('p', body)) : null,
      field,
      h('div.dialog-buttons', buttons.map((b) => h(`button.btn${b.primary ? '.primary' : ''}`, {
        type: 'button', onclick: () => close(field && b.value === true ? field.value : b.value),
      }, b.label))));
    const back = h('div.backdrop', { onclick: (e) => { if (e.target === back) close(null); } }, box);
    back.addEventListener('keydown', (e) => {
      if (e.key === 'Escape') close(null);
      if (e.key === 'Enter' && field) close(field.value);
    });
    document.body.appendChild(back);
    (field || box.querySelector('.btn.primary') || box.querySelector('button')).focus();
    if (field) field.select();
  });
}

export const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
export const mb = (bytes) => (bytes >= 1e9 ? `${(bytes / 1e9).toFixed(1)} GB` : `${Math.max(1, Math.round(bytes / 1e6))} MB`);
