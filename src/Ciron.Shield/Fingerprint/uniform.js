/*
 * Ciron uniform profile (Escudo Espejo, P0.4; RF-ESC-08, RF-ESC-09, RF-ESC-06, RF-ESC-14).
 * Injected at document start in every frame, before any site script and before extension scripts.
 * Uniformity, not randomness: every Ciron user of a platform shows the same values. Canvas,
 * WebGL and audio noise uses one seed per app session, never per visit.
 * The host replaces the two placeholders below with the published profile and the session seed.
 */
(function () {
  'use strict';
  const PROFILE = /*__CIRON_PROFILE__*/null;
  const SEED = /*__CIRON_SEED__*/0;
  const WORKER_SOURCE = /*__CIRON_WORKER__*/"";
  if (!PROFILE) { return; }

  const patched = new WeakSet(); // Private: pages cannot test whether a window is patched.
  const nativeToString = Function.prototype.toString;
  const disguised = new WeakMap();

  // --- helpers -------------------------------------------------------------------------------
  function disguise(fn, name) {
    disguised.set(fn, 'function ' + name + '() { [native code] }');
    return fn;
  }

  function patchToString(win) {
    const proto = win.Function.prototype;
    const original = proto.toString;
    const replacement = disguise(function toString() {
      return disguised.get(this) || original.call(this);
    }, 'toString');
    Object.defineProperty(proto, 'toString', { value: replacement, configurable: true, writable: true });
  }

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
      value: disguise(factory(original), prop),
      configurable: true,
      writable: true,
      enumerable: false,
    });
  }

  function remove(target, prop) {
    if (target && prop in target) {
      try { delete target[prop]; } catch (e) { /* non-configurable: leave it */ }
    }
  }

  // Deterministic PRNG (mulberry32) keyed by the session seed and a salt.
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

  function pickScreen(win) {
    const real = win.screen ? Math.min(win.screen.width, win.screen.height) : 0;
    const screens = PROFILE.screens;
    for (let i = 0; i < screens.length; i++) {
      if (screens[i].width >= real) { return screens[i]; }
    }
    return screens[screens.length - 1];
  }

  // --- the patch, applied to a window and to every same-origin child window ---------------------
  function apply(win) {
    if (!win || patched.has(win)) { return; }
    try {
      if (!win.Navigator || !win.Function) { return; }
    } catch (e) {
      return; // Cross-origin window: its own document-start script handles it.
    }
    patched.add(win);

    patchToString(win);
    const nav = win.Navigator && win.Navigator.prototype;
    const scr = win.Screen && win.Screen.prototype;
    const shape = pickScreen(win);

    // Navigator (RF-ESC-09, RF-ESC-10).
    defineGetter(nav, 'userAgent', () => PROFILE.userAgent);
    defineGetter(nav, 'appVersion', () => PROFILE.userAgent.replace(/^Mozilla\//, ''));
    defineGetter(nav, 'platform', () => PROFILE.platform);
    defineGetter(nav, 'hardwareConcurrency', () => PROFILE.hardwareConcurrency);
    defineGetter(nav, 'deviceMemory', () => PROFILE.deviceMemory);
    defineGetter(nav, 'maxTouchPoints', () => PROFILE.maxTouchPoints);
    defineGetter(nav, 'language', () => PROFILE.language);
    const languages = Object.freeze(PROFILE.languages.slice());
    defineGetter(nav, 'languages', () => languages);
    defineGetter(nav, 'doNotTrack', () => null);

    // Global Privacy Control signal for scripts (RF-ESC-12); the header is added by the engine.
    if (PROFILE.globalPrivacyControl) {
      defineGetter(nav, 'globalPrivacyControl', () => true);
    }

    // User-Agent Client Hints in JavaScript (RF-ESC-11): no model, fixed platform.
    if (win.NavigatorUAData) {
      const uad = win.NavigatorUAData.prototype;
      const ua = PROFILE.userAgentData;
      const brands = () => ua.brands.map((b) => ({ brand: b.brand, version: b.version }));
      const fullVersionList = () => ua.brands.map((b) => ({
        brand: b.brand,
        version: b.version + ua.fullVersion.slice(ua.fullVersion.indexOf('.')),
      }));
      defineGetter(uad, 'brands', brands);
      defineGetter(uad, 'platform', () => ua.platform);
      defineGetter(uad, 'mobile', () => ua.mobile);
      replaceMethod(uad, 'toJSON', () => function toJSON() {
        return { brands: brands(), mobile: ua.mobile, platform: ua.platform };
      });
      replaceMethod(uad, 'getHighEntropyValues', (original) => function getHighEntropyValues(hints) {
        const self = this;
        return original.call(self, hints).then(function (values) {
          const out = Object.assign({}, values, {
            brands: brands(),
            platform: ua.platform,
            mobile: ua.mobile,
            platformVersion: ua.platformVersion,
            model: ua.model,
            architecture: ua.architecture,
            bitness: ua.bitness,
            wow64: false,
          });
          if (out.fullVersionList) { out.fullVersionList = fullVersionList(); }
          if (out.uaFullVersion) { out.uaFullVersion = ua.fullVersion; }
          if (out.formFactors) { out.formFactors = ['Mobile']; }
          return out;
        });
      });
    }

    // Screen (RF-ESC-09). The layout viewport stays real: see docs/fase0/P0.4-informe.md.
    defineGetter(scr, 'width', () => shape.width);
    defineGetter(scr, 'height', () => shape.height);
    defineGetter(scr, 'availWidth', () => shape.width);
    defineGetter(scr, 'availHeight', () => shape.height);
    defineGetter(scr, 'colorDepth', () => PROFILE.colorDepth);
    defineGetter(scr, 'pixelDepth', () => PROFILE.colorDepth);
    defineGetter(win, 'devicePixelRatio', () => shape.devicePixelRatio);
    defineGetter(win, 'outerWidth', () => shape.width);
    defineGetter(win, 'outerHeight', () => shape.height);
    defineGetter(win, 'screenX', () => 0);
    defineGetter(win, 'screenY', () => 0);

    // Time zone: UTC everywhere (RF-ESC-09).
    patchTimeZone(win);

    // WebRTC: no API, so no local or real IP can leak (RF-ESC-06, PV-03).
    ['RTCPeerConnection', 'webkitRTCPeerConnection', 'RTCDataChannel', 'RTCSessionDescription',
      'RTCIceCandidate', 'RTCRtpSender', 'RTCRtpReceiver', 'RTCRtpTransceiver', 'RTCCertificate',
      'RTCDtlsTransport', 'RTCIceTransport', 'RTCSctpTransport', 'RTCEncodedAudioFrame',
      'RTCEncodedVideoFrame', 'RTCError', 'RTCErrorEvent', 'RTCPeerConnectionIceEvent',
      'RTCTrackEvent', 'RTCDTMFSender', 'RTCDTMFToneChangeEvent', 'RTCStatsReport',
      'RTCDataChannelEvent', 'RTCPeerConnectionIceErrorEvent'].forEach((n) => remove(win, n));

    // Battery and sensors are blocked (RF-ESC-14).
    remove(nav, 'getBattery');
    remove(nav, 'connection'); // Network type and speed (NetworkInformation).
    remove(win, 'NetworkInformation');
    ['BatteryManager', 'Accelerometer', 'Gyroscope', 'Magnetometer', 'AbsoluteOrientationSensor',
      'RelativeOrientationSensor', 'LinearAccelerationSensor', 'GravitySensor', 'AmbientLightSensor',
      'Sensor', 'DeviceMotionEvent', 'DeviceOrientationEvent', 'DeviceMotionEventAcceleration',
      'DeviceMotionEventRotationRate'].forEach((n) => remove(win, n));
    remove(win, 'ondevicemotion');
    remove(win, 'ondeviceorientation');
    remove(win, 'ondeviceorientationabsolute');
    const blockedEvents = { devicemotion: 1, deviceorientation: 1, deviceorientationabsolute: 1 };
    replaceMethod(win.EventTarget && win.EventTarget.prototype, 'addEventListener', (original) => function addEventListener(type) {
      if (this === win && blockedEvents[String(type).toLowerCase()]) { return undefined; }
      return original.apply(this, arguments);
    });

    // Canvas, WebGL and audio: deterministic per-session noise (RF-ESC-09).
    patchCanvas(win);
    patchWebGL(win);
    patchAudio(win);

    // Same-origin child frames that skip document-start injection (about:blank, srcdoc).
    patchFrames(win);

    // Web Workers: they do not inherit this script, so inject it into every worker (RF-ESC-09).
    patchWorkers(win);
  }

  // Wraps Worker/SharedWorker so the uniform profile runs in the worker scope BEFORE the site's
  // worker code. The worker script carries its own source so nested workers stay covered too.
  function patchWorkers(win) {
    if (!WORKER_SOURCE) { return; }
    const wrap = (OriginalCtor) => {
      if (typeof OriginalCtor !== 'function') { return OriginalCtor; }
      const Wrapped = function (scriptURL, options) {
        try {
          const abs = new win.URL(scriptURL, win.location.href).href;
          const isModule = options && options.type === 'module';
          const loader = isModule ? ('import(' + JSON.stringify(abs) + ');')
            : ('importScripts(' + JSON.stringify(abs) + ');');
          const body = 'self.CIRON_WORKER_SRC=' + JSON.stringify(WORKER_SOURCE) + ';\n' + WORKER_SOURCE + '\n;' + loader;
          const blobUrl = win.URL.createObjectURL(new win.Blob([body], { type: 'text/javascript' }));
          return new OriginalCtor(blobUrl, options);
        } catch (e) {
          return new OriginalCtor(scriptURL, options); // Never break the page.
        }
      };
      Wrapped.prototype = OriginalCtor.prototype;
      return disguise(Wrapped, OriginalCtor.name || 'Worker');
    };
    try {
      if (win.Worker) {
        Object.defineProperty(win, 'Worker', { value: wrap(win.Worker), configurable: true, writable: true });
      }
    } catch (e) { /* read-only: leave it */ }
    try {
      if (win.SharedWorker) {
        Object.defineProperty(win, 'SharedWorker', { value: wrap(win.SharedWorker), configurable: true, writable: true });
      }
    } catch (e) { /* read-only: leave it */ }
  }

  function patchTimeZone(win) {
    const RealDTF = win.Intl.DateTimeFormat;
    function DateTimeFormat(locales, options) {
      const opts = Object.assign({}, options);
      if (!opts.timeZone) { opts.timeZone = PROFILE.timeZone; }
      return new RealDTF(locales, opts);
    }
    DateTimeFormat.prototype = RealDTF.prototype;
    try {
      Object.defineProperty(RealDTF.prototype, 'constructor', { value: DateTimeFormat, configurable: true, writable: true });
    } catch (e) { /* keep going */ }
    DateTimeFormat.supportedLocalesOf = RealDTF.supportedLocalesOf;
    Object.defineProperty(win.Intl, 'DateTimeFormat', { value: disguise(DateTimeFormat, 'DateTimeFormat'), configurable: true, writable: true });

    const dp = win.Date.prototype;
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
    const DAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
    const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
    const pad = (n, w) => String(n).padStart(w || 2, '0');
    const utcDate = (d) => DAYS[d.getUTCDay()] + ' ' + MONTHS[d.getUTCMonth()] + ' ' + pad(d.getUTCDate()) + ' ' + pad(d.getUTCFullYear(), 4);
    const utcTime = (d) => pad(d.getUTCHours()) + ':' + pad(d.getUTCMinutes()) + ':' + pad(d.getUTCSeconds()) + ' GMT+0000 (Coordinated Universal Time)';
    replaceMethod(dp, 'toString', () => function toString() {
      return isNaN(this) ? 'Invalid Date' : utcDate(this) + ' ' + utcTime(this);
    });
    replaceMethod(dp, 'toDateString', () => function toDateString() {
      return isNaN(this) ? 'Invalid Date' : utcDate(this);
    });
    replaceMethod(dp, 'toTimeString', () => function toTimeString() {
      return isNaN(this) ? 'Invalid Date' : utcTime(this);
    });
  }

  function noisePixels(data, salt) {
    const rnd = prng(salt);
    // Flip the lowest bit of about 1 in 64 colour channels; alpha untouched.
    for (let i = 0; i < data.length; i += 4) {
      if (rnd() < 1 / 16) {
        const c = i + Math.floor(rnd() * 3);
        data[c] = data[c] ^ 1;
      }
    }
  }

  function patchCanvas(win) {
    const ctxProto = win.CanvasRenderingContext2D && win.CanvasRenderingContext2D.prototype;
    const canvasProto = win.HTMLCanvasElement && win.HTMLCanvasElement.prototype;
    if (!ctxProto || !canvasProto) { return; }
    const getImageData = ctxProto.getImageData;

    const offscreenProto = win.OffscreenCanvasRenderingContext2D && win.OffscreenCanvasRenderingContext2D.prototype;
    [ctxProto, offscreenProto].forEach((proto) => {
      replaceMethod(proto, 'getImageData', (original) => function getImageData() {
        const image = original.apply(this, arguments);
        noisePixels(image.data, 0x9E3779B1);
        return image;
      });
    });

    function noisyCopy(canvas) {
      const copy = canvas.ownerDocument.createElement('canvas');
      copy.width = canvas.width;
      copy.height = canvas.height;
      const ctx = copy.getContext('2d');
      if (!ctx || canvas.width === 0 || canvas.height === 0) { return canvas; }
      ctx.drawImage(canvas, 0, 0);
      const image = getImageData.call(ctx, 0, 0, copy.width, copy.height);
      noisePixels(image.data, 0x9E3779B1);
      ctx.putImageData(image, 0, 0);
      return copy;
    }

    replaceMethod(canvasProto, 'toDataURL', (original) => function toDataURL() {
      return original.apply(noisyCopy(this), arguments);
    });
    replaceMethod(canvasProto, 'toBlob', (original) => function toBlob() {
      return original.apply(noisyCopy(this), arguments);
    });
  }

  function patchWebGL(win) {
    const UNMASKED_VENDOR = 0x9245;
    const UNMASKED_RENDERER = 0x9246;
    const VENDOR = 0x1F00;
    const RENDERER = 0x1F01;
    const gl = PROFILE.webgl;
    [win.WebGLRenderingContext, win.WebGL2RenderingContext].forEach((ctor) => {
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
  }

  function patchAudio(win) {
    const bufferProto = win.AudioBuffer && win.AudioBuffer.prototype;
    if (bufferProto) {
      const noised = new WeakMap();
      replaceMethod(bufferProto, 'getChannelData', (original) => function getChannelData(channel) {
        const data = original.apply(this, arguments);
        let done = noised.get(this);
        if (!done) { done = new Set(); noised.set(this, done); }
        if (!done.has(channel)) {
          done.add(channel);
          const rnd = prng(0xC2B2AE35 + channel);
          for (let i = 0; i < data.length; i += 97) {
            data[i] = data[i] + (rnd() - 0.5) * 1e-7;
          }
        }
        return data;
      });
    }
    const analyserProto = win.AnalyserNode && win.AnalyserNode.prototype;
    if (analyserProto) {
      replaceMethod(analyserProto, 'getFloatFrequencyData', (original) => function getFloatFrequencyData(array) {
        const result = original.apply(this, arguments);
        const rnd = prng(0x27D4EB2F);
        for (let i = 0; i < array.length; i++) { array[i] = array[i] + (rnd() - 0.5) * 1e-4; }
        return result;
      });
    }
  }

  // Patches every same-origin frame under a node as soon as it is inserted, so that
  // window[0], frames[n] or a sandboxed about:blank frame never expose a clean window.
  function patchInserted(win, node) {
    try {
      if (!node || !node.nodeType) { return; }
      const list = [];
      if (node.nodeName === 'IFRAME' || node.nodeName === 'FRAME') { list.push(node); }
      if (node.querySelectorAll) {
        const found = node.querySelectorAll('iframe,frame');
        for (let i = 0; i < found.length; i++) { list.push(found[i]); }
      }
      for (let i = 0; i < list.length; i++) {
        try { apply(rawContentWindow.call(list[i])); } catch (e) { /* cross-origin */ }
      }
    } catch (e) { /* never break the page */ }
  }

  let rawContentWindow = null;

  function patchFrames(win) {
    const iframeProto = win.HTMLIFrameElement && win.HTMLIFrameElement.prototype;
    if (!iframeProto) { return; }
    if (!rawContentWindow) {
      rawContentWindow = Object.getOwnPropertyDescriptor(iframeProto, 'contentWindow').get;
    }

    const afterInsert = (original, pick) => function () {
      const result = original.apply(this, arguments);
      const target = pick ? pick(this, arguments) : this;
      patchInserted(win, target && target.nodeType ? target : this);
      return result;
    };
    const nodeProto = win.Node.prototype;
    const elementProto = win.Element.prototype;
    ['appendChild', 'insertBefore', 'replaceChild'].forEach((m) => {
      replaceMethod(nodeProto, m, (original) => afterInsert(original, (self) => self));
    });
    ['append', 'prepend', 'after', 'before', 'replaceWith', 'replaceChildren', 'insertAdjacentElement', 'insertAdjacentHTML', 'setHTMLUnsafe'].forEach((m) => {
      replaceMethod(elementProto, m, (original) => afterInsert(original, (self) => self.parentNode || self));
    });
    ['innerHTML', 'outerHTML'].forEach((prop) => {
      const d = Object.getOwnPropertyDescriptor(elementProto, prop);
      if (!d || !d.set) { return; }
      const setter = d.set;
      Object.defineProperty(elementProto, prop, {
        get: d.get,
        set: disguise(function (value) {
          const parent = this.parentNode;
          setter.call(this, value);
          patchInserted(win, prop === 'outerHTML' ? parent : this);
        }, 'set ' + prop),
        enumerable: d.enumerable,
        configurable: true,
      });
    });
    // Frames written by the HTML parser: the observer runs before the next page script does.
    try {
      new win.MutationObserver((records) => {
        for (let i = 0; i < records.length; i++) {
          const added = records[i].addedNodes;
          for (let j = 0; j < added.length; j++) { patchInserted(win, added[j]); }
        }
      }).observe(win.document, { childList: true, subtree: true });
    } catch (e) { /* no document yet */ }

    const docProto = win.Document && win.Document.prototype;
    ['write', 'writeln'].forEach((m) => {
      replaceMethod(docProto, m, (original) => afterInsert(original, (self) => self.documentElement));
    });

    ['contentWindow', 'contentDocument'].forEach((prop) => {
      const descriptor = Object.getOwnPropertyDescriptor(iframeProto, prop);
      if (!descriptor || !descriptor.get) { return; }
      const getter = descriptor.get;
      Object.defineProperty(iframeProto, prop, {
        get: disguise(function () {
          const value = getter.call(this);
          try {
            const child = prop === 'contentWindow' ? value : (value && value.defaultView);
            if (child) { apply(child); }
          } catch (e) { /* cross-origin */ }
          return value;
        }, 'get ' + prop),
        enumerable: descriptor.enumerable,
        configurable: true,
      });
    });
  }

  apply(window);
}());
