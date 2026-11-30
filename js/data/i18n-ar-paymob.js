/** Arabic dictionary — Paymob test payments on the demo site (2026-11-30). */
(function (SA) {
  const D = SA.data.i18nAr;
  const add = (o) => Object.entries(o).forEach(([k, v]) => { if (!(k in D.strings)) D.strings[k] = v; });
  add({
    'Card or mobile wallet — Paymob': 'كارت أو محفظة موبايل — Paymob',
    'You pay on Paymob’s secure page, then come back here': 'هتدفع في صفحة Paymob الآمنة وبعدين ترجع هنا',
    'Checking the booking': 'بنراجع الحجز',
    'Opening Paymob’s secure page': 'بنفتح صفحة الدفع الآمنة بتاعة Paymob',
    'Payment': 'الدفع',
    'Payment — Super Malaab': 'الدفع — سوبر ملعب',
    'Checking your payment with Paymob': 'بنتأكد من الدفع مع Paymob',
    'One moment — don’t close this page.': 'لحظة واحدة، ماتقفلش الصفحة.',
    'The payment didn’t go through': 'الدفع ماتمّش',
    'We couldn’t confirm this payment': 'ماقدرناش نأكد الدفع ده',
    'Back to pitches': 'ارجع للملاعب',
    'Paymob payment result': 'نتيجة الدفع من Paymob',
    'Online card payment isn’t available right now.': 'الدفع بالكارت أونلاين مش متاح دلوقتي.',
    'Can’t reach the payment server. Check your connection and try again.': 'مش قادرين نوصل لسيرفر الدفع. اتأكد من النت وجرّب تاني.',
    'The payment didn’t go through. Try again.': 'الدفع ماتمّش. جرّب تاني.',
    'No payment is waiting on this device.': 'مفيش دفع مستني على الجهاز ده.',
    'This payment belongs to another booking.': 'الدفع ده تبع حجز تاني.',
    'Paymob hasn’t confirmed this payment.': 'Paymob مأكدش الدفع ده.',
    'Paymob test mode — no real money is taken. Use one of': 'وضع تجربة Paymob، مفيش فلوس حقيقية بتتخصم. استخدم واحد من',
    'Paymob’s test cards': 'كروت التجربة بتاعة Paymob',
    '(name Test Account, expiry 01/39, CVV 123) or the test wallet 01010101010 (PIN and OTP 123456).': '(الاسم Test Account، الانتهاء 01/39، CVV 123) أو محفظة التجربة 01010101010 (الـPIN والـOTP 123456).',
  });
})(window.SA);
