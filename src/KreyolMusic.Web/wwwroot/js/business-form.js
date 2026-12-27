// Business form: show only the contact details and subcategories that the chosen category uses.
// Without this script every field shows, and the server ignores the ones the category doesn't use.
(function () {
    var category = document.getElementById('category');
    var sub = document.getElementById('subcategory');
    if (!category) return;
    function update() {
        var opt = category.options[category.selectedIndex];
        var fields = opt && opt.dataset.fields ? opt.dataset.fields.split(' ') : null;
        document.querySelectorAll('.biz-form [data-field]').forEach(function (el) {
            el.hidden = fields !== null && fields.indexOf(el.dataset.field) < 0;
        });
        if (sub) {
            var any = false;
            sub.querySelectorAll('optgroup').forEach(function (g) {
                var on = g.dataset.category === category.value;
                g.hidden = !on; g.disabled = !on; if (on) any = true;
            });
            var chosen = sub.options[sub.selectedIndex];
            if (chosen && chosen.parentElement.tagName === 'OPTGROUP' && chosen.parentElement.disabled) sub.value = '';
            sub.disabled = !any;
        }
    }
    category.addEventListener('change', update);
    update();
})();

// City field: once a country is chosen, a menu of its towns (from the page's datalists), with "Other…" to type
// one the site doesn't know. The typed text field stays the one the form sends; without this script it is shown
// with the towns as suggestions.
(function () {
    var country = document.getElementById('country');
    var city = document.getElementById('city');
    if (!country || !city) return;
    var other = city.dataset.other || 'Other…';
    var pick = document.createElement('select');
    pick.id = 'city-pick';
    pick.setAttribute('aria-label', city.dataset.label || 'City');
    city.parentNode.insertBefore(pick, city);
    city.removeAttribute('list');

    function towns() {
        var list = document.getElementById('cities-' + country.value);
        return list ? Array.prototype.map.call(list.options, function (o) { return o.value; }) : [];
    }
    function option(value, text) {
        var o = document.createElement('option');
        o.value = value; o.textContent = text;
        return o;
    }
    function build() {
        var names = towns();
        pick.textContent = '';
        if (!names.length) { pick.hidden = true; city.hidden = false; return; }
        pick.appendChild(option('', '—'));
        names.forEach(function (n) { pick.appendChild(option(n, n)); });
        pick.appendChild(option('__other__', other));
        var now = city.value.trim().toLowerCase();
        var match = names.filter(function (n) { return n.toLowerCase() === now; })[0];
        pick.hidden = false;
        if (match) { pick.value = match; city.value = match; city.hidden = true; }
        else if (now) { pick.value = '__other__'; city.hidden = false; }
        else { pick.value = ''; city.hidden = true; }
    }
    pick.addEventListener('change', function () {
        if (pick.value === '__other__') { city.value = ''; city.hidden = false; city.focus(); }
        else { city.value = pick.value; city.hidden = true; }
    });
    country.addEventListener('change', function () { city.value = ''; build(); });
    build();
})();
