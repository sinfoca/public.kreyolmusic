// Image cropper for the admin editors: after choosing a file, drag to move and use the slider to zoom.
// The file input then holds a JPEG of the visible frame: 1600 \u00d7 900 by default (article and event images), or the
// size in the cropper's data-width / data-height (square artist photos and covers).
(function () {
  var input = document.querySelector('.image-field input[type=file]');
  var box = document.querySelector('.cropper');
  if (!input || !box || !window.DataTransfer || !window.FileReader) return;
  var OUT_W = parseInt(box.getAttribute('data-width'), 10) || 1600, OUT_H = parseInt(box.getAttribute('data-height'), 10) || 900;
  var VIEW_W = Math.min(800, OUT_W), VIEW_H = Math.round(VIEW_W * OUT_H / OUT_W);
  if (VIEW_H > 600) { VIEW_H = 600; VIEW_W = Math.round(VIEW_H * OUT_W / OUT_H); }
  var SIZE = OUT_W + ' \u00d7 ' + OUT_H;
  var canvas = box.querySelector('canvas');
  var zoom = box.querySelector('input[type=range]');
  var note = box.querySelector('.crop-note');
  var ctx = canvas.getContext('2d');
  canvas.width = VIEW_W; canvas.height = VIEW_H;

  var img = null, base = 1, scale = 1, x = 0, y = 0, busy = false, original = null;

  function clamp() {
    var w = img.width * scale, h = img.height * scale;
    x = Math.min(0, Math.max(VIEW_W - w, x));
    y = Math.min(0, Math.max(VIEW_H - h, y));
  }

  function draw() {
    ctx.fillStyle = '#fff';
    ctx.fillRect(0, 0, VIEW_W, VIEW_H);
    ctx.drawImage(img, x, y, img.width * scale, img.height * scale);
  }

  var timer = null;
  function exportSoon() { clearTimeout(timer); timer = setTimeout(exportCrop, 250); }

  function exportCrop() {
    var out = document.createElement('canvas');
    out.width = OUT_W; out.height = OUT_H;
    var o = out.getContext('2d');
    o.imageSmoothingQuality = 'high';
    var k = OUT_W / VIEW_W;
    o.fillStyle = '#fff';
    o.fillRect(0, 0, OUT_W, OUT_H);
    o.drawImage(img, x * k, y * k, img.width * scale * k, img.height * scale * k);
    out.toBlob(function (blob) {
      if (!blob) return;
      var name = (original && original.name ? original.name.replace(/\.[^.]+$/, '') : 'image') + '-' + OUT_W + 'x' + OUT_H + '.jpg';
      var dt = new DataTransfer();
      dt.items.add(new File([blob], name, { type: 'image/jpeg' }));
      busy = true;
      input.files = dt.files;
      busy = false;
    }, 'image/jpeg', 0.9);
  }

  input.addEventListener('change', function () {
    if (busy) return;
    var f = input.files && input.files[0];
    if (!f || !/^image\/(jpeg|png|webp)$/.test(f.type)) { box.hidden = true; return; }
    original = f;
    var reader = new FileReader();
    reader.onload = function () {
      var i = new Image();
      i.onload = function () {
        img = i;
        base = Math.max(VIEW_W / img.width, VIEW_H / img.height);
        scale = base;
        zoom.value = '1';
        x = (VIEW_W - img.width * scale) / 2;
        y = (VIEW_H - img.height * scale) / 2;
        box.hidden = false;
        note.textContent = (img.width < OUT_W || img.height < OUT_H)
          ? 'This image is ' + img.width + ' \u00d7 ' + img.height + ', smaller than ' + SIZE + ', so it will look soft.'
          : 'Drag to move, use the slider to zoom. Saved as ' + SIZE + '.';
        draw();
        exportCrop();
      };
      i.src = reader.result;
    };
    reader.readAsDataURL(f);
  });

  zoom.addEventListener('input', function () {
    if (!img) return;
    var cx = (VIEW_W / 2 - x) / scale, cy = (VIEW_H / 2 - y) / scale;
    scale = base * parseFloat(zoom.value);
    x = VIEW_W / 2 - cx * scale;
    y = VIEW_H / 2 - cy * scale;
    clamp(); draw(); exportSoon();
  });

  var drag = null;
  canvas.addEventListener('pointerdown', function (e) {
    if (!img) return;
    canvas.setPointerCapture(e.pointerId);
    var r = canvas.getBoundingClientRect();
    drag = { px: e.clientX, py: e.clientY, x: x, y: y, k: VIEW_W / r.width };
  });
  canvas.addEventListener('pointermove', function (e) {
    if (!drag) return;
    x = drag.x + (e.clientX - drag.px) * drag.k;
    y = drag.y + (e.clientY - drag.py) * drag.k;
    clamp(); draw();
  });
  function end() { if (drag) { drag = null; exportSoon(); } }
  canvas.addEventListener('pointerup', end);
  canvas.addEventListener('pointercancel', end);

  // Arrow keys move the frame, for keyboard users.
  canvas.addEventListener('keydown', function (e) {
    if (!img) return;
    var step = e.shiftKey ? 40 : 10, moved = true;
    if (e.key === 'ArrowLeft') x += step; else if (e.key === 'ArrowRight') x -= step;
    else if (e.key === 'ArrowUp') y += step; else if (e.key === 'ArrowDown') y -= step; else moved = false;
    if (moved) { e.preventDefault(); clamp(); draw(); exportSoon(); }
  });
})();
