/**
 * "Get the app" for iPhone. There is no App Store app yet, so iPhone visitors install Super Malaab from the site:
 * the button downloads /SuperMalaab.mobileconfig, a Home Screen web clip that opens the site full screen like an app
 * (Safari only). After the download the card shows the two steps left in Settings, and the manual way
 * (Share → Add to Home Screen) as a fallback. In other iPhone browsers (Chrome, Facebook, Instagram…) it asks to open
 * the page in Safari and offers to copy the link.
 *
 * Shown once per visit, on iPhone / iPad only, never inside the app itself (the web clip or the Android app), never on
 * checkout or dashboards. The visitor closes it to go on using the site.
 */
(function (SA) {
  const { icon } = SA.ui;
  const SEEN = 'superapp.iosapp.session';
  const PROFILE = 'SuperMalaab.mobileconfig';
  const QUIET = /^\/(checkout|cart|book|order|auth|dash|seller|admin|factory|ceo)(\/|$)/;
  const ua = navigator.userAgent;
  const isIos = () => /iPhone|iPod|iPad/.test(ua) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
  const isSafari = () => /Safari\//.test(ua) && !/CriOS|FxiOS|EdgiOS|OPiOS|YaBrowser|DuckDuckGo|GSA\/|FBAN|FBAV|Instagram|Line\/|Snapchat|TikTok|musical_ly/.test(ua);
  const installed = () => navigator.standalone === true || matchMedia('(display-mode: standalone)').matches
    || !!window.Capacitor?.isNativePlatform?.();
  const ss = { get: (k) => { try { return sessionStorage.getItem(k); } catch { return '1'; } }, set: (k, v) => { try { sessionStorage.setItem(k, v); } catch { /* private mode */ } } };
  const path = () => SA.core.router.location().split('?')[0];

  const step = (n, text) => `<li class="ia-step"><span class="ia-n">${n}</span><span>${text}</span></li>`;
  const manual = () => `<details class="ia-manual"><summary class="small">Or add it yourself</summary>
    <ol class="ia-steps">${step(1, 'Tap the Share button at the bottom of Safari')}${step(2, 'Choose “Add to Home Screen”')}${step(3, 'Tap “Add”')}</ol></details>`;

  const body = () => isSafari() ? `
    <div class="ia">
      <div class="ia-hero"><img src="icons/apple-touch-icon.png" alt="" width="64" height="64"><div><b>Super Malaab</b><span class="xs muted">For iPhone · Free</span></div></div>
      <p class="small">Book pitches and padel courts, find players and play fantasy, right from your Home Screen.</p>
      <div data-ia-before>
        <a class="btn btn-primary btn-block" href="${PROFILE}" data-ia-get>${icon('arrowUpRight', 16)} Download the app</a>
      </div>
      <div data-ia-after hidden>
        <p class="small"><b>Almost done!</b></p><p class="small">Finish in Settings:</p>
        <ol class="ia-steps">${step(1, 'Tap “Allow”, then “Close”')}${step(2, 'Open Settings and tap “Profile Downloaded” at the top')}${step(3, 'Tap “Install”, enter your passcode and tap “Install” again')}${step(4, 'Super Malaab is now on your Home Screen')}</ol>
      </div>
      ${manual()}
    </div>` : `
    <div class="ia">
      <div class="ia-hero"><img src="icons/apple-touch-icon.png" alt="" width="64" height="64"><div><b>Super Malaab</b><span class="xs muted">For iPhone · Free</span></div></div>
      <p class="small">To install the app, open this page in Safari, then tap “Download the app”.</p>
      <button type="button" class="btn btn-primary btn-block" data-ia-copy>${icon('copy', 16)} Copy the link</button>
    </div>`;

  const TOUR_DONE = 'superapp.tour.done';
  const tourPending = () => { try { return path() === '/' && !localStorage.getItem(TOUR_DONE); } catch { return false; } };

  const show = () => {
    // Counts as seen only when the visitor closes it: a page re-render closes every overlay, and then the card comes back
    let closedByUser = false;
    const m = SA.ui.overlay.open({
      title: 'Get the app on your iPhone',
      body: body(),
      onMount(el) {
        el.addEventListener('click', (e) => { if (e.target.closest('[data-close]')) { closedByUser = true; ss.set(SEEN, '1'); } });
        el.querySelector('[data-ia-get]')?.addEventListener('click', () => {
          // The link downloads the profile; the card then shows what is left to do in Settings
          setTimeout(() => { el.querySelector('[data-ia-before]').hidden = true; el.querySelector('[data-ia-after]').hidden = false; }, 600);
        });
        el.querySelector('[data-ia-copy]')?.addEventListener('click', async () => {
          try { await navigator.clipboard.writeText(location.origin + '/'); SA.ui.overlay.toast('Link copied. Paste it in Safari.'); }
          catch { SA.ui.overlay.toast(location.origin + '/'); }
        });
      },
    });
    const esc = (e) => { if (e.key === 'Escape') { closedByUser = true; ss.set(SEEN, '1'); } };
    addEventListener('keydown', esc);
    const watch = setInterval(() => {
      if (m.el.isConnected) return;
      clearInterval(watch); removeEventListener('keydown', esc);
      if (!closedByUser) maybe();
    }, 500);
  };

  let waiting = false;
  /** Wait until the page has settled and nothing else is open, then show the card (once per visit) */
  const maybe = () => {
    if (waiting || !isIos() || installed() || ss.get(SEEN) || QUIET.test(path())) return;
    waiting = true;
    let tries = 0;
    const wait = () => {
      if (ss.get(SEEN) || QUIET.test(path())) { waiting = false; return; }
      // The welcome tour goes first on a first visit; the card follows once it has finished
      const tour = document.body.classList.contains('gt-on') || (tourPending() && tries < 12);
      if (tour) { tries++; setTimeout(wait, 1500); return; }
      const busy = document.hidden || document.querySelector('#overlay-root .modal, #overlay-root .drawer, .wa.is-open, #boot-splash:not(.bs-out)');
      if (busy) { if (++tries < 60) setTimeout(wait, 1500); else waiting = false; return; }
      waiting = false; show();
    };
    setTimeout(wait, 1200);
  };

  SA.ui.iosApp = { show, init() { SA.core.router.onChange(() => maybe()); maybe(); } };
})(window.SA);
