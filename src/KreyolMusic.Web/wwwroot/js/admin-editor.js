// Article text editor for /admin/articles: a small rich-text box (paragraphs, headings, bold, italic, lists,
// quotes, links). Without JavaScript the plain HTML textarea is used. The server cleans the HTML on save.
(function () {
  var source = document.querySelector('.editor-source');
  var box = document.querySelector('.editor');
  var bar = document.querySelector('.editor-toolbar');
  if (!source || !box || !bar || !document.execCommand) return;

  // The textarea holds HTML the server already cleaned.
  box.innerHTML = source.value.trim() || '<p><br></p>';
  source.hidden = true;
  box.hidden = false;
  bar.hidden = false;
  try { document.execCommand('defaultParagraphSeparator', false, 'p'); } catch (e) { /* older browsers */ }

  bar.addEventListener('click', function (ev) {
    var b = ev.target.closest('button[data-cmd]');
    if (!b) return;
    ev.preventDefault();
    box.focus();
    var cmd = b.getAttribute('data-cmd');
    if (cmd === 'createLink') {
      var url = window.prompt('Link address (https://…)', 'https://');
      if (!url || !/^(https?:\/\/|mailto:)/i.test(url)) return;
      document.execCommand('createLink', false, url);
    } else if (cmd === 'formatBlock') {
      document.execCommand('formatBlock', false, '<' + b.getAttribute('data-arg') + '>');
    } else {
      document.execCommand(cmd, false, null);
    }
  });

  // Paste as plain text, so formatting from Word or web pages doesn't come along.
  box.addEventListener('paste', function (ev) {
    var text = (ev.clipboardData || window.clipboardData).getData('text/plain');
    if (text == null) return;
    ev.preventDefault();
    var html = text.replace(/\r\n/g, '\n').split(/\n{2,}/).map(function (p) {
      var d = document.createElement('div');
      d.textContent = p.trim();
      return '<p>' + d.innerHTML.replace(/\n/g, '<br>') + '</p>';
    }).join('');
    document.execCommand('insertHTML', false, html);
  });

  var form = box.closest('form');
  form.addEventListener('submit', function () { source.value = box.innerHTML; });

  // Warn before leaving with unsaved changes.
  var dirty = false;
  form.addEventListener('input', function () { dirty = true; });
  form.addEventListener('submit', function () { dirty = false; });
  window.addEventListener('beforeunload', function (ev) { if (dirty) { ev.preventDefault(); ev.returnValue = ''; } });
})();
