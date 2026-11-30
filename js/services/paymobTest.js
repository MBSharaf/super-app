/**
 * Paymob TEST payments on the demo site (GitHub Pages, no server of its own) — owner, 2026-11-30: the payment gateway
 * team tests Paymob here. A small Cloudflare Worker keeps the test keys and talks to Paymob (SA.config.paymobTest.api,
 * code in tools/paymob-test-worker/worker.js); the Super Malaab server is not involved (owner's wish).
 *   1. checkout(): the Worker opens a test payment and returns Paymob's checkout page; the booking waits on this device.
 *   2. The payer pays on Paymob's page (test card or wallet) and Paymob sends them back here with a signed result.
 *   3. resume(): the Worker checks Paymob's signature, the signed reference and the amount; only then the booking
 *      is made, with the same rules as before. A declined or forged result makes no booking.
 * No real money moves: the Worker only accepts Paymob's test keys.
 */
(function (SA) {
  const { ApiError } = SA.services.http;
  const PENDING = 'sa.paymob.pending';
  const RETURN = 'sa.paymob.return';
  const cfg = () => SA.config.paymobTest || {};

  const call = async (path, body) => {
    let res;
    try {
      res = await fetch(cfg().api + path, body ? { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) } : {});
    } catch { throw new ApiError('Can’t reach the payment server. Check your connection and try again.', 'offline'); }
    const json = await res.json().catch(() => null);
    if (!res.ok || !json?.success) throw new ApiError(json?.message || 'The payment didn’t go through. Try again.', json?.errors?.code?.[0] || 'paymob_error');
    return json.data;
  };

  /** The part a Super Points voucher doesn't cover (what the card pays) */
  const cardPart = (amount, voucher) => {
    const v = voucher ? (SA.services.loyalty?.usable().find((x) => x.code === voucher)?.balance || 0) : 0;
    return Math.max(0, Math.round(amount) - Math.min(v, Math.round(amount)));
  };

  const paymobTest = {
    on: () => !!cfg().on && !!cfg().api,
    cardPart,

    /**
     * Sends the payer to Paymob's page. `resume` = { fn, args } — the booking call to make once Paymob says paid.
     * Never resolves (the page is left); throws if the server refuses.
     */
    async checkout({ amount, label, resume }) {
      const u = SA.core.store.get().user || {};
      const out = await call('/checkout', {
        amount, description: String(label).slice(0, 80), name: u.name || 'Super Malaab player',
        email: /^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(u.email || '') ? u.email : 'player@supermalaab.com', phone: (u.phone || '').replace(/[^\d+ ]/g, '').slice(0, 20),
      });
      localStorage.setItem(PENDING, JSON.stringify({ reference: out.reference, amount: out.amount, label, resume, at: Date.now() }));
      location.assign(out.checkoutUrl);
      return new Promise(() => {});
    },

    /** At start-up: Paymob's return (?…&hmac=…) is kept, the address cleaned and the result page opened. */
    catchReturn() {
      const q = new URLSearchParams(location.search);
      if (!q.has('hmac') || !localStorage.getItem(PENDING)) return;
      sessionStorage.setItem(RETURN, JSON.stringify(Object.fromEntries(q)));
      history.replaceState(null, '', `${location.pathname}#/payment-result`);
    },

    /** The signed result → the booking. Returns { ok, booking?, result?, message } */
    async resume() {
      const query = JSON.parse(sessionStorage.getItem(RETURN) || 'null');
      const pending = JSON.parse(localStorage.getItem(PENDING) || 'null');
      if (!query || !pending) return { ok: false, message: 'No payment is waiting on this device.' };
      sessionStorage.removeItem(RETURN);
      const result = await call('/confirm', query);
      if (!result.paid) { localStorage.removeItem(PENDING); return { ok: false, result, message: result.message }; }
      if (result.reference !== pending.reference) throw new ApiError('This payment belongs to another booking.', 'mismatch');
      localStorage.removeItem(PENDING);
      const { fn, args } = pending.resume;
      const booking = await SA.services.bookings[fn]({ ...args, payment: { ...args.payment, paymob: result } });
      return { ok: true, booking, result };
    },
  };

  SA.services.paymobTest = paymobTest;
})(window.SA);
