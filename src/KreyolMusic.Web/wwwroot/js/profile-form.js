// Fan profile: the State / province menu and the Time zone menu follow the chosen country.
// Without this script every country's choices show, grouped by country.
(function () {
    var country = document.getElementById('country');
    var region = document.getElementById('region');
    var row = document.getElementById('region-row');
    var tz = document.getElementById('tz');
    if (!country) return;
    var browserZone = '';
    try { browserZone = Intl.DateTimeFormat().resolvedOptions().timeZone || ''; } catch (e) { }

    // Shows only the chosen country's group; clears a choice that belongs to another country.
    function only(select, code) {
        var any = false;
        select.querySelectorAll('optgroup').forEach(function (g) {
            var on = !code || g.dataset.country === code;
            g.hidden = !on; g.disabled = !on;
            if (on && g.dataset.country === code) any = true;
        });
        var chosen = select.options[select.selectedIndex];
        if (chosen && chosen.parentElement.tagName === 'OPTGROUP' && chosen.parentElement.disabled) select.value = '';
        return any;
    }
    function update(changed) {
        var code = country.value;
        if (region) {
            var has = only(region, code);
            if (row) row.hidden = !has;
            if (!has) region.value = '';
        }
        if (tz) {
            only(tz, code);
            if (!tz.value) {
                var group = code ? tz.querySelector('optgroup[data-country="' + code + '"]') : null;
                var zones = group ? Array.prototype.map.call(group.querySelectorAll('option'), function (o) { return o.value; }) : [];
                if (zones.indexOf(browserZone) >= 0) tz.value = browserZone;
                else if (zones.length === 1) tz.value = zones[0];
                else if (!code && !changed && tz.querySelector('option[value="' + browserZone + '"]')) tz.value = browserZone;
            }
        }
    }
    country.addEventListener('change', function () { if (tz) tz.value = ''; update(true); });
    update(false);
})();

// Account type: the company fields show only for a business account (the server ignores them otherwise).
(function () {
    var box = document.getElementById('company-fields');
    if (!box) return;
    var radios = document.querySelectorAll('input[name="AccountKind"]');
    var name = document.getElementById('company');
    function update() {
        var business = document.querySelector('input[name="AccountKind"]:checked');
        var on = !!business && business.value === 'business';
        box.hidden = !on;
        if (name) name.required = on;
    }
    radios.forEach(function (r) { r.addEventListener('change', update); });
    update();
})();
