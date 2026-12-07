/*
 * ServiceBook document host page.
 *
 * Apps load doc.html once, then call:
 *   SB.show({ base: 'https://…/ds-1ch5/data/', ldp: '1CH5',
 *             variant: 'B0D=B0DAF&B0F=B0FBM', ref: 'B1BB015UP0', lang: 'en_GB' })
 * or open doc.html?base=…&ldp=…&variant=…&ref=… directly.
 *
 * Messages back to the app (Android: SBNative.post; Windows: parent.postMessage when shown in an
 * iframe, or chrome.webview.postMessage in WebView2):
 *   { type: 'loaded', ref, title, applicability, nature, kind }
 *   { type: 'openDoc', ref }      – a link to another document was tapped
 *   { type: 'error', ref, message }
 *   { type: 'openUrl', url }      – open a shop search in the browser
 *   { type: 'partsResults', query, results, indexed, total, done }  – answer to SB.findParts
 *
 * SB.findParts({ base, ldp, variant, refs, query }) searches the parts on this car's diagrams
 * (refs = the car's parts documents). The first call builds a parts index from those diagrams
 * (kept in localStorage), sending partial results as it goes.
 */
(function () {
  'use strict';

  var cache = {};
  function getJSON(url) {
    if (!cache[url]) {
      cache[url] = fetch(url).then(function (r) {
        if (!r.ok) throw new Error('HTTP ' + r.status + ' for ' + url.split('/').slice(-2).join('/'));
        return r.json();
      });
      cache[url].catch(function () { delete cache[url]; });
    }
    return cache[url];
  }

  function post(msg) {
    try {
      if (window.SBNative && window.SBNative.post) window.SBNative.post(JSON.stringify(msg));
      else if (window.chrome && window.chrome.webview) window.chrome.webview.postMessage(msg);
      else if (window.parent && window.parent !== window) window.parent.postMessage({ sb: msg }, '*');
    } catch (e) { /* no host */ }
  }

  function variantKey(v) {
    // Accept both "B0D=B0DAF&B0F=B0FBM" and the URL form "B0D-B0DAF_B0F-B0FBM".
    if (!v || v.indexOf('=') >= 0) return v || '';
    return v.split('_').map(function (p) { return p.replace('-', '='); }).join('&');
  }
  function variantFile(key) { return key ? key.replace(/=/g, '-').replace(/&/g, '_') : 'default'; }

  function imageUrl(base) {
    return function (path) { return base + ('img' + path).replace(/\.(jpe?g|gif|png)$/i, '.avif'); };
  }

  var current = 0;

  /** The version's selections, so documents show only what applies to this car. */
  function selectionFor(base, ldp, key) {
    return key
      ? getJSON(base + 'variants/' + ldp + '/' + variantFile(key) + '.json').then(function (v) {
          return { ldp: ldp, lcdv: Object.keys(v.variant.selections).map(function (k) { return v.variant.selections[k]; }),
            groups: v.variant.groups, undecided: v.variant.undecided };
        }).catch(function () { return { ldp: ldp, lcdv: [] }; })
      : Promise.resolve({ ldp: ldp, lcdv: [] });
  }

  function show(o) {
    var token = ++current;
    var rootEl = document.getElementById('sb-root');
    var base = o.base.replace(/\/?$/, '/');
    var lang = o.lang || 'en_GB';
    var key = variantKey(o.variant);
    if (o.theme === 'dark' || o.theme === 'light') document.documentElement.className = o.theme;
    rootEl.innerHTML = '<div class="sb-status">Loading…</div>';

    var selP = selectionFor(base, o.ldp, key);

    return Promise.all([getJSON(base + 'docs/' + o.ref + '.json'), getJSON(base + 'dict/' + lang + '.json'), selP]).then(function (r) {
      if (token !== current) return;
      var out = SBRender.render(r[0], { dict: r[1], selection: r[2], imageUrl: imageUrl(base) });
      rootEl.innerHTML = out.html || '<div class="sb-error">This document has no content in the backup.</div>';
      document.title = out.title;
      setupHotspots();
      window.scrollTo(0, 0);
      if (o.highlight) setTimeout(function () { highlight(String(o.highlight)); }, 50); // opened from a parts search
      post({ type: 'loaded', ref: o.ref, title: out.title, applicability: out.applicability, nature: out.nature, kind: out.kind });
    }).catch(function (e) {
      if (token !== current) return;
      rootEl.innerHTML = '<div class="sb-error">Couldn’t open this document: ' + String(e.message || e).replace(/</g, '&lt;') +
        '<br>If you’re offline, download this model in the app first.</div>';
      post({ type: 'error', ref: o.ref, message: String(e.message || e) });
    });
  }

  // Hotspot coordinates are for the picture at its natural size; rescale them to
  // the size it's drawn at so taps land on the right part number.
  function setupHotspots() {
    var img = document.getElementById('idImage');
    if (!img) return;
    var areas = document.querySelectorAll('map[name="hotspots"] area');
    Array.prototype.forEach.call(areas, function (a) { a.setAttribute('data-coords', a.getAttribute('coords') || ''); });
    function scale() {
      if (!img.naturalWidth) return;
      var f = img.clientWidth / img.naturalWidth;
      Array.prototype.forEach.call(areas, function (a) {
        a.setAttribute('coords', a.getAttribute('data-coords').split(',').map(function (n) { return Math.round(Number(n) * f); }).join(','));
      });
    }
    if (img.complete) scale(); else img.addEventListener('load', scale);
    window.onresize = scale;
  }

  // ------------------------------------------------------------ interaction --
  function openViewer(src) {
    var v = document.getElementById('sb-viewer');
    v.querySelector('img').src = src;
    v.className = 'open';
  }

  function highlight(rep, noScroll) {
    var rows = document.querySelectorAll('.sb-partlist tr');
    var first = null;
    Array.prototype.forEach.call(rows, function (tr) {
      var on = tr.getAttribute('data-repere') === rep;
      tr.classList.toggle('sb-hl', on);
      if (on && !first) first = tr;
    });
    if (first && !noScroll) first.scrollIntoView({ behavior: 'smooth', block: 'center' });
  }

  // ------------------------------------------------- part numbers and shops --
  var SHOPS = [
    { name: 'eBay UK', url: function (pn) { return 'https://www.ebay.co.uk/sch/i.html?_nkw=' + encodeURIComponent(pn); } },
    { name: 'Google', url: function (pn) { return 'https://www.google.com/search?q=' + encodeURIComponent('Citroën ' + pn); } },
    { name: 'Autodoc', url: function (pn) { return 'https://www.autodoc.co.uk/search?keyword=' + encodeURIComponent(pn); } },
    { name: 'Euro Car Parts', url: function (pn) { return 'https://www.google.com/search?q=' + encodeURIComponent('site:eurocarparts.com ' + pn); } },
  ];

  function openUrl(url) {
    if (window.SBNative || (window.chrome && window.chrome.webview) || (window.parent && window.parent !== window)) post({ type: 'openUrl', url: url });
    else window.open(url, '_blank', 'noopener');
  }

  var toastTimer = null;
  function toast(text) {
    var t = document.getElementById('sb-toast');
    if (!t) { t = document.createElement('div'); t.id = 'sb-toast'; t.setAttribute('role', 'status'); document.body.appendChild(t); }
    t.textContent = text;
    t.className = 'show';
    clearTimeout(toastTimer);
    toastTimer = setTimeout(function () { t.className = ''; }, 1800);
  }

  function copy(text) {
    var done = function () { toast('Copied ' + text); };
    var fallback = function () {
      var ta = document.createElement('textarea');
      ta.value = text; ta.style.position = 'fixed'; ta.style.opacity = '0';
      document.body.appendChild(ta); ta.select();
      try { document.execCommand('copy'); done(); } catch (e) { toast('Couldn’t copy'); }
      ta.remove();
    };
    if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(text).then(done, fallback);
    else fallback();
  }

  /** The parts behind one diagram number: name, part numbers and quantity, from the list rows. */
  function partsFor(rep, root) {
    var out = [];
    var lastName = '';
    Array.prototype.forEach.call((root || document).querySelectorAll('.sb-partlist tr[data-repere="' + rep.replace(/"/g, '') + '"]'), function (tr) {
      var desi = tr.querySelector('.coldesi .desi');
      var name = desi ? desi.textContent.trim() : '';
      if (name) lastName = name;
      var pns = Array.prototype.map.call(tr.querySelectorAll('[data-pn]'), function (el) {
        return { pn: el.getAttribute('data-pn'), shown: el.textContent.replace(/^RP\s*/, '').trim(), replacement: el.classList.contains('prremp') };
      });
      if (!pns.length) return;
      var coef = tr.querySelector('.coef');
      var details = ['.cote', '.descomp', '.microappl'].map(function (q) { var el = tr.querySelector(q); return el ? el.textContent.trim() : ''; })
        .filter(Boolean).join(' ').replace(/\s+/g, ' ');
      out.push({ name: name || lastName, pns: pns, qty: coef ? coef.textContent.trim() : '', details: details });
    });
    return out;
  }

  function closeCard() {
    var c = document.getElementById('sb-card');
    if (c) c.remove();
  }

  function showCard(rep, x, y) {
    closeCard();
    var parts = partsFor(rep);
    var card = document.createElement('div');
    card.id = 'sb-card';
    card.setAttribute('role', 'dialog');
    card.setAttribute('aria-label', 'Part ' + rep);
    var html = '<button type="button" class="sb-card-close" aria-label="Close">✕</button><div class="sb-card-rep">' + esc(rep) + '</div>';
    if (!parts.length) html += '<div class="sb-card-empty">No part listed for this number on this version.</div>';
    parts.forEach(function (p) {
      html += '<div class="sb-card-part"><div class="sb-card-name">' + esc(p.name || 'Part') + (p.qty ? ' <span class="sb-card-qty">× ' + esc(p.qty) + '</span>' : '') + '</div>' +
        (p.details ? '<div class="sb-card-details">' + esc(p.details) + '</div>' : '');
      p.pns.forEach(function (n) {
        html += '<div class="sb-card-pn"><span class="sb-card-num" data-pn="' + esc(n.pn) + '" title="Click to copy">' + (n.replacement ? '<em>Replaced by</em> ' : '') + esc(n.shown) + '</span>' +
          '<button type="button" class="sb-btn" data-copy="' + esc(n.pn) + '">Copy</button></div>' +
          '<div class="sb-card-shops">' + SHOPS.map(function (s, i) {
            return '<button type="button" class="sb-btn sb-shop" data-shop="' + i + '" data-for="' + esc(n.pn) + '">' + esc(s.name) + '</button>';
          }).join('') + '</div>';
      });
      html += '</div>';
    });
    card.innerHTML = html;
    document.body.appendChild(card);
    // Place it beside the click, kept inside the window.
    var w = card.offsetWidth, hgt = card.offsetHeight;
    var left = Math.min(Math.max(8, x + 12), window.innerWidth - w - 8);
    var top = y + 12 + hgt > window.innerHeight ? Math.max(8, y - hgt - 12) : y + 12;
    card.style.left = left + window.scrollX + 'px';
    card.style.top = top + window.scrollY + 'px';
  }

  function esc(s) { return String(s).replace(/[&<>"]/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]; }); }

  document.addEventListener('click', function (e) {
    var t = e.target;
    // the pop-up card's own buttons
    var inCard = t.closest && t.closest('#sb-card');
    if (inCard) {
      if (t.classList.contains('sb-card-close')) closeCard();
      else if (t.getAttribute('data-copy')) copy(t.getAttribute('data-copy'));
      else if (t.getAttribute('data-shop') != null) openUrl(SHOPS[Number(t.getAttribute('data-shop'))].url(t.getAttribute('data-for')));
      else if (t.closest('[data-pn]')) copy(t.closest('[data-pn]').getAttribute('data-pn'));
      return;
    }
    closeCard();
    // a part number in the list: copy it
    var pnEl = t.closest && t.closest('.sb-partlist [data-pn]');
    if (pnEl) {
      copy(pnEl.getAttribute('data-pn'));
      var r = pnEl.closest('tr[data-repere]');
      if (r) highlight(r.getAttribute('data-repere'));
      return;
    }
    var viewer = t.closest && t.closest('#sb-viewer');
    if (viewer) {
      if (t.tagName === 'BUTTON') viewer.className = '';
      else if (t.tagName === 'IMG') viewer.classList.toggle('zoom');
      else viewer.className = '';
      return;
    }
    var fig = t.closest && t.closest('a[data-figure]');
    if (fig) { e.preventDefault(); openViewer(fig.getAttribute('href')); return; }
    var link = t.closest && t.closest('a[data-docref]');
    if (link) { e.preventDefault(); post({ type: 'openDoc', ref: link.getAttribute('data-docref') }); return; }
    var area = t.closest && t.closest('area[data-repere]');
    if (area) {
      e.preventDefault();
      highlight(area.getAttribute('data-repere'), true); // the card shows the part, so stay on the picture
      showCard(area.getAttribute('data-repere'), e.clientX, e.clientY);
      return;
    }
    if (t.id === 'idImage') { openViewer(t.src); return; }
    var row = t.closest && t.closest('.sb-partlist tr[data-repere]');
    if (row) highlight(row.getAttribute('data-repere'));
  });

  document.addEventListener('keydown', function (e) {
    if (e.key === 'Escape') { document.getElementById('sb-viewer').className = ''; closeCard(); }
  });

  // ------------------------------------------------------------ parts search --
  var INDEX_VERSION = 1;
  var indexes = {}; // ldp|variant → { rows, indexed, total, done, building, waiting: [] }

  /** Every part on one diagram, from the same rendering the user sees (so it fits this car). */
  function rowsOfDoc(json, ctx, ref) {
    var out = SBRender.render(json, ctx);
    if (out.kind && out.kind !== 'parts' && !/sb-partlist/.test(out.html || '')) return [];
    var docEl = new DOMParser().parseFromString('<div>' + (out.html || '') + '</div>', 'text/html'); // inert: no pictures load
    var reps = [];
    Array.prototype.forEach.call(docEl.querySelectorAll('.sb-partlist tr[data-repere]'), function (tr) {
      var r = tr.getAttribute('data-repere');
      if (reps.indexOf(r) < 0) reps.push(r);
    });
    var rows = [];
    reps.forEach(function (r) {
      partsFor(r, docEl).forEach(function (p) {
        rows.push({ r: ref, t: out.title || ref, p: r, n: p.name, q: p.qty, d: p.details,
          pn: p.pns.map(function (x) { return x.pn; }), rp: p.pns.filter(function (x) { return x.replacement; }).map(function (x) { return x.pn; }) });
      });
    });
    return rows;
  }

  function storeKey(o) { return 'sb.parts.' + INDEX_VERSION + '.' + o.ldp + '.' + variantFile(variantKey(o.variant)); }

  function ensureIndex(o, onUpdate) {
    var key = storeKey(o);
    var ix = indexes[key];
    if (!ix) {
      ix = indexes[key] = { rows: [], indexed: 0, total: o.refs.length, done: false, building: false, listeners: [] };
      try {
        var saved = JSON.parse(localStorage.getItem(key) || 'null');
        if (saved && saved.total === o.refs.length) { ix.rows = saved.rows; ix.indexed = ix.total; ix.done = true; }
      } catch (e) { /* storage unavailable */ }
    }
    ix.listeners = [onUpdate];
    if (ix.done || ix.building) { onUpdate(ix); return; }
    ix.building = true;
    var base = o.base.replace(/\/?$/, '/');
    Promise.all([getJSON(base + 'dict/' + (o.lang || 'en_GB') + '.json'), selectionFor(base, o.ldp, variantKey(o.variant))]).then(function (r) {
      var ctx = { dict: r[0], selection: r[1], imageUrl: imageUrl(base) };
      var next = 0;
      var failed = 0;
      var lastTell = 0;
      var tell = function (force) {
        var now = Date.now();
        if (!force && now - lastTell < 400) return;
        lastTell = now;
        ix.listeners.forEach(function (fn) { fn(ix); });
      };
      var work = function () {
        if (next >= o.refs.length) return Promise.resolve();
        var ref = o.refs[next++];
        return fetch(base + 'docs/' + ref + '.json').then(function (res) { return res.ok ? res.json() : null; })
          .then(function (json) { if (json) ix.rows = ix.rows.concat(rowsOfDoc(json, ctx, ref)); else failed++; })
          .catch(function () { failed++; })
          .then(function () { ix.indexed++; tell(false); return work(); });
      };
      var pool = [];
      for (var i = 0; i < 6; i++) pool.push(work());
      return Promise.all(pool).then(function () {
        ix.building = false;
        ix.done = true;
        ix.failed = failed;
        // Only keep a complete index (a model that's partly offline gets rebuilt next time).
        if (!failed) { try { localStorage.setItem(key, JSON.stringify({ total: ix.total, rows: ix.rows })); } catch (e) { /* full */ } }
        tell(true);
      });
    }).catch(function () { ix.building = false; ix.done = true; ix.failed = o.refs.length; ix.listeners.forEach(function (fn) { fn(ix); }); });
  }

  var normPn = function (s) { return String(s || '').toUpperCase().replace(/[^A-Z0-9]/g, ''); };
  /** Part number typed (or pasted)? Otherwise it's words to look for in the part names. */
  function matchParts(rows, query, limit) {
    var qn = normPn(query);
    var words = String(query || '').toLowerCase().split(/[^a-z0-9]+/).filter(Boolean);
    if (!qn) return [];
    var byNumber = /\d{4,}/.test(qn);
    var seen = {};
    var hits = [];
    rows.forEach(function (row) {
      var score = 0;
      if (byNumber) {
        row.pn.forEach(function (pn) { if (pn === qn) score = Math.max(score, 3); else if (pn.indexOf(qn) >= 0) score = Math.max(score, 1); });
      } else {
        var text = (row.n + ' ' + row.d).toLowerCase();
        var tokens = text.split(/[^a-z0-9]+/);
        var all = words.every(function (w) { return tokens.some(function (t) { return t.indexOf(w) === 0; }); });
        if (all) score = row.n.toLowerCase().indexOf(words[0]) === 0 ? 2 : 1;
      }
      if (!score) return;
      var k = row.pn.join(',') + '|' + row.r + '|' + row.p; // one entry per part per diagram
      if (seen[k]) return;
      seen[k] = 1;
      hits.push({ score: score, row: row });
    });
    hits.sort(function (a, b) { return b.score - a.score || a.row.n.localeCompare(b.row.n); });
    return hits.slice(0, limit || 100).map(function (h) { return h.row; });
  }

  var partsAsk = 0;
  function findParts(o) {
    var ask = ++partsAsk;
    ensureIndex(o, function (ix) {
      if (ask !== partsAsk) return;
      post({ type: 'partsResults', query: o.query, results: matchParts(ix.rows, o.query, o.limit), indexed: ix.indexed, total: ix.total, done: ix.done, failed: ix.failed || 0 });
    });
  }

  window.SB = { show: show, findParts: findParts };

  document.addEventListener('DOMContentLoaded', function () {
    var q = new URLSearchParams(location.search);
    if (q.get('ref') && q.get('base')) {
      show({ base: q.get('base'), ldp: q.get('ldp'), variant: q.get('variant'), ref: q.get('ref'), lang: q.get('lang'), theme: q.get('theme') });
    }
    post({ type: 'ready' });
  });
})();
