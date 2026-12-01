/**
 * Super Malaab — Paymob TEST payments for the demo site on GitHub Pages (owner, 2026-11-30).
 * A Cloudflare Worker, separate from the Super Malaab server (the owner wants nothing added there for this test).
 * Paymob's "Flash" flow: create an intention from a backend (here), send the payer to Unified Checkout, check the result.
 *
 * Secrets (Cloudflare → Worker → Settings → Variables, type "Secret"; never in git):
 *   PAYMOB_SECRET_KEY  egy_sk_test_…  (live keys are refused: nothing here can move real money)
 *   PAYMOB_PUBLIC_KEY  egy_pk_test_…
 *   PAYMOB_HMAC        the HMAC from Paymob → Settings → API keys
 *   PAYMOB_INTEGRATION_IDS  test integration ids, comma separated (card,wallet)
 * Optional plain variables: RETURN_URL (default https://mbsharaf.github.io/super-app/), ALLOWED_ORIGINS (comma list).
 *
 * Routes (JSON, same shape as the Super Malaab API: { success, data, message, errors: { code: [..] } }):
 *   GET  /status    { ready }
 *   POST /checkout  { amount, description, name, email, phone } → { reference, checkoutUrl, amount }
 *   POST /confirm   { …the query Paymob added to the return address } → { reference, paid, pending, amount, card, … }
 *   POST /webhook   Paymob's "transaction processed" callback (checked, then acknowledged)
 * No storage: the reference carries the amount and is signed, so a changed amount or a made-up reference is refused.
 */
const PAYMOB = 'https://accept.paymob.com/';
const SIGNED = ['amount_cents', 'created_at', 'currency', 'error_occured', 'has_parent_transaction', 'id', 'integration_id', 'is_3d_secure',
  'is_auth', 'is_capture', 'is_refunded', 'is_standalone_payment', 'is_voided', 'order.id', 'owner', 'pending', 'source_data.pan',
  'source_data.sub_type', 'source_data.type', 'success'];
const MAX_EGP = 50000;
const enc = new TextEncoder();

const hex = (buf) => [...new Uint8Array(buf)].map((b) => b.toString(16).padStart(2, '0')).join('');
const hmac = async (hash, key, text) => hex(await crypto.subtle.sign('HMAC', await crypto.subtle.importKey('raw', enc.encode(key), { name: 'HMAC', hash }, false, ['sign']), enc.encode(text)));
const same = (a, b) => { if (a.length !== b.length) return false; let d = 0; for (let i = 0; i < a.length; i++) d |= a.charCodeAt(i) ^ b.charCodeAt(i); return d === 0; };

// Keys must be pasted whole: a copy of the masked text (egy_sk_test_••••) is refused here instead of by Paymob.
const ready = (env) => /^egy_sk_test_[\x21-\x7e]+$/.test(env.PAYMOB_SECRET_KEY || '') && /^egy_pk_test_[\x21-\x7e]+$/.test(env.PAYMOB_PUBLIC_KEY || '') && !!env.PAYMOB_HMAC && ids(env).length > 0;
const ids = (env) => String(env.PAYMOB_INTEGRATION_IDS || '').split(',').map((s) => parseInt(s.trim(), 10)).filter((n) => n > 0);
const origins = (env) => String(env.ALLOWED_ORIGINS || 'https://mbsharaf.github.io').split(',').map((s) => s.trim()).filter(Boolean);

const cors = (req, env) => {
  const o = req.headers.get('Origin');
  return o && origins(env).includes(o) ? { 'Access-Control-Allow-Origin': o, 'Access-Control-Allow-Methods': 'GET, POST', 'Access-Control-Allow-Headers': 'Content-Type', 'Vary': 'Origin' } : {};
};
const json = (status, body, headers = {}) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', 'Cache-Control': 'no-store', ...headers } });
const ok = (data, h, message = null) => json(200, { success: true, data, message }, h);
const fail = (status, message, code, h) => json(status, { success: false, message, errors: { code: [code] } }, h);

/** SBX-<random>-<cents>-<signature>: the amount can't be changed and a reference can't be made up */
const signRef = async (env, rand, cents) => `SBX-${rand}-${cents}-${(await hmac('SHA-256', env.PAYMOB_SECRET_KEY, `${rand}|${cents}`)).slice(0, 16)}`;
const readRef = async (env, ref) => {
  const m = /^SBX-([0-9a-f]{12})-(\d{1,9})-([0-9a-f]{16})$/.exec(ref || '');
  return m && same(await signRef(env, m[1], m[2]), ref) ? { cents: Number(m[2]) } : null;
};

const field = (obj, path) => {
  let v = obj;
  for (const p of path.split('.')) { if (v === null || typeof v !== 'object' || !(p in v)) return ''; v = v[p]; }
  return v === null || v === undefined ? '' : typeof v === 'object' ? JSON.stringify(v) : String(v);
};
const card = (type, pan) => [type, pan ? `•••• ${String(pan).slice(-4)}` : ''].filter(Boolean).join(' ');

async function checkout(req, env, h) {
  const b = await req.json().catch(() => null);
  const amount = Math.round(Number(b?.amount) * 100) / 100;
  const text = (v, max) => String(v ?? '').trim().slice(0, max);
  const name = text(b?.name, 80), email = text(b?.email, 120), description = text(b?.description, 80), phone = text(b?.phone, 20).replace(/[^\d+]/g, '');
  if (!(amount >= 1 && amount <= MAX_EGP)) return fail(400, `Amount must be 1 to ${MAX_EGP} EGP.`, 'invalid_amount', h);
  if (name.length < 2 || !description || !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(email)) return fail(400, 'Check the name, email and description.', 'invalid', h);
  const cents = Math.round(amount * 100);
  const reference = await signRef(env, hex(crypto.getRandomValues(new Uint8Array(6))), cents);
  const [first, ...rest] = name.split(/\s+/);
  const res = await fetch(`${PAYMOB}v1/intention/`, {
    method: 'POST', headers: { Authorization: `Token ${env.PAYMOB_SECRET_KEY}`, 'Content-Type': 'application/json' },
    body: JSON.stringify({
      amount: cents, currency: 'EGP', payment_methods: ids(env), special_reference: reference,
      items: [{ name: description.slice(0, 50), amount: cents, description, quantity: 1 }],
      billing_data: { first_name: first, last_name: rest.join(' ') || '-', email, phone_number: phone || 'NA', apartment: 'NA', street: 'NA', building: 'NA', floor: 'NA', city: 'NA', country: 'EG' },
      notification_url: new URL('/webhook', req.url).toString(),
      redirection_url: env.RETURN_URL || 'https://mbsharaf.github.io/super-app/',
    }),
  });
  const out = await res.json().catch(() => null);
  if (!res.ok || !out?.client_secret) { console.log('paymob refused', res.status, JSON.stringify(out).slice(0, 300)); return fail(502, `Paymob refused the payment (HTTP ${res.status}): ${String(out?.detail || out?.message || JSON.stringify(out) || '').slice(0, 200)}`, 'paymob_refused', h); }
  const url = `${PAYMOB}unifiedcheckout/?publicKey=${encodeURIComponent(env.PAYMOB_PUBLIC_KEY)}&clientSecret=${encodeURIComponent(out.client_secret)}`;
  return ok({ reference, checkoutUrl: url, amount: cents / 100 }, h);
}

/** The return query: Paymob signs the same fields as the callback, with the order id under "order". */
async function confirm(req, env, h) {
  const q = await req.json().catch(() => null);
  if (!q || typeof q !== 'object') return fail(400, 'Missing Paymob result.', 'invalid', h);
  const g = (k) => (q[k] === undefined || q[k] === null ? '' : String(q[k]));
  const expected = await hmac('SHA-512', env.PAYMOB_HMAC, SIGNED.map((f) => g(f === 'order.id' ? 'order' : f)).join(''));
  if (!same(expected, g('hmac').toLowerCase())) return fail(400, 'Paymob’s signature doesn’t match. The payment wasn’t confirmed.', 'bad_signature', h);
  const ref = await readRef(env, g('merchant_order_id'));
  if (!ref) return fail(404, 'This payment wasn’t started here.', 'not_found', h);
  if (ref.cents !== Number(g('amount_cents'))) return fail(400, 'The amount paid doesn’t match the booking.', 'amount_mismatch', h);
  const paid = g('success') === 'true' && g('pending') !== 'true';
  return ok({ reference: g('merchant_order_id'), paid, pending: g('pending') === 'true', transactionId: g('id'), orderId: g('order'), amount: ref.cents / 100,
    card: card(g('source_data.sub_type'), g('source_data.pan')), message: paid ? 'Paid.' : g('data.message') || 'The payment was declined.' }, h);
}

async function webhook(req, env) {
  const type = req.headers.get('content-type') || '';
  const raw = await req.text();
  let body = null;
  try { body = JSON.parse(raw); } catch { body = null; }
  // Classic callback: { type: 'TRANSACTION', obj } with ?hmac=; Intention callback: { transaction, intention, hmac, ... }.
  const obj = body?.type === 'TRANSACTION' ? body.obj : body?.transaction && typeof body.transaction === 'object' ? body.transaction : null;
  const given = String(new URL(req.url).searchParams.get('hmac') || body?.hmac || '').toLowerCase();
  const valid = !!obj && !!given && same(await hmac('SHA-512', env.PAYMOB_HMAC, SIGNED.map((f) => field(obj, f)).join('')), given);
  // Diagnostics only: the shape of the callback and Paymob's own decline reason (no card or key data).
  console.log('paymob callback', JSON.stringify({ valid, type, keys: body ? Object.keys(body) : raw.slice(0, 80), hasHmac: !!given,
    ref: obj ? field(obj, 'order.merchant_order_id') : '', tx: obj ? field(obj, 'id') : '', success: obj ? field(obj, 'success') : '',
    reason: obj ? ['data.message', 'data.txn_response_code', 'data.acq_response_code', 'data.gateway_integration_pk', 'error_occured', 'pending', 'is_3d_secure', 'integration_id']
      .map((f) => `${f}=${field(obj, f)}`).join(' | ') : '' }));
  return ok({ received: valid });
}

export default {
  async fetch(req, env) {
    const h = cors(req, env);
    const path = new URL(req.url).pathname.replace(/\/+$/, '') || '/';
    if (req.method === 'OPTIONS') return new Response(null, { status: 204, headers: h });
    if (path === '/status' && req.method === 'GET') return ok({ ready: ready(env) }, h);
    if (path === '/webhook' && req.method === 'POST') return ready(env) ? webhook(req, env) : ok({ received: false });
    if (!ready(env)) return fail(423, 'Paymob test payments aren’t set up yet.', 'sandbox_off', h);
    if (path === '/checkout' && req.method === 'POST') return checkout(req, env, h);
    if (path === '/confirm' && req.method === 'POST') return confirm(req, env, h);
    return fail(404, 'This address does not exist.', 'not_found', h);
  },
};
