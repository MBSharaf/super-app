/**
 * Back from Paymob (demo site, test mode): #/payment-result. The Worker checks Paymob's signed result; a paid result
 * makes the booking that was waiting (js/services/paymobTest.js), a declined one makes nothing.
 */
(function (SA) {
  const { esc, money } = SA.core.utils;
  const c = SA.ui.c;
  const head = () => c.pageHead({ crumbs: [['Home', '#/'], ['Payment']], title: 'Payment' });
  const box = (inner) => `${head()}<div class="container" style="max-width:640px"><section class="panel panel-pad stack" style="--gap:14px" data-paymob-result>${inner}</section></div>`;

  SA.pages.paymentResult = {
    title: 'Payment — Super Malaab',
    render: () => box(`<div class="processing"><span class="ball-loader" aria-hidden="true"><span class="b"></span><span class="s"></span></span>
      <h2 class="h3">Checking your payment with Paymob</h2><p class="small soft">One moment — don’t close this page.</p></div>`),
    async mount(el) {
      const out = el.querySelector('[data-paymob-result]');
      if (!out) return;
      try {
        const r = await SA.services.paymobTest.resume();
        if (r.ok) {
          const id = r.booking.id || r.booking.bookings?.[0]?.id;
          SA.ui.overlay.toast(`Paid ${money(r.result.amount)} with Paymob`, { type: 'success' });
          SA.core.router.go(`/booking/${id}?new=1`, { replace: true });
          return;
        }
        out.innerHTML = c.empty({ icon: 'alert', title: 'The payment didn’t go through',
          text: `${esc(r.message || 'Paymob declined the payment.')} No booking was made and no money was taken.`,
          action: '<a class="btn btn-primary" href="#/pitches">Back to pitches</a>' });
      } catch (err) {
        out.innerHTML = c.empty({ icon: 'alert', title: 'We couldn’t confirm this payment', text: esc(err.message || 'Try again.'),
          action: '<a class="btn btn-primary" href="#/pitches">Back to pitches</a>' });
      }
    },
  };
})(window.SA);
