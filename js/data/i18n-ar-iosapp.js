/** Arabic dictionary — "Get the app" card for iPhone (2026-11-29). */
(function (SA) {
  const D = SA.data.i18nAr;
  const add = (o) => Object.entries(o).forEach(([k, v]) => { if (!(k in D.strings)) D.strings[k] = v; });
  add({
    'Get the app on your iPhone': 'نزّل التطبيق على الآيفون',
    'For iPhone · Free': 'للآيفون · مجانًا',
    'Book pitches and padel courts, find players and play fantasy, right from your Home Screen.': 'احجز ملاعب الكورة والبادل، دوّر على لعيبة والعب فانتازي، من الشاشة الرئيسية على طول.',
    'Download the app': 'نزّل التطبيق',
    'Almost done!': 'فاضل خطوة!',
    'Finish in Settings:': 'كمّل من الإعدادات:',
    'Or add it yourself': 'أو ضيفه بنفسك',
    'Link copied. Paste it in Safari.': 'اتنسخ اللينك، الصقه في سفاري.',
    'Copy the link': 'انسخ اللينك',
    'Tap the Share button at the bottom of Safari': 'دوس على زرار المشاركة تحت في سفاري',
    'Choose “Add to Home Screen”': 'اختار «إضافة إلى الشاشة الرئيسية»',
    'Tap “Add”': 'دوس «إضافة»',
    'Tap “Allow”, then “Close”': 'دوس «سماح» وبعدين «إغلاق»',
    'Open Settings and tap “Profile Downloaded” at the top': 'افتح الإعدادات ودوس «تم تنزيل ملف التعريف» اللي فوق',
    'Tap “Install”, enter your passcode and tap “Install” again': 'دوس «تثبيت»، اكتب رمز الموبايل، ودوس «تثبيت» تاني',
    'Super Malaab is now on your Home Screen': 'كده سوبر ملعب بقى على الشاشة الرئيسية',
    'To install the app, open this page in Safari, then tap “Download the app”.': 'عشان تنزّل التطبيق، افتح الصفحة دي في سفاري ودوس «نزّل التطبيق».',
  });
})(window.SA);
