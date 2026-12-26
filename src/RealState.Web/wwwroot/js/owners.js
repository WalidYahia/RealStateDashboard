// الملاك والاستثمارات — page tabs and popup buttons (Views/Shared/OwnPage), and the popup forms (via [data-modal-init="ownFormInit"]).
document.addEventListener('click', function (e) {
    var open = e.target.closest && e.target.closest('[data-own-modal]');
    if (open) { window.appOpenModal(open.getAttribute('data-own-modal'), open.getAttribute('data-own-title') || '', open.getAttribute('data-own-size') || undefined); return; }
    var tab = e.target.closest && e.target.closest('[data-own-tabs] .subtab');
    if (tab) { e.preventDefault(); ownShowTab(tab.getAttribute('data-tab')); }
});
// The open tab is kept in the URL hash, so saving a popup (which reloads the page) comes back to it.
function ownShowTab(key) {
    var tabs = document.querySelector('[data-own-tabs]');
    if (!tabs || !tabs.querySelector('[data-tab="' + key + '"]')) return;
    tabs.querySelectorAll('.subtab').forEach(function (a) { a.classList.toggle('active', a.getAttribute('data-tab') === key); });
    document.querySelectorAll('[data-own-panel]').forEach(function (p) { p.style.display = p.getAttribute('data-own-panel') === key ? '' : 'none'; });
    if (history.replaceState) history.replaceState(null, '', '#' + key);
}
if (/^#[a-z-]+$/.test(location.hash)) ownShowTab(location.hash.slice(1));

window.ownFormInit = function () {
    var form = document.querySelector('#appModalBody #appModalForm[data-modal-init="ownFormInit"]');
    if (!form) return;

    // Money form: show only the fields the chosen type needs. Without a type list only the safe shows.
    var type = form.querySelector('[data-own-type]'), hint = form.querySelector('[data-own-hint]'), amountLabel = form.querySelector('[data-own-amount-label]');
    function applyType() {
        var opt = type && type.options[type.selectedIndex];
        var needs = opt ? (opt.getAttribute('data-needs') || '').split(' ') : ['safe'];
        form.querySelectorAll('[data-need]').forEach(function (el) { el.style.display = needs.indexOf(el.getAttribute('data-need')) >= 0 ? '' : 'none'; });
        if (hint && opt) hint.textContent = opt.getAttribute('data-hint') || '';
        if (amountLabel) amountLabel.textContent = needs.indexOf('proceeds') >= 0 ? 'متحصلات البيع (0 = بلا متحصلات)' : 'المبلغ';
    }
    if (type) type.addEventListener('change', applyType);
    applyType();

    // [data-show-when="Field=1,2"]: shown while the field holds one of the values.
    function applyWhen() {
        form.querySelectorAll('[data-show-when]').forEach(function (el) {
            var p = el.getAttribute('data-show-when').split('='), f = form.querySelector('[name="' + p[0] + '"]');
            el.style.display = f && p[1].split(',').indexOf(f.value) >= 0 ? '' : 'none';
        });
    }
    form.addEventListener('change', applyWhen);
    applyWhen();

    // Distribution draft: what may be distributed for the chosen scope.
    var avail = form.querySelector('[data-own-available]');
    if (avail) {
        var val = function (n) { var f = form.querySelector('[name="' + n + '"]'); return f ? f.value : ''; };
        var load = function () {
            fetch(avail.getAttribute('data-own-available') + '?scope=' + val('Scope') + '&projectId=' + val('ProjectId') + '&investmentId=' + val('InvestmentId'))
                .then(function (r) { return r.json(); })
                .then(function (j) { avail.textContent = 'المتاح للتوزيع: ' + (j.amount === null ? '— (اختر المشروع / الاستثمار)' : j.amount.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + ' ج.م'); })
                .catch(function () { });
        };
        ['Scope', 'ProjectId', 'InvestmentId'].forEach(function (n) { var f = form.querySelector('[name="' + n + '"]'); if (f) f.addEventListener('change', load); });
        load();
    }

    // Party lines: add / remove, names renumbered so the server binds every row, live totals.
    var box = form.querySelector('[data-own-lines]');
    if (!box) return;
    var body = box.querySelector('tbody'), template = box.querySelector('template');
    function refresh() {
        body.querySelectorAll('[data-own-row]').forEach(function (row, i) {
            row.querySelectorAll('[name^="Lines["]').forEach(function (f) { f.name = f.name.replace(/^Lines\[\d+\]/, 'Lines[' + i + ']'); });
        });
        box.querySelectorAll('[data-own-sum]').forEach(function (out) {
            var sum = 0, col = out.getAttribute('data-own-sum');
            body.querySelectorAll('[data-own-col="' + col + '"]').forEach(function (f) { sum += parseFloat(f.value) || 0; });
            sum = Math.round(sum * 10000) / 10000;
            var target = out.getAttribute('data-own-target');
            out.textContent = sum.toLocaleString('en-US', { maximumFractionDigits: 4 }) + (target ? ' / ' + target + '%' : '');
            out.style.color = !target ? '' : sum === parseFloat(target) ? 'var(--good)' : 'var(--critical)';
        });
    }
    box.addEventListener('click', function (e) {
        if (e.target.closest('[data-own-add]')) { body.appendChild(template.content.cloneNode(true)); refresh(); }
        var del = e.target.closest('[data-own-del]');
        if (del) { del.closest('[data-own-row]').remove(); refresh(); }
    });
    box.addEventListener('input', refresh);
    if (!body.querySelector('[data-own-row]')) body.appendChild(template.content.cloneNode(true));
    refresh();
};
