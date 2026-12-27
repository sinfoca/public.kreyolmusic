// Business directory maps (Leaflet with OpenStreetMap tiles).
//  - #biz-map: the directory's pins, read from the #biz-pins JSON, grouped into clusters when zoomed out.
//  - #pin-map: the business form; clicking the map (or dragging the pin) places the business's pin.
(function () {
    if (typeof L === 'undefined') return;
    var tiles = 'https://tile.openstreetmap.org/{z}/{x}/{y}.png';
    var attribution = '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>';
    var caribbean = [18.5, -72.3];

    function base(el) {
        var map = L.map(el, { scrollWheelZoom: false, worldCopyJump: true });
        L.tileLayer(tiles, { maxZoom: 19, attribution: attribution }).addTo(map);
        // Scroll-zoom only once the visitor has clicked the map, so the page still scrolls past it.
        map.on('focus click', function () { map.scrollWheelZoom.enable(); });
        map.on('blur mouseout', function () { map.scrollWheelZoom.disable(); });
        return map;
    }

    function popup(p) {
        var box = document.createElement('div');
        box.className = 'biz-pop';
        var a = document.createElement('a');
        a.href = p.u; a.textContent = p.n;
        box.appendChild(a);
        [p.k, p.w].forEach(function (t) {
            if (!t) return;
            var s = document.createElement('span');
            s.textContent = t;
            box.appendChild(s);
        });
        return box;
    }

    var dir = document.getElementById('biz-map');
    var data = document.getElementById('biz-pins');
    if (dir && data) {
        var pins = [];
        try { pins = JSON.parse(data.textContent || '[]'); } catch (e) { pins = []; }
        var map = base(dir);
        var group = L.markerClusterGroup ? L.markerClusterGroup({ showCoverageOnHover: false }) : L.featureGroup();
        pins.forEach(function (p) { group.addLayer(L.marker([p.a, p.o], { title: p.n }).bindPopup(popup(p))); });
        map.addLayer(group);
        if (pins.length) map.fitBounds(group.getBounds(), { padding: [30, 30], maxZoom: 14 });
        else map.setView(caribbean, 3);
    }

    var form = document.getElementById('pin-map');
    if (form) {
        var lat = document.getElementById('lat'), lng = document.getElementById('lng'), moved = document.getElementById('pin-moved');
        var start = form.dataset.lat && form.dataset.lng ? [parseFloat(form.dataset.lat), parseFloat(form.dataset.lng)] : null;
        var m = base(form);
        m.setView(start || caribbean, start ? 15 : 3);
        var marker = null;
        function place(ll) {
            var p = L.latLng(ll).wrap();
            if (!marker) {
                marker = L.marker(p, { draggable: true }).addTo(m);
                marker.on('dragend', function () { place(marker.getLatLng()); });
            } else marker.setLatLng(p);
            lat.value = p.lat.toFixed(6);
            lng.value = p.lng.toFixed(6);
            moved.value = 'true';
        }
        if (start) {
            marker = L.marker(start, { draggable: true }).addTo(m);
            marker.on('dragend', function () { place(marker.getLatLng()); });
        }
        m.on('click', function (e) { place(e.latlng); });
    }
})();
