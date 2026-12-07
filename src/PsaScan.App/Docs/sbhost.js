// PSA Scan's stand-in for ServiceBook's Electron preload (windows/preload.js).
// PSA Scan's Docs server adds it to the head of every ServiceBook page, before the page's own scripts.
//  - Top page: defines window.sbHost, whose calls go to PSA Scan (POST /api/call), and
//    window.psascan, which PSA Scan drives through the event stream (GET /api/events).
//  - Frames (shared/renderer/doc.html): hides chrome.webview, if the web view has one, so the
//    renderer talks to the ServiceBook screen through parent.postMessage.
(function () {
  'use strict';
  if (window !== window.top) {
    try { delete window.chrome; } catch (e) { /* ignore */ }
    if (window.chrome && window.chrome.webview) {
      try { Object.defineProperty(window, 'chrome', { value: undefined, configurable: true, writable: true }); } catch (e) { /* ignore */ }
    }
    return;
  }

  var nextId = 1;
  var listeners = { 'packs:state': [], 'update:state': [] };

  function call(method) {
    var args = Array.prototype.slice.call(arguments, 1);
    var id = nextId++;
    return fetch('/api/call', {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ id: id, method: method, args: args }),
    }).then(function (r) {
      if (!r.ok) throw new Error('PSA Scan said no (' + r.status + ').');
      return r.json();
    }).then(function (m) {
      if (m.error) throw new Error(m.error);
      return m.result;
    });
  }
  function on(channel) { return function (fn) { listeners[channel].push(fn); }; }
  function emit(channel, value) {
    (listeners[channel] || []).forEach(function (fn) { try { fn(value); } catch (err) { /* ignore */ } });
  }

  // ---- Printing: PSA Scan answers doc:print / doc:pdf with the page to print (the document on its
  // own, in light colours). It's loaded out of sight and printed; "Save as PDF" is in the print dialog.
  function docReady(frame) {
    try {
      var d = frame.contentDocument;
      if (!d || d.readyState !== 'complete' || !d.querySelector('#sb-root') || d.querySelector('.sb-status')) return false;
      return Array.prototype.every.call(d.images, function (i) { return i.complete; });
    } catch (e) { return false; }
  }
  function printPage(answer) {
    if (!answer || typeof answer.print !== 'string' || answer.print.charAt(0) !== '/') return Promise.resolve(answer);
    return new Promise(function (resolve, reject) {
      var frame = document.createElement('iframe');
      frame.setAttribute('aria-hidden', 'true');
      frame.style.cssText = 'position:fixed;left:-10000px;top:0;width:900px;height:1200px;border:0;';
      frame.src = answer.print;
      document.body.appendChild(frame);
      var tries = 0;
      var timer = setInterval(function () {
        tries++;
        if (docReady(frame)) {
          clearInterval(timer);
          var w = frame.contentWindow;
          var title = document.title;
          try {
            if (answer.title) { document.title = answer.title; frame.contentDocument.title = answer.title; }
            w.focus();
            w.print();
          } catch (e) {
            reject(new Error('This window can’t print.'));
          } finally {
            document.title = title;
            // Some web views print in the background; give them time before the page goes.
            setTimeout(function () { frame.remove(); }, 60000);
          }
          resolve(null);
        } else if (tries > 300) { // 60 seconds
          clearInterval(timer);
          frame.remove();
          reject(new Error('The document took too long to load.'));
        }
      }, 200);
    });
  }

  window.sbHost = {
    embedded: true,
    info: function () { return call('app:info'); },
    store: {
      get: function (name) { return call('store:get', name); },
      set: function (name, value) { return call('store:set', name, value); },
    },
    // There's no file to report: the user saves the PDF from the print dialog.
    savePdf: function (o) { return call('doc:pdf', o).then(printPage).then(function () { return null; }); },
    printDoc: function (o) { return call('doc:print', o).then(printPage); },
    packs: {
      state: function () { return call('packs:state'); },
      download: function (repo, estimate) { return call('packs:download', repo, estimate); },
      cancel: function (repo) { return call('packs:cancel', repo); },
      remove: function (repo) { return call('packs:delete', repo); },
      openFolder: function () { return call('packs:folder'); },
      onState: on('packs:state'),
    },
    openExternal: function (url) { return call('open:external', url); },
    backup: {
      save: function (json, name) { return call('backup:save', json, name); },
      open: function () { return call('backup:open'); },
    },
    // Service reminders need ServiceBook for Windows running in the tray; PSA Scan doesn't do that.
    notify: function () { return Promise.resolve(false); },
    background: {
      get: function () { return Promise.resolve(false); },
      set: function () { return Promise.resolve(false); },
    },
    // PSA Scan updates ServiceBook's screens with its own releases.
    update: {
      state: function () { return Promise.resolve({ state: 'dev' }); },
      check: function () { return Promise.resolve({ state: 'dev' }); },
      install: function () { },
      onState: on('update:state'),
    },
  };

  // ---- ServiceBook's ⋯ menu: drop the items that only make sense in ServiceBook for Windows.
  var hidden = ['Check for updates', 'Start with Windows'];
  new MutationObserver(function () {
    var items = document.querySelectorAll('.menu .menu-item');
    for (var i = 0; i < items.length; i++) {
      var text = (items[i].textContent || '').trim();
      if (hidden.indexOf(text) >= 0) items[i].remove();
    }
  }).observe(document, { childList: true, subtree: true }); // document.documentElement may not exist yet here

  // ---- Opening a car and searching it, for PSA Scan.
  var openedVin = null;
  var pendingSearch = null;
  var fillTimer = null;

  function keyFile(key) { return key ? key.replace(/=/g, '-').replace(/&/g, '_') : 'default'; }
  // The car screen's search box exists before the car's data has loaded; ".tree-head" (the
  // systems list) appears once it has, and searching only works from then on.
  function searchBox() { return document.querySelector('.tree-head') ? document.querySelector('input.search-input') : null; }

  function runSearch(text) {
    var box = searchBox();
    if (!box) return false;
    box.value = text;
    box.dispatchEvent(new Event('input', { bubbles: true }));
    box.focus();
    return true;
  }
  // The car screen draws its search box after its data has loaded; fill it in as soon as it's there.
  function fillWhenReady() {
    clearInterval(fillTimer);
    var tries = 0;
    fillTimer = setInterval(function () {
      tries++;
      if (pendingSearch === null) { clearInterval(fillTimer); return; }
      if (runSearch(pendingSearch)) { pendingSearch = null; clearInterval(fillTimer); }
      else if (tries > 1200) clearInterval(fillTimer); // 10 minutes: the user never picked a car
    }, 500);
  }

  window.psascan = {
    /** Opens the car with this VIN (or ServiceBook's home without one), then runs the search. */
    open: function (vin, search) {
      pendingSearch = search || null;
      var onCar = /^#\/?car\//.test(location.hash);
      if (vin && vin !== openedVin) {
        openedVin = vin;
        return call('store:get', 'garage').then(function (garage) {
          var car = (garage || []).filter(function (c) { return c.vin === vin; })[0];
          location.hash = car ? '#/car/' + car.ldp + '/' + keyFile(car.variantKey) : '#/vin/' + encodeURIComponent(vin);
          if (pendingSearch !== null) fillWhenReady();
        }, function () {
          location.hash = '#/vin/' + encodeURIComponent(vin);
          if (pendingSearch !== null) fillWhenReady();
        });
      }
      if (pendingSearch !== null) {
        if (onCar && runSearch(pendingSearch)) pendingSearch = null;
        else fillWhenReady();
      }
      return Promise.resolve();
    },
  };

  // ---- PSA Scan's events, once ServiceBook's own scripts have started.
  function listen() {
    if (typeof EventSource === 'undefined') return;
    var events = new EventSource('/api/events', { withCredentials: true });
    events.addEventListener('packs:state', function (e) {
      try { emit('packs:state', JSON.parse(e.data)); } catch (err) { /* ignore */ }
    });
    events.addEventListener('psascan:open', function (e) {
      try {
        var m = JSON.parse(e.data);
        window.psascan.open(m.vin || null, m.search || null);
      } catch (err) { /* ignore */ }
    });
  }
  if (document.readyState === 'complete') listen();
  else window.addEventListener('load', listen);
})();
