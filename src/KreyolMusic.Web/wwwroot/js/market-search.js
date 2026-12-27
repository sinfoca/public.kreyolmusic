// Business directory search: picking a country or city shows the results right away; a new country
// clears the city, since the City menu lists the chosen country's cities.
(function () {
    var form = document.querySelector('form.biz-search');
    if (!form) return;
    var country = form.querySelector('#biz-country');
    var city = form.querySelector('#biz-city');
    if (country) country.addEventListener('change', function () {
        if (city) city.value = '';
        form.submit();
    });
    if (city) city.addEventListener('change', function () { form.submit(); });
})();
