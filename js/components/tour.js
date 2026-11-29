/**
 * Welcome tour for new visitors: a step-by-step guide over the home page. Each step lights up one part of the page
 * (the rest is dimmed) with a short card: what it is, Back / Next, and Skip. Shown once, the first time someone lands on
 * the home page; "Take the tour" in the menu (or #/?tour=1) plays it again. Steps whose part isn't on the screen (the
 * tab bar on desktop, the wallet for guests, a closed section) are skipped. While it runs, pop-up offers wait.
 * Pure presentation: it only reads the page and saves "seen" on this device.
 */
(function (SA) {
  const { icon } = SA.ui;
  const DONE = 'superapp.tour.done';
  const ls = { get: (k) => { try { return localStorage.getItem(k); } catch { return '1'; } }, set: (k, v) => { try { localStorage.setItem(k, v); } catch { /* private mode */ } } };

  /** The steps, in order. `sel` may list several selectors: the first one visible is used. No `sel` = a centred card. */
  const STEPS = () => [
    { ic: 'sparkle', title: 'Welcome to Super Malaab', text: 'Take a quick tour of the app. It takes less than a minute.' },
    { sel: '.sport-switch', ic: 'padel', title: 'Football or padel', text: 'Switch between football and padel. The whole page follows your choice.' },
    { sel: '.hero-ctas', ic: 'pitch', title: 'Book in a few taps', text: 'Pick a pitch or a padel court near you, choose the hour and pay a small deposit. The rest is paid at the pitch.' },
    { sel: '.quick-nav', ic: 'dashboard', title: 'Everything in one place', text: 'Pitches, padel, players, matches and more. Every part of the app is one tap away.' },
    { sel: '.qn-players', ic: 'users', title: 'Find players for your game', text: 'Missing players? Post your match, or join a game that needs one more player.' },
    { sel: '.qn-fantasy', ic: 'trophy', title: 'Premier League fantasy', text: 'Pick your squad, join leagues with your friends and win prizes every gameweek.', when: () => SA.config.fantasyEnabled },
    { sel: '.qn-matches', ic: 'calendar', title: 'Live matches', text: 'Fixtures, live scores and tables. Follow your favourite clubs and get match alerts.' },
    { sel: '.qn-shop', ic: 'bag', title: 'The shop', text: 'Sports gear and printed designs from our sellers, delivered to your door.', when: () => SA.config.storeEnabled },
    { sel: '.wallet-chip', ic: 'wallet', title: 'Your wallet and points', text: 'You earn 1 point for every pound you spend. Your balance and points are here.' },
    { sel: '[data-action="open-notifications"]', ic: 'bell', title: 'Notifications', text: 'Booking confirmations, match updates and offers arrive here.' },
    { sel: ['#tabbar', '.main-nav'], ic: 'home', title: 'Move around the app', text: 'Use this bar to go to any section at any time.' },
    { sel: '.menu-btn', ic: 'menu', title: 'The menu', text: 'Your bookings, orders, profile, help and settings. You can play this tour again from here.' },
    { sel: '.wa', ic: 'message', title: 'Need help?', text: 'Our assistant answers your questions any time, day or night.' },
    { ic: 'check', title: 'You’re ready!', text: 'Book your first game now.', cta: { label: 'Book a pitch', href: '#/pitches?locate=1' } },
  ].filter((s) => !s.when || s.when());

  const visible = (el) => { if (!el) return false; const r = el.getBoundingClientRect(); const cs = getComputedStyle(el); return r.width > 4 && r.height > 4 && cs.visibility !== 'hidden' && cs.display !== 'none' && +cs.opacity !== 0; };
  const find = (sel) => [].concat(sel).map((s) => [...document.querySelectorAll(s)].find(visible)).find(Boolean) || null;

  let root = null, steps = [], at = 0, target = null, raf = 0;

  const card = (s, i, n) => `
    <div class="gt-card" role="dialog" aria-modal="true" aria-labelledby="gt-t" aria-describedby="gt-d">
      <div class="gt-top"><span class="gt-ico">${icon(s.ic, 20)}</span><span class="gt-count xs">${i + 1} / ${n}</span>
        <button type="button" class="gt-x" data-tour="skip" aria-label="Close the tour">${icon('x', 18)}</button></div>
      <h2 class="h4" id="gt-t">${s.title}</h2>
      <p class="small" id="gt-d">${s.text}</p>
      <div class="gt-dots" aria-hidden="true">${Array.from({ length: n }, (_, k) => `<i class="${k === i ? 'on' : k < i ? 'past' : ''}"></i>`).join('')}</div>
      <div class="gt-btns">
        ${i === 0 ? '<button type="button" class="btn btn-ghost btn-sm" data-tour="skip">Skip</button>' : '<button type="button" class="btn btn-ghost btn-sm" data-tour="back">Previous step</button>'}
        ${s.cta ? `<a class="btn btn-primary btn-sm" href="${s.cta.href}" data-tour="done">${s.cta.label}</a>` : `<button type="button" class="btn btn-primary btn-sm" data-tour="next">${i === 0 ? 'Start the tour' : 'Next'} ${icon('arrowRight', 16)}</button>`}
      </div>
    </div>`;

  /** Light up the target and place the card under it, or above it when there's no room (always inside the screen) */
  const place = () => {
    if (!root) return;
    const hole = root.querySelector('.gt-hole'), box = root.querySelector('.gt-card');
    const vw = innerWidth, vh = innerHeight, pad = 8, gap = 14;
    if (!target || !target.isConnected) { hole.classList.add('is-center'); Object.assign(box.style, { left: `${Math.max(12, (vw - box.offsetWidth) / 2)}px`, top: `${Math.max(12, (vh - box.offsetHeight) / 2)}px` }); return; }
    hole.classList.remove('is-center');
    const r = target.getBoundingClientRect();
    const t = Math.max(4, r.top - pad), l = Math.max(4, r.left - pad), w = Math.min(vw - 8, r.width + pad * 2), h = Math.min(vh - 8, r.height + pad * 2);
    Object.assign(hole.style, { top: `${t}px`, left: `${l}px`, width: `${w}px`, height: `${h}px` });
    const bw = box.offsetWidth, bh = box.offsetHeight;
    const below = t + h + gap + bh <= vh - 8, above = t - gap - bh >= 8;
    const top = below ? t + h + gap : above ? t - gap - bh : Math.max(8, vh - bh - 8);
    const left = Math.min(vw - bw - 12, Math.max(12, r.left + r.width / 2 - bw / 2));
    Object.assign(box.style, { top: `${top}px`, left: `${left}px` });
  };
  const follow = () => { cancelAnimationFrame(raf); raf = requestAnimationFrame(place); };

  const go = (i) => {
    // Skip steps whose part of the page isn't showing right now
    while (i >= 0 && i < steps.length && steps[i].sel && !find(steps[i].sel)) i += i >= at ? 1 : -1;
    if (i < 0) i = 0;
    if (i >= steps.length) return end();
    at = i; const s = steps[i]; const n = steps.length;
    target = s.sel ? find(s.sel) : null;
    root.querySelector('.gt-card')?.remove();
    root.insertAdjacentHTML('beforeend', card(s, i, n));
    root.querySelector('.gt-card').style.visibility = 'hidden';
    const fixed = target && getComputedStyle(target).position === 'fixed' || target?.closest('#site-header, #tabbar, .wa');
    if (target && !fixed) target.scrollIntoView({ block: 'center', behavior: SA.core.motion?.enabled?.() === false ? 'auto' : 'smooth' });
    setTimeout(() => { place(); const c = root?.querySelector('.gt-card'); if (c) { c.style.visibility = ''; c.querySelector('[data-tour="next"], [data-tour="done"]')?.focus({ preventScroll: true }); } }, target && !fixed ? 380 : 30);
  };

  const onKey = (e) => {
    if (!root) return;
    if (e.key === 'Escape') end();
    else if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') { const fwd = (e.key === 'ArrowRight') !== (document.documentElement.dir === 'rtl'); go(at + (fwd ? 1 : -1)); }
  };
  const onClick = (e) => {
    const b = e.target.closest('[data-tour]');
    if (!b) return;
    const a = b.dataset.tour;
    if (a === 'next') go(at + 1);
    else if (a === 'back') go(at - 1);
    else { const href = b.getAttribute('href'); e.preventDefault(); end(); if (href) SA.core.router.go(href); }
  };

  function end() {
    ls.set(DONE, String(Date.now()));
    removeEventListener('resize', follow); removeEventListener('scroll', follow, true); removeEventListener('keydown', onKey);
    root?.remove(); root = null; target = null;
    document.body.classList.remove('gt-on');
  }

  function start() {
    if (root) return;
    steps = STEPS().filter((s) => !s.sel || find(s.sel)); at = 0;
    root = document.createElement('div');
    root.className = 'gt';
    root.innerHTML = '<div class="gt-block"></div><div class="gt-hole is-center"></div>';
    document.body.appendChild(root);
    document.body.classList.add('gt-on');
    root.addEventListener('click', onClick);
    addEventListener('resize', follow); addEventListener('scroll', follow, true); addEventListener('keydown', onKey);
    go(0);
  }

  const path = () => SA.core.router.location().split('?')[0];
  const asked = () => /[?&]tour=1\b/.test(SA.core.router.location());
  /** On the home page: play when asked (#/?tour=1), or the first time, once the page has settled and nothing is open */
  const maybe = () => {
    if (root || path() !== '/') return;
    if (!asked() && ls.get(DONE)) return;
    let tries = 0;
    const wait = () => {
      if (path() !== '/') return;
      const busy = document.hidden || !document.querySelector('.quick-nav') || document.querySelector('#overlay-root .modal, #overlay-root .drawer, .wa.is-open, #boot-splash:not(.bs-out)');
      if (busy && ++tries < 30) return setTimeout(wait, 700);
      if (!busy) start();
    };
    setTimeout(wait, 1400);
  };

  SA.ui.guide = {
    start, end,
    init() { SA.core.router.onChange(() => maybe()); },
  };
})(window.SA);
