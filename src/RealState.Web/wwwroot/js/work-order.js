// Work order form (أمر شغل): add / remove rows, keep the Items[i].* names contiguous for model binding, and show
// each row's الإجمالي الفعلي plus the footer totals live.
// الإجمالي الفعلي = الإجمالي × نسبة التنفيذ × (1 − نسبة التعلية) − الخصومات.
(function () {
    var FIELDS = [
        ['wo-id', 'Id'], ['wo-desc', 'Description'], ['wo-total', 'Total'],
        ['wo-exec', 'ExecutionPercent'], ['wo-uplift', 'UpliftPercent'], ['wo-ded', 'Deductions']
    ];

    function tbody() { var t = document.getElementById('woItems'); return t ? t.tBodies[0] : null; }
    function num(row, cls) { var i = row.querySelector('.' + cls); return i ? (parseFloat(i.value) || 0) : 0; }
    function fmt(n) { return n.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 }); }

    function reindex() {
        var b = tbody(); if (!b) return;
        Array.prototype.forEach.call(b.rows, function (row, i) {
            FIELDS.forEach(function (f) {
                var el = row.querySelector('.' + f[0]);
                if (el) el.name = 'Items[' + i + '].' + f[1];
            });
            var idx = row.querySelector('.wo-idx'); if (idx) idx.textContent = i + 1;
        });
    }

    window.woRecalc = function () {
        var b = tbody(); if (!b) return;
        var sumTotal = 0, sumDed = 0, sumActual = 0;
        Array.prototype.forEach.call(b.rows, function (row) {
            var total = num(row, 'wo-total'), exec = num(row, 'wo-exec'), uplift = num(row, 'wo-uplift'), ded = num(row, 'wo-ded');
            var actual = total * (exec / 100) * (1 - uplift / 100) - ded;
            var cell = row.querySelector('.wo-actual'); if (cell) cell.textContent = fmt(actual);
            sumTotal += total; sumDed += ded; sumActual += actual;
        });
        var set = function (id, v) { var el = document.getElementById(id); if (el) el.textContent = fmt(v); };
        set('woSumTotal', sumTotal); set('woSumDed', sumDed); set('woSumActual', sumActual);
    };

    window.woAddRow = function () {
        var b = tbody(); if (!b || !b.rows.length) return;
        var row = b.rows[0].cloneNode(true);
        Array.prototype.forEach.call(row.querySelectorAll('input'), function (i) { i.value = ''; });
        b.appendChild(row);
        reindex(); window.woRecalc();
        var d = row.querySelector('.wo-desc'); if (d) d.focus();
    };

    window.woRemoveRow = function (btn) {
        var b = tbody(); if (!b) return;
        if (b.rows.length <= 1) { if (window.appAlertError) window.appAlertError('أمر الشغل يحتاج بندًا واحدًا على الأقل.'); return; }
        var row = btn.closest('tr'); if (row) row.remove();
        reindex(); window.woRecalc();
    };

    // Called by app-modal.js (data-modal-init) each time the form is loaded or re-rendered after validation.
    window.woInit = function () {
        var t = document.getElementById('woItems'); if (!t) return;
        if (!t.dataset.bound) {
            t.dataset.bound = '1';
            t.addEventListener('input', window.woRecalc);
        }
        reindex(); window.woRecalc();
    };
})();
