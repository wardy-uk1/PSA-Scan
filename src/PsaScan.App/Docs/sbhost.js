// PSA Scan's stand-in for ServiceBook's Electron preload (windows/preload.js).
// Injected by DocsHost before any page script runs, in every frame.
//  - Top frame: defines window.sbHost, whose calls go to PSA Scan over chrome.webview, and
//    window.psascan, which PSA Scan calls to open a car or search its documents.
//  - Document frame (shared/renderer/doc.html): hides chrome.webview so the renderer talks to
//    the ServiceBook screen through parent.postMessage, as it does in ServiceBook for Windows.
(function () {
  'use strict';
  if (window !== window.top) {
    try { delete window.chrome; } catch (e) { /* ignore */ }
    if (window.chrome && window.chrome.webview) {
      try { Object.defineProperty(window, 'chrome', { value: undefined, configurable: true, writable: true }); } catch (e) { /* ignore */ }
    }
    return;
  }
  var webview = window.chrome && window.chrome.webview;
  if (!webview) return;

  var nextId = 1;
  var waiting = {};
  var listeners = { 'packs:state': [], 'update:state': [] };
  function call(method) {
    var args = Array.prototype.slice.call(arguments, 1);
    return new Promise(function (resolve, reject) {
      var id = nextId++;
      waiting[id] = { resolve: resolve, reject: reject };
      webview.postMessage({ kind: 'call', id: id, method: method, args: args });
    });
  }
  function on(channel) { return function (fn) { listeners[channel].push(fn); }; }

  webview.addEventListener('message', function (e) {
    var m = e.data || {};
    if (m.kind === 'reply' && waiting[m.id]) {
      var w = waiting[m.id];
      delete waiting[m.id];
      if (m.error) w.reject(new Error(m.error)); else w.resolve(m.value);
    } else if (m.kind === 'event' && listeners[m.channel]) {
      listeners[m.channel].forEach(function (fn) { try { fn(m.value); } catch (err) { /* ignore */ } });
    } else if (m.kind === 'frame') {
      // A message the document frame sent to PSA Scan instead of its parent: hand it on.
      var frame = document.querySelector('iframe.doc-frame');
      if (frame) window.dispatchEvent(new MessageEvent('message', { data: { sb: m.value }, source: frame.contentWindow }));
    }
  });

  window.sbHost = {
    embedded: true,
    info: function () { return call('app:info'); },
    store: {
      get: function (name) { return call('store:get', name); },
      set: function (name, value) { return call('store:set', name, value); },
    },
    savePdf: function (o) { return call('doc:pdf', o); },
    printDoc: function (o) { return call('doc:print', o); },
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
  }).observe(document, { childList: true, subtree: true }); // document.documentElement doesn't exist yet here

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
})();
