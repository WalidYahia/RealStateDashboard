// Branch location picker (الموقع / الفرع ← الموقع الجغرافي): an interactive OpenStreetMap (Leaflet, wwwroot/lib/leaflet).
// Search a place, click the map (or drag the pin) to set the location, or use «موقعي الحالي»; full-screen button on the
// map. The latitude / longitude inputs stay in
// sync both ways. The form arrives in the shared modal (innerHTML — its own scripts don't run), so the map is created
// here whenever the form appears.
(function () {
    var DEFAULT_CENTER = [30.0444, 31.2357]; // Cairo
    var TILES = 'https://tile.openstreetmap.org/{z}/{x}/{y}.png';

    function num(v) { var n = parseFloat(String(v || '').replace(',', '.')); return isFinite(n) ? n : null; }
    function fmt(v) { return (+v).toFixed(7).replace(/0+$/, '').replace(/\.$/, ''); }

    function init(f) {
        var el = f.querySelector('[data-geo-map]');
        if (!el || el._geoMap || !window.L) return;
        var latIn = f.querySelector('[data-geo-lat]'), lngIn = f.querySelector('[data-geo-lng]');
        var clearBtn = f.querySelector('[data-geo-clear]');
        var lat = num(latIn.value), lng = num(lngIn.value);
        var has = lat !== null && lng !== null;

        var map = L.map(el, { attributionControl: true }).setView(has ? [lat, lng] : DEFAULT_CENTER, has ? 16 : 11);
        el._geoMap = map;
        L.tileLayer(TILES, { maxZoom: 19, attribution: '&copy; OpenStreetMap' }).addTo(map);
        var marker = null;

        function place(la, ln, pan) {
            if (marker) marker.setLatLng([la, ln]);
            else {
                marker = L.marker([la, ln], { draggable: true }).addTo(map);
                marker.on('dragend', function () { var p = marker.getLatLng(); write(p.lat, p.lng); });
            }
            if (pan) map.setView([la, ln], Math.max(map.getZoom(), 16));
            if (clearBtn) clearBtn.style.display = '';
        }
        function write(la, ln) { latIn.value = fmt(la); lngIn.value = fmt(ln); }

        if (has) place(lat, lng, false);
        map.on('click', function (e) { write(e.latlng.lat, e.latlng.lng); place(e.latlng.lat, e.latlng.lng, false); });

        searchControl(map, function (la, ln) { write(la, ln); place(la, ln, true); }).addTo(map);
        fullscreenControl(map, el).addTo(map);

        // Typing coordinates moves the pin.
        f.addEventListener('input', function (e) {
            if (!e.target.matches('[data-geo-lat],[data-geo-lng]')) return;
            var a = num(latIn.value), b = num(lngIn.value);
            if (a !== null && b !== null && Math.abs(a) <= 90 && Math.abs(b) <= 180) place(a, b, true);
        });

        if (clearBtn) clearBtn.addEventListener('click', function () {
            latIn.value = ''; lngIn.value = '';
            if (marker) { map.removeLayer(marker); marker = null; }
            clearBtn.style.display = 'none';
        });

        var here = f.querySelector('[data-geo-here]');
        if (here) here.addEventListener('click', function () {
            if (!navigator.geolocation) { window.appAlertInfo('المتصفح لا يدعم تحديد الموقع.'); return; }
            here.disabled = true;
            navigator.geolocation.getCurrentPosition(function (pos) {
                here.disabled = false;
                write(pos.coords.latitude, pos.coords.longitude);
                place(pos.coords.latitude, pos.coords.longitude, true);
                if (pos.coords.accuracy > 100) window.appToast('دقة الموقع ' + Math.round(pos.coords.accuracy) + ' متر — راجع النقطة على الخريطة', 'warning');
            }, function () {
                here.disabled = false;
                window.appAlertInfo('تعذّر تحديد موقعك. اسمح للمتصفح بالوصول إلى الموقع، أو اختر المكان على الخريطة.');
            }, { enableHighAccuracy: true, timeout: 15000 });
        });

        // The modal may still be animating in: re-measure once it has its final size.
        setTimeout(function () { map.invalidateSize(); }, 250);
    }

    // ---- Place search (Google Places via /PlaceSearch, or OpenStreetMap Nominatim when no Google key is configured;
    //      also accepts «30.0444, 31.2357»). Picking a result moves the pin. ----
    var PLACES = '/PlaceSearch';
    var GEOCODER ='https://nominatim.openstreetmap.org/search?format=jsonv2&limit=6&accept-language=ar,en&q=';

    function searchControl(map, pick) {
        var ctl = L.control({ position: 'topright' });
        ctl.onAdd = function () {
            var box = L.DomUtil.create('div', 'geo-search');
            box.innerHTML =
                '<input type="search" dir="auto" placeholder="ابحث عن مكان أو عنوان…" autocomplete="off" />' +
                '<ul class="geo-search-results" hidden></ul>';
            L.DomEvent.disableClickPropagation(box);
            L.DomEvent.disableScrollPropagation(box);
            var input = box.querySelector('input'), list = box.querySelector('ul'), timer = null, seq = 0;

            function show(items) {
                list.innerHTML = '';
                items.forEach(function (it) {
                    var li = document.createElement('li');
                    li.textContent = it.label;
                    li.addEventListener('click', function () {
                        pick(it.lat, it.lng);
                        input.value = it.label;
                        list.hidden = true;
                    });
                    list.appendChild(li);
                });
                list.hidden = items.length === 0;
            }

            function run(q) {
                q = q.trim();
                if (q.length < 2) { show([]); return; }
                var m = q.match(/^(-?\d+(?:\.\d+)?)\s*[,،\s]\s*(-?\d+(?:\.\d+)?)$/);
                if (m) { show([{ label: q, lat: +m[1], lng: +m[2] }]); return; }
                var mine = ++seq;
                list.hidden = false;
                list.innerHTML = '<li class="geo-search-muted">جارٍ البحث…</li>';
                function done(items) {
                    if (mine !== seq) return;
                    if (!items.length) { list.innerHTML = '<li class="geo-search-muted">لا توجد نتائج.</li>'; return; }
                    show(items);
                }
                function fail() { if (mine === seq) list.innerHTML = '<li class="geo-search-muted">تعذّر البحث. حاول مرة أخرى.</li>'; }
                function osm() {
                    return fetch(GEOCODER + encodeURIComponent(q), { headers: { 'Accept': 'application/json' } })
                        .then(function (r) { return r.json(); })
                        .then(function (rows) { done(rows.map(function (r) { return { label: r.display_name, lat: +r.lat, lng: +r.lon }; })); });
                }
                // Google Places through the server (same results as Google Maps); OpenStreetMap when no key is set.
                var c = map.getCenter();
                fetch(PLACES + '?q=' + encodeURIComponent(q) + '&lat=' + c.lat + '&lng=' + c.lng, { headers: { 'Accept': 'application/json' } })
                    .then(function (r) { if (!r.ok) throw new Error(r.status); return r.json(); })
                    .then(function (res) {
                        if (res.provider !== 'google') return osm();
                        done(res.items.map(function (p) {
                            return { label: p.address && p.address !== p.name ? p.name + ' — ' + p.address : p.name, lat: p.lat, lng: p.lng };
                        }));
                    })
                    .catch(fail);
            }

            // Wait for a pause in typing (the free geocoder allows about one request a second).
            input.addEventListener('input', function () { clearTimeout(timer); timer = setTimeout(function () { run(input.value); }, 700); });
            input.addEventListener('keydown', function (e) {
                if (e.key !== 'Enter') return;
                e.preventDefault(); // don't submit the branch form
                clearTimeout(timer);
                run(input.value);
            });
            return box;
        };
        return ctl;
    }

    // ---- Full screen: the browser's fullscreen for the map, or a fixed overlay where that isn't available. ----
    function fullscreenControl(map, el) {
        var ctl = L.control({ position: 'topleft' });
        ctl.onAdd = function () {
            var btn = L.DomUtil.create('a', 'leaflet-bar geo-fs-btn');
            btn.href = '#';
            btn.title = 'ملء الشاشة';
            btn.setAttribute('role', 'button');
            btn.innerHTML = '⛶';
            L.DomEvent.disableClickPropagation(btn);
            function isFull() { return document.fullscreenElement === el || el.classList.contains('geo-map-full'); }
            function sync() {
                btn.innerHTML = isFull() ? '✕' : '⛶';
                btn.title = isFull() ? 'إنهاء ملء الشاشة' : 'ملء الشاشة';
                setTimeout(function () { map.invalidateSize(); }, 150);
            }
            btn.addEventListener('click', function (e) {
                e.preventDefault();
                if (isFull()) {
                    if (document.fullscreenElement) document.exitFullscreen(); else { el.classList.remove('geo-map-full'); sync(); }
                } else if (el.requestFullscreen) {
                    el.requestFullscreen().catch(function () { el.classList.add('geo-map-full'); sync(); });
                } else { el.classList.add('geo-map-full'); sync(); }
            });
            document.addEventListener('fullscreenchange', sync);
            document.addEventListener('keydown', function (e) {
                if (e.key === 'Escape' && el.classList.contains('geo-map-full')) { el.classList.remove('geo-map-full'); sync(); }
            });
            return btn;
        };
        return ctl;
    }

    // Styles for the search box and the full-screen fallback (scoped to the map).
    if (!document.getElementById('geo-zone-css')) {
        var css = document.createElement('style');
        css.id = 'geo-zone-css';
        css.textContent =
            '.geo-search{width:min(320px,calc(100vw - 90px));font-family:inherit}' +
            '.geo-search input{width:100%;box-sizing:border-box;padding:8px 12px;border:1px solid #cbd5e1;border-radius:10px;' +
            'background:#fff;color:#0f172a;font:inherit;font-size:13px;box-shadow:0 2px 8px rgba(0,0,0,.15)}' +
            '.geo-search-results{list-style:none;margin:4px 0 0;padding:4px;max-height:240px;overflow:auto;background:#fff;color:#0f172a;' +
            'border-radius:10px;box-shadow:0 4px 14px rgba(0,0,0,.18);text-align:right;direction:rtl}' +
            '.geo-search-results li{padding:7px 9px;border-radius:8px;cursor:pointer;font-size:12.5px;line-height:1.5}' +
            '.geo-search-results li:hover{background:#e0f2fe}' +
            '.geo-search-results li.geo-search-muted{color:#64748b;cursor:default;background:none}' +
            '.geo-fs-btn{display:block;width:34px;height:34px;line-height:34px;text-align:center;font-size:18px;background:#fff;color:#0f172a;text-decoration:none}' +
            '.geo-map-full{position:fixed!important;inset:0!important;width:100vw!important;height:100vh!important;z-index:99999!important;border-radius:0!important}';
        document.head.appendChild(css);
    }

    var body = document.getElementById('appModalBody');
    if (body) new MutationObserver(function () {
        var f = body.querySelector('[data-geo-zone-form]');
        if (f) init(f);
    }).observe(body, { childList: true, subtree: true });
})();
