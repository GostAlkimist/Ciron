// Ciron page runtime for extensions (API level 1). Registered as a document-start script in every
// page, always after the Shield's uniform profile script. It takes the native bridge object off the
// page, and lends content scripts their API and their own scope through a hand-off property that
// the last document-start script removes before any page script runs.
(function () {
  var W = window;
  var bridge = W['__BRIDGE__'];
  try { delete W['__BRIDGE__']; } catch (e) { /* not removable: stays, the same for everyone */ }
  if (W.top !== W) { return; } // Content scripts and popups live in the top frame only.

  // Natives captured before any page script can replace them.
  var jsonParse = JSON.parse, jsonStringify = JSON.stringify;
  var defineProperty = Object.defineProperty, defineProperties = Object.defineProperties, getDescriptor = Object.getOwnPropertyDescriptor;
  var getPrototypeOf = Object.getPrototypeOf, setPrototypeOf = Object.setPrototypeOf, objectKeys = Object.keys, objectAssign = Object.assign;
  var hasOwn = Function.prototype.call.bind(Object.prototype.hasOwnProperty);
  var bind = Function.prototype.call.bind(Function.prototype.bind);
  var reflectGet = Reflect.get, reflectSet = Reflect.set, reflectHas = Reflect.has, reflectOwnKeys = Reflect.ownKeys;
  var reflectDefine = Reflect.defineProperty, reflectDelete = Reflect.deleteProperty;
  var PromiseCtor = Promise, MapCtor = Map, WeakMapCtor = WeakMap, WeakSetCtor = WeakSet, ProxyCtor = Proxy, ErrorCtor = Error, TypeErrorCtor = TypeError;
  var addListener = bind(W.addEventListener, W), docAddListener = bind(document.addEventListener, document);
  var setTimer = bind(W.setTimeout, W);
  var post = bridge ? bind(bridge.postMessage, bridge) : null;

  // ---- messages to the host ----
  var pending = new MapCtor();
  var sequence = 0;
  if (bridge) {
    bridge.onmessage = function (event) {
      var reply;
      try { reply = jsonParse(event.data); } catch (e) { return; }
      var entry = pending.get(reply.id);
      if (!entry) { return; }
      pending.delete(reply.id);
      if (reply.ok) { entry[0](reply.v); } else { entry[1](new ErrorCtor(reply.e || 'Ciron: request refused')); }
    };
  }

  function connect(token) {
    return function send(op, args) {
      return new PromiseCtor(function (resolve, reject) {
        if (!post) { reject(new ErrorCtor('Ciron: extensions are not available on this page')); return; }
        var id = ++sequence;
        pending.set(id, [resolve, reject]);
        post(jsonStringify({ t: token, id: id, op: op, a: args === undefined ? null : args }));
      });
    };
  }

  // ---- the ciron.* object for content scripts and popups ----
  function makeApi(send, details) {
    function finish(promise, callback) {
      if (typeof callback !== 'function') { return promise; }
      promise.then(function (value) { callback(value); }, function (error) {
        runtime.lastError = { message: String(error && error.message ? error.message : error) };
        try { callback(undefined); } finally { delete runtime.lastError; }
      });
      return undefined;
    }
    var local = {
      get: function (keys, callback) {
        if (typeof keys === 'function') { callback = keys; keys = null; }
        return finish(send('storage.get', null).then(function (all) {
          all = all || {};
          if (keys === null || keys === undefined) { return all; }
          var out = {};
          if (typeof keys === 'string') { keys = [keys]; }
          if (Array.isArray(keys)) { keys.forEach(function (k) { if (hasOwn(all, k)) { out[k] = all[k]; } }); return out; }
          objectKeys(keys).forEach(function (k) { out[k] = hasOwn(all, k) ? all[k] : keys[k]; });
          return out;
        }), callback);
      },
      set: function (items, callback) { return finish(send('storage.set', items).then(function () { }), callback); },
      remove: function (keys, callback) { return finish(send('storage.remove', typeof keys === 'string' ? [keys] : keys).then(function () { }), callback); },
      clear: function (callback) { return finish(send('storage.clear', null).then(function () { }), callback); }
    };
    var noEvent = Object.freeze({ addListener: function () { }, removeListener: function () { }, hasListener: function () { return false; }, hasListeners: function () { return false; } });
    var runtime = {
      id: details.id,
      getManifest: function () { return jsonParse(jsonStringify(details.manifest)); },
      sendMessage: function (message, callback) { return finish(send('runtime.sendMessage', message === undefined ? null : message), callback); },
      onMessage: noEvent
    };
    if (details.popup) {
      // Ciron addition: the page the popup was opened from, only if the extension may act there.
      runtime.getPageInfo = function (callback) { return finish(send('runtime.getPageInfo', null), callback); };
    }
    return Object.freeze({ storage: Object.freeze({ local: Object.freeze(local) }), runtime: runtime });
  }

  // ---- a scope of its own for each extension's content scripts ----
  // What the Shield's uniform profile defines must stay as the page sees it (RF-EXT-05).
  var guarded = new WeakSetCtor();
  [W, W.navigator, W.screen, W.Intl, W.performance, W.history, W.document].forEach(function (o) { if (o) { guarded.add(o); } });
  ['Navigator', 'Screen', 'Window', 'Document', 'HTMLDocument', 'Element', 'HTMLElement', 'HTMLCanvasElement', 'CanvasRenderingContext2D',
    'OffscreenCanvas', 'OffscreenCanvasRenderingContext2D', 'WebGLRenderingContext', 'WebGL2RenderingContext', 'AudioBuffer', 'AnalyserNode',
    'AudioContext', 'OfflineAudioContext', 'BaseAudioContext', 'Date', 'Performance', 'MediaDevices', 'RTCPeerConnection', 'Function', 'Object',
    'Storage', 'Permissions', 'NetworkInformation', 'Worker', 'SharedWorker', 'History', 'Location', 'FontFaceSet', 'Range', 'DOMRect', 'DOMRectReadOnly',
    'SVGTextContentElement', 'TextMetrics', 'Event', 'EventTarget', 'MediaQueryList', 'Plugin', 'PluginArray', 'MimeTypeArray', 'UserActivation']
    .forEach(function (name) {
      var ctor = W[name];
      if (typeof ctor === 'function') { guarded.add(ctor); if (ctor.prototype) { guarded.add(ctor.prototype); } }
    });
  if (W.Intl) {
    ['DateTimeFormat', 'NumberFormat', 'Collator', 'ListFormat', 'PluralRules', 'RelativeTimeFormat', 'DisplayNames', 'Locale', 'Segmenter'].forEach(function (name) {
      var ctor = W.Intl[name];
      if (typeof ctor === 'function') { guarded.add(ctor); if (ctor.prototype) { guarded.add(ctor.prototype); } }
    });
  }
  function isGuarded(target) { return (typeof target === 'object' || typeof target === 'function') && target !== null && guarded.has(target); }
  function refuse() { throw new TypeErrorCtor('Ciron: this object is protected by the Shield'); }

  function makeScope(api) {
    // Forwards reads to the real object, keeps writes in a layer only this extension sees.
    function shadow(real, special) {
      var layer = {};
      var bound = new WeakMapCtor();
      function forward(value) {
        if (typeof value !== 'function' || hasOwn(value, 'prototype')) { return value; }
        var b = bound.get(value);
        if (!b) { b = bind(value, real); bound.set(value, b); }
        return b;
      }
      var proxy = new ProxyCtor(layer, {
        get: function (target, key) {
          if (special && hasOwn(special, key)) { return special[key]; }
          if (hasOwn(layer, key)) { return reflectGet(layer, key, proxy); }
          if (key === '__defineGetter__') { return function (name, fn) { defineProperty(layer, name, { get: fn, configurable: true, enumerable: true }); }; }
          if (key === '__defineSetter__') { return function (name, fn) { defineProperty(layer, name, { set: fn, configurable: true, enumerable: true }); }; }
          return forward(reflectGet(real, key, real));
        },
        set: function (target, key, value) {
          if (special && hasOwn(special, key)) { return true; }
          var own = getDescriptor(layer, key);
          if (own && (own.set || own.get)) { return reflectSet(layer, key, value, proxy); }
          return reflectDefine(layer, key, { value: value, writable: true, configurable: true, enumerable: true });
        },
        has: function (target, key) { return (special && hasOwn(special, key)) || hasOwn(layer, key) || reflectHas(real, key); },
        deleteProperty: function (target, key) { return reflectDelete(layer, key); },
        defineProperty: function (target, key, descriptor) { return reflectDefine(layer, key, descriptor); },
        getOwnPropertyDescriptor: function (target, key) {
          var own = getDescriptor(layer, key);
          if (own) { return own; }
          var theirs = getDescriptor(real, key);
          if (theirs) { theirs.configurable = true; }
          return theirs;
        },
        ownKeys: function () {
          var keys = reflectOwnKeys(layer);
          reflectOwnKeys(real).forEach(function (k) { if (keys.indexOf(k) < 0) { keys.push(k); } });
          return keys;
        },
        getPrototypeOf: function () { return getPrototypeOf(real); },
        setPrototypeOf: function () { return false; },
        preventExtensions: function () { return false; }
      });
      return proxy;
    }

    var navigatorProxy = shadow(W.navigator, null);
    var screenProxy = shadow(W.screen, null);
    var objectProxy = new ProxyCtor(Object, {
      get: function (target, key) {
        switch (key) {
          case 'defineProperty': return function (o, k, d) { if (isGuarded(o)) { refuse(); } return defineProperty(o, k, d); };
          case 'defineProperties': return function (o, d) { if (isGuarded(o)) { refuse(); } return defineProperties(o, d); };
          case 'setPrototypeOf': return function (o, p) { if (isGuarded(o)) { refuse(); } return setPrototypeOf(o, p); };
          case 'assign': return function (o) { if (isGuarded(o)) { refuse(); } return objectAssign.apply(Object, arguments); };
          case 'freeze': case 'seal': case 'preventExtensions': return function (o) { return isGuarded(o) ? o : target[key](o); };
          default: return target[key];
        }
      }
    });
    var reflectProxy = new ProxyCtor(Reflect, {
      get: function (target, key) {
        switch (key) {
          case 'defineProperty': case 'deleteProperty': case 'setPrototypeOf': case 'preventExtensions':
            return function (o) { return isGuarded(o) ? false : target[key].apply(target, arguments); };
          case 'set': return function (o) { return isGuarded(o) ? false : target.set.apply(target, arguments); };
          default: return target[key];
        }
      }
    });
    var special = { ciron: api, chrome: api, navigator: navigatorProxy, clientInformation: navigatorProxy, screen: screenProxy, Object: objectProxy, Reflect: reflectProxy };
    var windowProxy = shadow(W, special);
    special.window = special.self = special.globalThis = special.top = special.parent = special.frames = windowProxy;

    // The object a `with` block resolves every free name against: nothing falls through to the page.
    var names = new ProxyCtor({}, {
      has: function () { return true; },
      get: function (target, key) { return key === Symbol.unscopables ? undefined : windowProxy[key]; },
      set: function (target, key, value) { windowProxy[key] = value; return true; }
    });
    return { names: names, window: windowProxy };
  }

  // ---- when and where a content script runs ----
  function test(patterns, hosts) {
    var href = W.location.href;
    if (hosts) {
      var host = W.location.hostname.toLowerCase();
      var allowed = false;
      for (var h = 0; h < hosts.length; h++) {
        if (host === hosts[h] || host.slice(-(hosts[h].length + 1)) === '.' + hosts[h]) { allowed = true; break; }
      }
      if (!allowed) { return false; }
    }
    for (var i = 0; i < patterns.length; i++) { if (patterns[i].test(href)) { return true; } }
    return false;
  }

  function when(runAt, run) {
    var guard = function () { try { run(); } catch (e) { if (W.console) { W.console.error(e); } } };
    if (runAt === 'document_start') { guard(); return; }
    var ready = function () { if (runAt === 'document_idle') { setTimer(guard, 0); } else { guard(); } };
    if (document.readyState === 'loading') { docAddListener('DOMContentLoaded', ready, { once: true }); } else { ready(); }
  }

  function css(text) {
    try {
      var sheet = new CSSStyleSheet();
      sheet.replaceSync(text);
      document.adoptedStyleSheets = document.adoptedStyleSheets.concat([sheet]);
    } catch (e) { /* no constructable sheets: the styles are skipped */ }
  }

  defineProperty(W, '__HANDOFF__', {
    value: Object.freeze({ connect: connect, api: makeApi, scope: makeScope, test: test, when: when, css: css }),
    configurable: true, enumerable: false, writable: false
  });
})();
