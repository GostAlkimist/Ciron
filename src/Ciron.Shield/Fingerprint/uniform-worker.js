/*
 * Ciron uniform profile for Web Workers (Escudo Espejo; RF-ESC-08, RF-ESC-09, PV-06).
 * A worker runs in its own global scope that does NOT inherit the page's document-start
 * overrides, so without this patch a dedicated/shared worker leaks the real userAgent,
 * platform, language(s), hardware, time zone and WebGL identity (known Fase 0 gap, PV-06).
 *
 * The page-side uniform.js injects this source as the FIRST statements of every worker it
 * creates (before the site's own worker code), and this script in turn re-injects itself into
 * any nested worker. The host fills the same two placeholders as uniform.js.
 */
(function () {
  'use strict';
  const PROFILE = /*__CIRON_PROFILE__*/null;
  const SEED = /*__CIRON_SEED__*/0;
  const scope = (typeof self !== 'undefined') ? self : this;
  if (!PROFILE || !scope) { return; }

  const disguised = new WeakMap();
  function disguise(fn, name) {
    disguised.set(fn, 'function ' + name + '() { [native code] }');
    return fn;
  }
  (function patchToString() {
    const proto = scope.Function && scope.Function.prototype;
    if (!proto) { return; }
    const original = proto.toString;
    Object.defineProperty(proto, 'toString', {
      value: disguise(function toString() { return disguised.get(this) || original.call(this); }, 'toString'),
      configurable: true, writable: true,
    });
  }());

  function defineGetter(target, prop, getter) {
    if (!target) { return; }
    const descriptor = Object.getOwnPropertyDescriptor(target, prop);
    Object.defineProperty(target, prop, {
      get: disguise(function () { return getter.call(this); }, 'get ' + prop),
      set: descriptor && descriptor.set,
      enumerable: descriptor ? descriptor.enumerable : true,
      configurable: true,
    });
  }

  function replaceMethod(target, prop, factory) {
    if (!target || typeof target[prop] !== 'function') { return; }
    const original = target[prop];
    Object.defineProperty(target, prop, {
      value: disguise(factory(original), prop), configurable: true, writable: true, enumerable: false,
    });
  }

  function prng(salt) {
    let a = (SEED ^ salt) >>> 0;
    return function () {
      a = (a + 0x6D2B79F5) >>> 0;
      let t = a;
      t = Math.imul(t ^ (t >>> 15), t | 1);
      t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }
  function noisePixels(data, salt) {
    const rnd = prng(salt);
    for (let i = 0; i < data.length; i += 4) {
      if (rnd() < 1 / 16) { const c = i + Math.floor(rnd() * 3); data[c] = data[c] ^ 1; }
    }
  }

  // Navigator (WorkerNavigator): the same values the page reports (RF-ESC-09, RF-ESC-10).
  const nav = scope.WorkerNavigator && scope.WorkerNavigator.prototype;
  if (nav) {
    defineGetter(nav, 'userAgent', () => PROFILE.userAgent);
    defineGetter(nav, 'appVersion', () => PROFILE.userAgent.replace(/^Mozilla\//, ''));
    defineGetter(nav, 'platform', () => PROFILE.platform);
    defineGetter(nav, 'hardwareConcurrency', () => PROFILE.hardwareConcurrency);
    defineGetter(nav, 'deviceMemory', () => PROFILE.deviceMemory);
    defineGetter(nav, 'language', () => PROFILE.language);
    const languages = Object.freeze(PROFILE.languages.slice());
    defineGetter(nav, 'languages', () => languages);
  }

  // Time zone: UTC everywhere (RF-ESC-09), identical to the page.
  if (scope.Intl && scope.Intl.DateTimeFormat) {
    const RealDTF = scope.Intl.DateTimeFormat;
    function DateTimeFormat(locales, options) {
      const opts = Object.assign({}, options);
      if (!opts.timeZone) { opts.timeZone = PROFILE.timeZone; }
      return new RealDTF(locales, opts);
    }
    DateTimeFormat.prototype = RealDTF.prototype;
    try { Object.defineProperty(RealDTF.prototype, 'constructor', { value: DateTimeFormat, configurable: true, writable: true }); } catch (e) { /* keep going */ }
    DateTimeFormat.supportedLocalesOf = RealDTF.supportedLocalesOf;
    Object.defineProperty(scope.Intl, 'DateTimeFormat', { value: disguise(DateTimeFormat, 'DateTimeFormat'), configurable: true, writable: true });
  }
  if (scope.Date) {
    const dp = scope.Date.prototype;
    replaceMethod(dp, 'getTimezoneOffset', () => function getTimezoneOffset() { return 0; });
    ['FullYear', 'Month', 'Date', 'Day', 'Hours', 'Minutes', 'Seconds', 'Milliseconds'].forEach((part) => {
      const utcGet = dp['getUTC' + part];
      replaceMethod(dp, 'get' + part, () => function () { return utcGet.call(this); });
      if (part !== 'Day') {
        const utcSet = dp['setUTC' + part];
        replaceMethod(dp, 'set' + part, () => function () { return utcSet.apply(this, arguments); });
      }
    });
    const utcLocale = () => (original) => function (locales, options) {
      const opts = Object.assign({}, options);
      if (!opts.timeZone) { opts.timeZone = PROFILE.timeZone; }
      return original.call(this, locales, opts);
    };
    replaceMethod(dp, 'toLocaleString', utcLocale());
    replaceMethod(dp, 'toLocaleDateString', utcLocale());
    replaceMethod(dp, 'toLocaleTimeString', utcLocale());
  }

  // OffscreenCanvas 2D: deterministic per-session noise, same as the page canvas (RF-ESC-09).
  const offscreenCtx = scope.OffscreenCanvasRenderingContext2D && scope.OffscreenCanvasRenderingContext2D.prototype;
  if (offscreenCtx) {
    replaceMethod(offscreenCtx, 'getImageData', (original) => function getImageData() {
      const image = original.apply(this, arguments);
      noisePixels(image.data, 0x9E3779B1);
      return image;
    });
  }
  const offscreen = scope.OffscreenCanvas && scope.OffscreenCanvas.prototype;
  if (offscreen) {
    replaceMethod(offscreen, 'convertToBlob', (original) => function convertToBlob() {
      try {
        const ctx = this.getContext('2d');
        if (ctx && this.width > 0 && this.height > 0) {
          const image = ctx.getImageData(0, 0, this.width, this.height);
          ctx.putImageData(image, 0, 0); // getImageData above already applied noise
        }
      } catch (e) { /* 2d not available (e.g. webgl canvas): leave as is */ }
      return original.apply(this, arguments);
    });
  }

  // WebGL inside a worker (RF-ESC-09).
  const UNMASKED_VENDOR = 0x9245, UNMASKED_RENDERER = 0x9246, VENDOR = 0x1F00, RENDERER = 0x1F01;
  const gl = PROFILE.webgl;
  [scope.WebGLRenderingContext, scope.WebGL2RenderingContext].forEach((ctor) => {
    if (!ctor) { return; }
    replaceMethod(ctor.prototype, 'getParameter', (original) => function getParameter(name) {
      switch (name) {
        case UNMASKED_VENDOR: return gl.unmaskedVendor;
        case UNMASKED_RENDERER: return gl.unmaskedRenderer;
        case VENDOR: return gl.vendor;
        case RENDERER: return gl.renderer;
        default: return original.apply(this, arguments);
      }
    });
    replaceMethod(ctor.prototype, 'readPixels', (original) => function readPixels() {
      const result = original.apply(this, arguments);
      const pixels = arguments[6];
      if (pixels && pixels.length) { noisePixels(pixels, 0x85EBCA6B); }
      return result;
    });
  });

  // Re-inject into nested workers, so a worker that spawns a worker stays covered too.
  const src = (typeof scope.CIRON_WORKER_SRC === 'string') ? scope.CIRON_WORKER_SRC : null;
  if (src) {
    const wrap = (OriginalCtor) => {
      if (typeof OriginalCtor !== 'function') { return OriginalCtor; }
      const Wrapped = function (scriptURL, options) {
        try {
          const abs = new URL(scriptURL, scope.location ? scope.location.href : undefined).href;
          const isModule = options && options.type === 'module';
          const loader = isModule ? ('import(' + JSON.stringify(abs) + ');')
            : ('importScripts(' + JSON.stringify(abs) + ');');
          const body = 'self.CIRON_WORKER_SRC=' + JSON.stringify(src) + ';\n' + src + '\n;' + loader;
          const blobUrl = URL.createObjectURL(new Blob([body], { type: 'text/javascript' }));
          return new OriginalCtor(blobUrl, options);
        } catch (e) {
          return new OriginalCtor(scriptURL, options); // Never break the worker.
        }
      };
      Wrapped.prototype = OriginalCtor.prototype;
      return disguise(Wrapped, OriginalCtor.name || 'Worker');
    };
    if (scope.Worker) { try { scope.Worker = wrap(scope.Worker); } catch (e) { /* read-only */ } }
    if (scope.SharedWorker) { try { scope.SharedWorker = wrap(scope.SharedWorker); } catch (e) { /* read-only */ } }
  }
}());
