// Contests in the admin: shows prize rows as they are needed, and copies the post before opening a social network.
(function () {
  var add = document.getElementById('add-prize');
  if (add) {
    var rows = Array.prototype.slice.call(document.querySelectorAll('.contest-prize[data-empty="true"]'));
    rows.forEach(function (r) { r.hidden = true; });
    add.hidden = rows.length === 0;
    add.addEventListener('click', function () {
      var row = rows.shift();
      row.hidden = false;
      row.querySelector('input').focus();
      add.hidden = rows.length === 0;
    });
  }
  document.querySelectorAll('a[data-copy]').forEach(function (a) {
    a.addEventListener('click', function () {
      var text = document.getElementById(a.getAttribute('data-copy'));
      var note = a.closest('div').querySelector('[data-copied]');
      function done() { if (note) note.hidden = false; }
      if (navigator.clipboard) navigator.clipboard.writeText(text.value).then(done, function () { text.select(); });
      else { text.select(); if (document.execCommand('copy')) done(); }
    });
  });
})();
