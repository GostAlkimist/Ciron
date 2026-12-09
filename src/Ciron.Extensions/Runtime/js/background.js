// Ciron extension background prelude (API level 1). Runs inside Jint before the extension's own
// background script. Everything the extension can reach is defined here; the only door to the
// host is the single function received as argument, which is never left on the global object.
(function (host) {
  'use strict';

  var call = function (op, args) {
    var out = host(op, JSON.stringify(args === undefined ? null : args));
    return out === undefined || out === null || out === '' ? undefined : JSON.parse(out);
  };

  var report = function (error) {
    try { call('log', { level: 'error', text: String(error && error.stack ? error.stack : error) }); } catch (e) { /* nothing to do */ }
  };

  function makeEvent() {
    var listeners = [];
    var event = {
      addListener: function (fn) { if (typeof fn === 'function' && listeners.indexOf(fn) < 0) { listeners.push(fn); } },
      removeListener: function (fn) { var i = listeners.indexOf(fn); if (i >= 0) { listeners.splice(i, 1); } },
      hasListener: function (fn) { return listeners.indexOf(fn) >= 0; },
      hasListeners: function () { return listeners.length > 0; }
    };
    return { event: Object.freeze(event), listeners: listeners };
  }

  // Promise when no callback is given, callback otherwise (both styles of Manifest V3).
  function finish(work, callback) {
    if (typeof callback === 'function') {
      var value;
      try { value = work(); } catch (e) { runtime.lastError = { message: String(e && e.message ? e.message : e) }; }
      try { callback(value); } finally { delete runtime.lastError; }
      return undefined;
    }
    try { return Promise.resolve(work()); } catch (e) { return Promise.reject(e); }
  }

  function hostCall(op, args) {
    var result = call(op, args);
    if (result && result.error) { throw new Error(result.error); }
    return result ? result.value : undefined;
  }

  // ---- storage.local ----
  var local = {
    get: function (keys, callback) {
      if (typeof keys === 'function') { callback = keys; keys = null; }
      return finish(function () {
        var all = hostCall('storage.get', null) || {};
        if (keys === null || keys === undefined) { return all; }
        var out = {};
        if (typeof keys === 'string') { keys = [keys]; }
        if (Array.isArray(keys)) {
          keys.forEach(function (k) { if (Object.prototype.hasOwnProperty.call(all, k)) { out[k] = all[k]; } });
          return out;
        }
        Object.keys(keys).forEach(function (k) { out[k] = Object.prototype.hasOwnProperty.call(all, k) ? all[k] : keys[k]; });
        return out;
      }, callback);
    },
    set: function (items, callback) {
      return finish(function () { hostCall('storage.set', items); }, callback);
    },
    remove: function (keys, callback) {
      return finish(function () { hostCall('storage.remove', typeof keys === 'string' ? [keys] : keys); }, callback);
    },
    clear: function (callback) {
      return finish(function () { hostCall('storage.clear', null); }, callback);
    }
  };

  // ---- runtime ----
  var info = call('info', null);
  var onMessage = makeEvent();
  var onInstalled = makeEvent();
  var onStartup = makeEvent();
  var runtime = {
    id: info.id,
    getManifest: function () { return JSON.parse(JSON.stringify(info.manifest)); },
    sendMessage: function (message, callback) {
      // Level 1 has no receiver for messages sent by the background script.
      var error = new Error('Could not establish connection. Receiving end does not exist.');
      if (typeof callback === 'function') {
        runtime.lastError = { message: error.message };
        try { callback(undefined); } finally { delete runtime.lastError; }
        return undefined;
      }
      return Promise.reject(error);
    },
    onMessage: onMessage.event,
    onInstalled: onInstalled.event,
    onStartup: onStartup.event
  };

  // ---- contextMenus ----
  var onClicked = makeEvent();
  var menus = [];
  var allowedContexts = ['page', 'selection', 'link', 'all'];
  function syncMenus() { call('menus.set', menus); }
  function findMenu(id) { for (var i = 0; i < menus.length; i++) { if (menus[i].id === String(id)) { return i; } } return -1; }
  var menuSeq = 0;
  var contextMenus = {
    create: function (properties, callback) {
      properties = properties || {};
      var id = properties.id === undefined ? 'menu-' + (++menuSeq) : String(properties.id);
      var contexts = (Array.isArray(properties.contexts) ? properties.contexts : ['page']).filter(function (c) { return allowedContexts.indexOf(c) >= 0; });
      var item = { id: id, title: String(properties.title === undefined ? '' : properties.title), contexts: contexts.length ? contexts : ['page'] };
      var index = findMenu(id);
      if (index >= 0) { menus[index] = item; } else { menus.push(item); }
      syncMenus();
      if (typeof callback === 'function') { callback(); }
      return id;
    },
    update: function (id, properties, callback) {
      return finish(function () {
        var index = findMenu(id);
        if (index < 0) { throw new Error('Cannot find menu item with id ' + id); }
        if (properties && properties.title !== undefined) { menus[index].title = String(properties.title); }
        if (properties && Array.isArray(properties.contexts)) {
          var contexts = properties.contexts.filter(function (c) { return allowedContexts.indexOf(c) >= 0; });
          if (contexts.length) { menus[index].contexts = contexts; }
        }
        syncMenus();
      }, callback);
    },
    remove: function (id, callback) {
      return finish(function () {
        var index = findMenu(id);
        if (index < 0) { throw new Error('Cannot find menu item with id ' + id); }
        menus.splice(index, 1);
        syncMenus();
      }, callback);
    },
    removeAll: function (callback) {
      return finish(function () { menus.length = 0; syncMenus(); }, callback);
    },
    onClicked: onClicked.event
  };

  // ---- declarativeNetRequest (static rule sets from the manifest) ----
  var declarativeNetRequest = {
    getEnabledRulesets: function (callback) { return finish(function () { return hostCall('rules.enabled', null) || []; }, callback); }
  };

  // ---- network (only with the "network" permission, only through the Shield tunnel) ----
  var waiting = {};
  var waitSeq = 0;
  function fetchThroughShield(url, init) {
    init = init || {};
    return new Promise(function (resolve, reject) {
      var id = ++waitSeq;
      waiting[id] = { resolve: resolve, reject: reject };
      var headers = {};
      if (init.headers && typeof init.headers === 'object') {
        Object.keys(init.headers).forEach(function (k) { headers[k] = String(init.headers[k]); });
      }
      try {
        call('fetch', { id: id, url: String(url), method: String(init.method || 'GET'), headers: headers, body: init.body === undefined || init.body === null ? null : String(init.body) });
      } catch (e) { delete waiting[id]; reject(e); }
    });
  }
  function makeResponse(r) {
    var headers = r.headers || {};
    return Object.freeze({
      ok: r.status >= 200 && r.status < 300,
      status: r.status,
      statusText: r.statusText || '',
      url: r.url,
      headers: Object.freeze({ get: function (name) { var v = headers[String(name).toLowerCase()]; return v === undefined ? null : v; } }),
      text: function () { return Promise.resolve(r.body); },
      json: function () { try { return Promise.resolve(JSON.parse(r.body)); } catch (e) { return Promise.reject(e); } }
    });
  }

  var groups = {
    storage: Object.freeze({ local: Object.freeze(local) }),
    runtime: runtime,
    contextMenus: Object.freeze(contextMenus),
    declarativeNetRequest: Object.freeze(declarativeNetRequest)
  };

  // ---- internal APIs: only for extensions that are part of Ciron itself (RF-QR-06) ----
  var internalEvents = {};
  if (info.internal.indexOf('linkAnalysis') >= 0) {
    var onCheck = makeEvent();
    internalEvents['links.onCheck'] = onCheck.listeners;
    groups.links = Object.freeze({
      // Facts about a link or QR text, worked out on the device. Nothing is requested from the network.
      inspect: function (text) { return hostCall('internal', { name: 'links.inspect', args: String(text === undefined || text === null ? '' : text) }); },
      // The listener receives { text, source } and returns { level, reasons } (or a promise of it).
      onCheck: onCheck.event
    });
  }

  var api = Object.freeze(groups);

  var levels = { log: 'log', info: 'info', warn: 'warn', error: 'error', debug: 'debug' };
  var consoleObject = {};
  Object.keys(levels).forEach(function (level) {
    consoleObject[level] = function () {
      var parts = [];
      for (var i = 0; i < arguments.length; i++) {
        var a = arguments[i];
        try { parts.push(typeof a === 'string' ? a : a instanceof Error ? String(a) : JSON.stringify(a)); } catch (e) { parts.push(String(a)); }
      }
      call('log', { level: level, text: parts.join(' ') });
    };
  });

  var define = function (name, value) { Object.defineProperty(globalThis, name, { value: value, writable: false, configurable: false, enumerable: false }); };
  define('ciron', api);
  define('chrome', api); // Alias only for what level 1 implements.
  define('console', Object.freeze(consoleObject));
  define('fetch', fetchThroughShield);
  define('self', globalThis);

  function fire(listeners, args) {
    for (var i = 0; i < listeners.length; i++) {
      try { listeners[i].apply(undefined, args); } catch (e) { report(e); }
    }
  }

  // Entry point for the host. Returned as the completion value of this script: it is not a global.
  return function dispatch(kind, json) {
    var p = json ? JSON.parse(json) : null;
    if (kind === 'message') {
      var done = false;
      var later = false;
      var respond = function (value) {
        if (done) { return; }
        done = true;
        call('respond', { id: p.id, answered: true, value: value === undefined ? null : value });
      };
      var listeners = onMessage.listeners.slice();
      for (var i = 0; i < listeners.length; i++) {
        var result;
        try { result = listeners[i](p.message, p.sender, respond); } catch (e) { report(e); continue; }
        if (result === true) {
          later = true;
        } else if (result && typeof result.then === 'function') {
          later = true;
          result.then(respond, function (e) { report(e); if (!done) { done = true; call('respond', { id: p.id, answered: false }); } });
        }
      }
      if (!done && !later) { done = true; call('respond', { id: p.id, answered: false }); }
    } else if (kind === 'internal') {
      var answered = false;
      var answer = function (value) {
        if (answered) { return; }
        answered = true;
        call('respond', value === undefined ? { id: p.id, answered: false } : { id: p.id, answered: true, value: value });
      };
      var handlers = (internalEvents[p.name] || []).slice();
      var pendingAnswer = false;
      for (var h = 0; h < handlers.length && !answered && !pendingAnswer; h++) {
        var out;
        try { out = handlers[h](p.payload); } catch (e) { report(e); continue; }
        if (out && typeof out.then === 'function') {
          pendingAnswer = true;
          out.then(answer, function (e) { report(e); answer(undefined); });
        } else if (out !== undefined) {
          answer(out);
        }
      }
      if (!answered && !pendingAnswer) { answer(undefined); }
    } else if (kind === 'menu') {
      fire(onClicked.listeners.slice(), [p.info, p.tab]);
    } else if (kind === 'installed') {
      fire(onInstalled.listeners.slice(), [p]);
    } else if (kind === 'startup') {
      fire(onStartup.listeners.slice(), []);
    } else if (kind === 'settle') {
      var entry = waiting[p.id];
      if (entry) {
        delete waiting[p.id];
        if (p.ok) { entry.resolve(makeResponse(p.response)); } else { entry.reject(new TypeError(p.error || 'Failed to fetch')); }
      }
    }
  };
})
