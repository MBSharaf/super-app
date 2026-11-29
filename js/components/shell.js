/** App shell: header, mobile tab bar, footer, notifications drawer and global delegated actions. */
(function (SA) {
  const { esc, money, timeAgo } = SA.core.utils;
  const { icon } = SA.ui;
  const store = SA.core.store;

  const NAV = [
    { key: 'home', label: 'Home', href: '#/', icon: 'home', match: (p) => p === '/' },
    { key: 'pitches', label: 'Book a pitch', short: 'Book', href: '#/pitches', icon: 'pitch', match: (p) => /^\/(pitches|booking|bookings)/.test(p) },
    { key: 'players', label: 'Find players', short: 'Players', href: '#/players', icon: 'users', match: (p) => /^\/players/.test(p) },
    { key: 'fantasy', label: 'Fantasy', href: '#/fantasy', icon: 'trophy', match: (p) => /^\/fantasy/.test(p) },
    { key: 'shop', label: 'Shop', href: '#/shop', icon: 'bag', match: (p) => /^\/(shop|cart|checkout|order|wishlist)/.test(p) },
  ];

  // The whole site in three groups. The desktop dropdowns, the menu drawer and the home shortcuts all read from here.
  const L = (key, label, href, ic, text, re) => ({ key, label, href, icon: ic, text, match: (p) => re.test(p) });
  const LINKS = {
    pitches: L('pitches', 'Book a pitch', '#/pitches', 'pitch', 'Live availability near you', /^\/(pitches(?!.*sport=padel)|booking)/),
    padel: L('padel', 'Padel courts', '#/pitches?sport=padel', 'padel', 'Book a court or join an Open Match', /^\/pitches.*sport=padel/),
    players: L('players', 'Find players', '#/players', 'users', 'Join a game or fill your squad', /^\/players(?!\/new)/),
    post: L('post', 'Post a match', '#/players/new', 'plus', 'Short on players? Post your game', /^\/players\/new/),
    tournaments: L('tournaments', 'Tournaments', '#/tournaments', 'medal', 'Cups and leagues at pitches near you', /^\/tournaments/),
    community: L('community', 'Communities', '#/community', 'message', 'Talk football and find free slots', /^\/community/),
    matches: L('matches', 'Matches', '#/matches', 'calendar', 'Live scores and fixtures', /^\/matches/),
    fantasy: L('fantasy', 'Fantasy', '#/fantasy', 'trophy', 'Premier League fantasy and prizes', /^\/fantasy/),
    shop: L('shop', 'Shop', '#/shop', 'bag', 'Boots, kits and gear', /^\/(shop|cart|checkout|order\/)/),
    wishlist: L('wishlist', 'Wishlist', '#/wishlist', 'heart', 'Items you saved', /^\/wishlist/),
    sell: L('sell', 'Sell on Super Malaab', '#/sell', 'shirt', 'Sell your designs', /^\/(sell|s\/)/),
  };
  const GROUPS = [
    { key: 'play', label: 'Play', items: ['pitches', 'padel', 'players', 'post', 'tournaments', 'community'] },
    { key: 'football', label: 'Football', items: ['matches', 'fantasy'] },
    { key: 'shop', label: 'Shop', items: ['shop', 'wishlist', 'sell'] },
  ].map((g) => ({ ...g, items: g.items.map((k) => LINKS[k]) }));
  const MINE = [['#/bookings', 'ticket', 'My bookings'], ['#/my-games', 'users', 'My games'], ['#/orders', 'package', 'Orders'], ['#/wallet', 'wallet', 'Wallet'], ['#/alerts', 'bell', 'Free-slot alerts'], ['#/profile', 'user', 'Profile'], ['#/help', 'help', 'Help center'], ['#/support', 'message', 'Contact support']];
  // Desktop header: Home · Play ▾ · Fantasy · Matches · Shop ▾
  const DESK = [
    { link: NAV[0] },
    { label: 'Play', items: GROUPS[0].items },
    { link: LINKS.fantasy },
    { link: LINKS.matches },
    { label: 'Shop', items: GROUPS[2].items },
  ];
  const liveCount = () => { try { return SA.services.schedule.listSync(SA.core.utils.isoDate(SA.core.utils.today())).filter((m) => m.status === 'live').length; } catch { return 0; } };
  const linkBadge = (n, live) => (n.key === 'matches' && live ? `<span class="badge badge-danger"><span class="live-dot"></span>${live} live</span>` : '');
  const paused = (n) => !!SA.core.isPaused?.(n.href);  // closed parts (store, fantasy) leave the header
  const mainNav = (path) => DESK.filter((d) => (d.link ? !paused(d.link) : d.items.some((n) => !paused(n)))).map((d) => {
    if (d.link) return `<a href="${d.link.href}" ${d.link.match(path) ? 'aria-current="page"' : ''}>${d.link.label}</a>`;
    const on = d.items.some((n) => n.match(path));
    return `<div class="nav-dd"><button type="button" class="nav-dd-btn" data-nav-dd aria-expanded="false" aria-haspopup="true" ${on ? 'aria-current="page"' : ''}>${d.label} ${icon('chevronDown', 14)}</button>
      <div class="nav-dd-menu">${d.items.map((n) => `<a href="${n.href}" class="${n.match(path) ? 'is-active' : ''}"><span class="menu-ico">${icon(n.icon, 18)}</span><span class="grow"><b>${n.label}</b><span class="xs muted">${n.text}</span></span></a>`).join('')}</div></div>`;
  }).join('');

  const brand = `<a class="brand" href="#/" aria-label="Super Malaab home"><span class="brand-mark"><svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="#fff" stroke-width="2.6" stroke-linecap="round"><path d="M17 7.2C15.9 6 14.3 5.4 12.4 5.4c-2.7 0-4.5 1.4-4.5 3.4 0 4.6 9.2 2.6 9.2 7 0 2-1.9 3.4-4.8 3.4-2.1 0-3.9-.7-5.3-2"/></svg></span><span>SUPER MALAAB</span></a>`;

  /** Theme + language switches (header, dashboard, menu) */
  const prefButtons = (cls = '') => `<button class="icon-btn ${cls}" data-action="toggle-theme" aria-label="${SA.core.theme.current() === 'dark' ? 'Switch to light mode' : 'Switch to dark mode'}" title="${SA.core.theme.current() === 'dark' ? 'Light mode' : 'Dark mode'}">${icon(SA.core.theme.current() === 'dark' ? 'sun' : 'moon', 19)}</button><button class="icon-btn lang-btn ${cls}" data-action="toggle-lang" aria-label="${SA.i18n.isAr ? 'English' : 'العربية'}" title="${SA.i18n.isAr ? 'English' : 'العربية'}" data-i18n-skip>${SA.i18n.isAr ? 'EN' : 'ع'}</button>`;

  /** API mode with no account signed in: the header shows "Sign in" instead of the wallet, alerts and avatar */
  const signedOut = () => !!SA.services.api?.isLive() && !!SA.services.session?.loaded() && !SA.services.session.me();
  const signInHref = (path) => `#/auth/sign-in${path && path !== '/' && !path.startsWith('/auth') ? `?next=${encodeURIComponent(SA.core.router.location())}` : ''}`;

  const header = (path) => {
    const s = store.get();
    const cartCount = s.cart.reduce((a, l) => a + l.qty, 0);
    const unread = s.notifications.filter((n) => !n.read && !SA.core.isPaused?.(n.link)).length;
    const u = s.user;
    const mt = SA.services.db?.settings().maintenance;
    const an = mt && (mt.bookings || mt.shop) ? { text: `${mt.bookings && mt.shop ? 'Bookings and shop checkout are' : mt.bookings ? 'Pitch bookings are' : 'Shop checkout is'} paused for maintenance. ${mt.message || ''}`.trim(), tone: 'alert', v: `m${mt.v || 0}` } : SA.services.content?.announcement();
    const bar = an && !SA.services.content.dismissed(an) ? `<div class="announce t-${an.tone || 'info'}" role="status"><div class="container announce-inner">${icon(an.tone === 'promo' ? 'gift' : an.tone === 'alert' ? 'alert' : 'megaphone', 16)}<span class="grow small">${SA.core.utils.esc(an.text)}${an.link ? ` <a class="announce-link" href="${SA.core.utils.esc(an.link)}">${SA.core.utils.esc(an.cta || 'Learn more')}</a>` : ''}</span><button class="icon-btn announce-x" data-announce-x aria-label="Hide announcement">${icon('x', 14)}</button></div></div>` : '';
    return `${bar}<div class="container header-inner">
      ${brand}
      <nav class="main-nav" aria-label="Main">${mainNav(path)}</nav>
      <div class="header-actions">
        ${prefButtons('hdr-pref')}
        ${signedOut() ? '' : `<a class="wallet-chip" href="#/wallet" aria-label="Wallet balance ${money(s.wallet.balance)}"><span class="w-ico">${icon('wallet', 15, 2)}</span><span class="num">${money(s.wallet.balance)}</span></a>
        <button class="icon-btn" data-action="open-notifications" aria-label="Notifications${unread ? `, ${unread} unread` : ''}">${icon('bell')}${unread ? `<span class="dot-count">${unread}</span>` : ''}</button>`}
        <a class="icon-btn" href="#/cart" data-cart-target aria-label="Cart${cartCount ? `, ${cartCount} items` : ''}">${icon('cart')}${cartCount ? `<span class="dot-count" data-cart-count>${cartCount}</span>` : ''}</a>
        ${signedOut() ? `<a class="btn btn-primary btn-sm hdr-signin" href="${signInHref(path)}">${icon('user', 15)} Sign in</a>` : `<a class="header-avatar" href="#/profile" aria-label="Your profile">${SA.ui.c.avatar(u)}</a>`}
        <button class="icon-btn menu-btn" data-action="open-menu" aria-label="Open menu">${icon('menu', 22)}</button>
      </div>
    </div>`;
  };

  // Phones: the match schedule (league tables) takes the Players tab; Players stays in the menu. Where the schedule is
  // closed (GitHub Pages demo) the tab stays Players.
  const MATCHES_TAB = { key: 'matches', label: 'Matches', href: '#/matches', icon: 'calendar', match: (p) => /^\/matches/.test(p) };
  const tabbar = (path) => NAV.map((n) => (n.key === 'players' && !SA.core.isPaused?.('/matches') ? MATCHES_TAB : n)).map((n) => {
    let badge = '';
    if (n.key === 'shop') { const c = store.get().cart.reduce((a, l) => a + l.qty, 0); if (c) badge = `<span class="tab-badge" data-cart-target>${c}</span>`; }
    return `<a href="${n.href}" ${n.match(path) ? 'aria-current="page"' : ''}>${icon(n.icon, 22)}<span>${n.short || n.label}</span>${badge}</a>`;
  }).join('');

  const footer = () => `<div class="container">
    <div class="footer-grid">
      <div class="footer-brand">${brand}<p>${SA.config.fantasyEnabled ? 'Book pitches, fill your squad, play Premier League fantasy and gear up — all from one account and one wallet.' : 'Book pitches and padel courts, fill your squad and join games — all from one account and one wallet.'}</p>${SA.ui.social.render({ variant: 'dark' })}</div>
      <div><h4>Play</h4><a href="#/pitches">Book a pitch</a><a href="#/players">Find players</a><a href="#/tournaments">Tournaments</a><a href="#/players/new">Post a match</a><a href="#/bookings">My bookings</a></div>
      ${SA.config.fantasyEnabled ? `<div><h4>Fantasy</h4><a href="#/fantasy">My team</a><a href="#/fantasy/leagues">Leagues</a><a href="#/fantasy/fixtures">Fixtures</a><a href="#/fantasy/stats">Player stats</a></div>` : ''}
      ${SA.config.storeEnabled ? `<div><h4>Shop</h4><a href="#/shop?cat=boots">Football boots</a><a href="#/shop?cat=kits">Jerseys & kits</a><a href="#/shop?sale=1">Sale</a><a href="#/orders">Order history</a><a href="#/sell">Sell on Super Malaab</a></div>` : ''}
      <div><h4>Account</h4><a href="#/profile">Profile</a><a href="#/wallet">Wallet</a><a href="#/wishlist">Wishlist</a><a href="#/community">Communities</a><a href="#/help">Help center</a><a href="#/support">Contact support</a><a href="#/dash">Partner dashboard</a><button class="footer-link" data-action="cycle-theme">Theme: <b data-theme-label>${SA.core.theme.label()}</b></button><button class="footer-link" data-action="toggle-lang" data-i18n-skip>${SA.i18n.isAr ? 'English' : 'العربية'}</button></div>
    </div>
    <div class="footer-legal"><a href="#/about">About us</a><a href="#/contact">Contact us</a><a href="#/legal/terms">Terms</a><a href="#/legal/privacy">Privacy</a><a href="#/legal/refunds">Refunds & returns</a><a href="#/legal/waiver">Injury waiver</a><a href="#/legal/cookies">Cookies</a><button class="footer-link" data-cookie-settings>Cookie settings</button><a href="#/legal">All legal</a></div>
    <div class="footer-base"><span>© 2026 Super Malaab. Cairo, Egypt.</span><span>${SA.config.realData ? '' : SA.config.fantasyEnabled ? 'Frontend demo: payments, bookings and fantasy scores are simulated on this device.' : 'Frontend demo: payments and bookings are simulated on this device.'}</span></div>
  </div>`;

  /** Mobile menu: account card, an icon grid of everything you can do, your stuff, then settings. Short labels, no descriptions. */
  const EXPLORE = [['pitches', 'Pitches'], ['padel', 'Padel'], ['players', 'Players'], ['fantasy', 'Fantasy'], ['matches', 'Matches'], ['shop', 'Shop'], ['tournaments', 'Cups'], ['community', 'Community']];
  const MORE = [['#/players/new', 'plus', 'Post a match'], ['#/sell', 'shirtPlain', 'Sell on Super Malaab'], ['#/alerts', 'bell', 'Free-slot alerts'], ['#/help', 'help', 'Help center'], ['#/support', 'message', 'Contact support'], ['#/?tour=1', 'sparkle', 'Take the tour']];
  const menuBody = (path, live) => {
    const s = store.get(); const u = s.user;
    const row = ([h, ic, l]) => `<a href="${h}" class="mnu-row" data-close><span class="mnu-row-ico">${icon(ic, 19)}</span><span class="grow">${l}</span>${icon('chevronRight', 16)}</a>`;
    const account = signedOut()
      ? `<div class="mnu-guest"><b>Welcome to Super Malaab</b><div class="mnu-guest-btns"><a class="btn btn-primary btn-sm" href="${signInHref(path)}" data-close>Sign in</a><a class="btn btn-outline btn-sm" href="#/auth/sign-up" data-close>Create an account</a></div></div>`
      : `<a class="mnu-me" href="#/profile" data-close>${SA.ui.c.avatar(u)}<span class="grow"><b>${esc(u?.name || 'My account')}</b><span class="xs">View profile</span></span><span class="mnu-bal"><span class="xs">Wallet</span><b class="num">${money(s.wallet.balance)}</b></span></a>`;
    return `${account}
      <nav class="mnu-grid" aria-label="Explore">${EXPLORE.filter(([k]) => !paused(LINKS[k])).map(([k, l]) => { const n = LINKS[k]; const on = n.match(path); return `<a href="${n.href}" class="mnu-tile ${on ? 'is-active' : ''}" data-close><span class="mnu-tile-ico">${icon(n.icon, 22)}${k === 'matches' && live ? `<span class="mnu-live">${live}</span>` : ''}</span><span>${l}</span></a>`; }).join('')}</nav>
      ${signedOut() ? '' : `<section class="mnu-sec"><h3 class="mnu-h">My activity</h3><div class="mnu-list">${[MINE[0], MINE[1], MINE[2], MINE[3], ['#/wishlist', 'heart', 'Wishlist']].map(row).join('')}</div></section>`}
      <section class="mnu-sec"><h3 class="mnu-h">More</h3><div class="mnu-list">${MORE.map(row).join('')}</div></section>
      <a class="mnu-partner" href="#/dash" data-close><span class="mnu-row-ico">${icon('dashboard', 19)}</span><span class="grow"><b>Partner dashboard</b><span class="xs">Pitch owners, sellers and print partners</span></span>${icon('arrowUpRight', 16)}</a>
      <div class="mnu-prefs"><button class="mnu-pref" data-action="toggle-theme">${icon(SA.core.theme.current() === 'dark' ? 'sun' : 'moon', 18)}<span>${SA.core.theme.current() === 'dark' ? 'Light mode' : 'Dark mode'}</span></button><button class="mnu-pref" data-action="toggle-lang" data-i18n-skip>${icon('globe', 18)}<span>${SA.i18n.isAr ? 'English' : 'العربية'}</span></button></div>`;
  };

  const openNotifications = () => {
    const list = store.get().notifications.filter((n) => !SA.core.isPaused?.(n.link));  // none from closed parts
    const kindIcon = { fantasy: 'trophy', match: 'users', booking: 'pitch', shop: 'bag', news: 'news' };
    const m = SA.ui.overlay.open({
      drawer: true, title: 'Notifications', subtitle: list.some((n) => !n.read) ? `${list.filter((n) => !n.read).length} unread` : 'You’re all caught up',
      body: list.length ? `<ul class="notif-list">${list.map((n) => `<li><a href="#${n.link || '/'}" class="notif ${n.read ? '' : 'is-unread'}" data-nid="${n.id}">
          <span class="notif-ico k-${n.kind}">${icon(kindIcon[n.kind] || 'bell', 18)}</span>
          <span class="grow"><b>${esc(n.title)}</b><span class="small soft" style="display:block">${esc(n.body)}</span><span class="xs muted">${timeAgo(n.at)}</span></span></a></li>`).join('')}</ul>`
        : SA.ui.c.empty({ icon: 'bell', title: 'No notifications yet', text: 'Booking confirmations, match updates and fantasy deadlines will show up here.' }),
      footer: list.length ? `<button class="btn btn-outline btn-block" data-mark-all>Mark all as read</button>` : '',
      onMount: (el, close) => {
        el.querySelectorAll('[data-nid]').forEach((a) => a.addEventListener('click', () => { SA.services.user.markRead(a.dataset.nid); close(); }));
        el.querySelector('[data-mark-all]')?.addEventListener('click', () => { SA.services.user.markAllRead(); close(); SA.ui.overlay.toast('All notifications marked as read'); });
      },
    });
    return m;
  };

  /** Size picker used by "quick add" on product cards */
  const quickAdd = (id, fromEl) => {
    const p = SA.services.shop.getSync(id);
    const add = (size) => {
      try { SA.services.shop.addToCart(id, { size }); } catch (err) { SA.ui.overlay.toast(err.message, { type: 'error' }); return; }
      SA.core.motion.flyTo(fromEl?.closest('[data-product]')?.querySelector('[data-fly]'));
      SA.ui.overlay.toast(`Added to cart — ${esc(p.name)}`, { action: 'View cart', onAction: () => SA.core.router.go('/cart') });
    };
    if (p.sizes.length <= 1) return add(p.sizes[0]);
    SA.ui.overlay.open({
      title: 'Choose a size', subtitle: esc(p.name),
      body: `<div class="size-grid">${p.sizes.map((s) => `<button class="size-btn" data-size="${esc(s)}">${esc(s)}</button>`).join('')}</div><p class="xs muted" style="margin-top:14px">Not sure? Open the product for the size guide.</p>`,
      onMount: (el, close) => el.querySelectorAll('[data-size]').forEach((b) => b.addEventListener('click', () => { close(); add(b.dataset.size); })),
    });
  };

  /** Global click delegation for actions that appear on many pages. */
  const bindGlobal = () => {
    document.addEventListener('click', async (e) => {
      if (e.target.closest('[data-announce-x]')) { const an = SA.services.content?.announcement(); if (an) SA.services.content.dismiss(an); render(); return; }
      const tg = e.target.closest('[data-tag]'); if (tg) SA.services.shop?.trackTag(tg.dataset.tag, 'tap');
      const dd = e.target.closest('[data-nav-dd]');
      document.querySelectorAll('.nav-dd.is-open').forEach((x) => { if (!dd || x !== dd.parentElement) { x.classList.remove('is-open'); x.querySelector('[data-nav-dd]').setAttribute('aria-expanded', 'false'); } });
      if (dd) { const open = dd.parentElement.classList.toggle('is-open'); dd.setAttribute('aria-expanded', String(open)); return; }
      const t = e.target.closest('[data-action]');
      if (!t) return;
      const { action, id } = t.dataset;
      switch (action) {
        case 'open-notifications': e.preventDefault(); openNotifications(); break;
        case 'open-menu': {
          e.preventDefault();
          const path = SA.core.router.current()?.path || '/';
          const live = liveCount();
          SA.ui.overlay.open({ drawer: true, title: 'Menu', body: menuBody(path, live) });
          break;
        }
        case 'toggle-theme': {
          e.preventDefault();
          const next = SA.core.theme.toggle();
          document.querySelectorAll('[data-action="toggle-theme"]').forEach((b) => { const svg = b.querySelector('svg'); if (svg) svg.outerHTML = icon(next === 'dark' ? 'sun' : 'moon', b.classList.contains('btn') ? 16 : 19); });
          render();
          break;
        }
        case 'cycle-theme': { e.preventDefault(); const p = SA.core.theme.cycle(); SA.ui.overlay.toast(`Theme: ${SA.core.theme.label()}`, { type: 'info' }); render(); void p; break; }
        case 'toggle-lang': e.preventDefault(); SA.i18n.toggle(); break;
        case 'toggle-motion': {
          e.preventDefault();
          const next = SA.core.motion.enabled() ? 'reduced' : 'full';
          SA.core.motion.setPref(next);
          document.querySelectorAll('[data-motion-label]').forEach((b) => (b.textContent = next === 'full' ? 'On' : 'Reduced'));
          SA.ui.overlay.toast(next === 'full' ? 'Animations turned on' : 'Animations reduced', { type: 'info' });
          SA.app.rerender();
          break;
        }
        case 'fav-pitch': {
          e.preventDefault(); e.stopPropagation();
          SA.services.pitches.toggleFavorite(id);
          const on = SA.services.pitches.isFavorite(id);
          t.classList.toggle('is-on', on); t.setAttribute('aria-pressed', on); t.innerHTML = icon(on ? 'heartFill' : 'heart', 18);
          if (on) SA.core.motion.burst(t);
          SA.ui.overlay.toast(on ? 'Saved to your favourite pitches' : 'Removed from favourites', { type: 'info', duration: 2200 });
          break;
        }
        case 'wish': {
          e.preventDefault(); e.stopPropagation();
          const on = SA.services.shop.toggleWish(id);
          document.querySelectorAll(`[data-action="wish"][data-id="${id}"]`).forEach((b) => { b.classList.toggle('is-on', on); b.setAttribute('aria-pressed', on); b.innerHTML = icon(on ? 'heartFill' : 'heart', 18); });
          if (on) SA.core.motion.burst(t);
          SA.ui.overlay.toast(on ? 'Saved to your wishlist' : 'Removed from wishlist', { type: 'info', duration: 2200, action: on ? 'View' : '', onAction: () => SA.core.router.go('/wishlist') });
          break;
        }
        case 'quick-add': e.preventDefault(); e.stopPropagation(); quickAdd(id, t); break;
        case 'join-match': e.preventDefault(); e.stopPropagation(); SA.pages.players.openJoin(id); break;
        case 'reset-demo': {
          e.preventDefault();
          if (await SA.ui.overlay.confirm({ title: 'Reset demo data?', text: 'This clears bookings, orders, your fantasy team and wallet changes on this device.', confirmLabel: 'Reset', danger: true })) {
            store.reset(); SA.core.router.go('/'); SA.ui.overlay.toast('Demo data reset');
          }
          break;
        }
      }
    });
  };

  let lastPath = '/';
  const render = (path = lastPath) => {
    lastPath = path;
    document.getElementById('site-header').innerHTML = header(path);
    document.getElementById('tabbar').innerHTML = tabbar(path);
    document.body.classList.toggle('dash-mode', path.startsWith('/dash') || path.startsWith('/admin') || path.startsWith('/factory') || path.startsWith('/seller') || path.startsWith('/ceo'));
    SA.core.theme.apply(false);  // dashboards switch to their own skin
    requestAnimationFrame(() => SA.core.motion.syncIndicators());
  };

  const init = () => {
    document.getElementById('site-footer').innerHTML = footer();
    document.querySelectorAll('[data-motion-label]').forEach((b) => (b.textContent = SA.core.motion.enabled() ? 'On' : 'Reduced'));
    SA.core.motion.init();
    window.addEventListener('resize', SA.core.utils.debounce(() => SA.core.motion.syncIndicators(), 120));
    bindGlobal();
    SA.services.session?.subscribe(() => render());
    let prevCart = 0;
    store.subscribe((s, meta) => {
      if (meta === 'payment:new') {
        const r = (s.payments || [])[0];
        if (r) setTimeout(() => SA.ui.overlay.toast(`${r.kind === 'refund' ? 'Refund' : r.kind === 'topup' ? 'Top-up' : r.kind === 'voucher' ? 'Voucher' : 'Payment'} of ${money(r.amount)} recorded`, { action: 'Receipt (PDF)', onAction: () => SA.ui.docs.receipt(r) }), 900);
      }
      render();
      const c = s.cart.reduce((a, l) => a + l.qty, 0);
      if (c > prevCart) document.querySelectorAll('[data-cart-count]').forEach((el) => el.classList.add('bump'));
      prevCart = c;
    });
    const hdr = document.getElementById('site-header');
    window.addEventListener('scroll', () => hdr.classList.toggle('is-scrolled', scrollY > 8), { passive: true });
  };

  SA.ui.shell = { init, render, openNotifications, quickAdd, NAV, GROUPS, LINKS, liveCount, prefButtons };
})(window.SA);
