/**
 * The real signed-in account (API mode only). In demo mode `me()` is always null and the site keeps its demo user.
 *
 * After a real sign-in the demo profile on this device takes the real name, email and mobile, so the parts of the
 * site that still run on demo data greet the right person.
 */
(function (SA) {
  const api = () => SA.services.api;
  const subs = new Set();
  let me = null;
  let loaded = false;
  let providersCache = null;
  let retryIn = 0;
  let retryTimer = null;

  const emit = () => subs.forEach((fn) => { try { fn(me); } catch (e) { console.error(e); } });

  /** Copies the real account onto the demo profile (name, email, mobile) */
  const syncProfile = () => {
    if (!me) return;
    SA.core.store.set((s) => ({ user: { ...s.user, name: me.fullName, firstName: String(me.fullName || '').trim().split(/\s+/)[0] || s.user?.firstName, email: me.email, phone: me.phone || s.user?.phone || '',
      avatarUrl: me.avatarUrl || null, ...(SA.config.realData ? { id: me.id, memberSince: String(me.createdAt || '').slice(0, 10),
        position: me.position || '', level: me.level || '', foot: me.foot || '', area: me.area || '' } : {}) } }), 'session');
  };

  const set = (next) => { me = next; loaded = true; syncProfile(); emit(); return me; };

  const session = {
    me: () => me,
    loaded: () => loaded,
    /** Copy the signed-in account onto the local profile again (after the profile was reset) */
    resync: () => syncProfile(),
    subscribe(fn) { subs.add(fn); return () => subs.delete(fn); },
    can: (permission) => !!me?.permissions?.includes(permission),
    has: (dashboard) => !!me?.dashboards?.includes(dashboard),

    /** Loads the current account (null when signed out) */
    async load() {
      await api().ready;
      if (!api().isLive()) { loaded = true; return null; }
      try {
        retryIn = 0;
        const next = await api().get('/me');
        // Same account as shown: update it quietly (a re-check on resume must not reload every page's data)
        if (loaded && me && next && me.id === next.id) { me = next; syncProfile(); return me; }
        return set(next);
      } catch (err) {
        // Only the server saying "not signed in" (401) signs the person out. A dropped connection, a timeout or a
        // server restart keeps the account shown and asks again shortly (this was the "app signs me out" problem).
        if (err?.status === 401 || err?.status === 403) return set(null);
        retryIn = Math.min((retryIn || 2000) * 2, 60000);
        clearTimeout(retryTimer);
        retryTimer = setTimeout(() => session.load(), retryIn);
        loaded = true;
        return me;
      }
    },

    /** → { signedIn, requires2fa, me } */
    async signIn(login, password) {
      const r = await api().post('/auth/sign-in', { login, password, remember: true });
      await api().refreshCsrf();
      if (r.signedIn) set(r.me);
      return r;
    },
    async verify2fa(code, isRecoveryCode = false) {
      const r = await api().post('/auth/2fa/verify', { code, isRecoveryCode, remember: true });
      await api().refreshCsrf();
      return set(r.me);
    },
    async signUp(data) {
      const r = await api().post('/auth/sign-up', data);
      await api().refreshCsrf();
      return set(r);
    },
    /** Which "Continue with …" buttons the server offers: { googleClientId, facebookAppId } (null ids = hidden) */
    providers() {
      providersCache ||= api().get('/auth/providers').catch(() => ({ googleClientId: null, facebookAppId: null }));
      return providersCache;
    },
    /** "Continue with Google / Facebook": the server checks the provider's token → { signedIn, me } */
    async external(provider, token) {
      const r = await api().post('/auth/external', { provider, token, acceptTerms: true, remember: true, language: SA.i18n?.lang || 'ar' });
      await api().refreshCsrf();
      if (r.signedIn) set(r.me);
      return r;
    },
    async signOut(everywhere = false) {
      await api().post(everywhere ? '/auth/sign-out-everywhere' : '/auth/sign-out');
      await api().refreshCsrf();
      set(null);
    },
    forgot: (email) => api().post('/auth/forgot-password', { email }),
    reset: (userId, token, newPassword) => api().post('/auth/reset-password', { userId, token, newPassword }),
    confirm: (userId, token) => api().post('/auth/confirm-email', { userId, token }),
    resendConfirmation: () => api().post('/auth/resend-confirmation'),
    acceptInvite: (userId, token, password) => api().post('/auth/accept-invite', { userId, token, password }),
    setup2fa: () => api().post('/auth/2fa/setup'),
    async enable2fa(code) {
      const r = await api().post('/auth/2fa/enable', { code });
      await api().refreshCsrf();
      await session.load();
      return r;
    },
  };

  SA.services.session = session;
  session.load();
  // Back from the background (the app or the tab): check the account again so a session ended elsewhere shows, and a
  // check that failed while offline is retried at once
  let lastCheck = Date.now();
  const recheck = () => { if (document.visibilityState === 'visible' && Date.now() - lastCheck > 60000) { lastCheck = Date.now(); session.load(); } };
  document.addEventListener('visibilitychange', recheck);
  addEventListener('online', () => { lastCheck = 0; recheck(); });
})(window.SA);
