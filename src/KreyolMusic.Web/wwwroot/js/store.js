// Loads the Ecwid product browser into #my-store-{id} (Ecwid's own embed code, without the inline script).
(function () {
    var box = document.querySelector('[data-ecwid-store]');
    if (!box) return;
    var id = box.getAttribute('data-ecwid-store');
    if (!/^\d+$/.test(id)) return;
    window.ecwid_script_defer = true;
    window.ecwid_dynamic_widgets = true;
    var s = document.createElement('script');
    s.src = 'https://app.ecwid.com/script.js?' + id + '&data_platform=code&lang=' + encodeURIComponent(box.getAttribute('data-lang') || 'en');
    s.charset = 'utf-8';
    s.setAttribute('data-cfasync', 'false');
    s.onload = function () {
        var loading = box.querySelector('.store-loading');
        if (loading) loading.remove();
        // Ecwid's documented way to start a widget on a script loaded after the page.
        window._xnext_initialization_scripts = [{
            widgetType: 'ProductBrowser', id: 'my-store-' + id,
            arg: ['categoriesPerRow=3', 'views=grid(20,3) list(60) table(60)', 'categoryView=grid', 'searchView=list',
                'id=my-store-' + id]
        }];
        if (!window.ecwidLoaded && window.Ecwid && window.Ecwid.init) { window.ecwidLoaded = true; window.Ecwid.init(); }
    };
    s.onerror = function () {
        var loading = box.querySelector('.store-loading');
        if (loading) loading.textContent = box.getAttribute('data-error') || loading.textContent;
    };
    document.head.appendChild(s);
})();
