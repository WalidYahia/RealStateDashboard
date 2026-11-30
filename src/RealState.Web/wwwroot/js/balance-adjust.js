// تسوية رصيد (Areas/Accounting/Views/BalanceAdjustments/_Form, via [data-modal-init]). The account is the page the form was
// opened from (customer statement, supplier page, contractor page). The counter account shown follows the direction
// («تسويات أرصدة دائنة» when the party's account is debited: customer up / supplier or contractor down, «… مدينة» the other
// way), and the balance after the adjustment shows as it's typed (and the net, for «عميل ومورد»).
window.balanceAdjustInit = function () {
    var form = document.querySelector('#appModalBody #appModalForm[data-modal-init="balanceAdjustInit"]');
    if (!form) return;
    var credit = form.getAttribute('data-credit') === '1';             // supplier / contractor: + = owed to them
    var balance = parseFloat(form.getAttribute('data-balance')) || 0;
    var mergedSupplier = form.getAttribute('data-merged-supplier');     // «عميل ومورد»: its supplier balance (+ = owed to them)
    var amount = form.querySelector('[data-adj-amount]'), out = form.querySelector('[data-adj-result]');
    var counter = form.querySelector('[data-adj-counter]');
    function fmt(v) { return Math.abs(v).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 }); }
    function owedBy(v) { return Math.abs(v) < 0.005 ? 'متوازن' : v > 0 ? 'مستحق عليه' : 'مستحق له'; }

    function apply() {
        var dir = form.querySelector('[data-adj-dir]:checked');
        var up = dir && dir.value === 'true';
        var a = parseFloat(amount.value) || 0;
        var after = Math.round((balance + (up ? a : -a)) * 100) / 100;
        out.className = 'settle-total ok';
        var text = 'الرصيد بعد التسوية: ' + fmt(after) + ' ج.م (' + owedBy(credit ? -after : after) + ')';
        if (mergedSupplier !== null) {
            var net = Math.round((after - (parseFloat(mergedSupplier) || 0)) * 100) / 100;
            text += ' · الصافي ' + fmt(net) + ' ج.م (' + owedBy(net) + ')';
        }
        out.textContent = text;
        if (counter) counter.textContent = form.getAttribute((credit ? !up : up) ? 'data-auto-revenue' : 'data-auto-expense');
    }
    form.querySelectorAll('[data-adj-dir]').forEach(function (r) { r.addEventListener('change', apply); });
    amount.addEventListener('input', apply);
    apply();
};
