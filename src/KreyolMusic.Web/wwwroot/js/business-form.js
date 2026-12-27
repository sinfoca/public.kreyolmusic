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

// City field: suggest the towns of the chosen country when the site knows them.
(function () {
    var country = document.getElementById('country');
    var city = document.getElementById('city');
    if (!country || !city) return;
    function update() {
        var id = 'cities-' + country.value;
        if (document.getElementById(id)) city.setAttribute('list', id); else city.removeAttribute('list');
    }
    country.addEventListener('change', update);
    update();
})();
