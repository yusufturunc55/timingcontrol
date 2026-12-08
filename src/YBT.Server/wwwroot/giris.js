// YBT Web Admin giris sayfasi (Revizyon 58). Varsayilan / sabit parola YOKTUR; ilk yonetici sunucu konsolundan olusturulur.
'use strict';
(function () {
  const form = document.getElementById('login-form');
  const error = document.getElementById('error');
  const status = document.getElementById('status');
  const submit = document.getElementById('submit');

  function showStatus(text, kind) {
    status.textContent = '';
    status.className = 'note' + (kind ? ' ' + kind : '');
    if (Array.isArray(text)) {
      text.forEach(function (part) {
        if (typeof part === 'string') status.appendChild(document.createTextNode(part));
        else { const c = document.createElement('code'); c.textContent = part.code; status.appendChild(c); }
      });
    } else status.textContent = text;
  }

  fetch('/api/v1/auth/status', { credentials: 'same-origin' })
    .then(function (r) { return r.json(); })
    .then(function (s) {
      if (!s.databaseReady) {
        showStatus('Veritabanı kullanılamıyor: ' + (s.databaseMessage || 'bilinmiyor') + ' Giriş yapılamaz.', 'bad');
        submit.disabled = true;
      } else if (s.usersExist === false) {
        showStatus(['Henüz yönetici hesabı yok. İlk yöneticiyi sunucuda oluşturun: ',
          { code: 'sudo bash /opt/ybt-server/deploy/yonetici-olustur.sh <kullanıcı-adı>' }], 'warn');
        submit.disabled = true;
      }
    })
    .catch(function () { showStatus('Sunucuya ulaşılamadı.', 'bad'); });

  form.addEventListener('submit', function (e) {
    e.preventDefault();
    error.textContent = '';
    submit.disabled = true;
    fetch('/api/v1/auth/login', {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json', 'X-YBT-Istek': '1' },
      body: JSON.stringify({ userName: document.getElementById('user').value, password: document.getElementById('pass').value })
    }).then(function (r) {
      return r.json().catch(function () { return {}; }).then(function (body) {
        if (r.ok) { window.location.replace('/'); return; }
        error.textContent = body.error || ('Giriş başarısız (HTTP ' + r.status + ').');
        document.getElementById('pass').value = '';
        submit.disabled = false;
      });
    }).catch(function () {
      error.textContent = 'Sunucuya ulaşılamadı.';
      submit.disabled = false;
    });
  });
})();
