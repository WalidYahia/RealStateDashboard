/* «Get the app» buttons in the top bar (and the account menu on phones): see _TopNav.cshtml / MobileAppDownloads.
   Android: confirm → download the APK.  iPhone: a popup with the link and the «Add to Home Screen» steps. */
(function () {
    var el = document.getElementById('mobileAppData');
    if (!el) return;
    var data; try { data = JSON.parse(el.textContent); } catch (e) { return; }
    var ver = data.version ? 'v' + data.version : '';
    var apkVer = data.apkVersion ? 'v' + data.apkVersion : ver;   // the APK's own version (may differ from the web build)
    function esc(s) { var d = document.createElement('div'); d.textContent = s == null ? '' : String(s); return d.innerHTML; }
    // iPhone / iPad (iPadOS reports itself as a Mac, but has a touch screen).
    var isIos = /iPhone|iPad|iPod/i.test(navigator.userAgent) ||
        (/Macintosh/i.test(navigator.userAgent) && navigator.maxTouchPoints > 1);
    function closeMenus() { document.querySelectorAll('[data-menu-toggle][aria-expanded="true"]').forEach(function (b) { b.click(); }); }

    function android() {
        closeMenus();
        if (!data.apkUrl) {
            Swal.fire({ icon: 'info', title: 'تطبيق أندرويد', html: 'لم يتم رفع ملف التطبيق على الخادم بعد. تواصل مع مسؤول النظام.',
                confirmButtonText: 'حسنًا', confirmButtonColor: '#3987e5' });
            return;
        }
        var meta = '<div class="app-dl-meta">' + (apkVer ? '<span dir="ltr">' + esc(apkVer) + '</span>' : '') +
            (data.apkSize ? '<span dir="ltr">' + esc(data.apkSize) + '</span>' : '') + '</div>';
        Swal.fire({
            icon: 'question', title: 'تحميل تطبيق أندرويد',
            html: 'هل تريد تحميل تطبيق Syncro ERP لأندرويد؟' + meta +
                '<div style="margin-top:12px;font-size:13px;opacity:.85">بعد التحميل افتح الملف واختر «تثبيت». إذا طُلب منك، اسمح بالتثبيت من هذا المصدر.</div>',
            showCancelButton: true, confirmButtonText: 'تحميل', cancelButtonText: 'إلغاء',
            reverseButtons: true, confirmButtonColor: '#3987e5', cancelButtonColor: '#6b7280'
        }).then(function (r) { if (r.isConfirmed) window.location.href = data.apkUrl; });
    }

    function ios() {
        closeMenus();
        var html =
            '<div class="app-ios">' +
            '<div>افتح هذا الرابط على iPhone في متصفح <b>Safari</b>:</div>' +
            '<div class="app-ios-link"><input readonly value="' + esc(data.iosUrl) + '" onclick="this.select()">' +
            (isIos ? '<a class="app-ios-open" href="' + esc(data.iosUrl) + '" target="_blank" rel="noopener">فتح الرابط</a>' : '') +
            '<button type="button" data-copy>نسخ الرابط</button></div>' +
            '<ol>' +
            '<li><span>افتح الرابط في <b>Safari</b> (يمكنك إرساله لنفسك على واتساب أو البريد ثم فتحه).</span></li>' +
            '<li><span>اضغط زر المشاركة <b>⬆︎</b>. في iOS 26 تجده داخل قائمة <b>⋯</b> بجوار شريط العنوان.</span></li>' +
            '<li><span>اختر <b>«إضافة إلى الشاشة الرئيسية»</b> وتأكد أن خيار <b>«فتح كتطبيق ويب»</b> مفعّل، ثم اضغط <b>«إضافة»</b>.</span></li>' +
            '<li><span>افتح التطبيق من أيقونته على الشاشة الرئيسية وسجّل الدخول ببيانات النظام.</span></li>' +
            '<li><span>اضغط <b>«تفعيل الإشعارات»</b> في الصفحة الرئيسية للتطبيق ثم <b>«السماح»</b>.</span></li>' +
            '</ol>' +
            '<div class="app-ios-note">يتطلب iOS 16.4 أو أحدث لتصلك الإشعارات. لا يحتاج التطبيق إلى App Store، ويتحدّث تلقائيًا مع كل إصدار جديد.</div>' +
            '</div>';
        Swal.fire({
            title: 'تثبيت التطبيق على iPhone' + (ver ? ' <small dir="ltr" style="font-size:.6em;opacity:.7">' + esc(ver) + '</small>' : ''),
            html: html, width: 560, showCloseButton: true, confirmButtonText: 'تم', confirmButtonColor: '#3987e5',
            didOpen: function (popup) {
                var btn = popup.querySelector('[data-copy]');
                btn.addEventListener('click', function () {
                    var input = popup.querySelector('.app-ios-link input');
                    var done = function () { btn.textContent = 'تم النسخ ✓'; setTimeout(function () { btn.textContent = 'نسخ الرابط'; }, 2000); };
                    if (navigator.clipboard && window.isSecureContext) navigator.clipboard.writeText(input.value).then(done, function () { input.select(); document.execCommand('copy'); done(); });
                    else { input.select(); document.execCommand('copy'); done(); }
                });
            }
        });
    }

    document.addEventListener('click', function (e) {
        var a = e.target.closest('[data-app-android]');
        if (a) { e.preventDefault(); android(); return; }
        var i = e.target.closest('[data-app-ios]');
        if (i) { e.preventDefault(); ios(); }
    });
})();
