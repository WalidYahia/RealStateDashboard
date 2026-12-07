// «عقد شراء العقار» of a سمسرة project (Areas/Projects/Views/EstatePurchases/_EstatePurchaseForm, via [data-modal-init]).
// Same schedule behaviour as the sale contract form: hand-entered payments (مقدم / قسط), then «تلقائي للمتبقي» — the rest of
// the price split into equal installments every N months. The server rebuilds and validates the same schedule on save.
(function () {
    window.estatePurchaseInit = function () {
        var form = document.querySelector('#appModalBody #appModalForm[data-modal-init="estatePurchaseInit"]');
        var body = form && form.querySelector('[data-sched-rows]');
        var autoBody = form && form.querySelector('[data-sched-auto]');
        if (!body || !autoBody) return;
        var locked = !form.querySelector('[data-sched-add]');
        var STEP_MONTHS = { '0': 1, '1': 3, '2': 6, '3': 12 };
        var TYPES = [['1', 'مقدم'], ['0', 'قسط']];

        function num(name) { var el = form.querySelector('[name="' + name + '"]'); return parseFloat((el && el.value) || '0') || 0; }
        function stepMonths() { var el = form.querySelector('[name="Step"]'); return STEP_MONTHS[(el && el.value) || '0'] || 1; }
        function fmt(v) { return v.toLocaleString('en-US', { minimumFractionDigits: 0, maximumFractionDigits: 2 }); }
        function r2(v) { return Math.round(v * 100) / 100; }
        function iso(d) { return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0'); }
        function addMonths(d, m) {   // like .NET AddMonths: clamp to the target month's last day
            var r = new Date(d.getFullYear(), d.getMonth() + m, 1);
            r.setDate(Math.min(d.getDate(), new Date(r.getFullYear(), r.getMonth() + 1, 0).getDate()));
            return r;
        }
        function typeSelect(value, named) {
            return '<select ' + (named ? 'name="ManualTypes" ' : 'disabled ') + 'class="form-control">'
                + TYPES.map(function (t) { return '<option value="' + t[0] + '"' + (t[0] === value ? ' selected' : '') + '>' + t[1] + '</option>'; }).join('')
                + '</select>';
        }
        function sumOf(list) {
            var s = 0;
            list.querySelectorAll('[data-amt]').forEach(function (i) { s += parseFloat(i.value) || 0; });
            return r2(s);
        }

        function addManualRow(type, date) {
            var item = document.createElement('div');
            item.className = 'sched-item';
            item.innerHTML = '<span class="sched-no"></span>'
                + typeSelect(type, true)
                + '<input type="date" name="ManualDates" class="form-control" dir="ltr" required />'
                + '<input type="number" name="ManualAmounts" class="form-control" dir="ltr" step="any" min="0.01" inputmode="decimal" placeholder="القيمة (ج.م)" required data-amt />'
                + '<button type="button" class="btn-sm btn-danger" data-sched-del title="حذف الصف" aria-label="حذف الصف">✕</button>';
            if (date) item.querySelector('[name="ManualDates"]').value = date;
            body.appendChild(item);
            return item;
        }

        // Rebuild the auto «قسط» list from (price − manual payments) ÷ count, then refresh numbers and totals.
        function regenerate() {
            var remaining = r2(num('TotalPrice') - sumOf(body));
            if (!locked) {
                autoBody.innerHTML = '';
                var cnt = parseInt(num('InstallmentsCount'), 10) || 0;
                var first = (form.querySelector('[name="FirstInstallmentDate"]') || {}).value;
                if (remaining > 0 && cnt > 0 && first) {
                    var per = r2(remaining / cnt);
                    var start = new Date(first + 'T00:00:00');
                    for (var i = 1; i <= cnt; i++) {
                        var amount = i === cnt ? r2(remaining - per * (cnt - 1)) : per;
                        var item = document.createElement('div');
                        item.className = 'sched-item';
                        item.innerHTML = '<span class="sched-no"></span>'
                            + typeSelect('0', false)
                            + '<input type="date" class="form-control" dir="ltr" disabled value="' + iso(addMonths(start, (i - 1) * stepMonths())) + '" />'
                            + '<input type="number" class="form-control" dir="ltr" disabled value="' + amount + '" data-amt />'
                            + '<span></span>';
                        autoBody.appendChild(item);
                    }
                }
            }
            var out = form.querySelector('[data-sched-remaining]');
            if (out) {
                out.textContent = fmt(Math.abs(remaining)) + (remaining < 0 ? ' (زيادة)' : '');
                out.classList.toggle('off', remaining < 0);
            }
            refresh();
        }

        function refresh() {
            [[body, '[data-sched-empty]'], [autoBody, '[data-sched-auto-empty]']].forEach(function (p) {
                p[0].querySelectorAll('.sched-no').forEach(function (s, i) { s.textContent = i + 1; });
                var empty = form.querySelector(p[1]);
                if (empty) empty.style.display = p[0].querySelector('.sched-item') ? 'none' : '';
            });
            var out = form.querySelector('[data-sched-total]');
            if (!out) return;
            var sum = r2(sumOf(body) + sumOf(autoBody));
            var need = num('TotalPrice');
            var diff = r2(need - sum);
            out.className = 'sched-total ' + (diff === 0 ? 'ok' : 'off');
            out.textContent = 'مجموع الدفعات ' + fmt(sum) + ' من ' + fmt(need) + ' ج.م'
                + (diff === 0 ? ' ✓' : ' — ' + (diff > 0 ? 'غير موزّع ' : 'زيادة ') + fmt(Math.abs(diff)));
        }

        var add = form.querySelector('[data-sched-add]');
        if (add) add.addEventListener('click', function () {
            // The first payment defaults to a down payment on the purchase date; later ones to an installment one period
            // after the last hand-entered date.
            var items = body.querySelectorAll('.sched-item');
            var type = items.length ? '0' : '1', date = '';
            var pd = form.querySelector('[name="PurchaseDate"]');
            if (!items.length && pd && pd.value) date = pd.value;
            if (items.length) {
                var last = items[items.length - 1].querySelector('[name="ManualDates"]').value;
                if (last) date = iso(addMonths(new Date(last + 'T00:00:00'), stepMonths()));
            }
            var item = addManualRow(type, date);
            regenerate();
            item.scrollIntoView({ block: 'nearest' });
            item.querySelector('[name="ManualAmounts"]').focus();
        });
        body.addEventListener('click', function (e) {
            var del = e.target.closest('[data-sched-del]');
            if (!del) return;
            del.closest('.sched-item').remove();
            regenerate();
        });
        form.addEventListener('input', function (e) {
            if (e.target.matches('[name="ManualAmounts"], [name="TotalPrice"], [name="InstallmentsCount"], [name="FirstInstallmentDate"]')) regenerate();
        });
        form.addEventListener('change', function (e) {
            if (e.target.matches('[name="Step"], [name="FirstInstallmentDate"]')) regenerate();
        });
        regenerate();
    };
})();
