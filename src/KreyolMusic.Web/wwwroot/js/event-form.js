// Event form: an online event has no place, so its fields are hidden; any other one needs a country and a city.
// Loaded after city-pick.js, which adds the menu of towns. The server checks the same rules.
(function () {
    var online = document.getElementById('online');
    var fields = document.getElementById('place-fields');
    var country = document.getElementById('country');
    var city = document.getElementById('city');
    var pick = document.getElementById('city-pick');
    if (!online || !fields || !country || !city) return;
    function sync() {
        var place = !online.checked;
        fields.hidden = !place;
        country.required = place;
        if (pick) pick.required = place && !pick.hidden;
        city.required = place && !city.hidden;
    }
    [online, country, pick].forEach(function (el) { if (el) el.addEventListener('change', sync); });
    sync();
})();
