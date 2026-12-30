// Business form: show only what the ticked ways to buy and the chosen category need. Without this script every
// field shows, and the server ignores the ones the ticked ways don't use.
(function () {
    var form = document.querySelector('.biz-form');
    var category = document.getElementById('category');
    var sub = document.getElementById('subcategory');
    if (!form || !category) return;
    var each = function (selector, act) { Array.prototype.forEach.call(form.querySelectorAll(selector), act); };

    function ways() {
        var picked = [];
        each('input[name="Ways"]:checked', function (i) { picked.push(i.value); });
        return picked;
    }
    function value(name) {
        var i = form.querySelector('input[name="' + name + '"]:checked');
        return i ? i.value : '';
    }
    // What the listing would cost a month, as it is filled in now (the server has the last word).
    function cost(count) {
        var box = form.querySelector('[data-credit-cost]');
        if (!box) return;
        var d = box.dataset, video = document.getElementById('video'), files = document.getElementById('photos');
        var photos = Number(d.photos) - form.querySelectorAll('input[name="RemovePhotos"]:checked').length + (files ? files.files.length : 0);
        var media = photos > 0 || (video && video.value.trim() !== '');
        var price = Math.min(Math.max(count - 1, 0) * Number(d.wayPrice) + (media ? Number(d.mediaPrice) : 0), Number(d.fullPrice));
        var line = box.querySelector('.credit-cost-now');
        line.hidden = false;
        line.querySelector('strong').textContent = price === 0 ? d.free : d.month.replace('#', price);
    }
    function update() {
        var picked = ways();
        each('[data-way]', function (el) {
            el.hidden = !el.dataset.way.split(' ').some(function (w) { return picked.indexOf(w) >= 0; });
        });
        // An address and a pin only for a business customers can go to.
        var place = picked.indexOf('visit') >= 0 && value('VisitMode') !== 'travel';
        each('[data-place]', function (el) { el.hidden = !place; });
        each('[data-serves]', function (el) { el.hidden = value('Worldwide') !== 'false'; });

        // The main button: one of the ticked ways, shown when there is a choice.
        var main = value('MainWay');
        each('[data-main-way]', function (el) {
            var on = picked.indexOf(el.dataset.mainWay) >= 0;
            var input = el.querySelector('input');
            el.hidden = !on;
            if (!on) input.checked = false;
            else if (picked.indexOf(main) < 0) { input.checked = true; main = input.value; }
        });
        each('[data-main]', function (el) { el.hidden = picked.length < 2; });
        cost(picked.length);

        var opt = category.options[category.selectedIndex];
        var fields = opt && opt.dataset.fields ? opt.dataset.fields.split(' ') : [];
        each('[data-field]', function (el) { el.hidden = fields.indexOf(el.dataset.field) < 0; });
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
        // A map shown for the first time has to measure itself again.
        window.dispatchEvent(new Event('resize'));
    }
    form.addEventListener('change', function (e) {
        if (e.target === category || /^(Ways|VisitMode|Worldwide)$/.test(e.target.name || '')) update();
    });
    update();
})();
