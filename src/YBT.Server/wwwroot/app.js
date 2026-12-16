// YBT Web Admin (Revizyon 58). Sunucudan gelen her metin textContent ile yazilir (HTML olarak yorumlanmaz).
// Gelistirilmemis bolumler menude PASIF gosterilir; calismayan ozellik calisiyormus gibi gosterilmez.
'use strict';
(function () {
  const MENU = [
    { id: 'dashboard', label: 'Dashboard', ready: true },
    { id: 'bilgisayarlar', label: 'Bilgisayarlar', ready: true },
    { id: 'readerlar', label: "Reader'lar", ready: true },
    { id: 'yarislar', label: 'Yarışlar', ready: true },
    { id: 'canli', label: 'Canlı Veriler', ready: true },
    { id: 'uzaktan', label: 'Uzaktan Yönetim', ready: true },
    { id: 'kullanicilar', label: 'Kullanıcılar', ready: true, admin: true },
    { id: 'kayitlar', label: 'Log Kayıtları', ready: true, admin: true },
    { id: 'ayarlar', label: 'Ayarlar', ready: true, admin: true }
  ];

  let me = null;
  let refreshTimer = null;
  const view = document.getElementById('view');

  // ------------------------------------------------------------------ yardimcilar
  function el(tag, attrs) {
    const e = document.createElement(tag);
    if (attrs) {
      Object.keys(attrs).forEach(function (k) {
        const v = attrs[k];
        if (v === null || v === undefined || v === false) return;
        if (k === 'text') e.textContent = v;
        else if (k === 'cls') e.className = v;
        else if (k.slice(0, 2) === 'on') e.addEventListener(k.slice(2), v);
        else e.setAttribute(k, v === true ? '' : v);
      });
    }
    for (let i = 2; i < arguments.length; i++) {
      const c = arguments[i];
      if (c === null || c === undefined || c === false) continue;
      if (Array.isArray(c)) c.forEach(function (x) { if (x) e.appendChild(typeof x === 'string' ? document.createTextNode(x) : x); });
      else e.appendChild(typeof c === 'string' || typeof c === 'number' ? document.createTextNode(String(c)) : c);
    }
    return e;
  }

  function isAdmin() { return me && me.role === 'admin'; }

  function api(method, path, body) {
    const opts = { method: method, credentials: 'same-origin', headers: { 'X-YBT-Istek': '1' } };
    if (body !== undefined) { opts.headers['Content-Type'] = 'application/json'; opts.body = JSON.stringify(body); }
    return fetch(path, opts).then(function (r) {
      if (r.status === 401) { window.location.replace('/giris.html'); return new Promise(function () {}); }
      return r.json().catch(function () { return {}; }).then(function (data) {
        if (!r.ok) {
          const err = new Error(data.error || ('İstek başarısız (HTTP ' + r.status + ').'));
          err.status = r.status;
          throw err;
        }
        return data;
      });
    });
  }

  function toast(text, bad) {
    const t = document.getElementById('toast');
    t.textContent = text;
    t.className = 'show' + (bad ? ' bad' : '');
    clearTimeout(toast.timer);
    toast.timer = setTimeout(function () { t.className = ''; }, 3500);
  }

  function fmtTime(iso) {
    if (!iso) return '—';
    const d = new Date(iso);
    return isNaN(d) ? '—' : d.toLocaleString('tr-TR');
  }

  function fmtBytes(b) {
    if (b === null || b === undefined) return '—';
    const gb = b / (1024 * 1024 * 1024);
    return gb >= 1 ? gb.toFixed(1).replace('.', ',') + ' GB' : (b / (1024 * 1024)).toFixed(0) + ' MB';
  }

  function badge(text, kind) { return el('span', { cls: 'badge ' + (kind || 'muted'), text: text }); }

  // READER RENK STANDARDI (Revizyon 71): SİYAH bağlı değil, KIRMIZI bağlı ama saati eşit değil / doğrulanmamış, YEŞİL bağlı ve saati doğrulanmış.
  // Rengi yalnızca sunucu belirler (YBT.exe ve YBT Client ile aynı kural); burada başka renk üretilmez.
  function readerLight(status, label) {
    const color = status && (status.color === 'red' || status.color === 'green') ? status.color : 'black';
    const tip = status ? status.text + (status.detail ? ' — ' + status.detail : '') : 'Bağlı değil';
    return el('span', { cls: 'reader-light ' + color, title: tip }, el('i'), label === undefined ? (status ? status.text : 'Bağlı değil') : label);
  }

  function table(headers, rows, emptyText) {
    const thead = el('thead', null, el('tr', null, headers.map(function (h) { return el('th', { text: h }); })));
    const tbody = el('tbody');
    if (rows.length === 0) tbody.appendChild(el('tr', null, el('td', { cls: 'empty', colspan: String(headers.length), text: emptyText || 'Kayıt yok.' })));
    rows.forEach(function (r) { tbody.appendChild(r); });
    return el('div', { cls: 'table-wrap' }, el('table', null, thead, tbody));
  }

  function td(content, cls) {
    const c = el('td', cls ? { cls: cls } : null);
    if (content === null || content === undefined || content === '') c.textContent = '—';
    else if (typeof content === 'string' || typeof content === 'number') c.textContent = String(content);
    else c.appendChild(content);
    return c;
  }

  function errorNote(err) { return el('div', { cls: 'note bad', text: err.message || String(err) }); }

  // ------------------------------------------------------------------ pencere (form)
  const modal = document.getElementById('modal');
  const modalForm = document.getElementById('modal-form');

  // fields: [{ name, label, type: text|password|number|select|textarea|info, value, options:[{value,text}], placeholder, help }]
  function openForm(title, fields, onSubmit, opts) {
    opts = opts || {};
    document.getElementById('modal-title').textContent = title;
    modalForm.textContent = '';
    const inputs = {};
    fields.forEach(function (f) {
      if (f.type === 'info') { modalForm.appendChild(el('div', { cls: 'note' + (f.kind ? ' ' + f.kind : ''), text: f.text })); return; }
      if (f.type === 'node') { modalForm.appendChild(f.node); return; }
      // Revizyon 98: yan yana iki giriş alanı (ör. Veri portu / Kontrol portu).
      if (f.type === 'pair') {
        const row = el('div', { cls: 'field-pair' });
        f.fields.forEach(function (g) {
          const cell = el('div', { cls: 'field-cell' });
          cell.appendChild(el('label', { for: 'f-' + g.name, text: g.label }));
          const box = el('input', { id: 'f-' + g.name, name: g.name, type: g.type || 'text', autocomplete: 'off', min: g.min || null, max: g.max || null,
            placeholder: g.placeholder || null });
          box.value = g.value === null || g.value === undefined ? '' : String(g.value);
          inputs[g.name] = box;
          cell.appendChild(box);
          row.appendChild(cell);
        });
        modalForm.appendChild(row);
        if (f.help) modalForm.appendChild(el('div', { cls: 'muted', text: f.help }));
        return;
      }
      const id = 'f-' + f.name;
      modalForm.appendChild(el('label', { for: id, text: f.label }));
      let input;
      if (f.type === 'select') {
        input = el('select', { id: id, name: f.name });
        f.options.forEach(function (o) {
          const opt = el('option', { value: String(o.value), text: o.text });
          if (String(o.value) === String(f.value === null || f.value === undefined ? '' : f.value)) opt.selected = true;
          input.appendChild(opt);
        });
      } else if (f.type === 'textarea') {
        input = el('textarea', { id: id, name: f.name, maxlength: f.maxlength || null });
        input.value = f.value || '';
      } else {
        input = el('input', { id: id, name: f.name, type: f.type || 'text', maxlength: f.maxlength || null, placeholder: f.placeholder || null,
          autocomplete: f.type === 'password' ? 'new-password' : 'off', min: f.min || null, max: f.max || null });
        input.value = f.value === null || f.value === undefined ? '' : String(f.value);
      }
      inputs[f.name] = input;
      modalForm.appendChild(input);
      if (f.help) modalForm.appendChild(el('div', { cls: 'muted', text: f.help }));
    });
    const error = el('div', { cls: 'form-error', role: 'alert' });
    modalForm.appendChild(error);
    const actions = el('div', { cls: 'modal-actions' });
    if (!opts.forced) actions.appendChild(el('button', { cls: 'btn', type: 'button', text: opts.cancelText || 'Vazgeç', onclick: closeForm }));
    if (onSubmit) actions.appendChild(el('button', { cls: 'btn primary', type: 'submit', text: opts.submitText || 'Kaydet' }));
    modalForm.appendChild(actions);
    modalForm.onsubmit = function (e) {
      e.preventDefault();
      if (!onSubmit) return;
      error.textContent = '';
      const values = {};
      Object.keys(inputs).forEach(function (k) { values[k] = inputs[k].value; });
      const btns = modalForm.querySelectorAll('button');
      btns.forEach(function (b) { b.disabled = true; });
      Promise.resolve().then(function () { return onSubmit(values); }).then(function (keepOpen) {
        if (!keepOpen) closeForm();
      }).catch(function (err) {
        error.textContent = err.message || String(err);
      }).then(function () { btns.forEach(function (b) { b.disabled = false; }); });
    };
    modal.classList.remove('hidden');
    const first = modalForm.querySelector('input, select, textarea');
    if (first) first.focus();
  }

  function closeForm() { modal.classList.add('hidden'); modalForm.textContent = ''; }

  document.addEventListener('keydown', function (e) {
    if (e.key === 'Escape' && !modal.classList.contains('hidden') && modalForm.querySelector('.modal-actions .btn:not(.primary)')) closeForm();
  });

  function passwordForm(forced) {
    openForm(forced ? 'Parolanızı değiştirmeniz gerekiyor' : 'Parolamı Değiştir', [
      forced ? { type: 'info', kind: 'warn', text: 'Hesabınız için belirlenen başlangıç parolası değiştirilmeden devam edilemez.' } : null,
      { name: 'current', label: 'Mevcut parola', type: 'password', maxlength: 256 },
      { name: 'next', label: 'Yeni parola (en az 12 karakter)', type: 'password', maxlength: 256 },
      { name: 'again', label: 'Yeni parola (tekrar)', type: 'password', maxlength: 256 }
    ].filter(Boolean), function (v) {
      if (v.next !== v.again) throw new Error('Yeni parolalar aynı değil.');
      return api('POST', '/api/v1/auth/password', { currentPassword: v.current, newPassword: v.next }).then(function () {
        toast('Parola değiştirildi. Diğer oturumlarınız kapatıldı.');
        if (forced) window.location.reload();
      });
    }, { forced: forced, submitText: 'Parolayı Değiştir' });
  }

  // ------------------------------------------------------------------ menu ve yonlendirme
  function renderMenu(active) {
    const nav = document.getElementById('menu');
    nav.textContent = '';
    MENU.forEach(function (m) {
      if (!m.ready) {
        nav.appendChild(el('div', { cls: 'off', 'aria-disabled': 'true', title: 'Bu bölüm henüz geliştirilmedi.' }, m.label, el('span', { cls: 'tag', text: 'Henüz yok' })));
        return;
      }
      if (m.admin && !isAdmin()) {
        nav.appendChild(el('div', { cls: 'off', 'aria-disabled': 'true', title: 'Yalnızca yönetici rolü.' }, m.label, el('span', { cls: 'tag', text: 'Yönetici' })));
        return;
      }
      nav.appendChild(el('a', { href: '#' + m.id, cls: m.id === active ? 'active' : null, text: m.label }));
    });
  }

  function route() {
    clearInterval(refreshTimer);
    const id = (window.location.hash || '#dashboard').slice(1);
    const item = MENU.find(function (m) { return m.id === id; }) || MENU[0];
    renderMenu(item.id);
    document.getElementById('title').textContent = item.label;
    view.textContent = '';
    if (!item.ready) { view.appendChild(el('div', { cls: 'note warn', text: 'Bu bölüm henüz geliştirilmedi.' })); return; }
    if (item.admin && !isAdmin()) { view.appendChild(el('div', { cls: 'note warn', text: 'Bu bölüm yalnızca yönetici rolündeki kullanıcılar içindir.' })); return; }
    const pages = { dashboard: dashboard, bilgisayarlar: computers, readerlar: readers, yarislar: races, canli: live, uzaktan: remote, kullanicilar: users, kayitlar: auditLog, ayarlar: settings };
    pages[item.id]();
  }

  // ------------------------------------------------------------------ Dashboard
  function usageCard(title, m, extra) {
    const card = el('div', { cls: 'card' }, el('h3', { text: title }));
    if (!m || !m.available) {
      card.appendChild(el('div', { cls: 'value muted', text: 'Ölçülemedi' }));
      card.appendChild(el('div', { cls: 'sub', text: m ? m.detail : '' }));
      return card;
    }
    const pct = Math.max(0, Math.min(100, m.percent));
    card.appendChild(el('div', { cls: 'value', text: '%' + String(m.percent).replace('.', ',') }));
    const fill = el('i', { cls: pct >= 90 ? 'bad' : pct >= 75 ? 'warn' : null });
    fill.style.width = pct + '%';
    card.appendChild(el('div', { cls: 'bar' }, fill));
    card.appendChild(el('div', { cls: 'sub', text: extra || m.detail }));
    return card;
  }

  function infoCard(title, value, sub, kind) {
    return el('div', { cls: 'card' }, el('h3', { text: title }),
      kind ? el('div', { cls: 'value' }, badge(value, kind)) : el('div', { cls: 'value', text: value }),
      sub ? el('div', { cls: 'sub', text: sub }) : null);
  }

  function dashboard() {
    function load() {
      api('GET', '/api/v1/dashboard').then(function (d) {
        if ((window.location.hash || '#dashboard') !== '#dashboard') return;
        view.textContent = '';
        const db = d.database;
        const dbOk = db.state === 'Connected';
        const schemaOk = d.schema.state === 'Current' || d.schema.state === 'Newer';
        const ntp = d.time.ntpSynchronized;
        const inv = d.inventory;
        const cards = el('div', { cls: 'cards' },
          infoCard('Sunucu durumu', d.server.status, 'Sürüm ' + d.server.version + ' (Revizyon ' + d.server.revision + ')', 'ok'),
          infoCard('Sunucu sürümü', d.server.version, d.server.os),
          infoCard('Çalışma süresi', d.server.uptime, d.server.systemUptime ? 'Sistem açık: ' + d.server.systemUptime : 'Başlangıç: ' + fmtTime(d.server.startedUtc)),
          usageCard('İşlemci kullanımı', d.cpu),
          usageCard('RAM kullanımı', d.memory, d.memory.available ? fmtBytes(d.memory.usedBytes) + ' / ' + fmtBytes(d.memory.totalBytes) : null),
          usageCard('Disk kullanımı', d.disk, d.disk.available ? fmtBytes(d.disk.usedBytes) + ' / ' + fmtBytes(d.disk.totalBytes) + ' — ' + d.disk.detail : null),
          infoCard('PostgreSQL bağlantısı', dbOk ? 'Bağlı' : db.state === 'NotConfigured' ? 'Yapılandırılmadı' : 'Bağlantı yok',
            dbOk ? 'PostgreSQL ' + db.serverVersion + ' — ' + db.database + ' (' + db.latencyMs + ' ms)' : db.message, dbOk ? 'ok' : 'bad'),
          infoCard('Veritabanı şeması', schemaOk ? 'Sürüm ' + d.schema.appliedVersion : 'Kullanılamıyor', d.schema.message, schemaOk ? (d.schema.state === 'Newer' ? 'warn' : 'ok') : 'bad'),
          infoCard('Zaman senkronizasyonu', ntp === true ? 'NTP eşitli' : ntp === false ? 'Eşitli değil' : 'Doğrulanmadı',
            'Sunucu saati (UTC): ' + String(d.time.utc || '').replace('T', ' ').substring(0, 19) + ' — ' + d.time.detail, ntp === true ? 'ok' : ntp === false ? 'bad' : 'warn'),
          infoCard('Kayıtlı bilgisayar', inv ? String(inv.computersRegistered) : '—', inv ? inv.computersEnabled + ' etkin' : 'Veritabanı kullanılamıyor'),
          infoCard('Bağlı bilgisayar', d.connectedComputers === null || d.connectedComputers === undefined ? '—' : String(d.connectedComputers),
            (d.pairedComputers === null || d.pairedComputers === undefined ? '' : d.pairedComputers + ' eşleştirilmiş. ') + d.connectionNote, d.connectedComputers > 0 ? 'ok' : null),
          infoCard("Kayıtlı reader", inv ? String(inv.readersRegistered) : '—', inv ? inv.readersEnabled + ' etkin' : 'Veritabanı kullanılamıyor'),
          infoCard("Bağlı reader", d.connectedReaders === null || d.connectedReaders === undefined ? '—' : String(d.connectedReaders), d.connectionNote),
          infoCard('Etkin yarış', d.activeRaces && d.activeRaces.length ? d.activeRaces.map(function (r) { return r.name; }).join(', ') : 'Yok',
            d.activeRaces && d.activeRaces.length ? d.activeRaces.map(function (r) { return r.stateName; }).join(', ') : null));
        view.appendChild(cards);
        if (d.readerStatus && d.readerStatus.length) {
          view.appendChild(el('h2', { cls: 'section-title', text: "Reader'lar" }));
          view.appendChild(table(['Reader', 'Bilgisayar', 'Durum', 'Ayrıntı'], d.readerStatus.map(function (r) {
            return el('tr', null, td(r.name), td(r.computer), td(readerLight(r.status)), td(r.status.detail));
          })));
        }
        view.appendChild(el('div', { cls: 'muted', text: 'Son güncelleme: ' + fmtTime(d.time.utc) + ' — 15 saniyede bir yenilenir.' }));
      }).catch(function (err) { view.textContent = ''; view.appendChild(errorNote(err)); });
    }
    load();
    refreshTimer = setInterval(load, 15000);
  }

  // ------------------------------------------------------------------ Canli Veriler (Revizyon 96)
  // Kaynaklar: merkezdeki saha ham okumalari, Agent'larin bildirdigi aktarim sayaclari, YBT'nin resmi gecisleri (anlik goruntu).
  // Sunucu sonuc hesaplamaz; olculmeyen deger "Bilinmiyor" / "—" gosterilir. Akisi durdurmak yalnizca EKRANI dondurur (veri toplama surer).
  const LIVE_STATUS = {
    valid: ['Geçerli', 'ok'], manual: ['Manuel', 'info'], unknown: ['Bilinmeyen chip', 'bad'], prestart: ['Start öncesi', 'warn'],
    repeat: ['Tekrar okuma', 'warn'], minlap: ['Min. derece dolmadan', 'warn'], notcounted: ['Sayılmadı', 'warn'], nostart: ['Start yok', 'warn'],
    waiting: ['Değerlendiriliyor', 'muted'], nosnapshot: ['Sporcu listesi yok', 'muted']
  };

  function liveNum(v) { return v === null || v === undefined ? 'Bilinmiyor' : Number(v).toLocaleString('tr-TR'); }

  function live() {
    const st = { raceId: null, tab: 'raw', paused: false, rows: [], next: null, densityAt: 0, options: null };
    const raceSel = el('select', { 'data-live': 'race' });
    const pauseBtn = el('button', { cls: 'btn', type: 'button', text: 'Ekran akışını durdur', 'data-live': 'pause' });
    const stamp = el('span', { cls: 'muted', 'data-live': 'stamp' });
    view.appendChild(el('div', { cls: 'toolbar' }, el('span', { cls: 'muted', text: 'Yarış' }), raceSel, pauseBtn, el('span', { cls: 'grow' }), stamp));
    const snapNote = el('div');
    const cards = el('div', { cls: 'cards live-cards', 'data-live': 'cards' });
    const notesBox = el('div', { cls: 'live-notes muted', 'data-live': 'notes' });
    const alertsBox = el('div', { 'data-live': 'alerts' });
    const densityBox = el('div', { cls: 'density', 'data-live': 'density' });
    const compBox = el('div', { 'data-live': 'computers' });
    const tabRaw = el('button', { cls: 'btn tab active', type: 'button', text: 'Ham Okumalar', 'data-live': 'tab-raw' });
    const tabValid = el('button', { cls: 'btn tab', type: 'button', text: 'Geçerli Geçişler', 'data-live': 'tab-valid' });
    const tableBox = el('div', { 'data-live': 'table' });
    const moreBtn = el('button', { cls: 'btn hidden', type: 'button', text: 'Daha eski kayıtlar', 'data-live': 'more' });
    const tableNote = el('div', { cls: 'muted' });

    const f = {
      distance: el('select', { 'data-filter': 'distance' }), point: el('select', { 'data-filter': 'point' }),
      computer: el('select', { 'data-filter': 'computer' }), reader: el('select', { 'data-filter': 'reader' }),
      status: el('select', { 'data-filter': 'status' }),
      chip: el('input', { type: 'search', placeholder: 'Chip', 'data-filter': 'chip' }),
      bib: el('input', { type: 'search', placeholder: 'Göğüs no', 'data-filter': 'bib' }),
      name: el('input', { type: 'search', placeholder: 'Ad soyad', 'data-filter': 'name' }),
      from: el('input', { type: 'datetime-local', title: 'Başlangıç (reader saati)', 'data-filter': 'from' }),
      to: el('input', { type: 'datetime-local', title: 'Bitiş (reader saati)', 'data-filter': 'to' })
    };
    [['', 'Bütün durumlar'], ['valid', 'Geçerli geçiş'], ['unknown', 'Bilinmeyen chip'], ['notcounted', 'Sonuca sayılmayan (start öncesi, tekrar, min. derece)'],
      ['waiting', 'YBT değerlendirmesi bekleniyor']].forEach(function (o) { f.status.appendChild(el('option', { value: o[0], text: o[1] })); });
    const applyBtn = el('button', { cls: 'btn primary', type: 'button', text: 'Süz', 'data-live': 'apply' });
    const clearBtn = el('button', { cls: 'btn', type: 'button', text: 'Temizle', 'data-live': 'clear' });
    const csvBtn = el('button', { cls: 'btn', type: 'button', text: 'CSV', 'data-live': 'csv' });
    const xlsxBtn = el('button', { cls: 'btn', type: 'button', text: 'Excel', 'data-live': 'xlsx' });

    view.appendChild(snapNote);
    view.appendChild(cards);
    view.appendChild(notesBox);
    view.appendChild(el('h2', { cls: 'section-title', text: 'Uyarılar' }));
    view.appendChild(alertsBox);
    view.appendChild(el('h2', { cls: 'section-title', text: 'Kontrol noktası yoğunluğu (son 60 dk, dakika başına okuma)' }));
    view.appendChild(densityBox);
    view.appendChild(el('h2', { cls: 'section-title', text: 'Saha bilgisayarları ve aktarım' }));
    view.appendChild(compBox);
    view.appendChild(el('h2', { cls: 'section-title', text: 'Chip akışı' }));
    view.appendChild(el('div', { cls: 'toolbar' }, tabRaw, tabValid));
    view.appendChild(el('div', { cls: 'toolbar live-filters' }, f.distance, f.point, f.computer, f.reader, f.status, f.chip, f.bib, f.name, f.from, f.to,
      applyBtn, clearBtn, el('span', { cls: 'grow' }), csvBtn, xlsxBtn));
    view.appendChild(tableBox);
    view.appendChild(el('div', { cls: 'toolbar' }, moreBtn, tableNote));

    function query(extra) {
      const q = new URLSearchParams();
      q.set('tab', st.tab);
      Object.keys(f).forEach(function (k) {
        if (k === 'status' && st.tab === 'valid') return;
        const v = f[k].value.trim();
        if (v) q.set(k, v);
      });
      Object.keys(extra || {}).forEach(function (k) { q.set(k, extra[k]); });
      return q.toString();
    }

    function fillSelect(sel, items, all, valueOf, textOf) {
      const keep = sel.value;
      sel.textContent = '';
      sel.appendChild(el('option', { value: '', text: all }));
      items.forEach(function (i) { sel.appendChild(el('option', { value: String(valueOf(i)), text: textOf(i) })); });
      sel.value = keep;
      if (sel.value !== keep) sel.value = '';
    }

    function card(title, value, sub, kind, key) {
      return el('div', { cls: 'card', 'data-counter': key }, el('h3', { text: title }),
        el('div', { cls: 'value' + (kind ? ' ' + kind : ''), text: value }), sub ? el('div', { cls: 'sub', text: sub }) : null);
    }

    function drawSummary(s) {
      const c = s.counters;
      snapNote.textContent = '';
      if (!s.snapshot) snapNote.appendChild(el('div', { cls: 'note warn', text: 'YBT\'den canlı sporcu / geçiş bilgisi gelmedi: geçerli geçiş ve bilinmeyen chip sayıları hesaplanamaz. '
        + 'YBT.exe\'de bu yarış açık, merkezi sunucuya gönderilmiş ve sunucuyla eşleştirilmiş olmalı.' }));
      else if (s.snapshot.stale) snapNote.appendChild(el('div', { cls: 'note warn', text: 'YBT\'nin son canlı bilgisi ' + s.snapshot.ageSeconds + ' sn önce geldi (güncel değil). Geçerli geçiş sayıları son bilinen değerdir.' }));
      cards.textContent = '';
      cards.appendChild(card('Toplam ham chip okuması', liveNum(c.rawTotal), 'Saha bilgisayarlarından merkeze gelen', null, 'raw'));
      cards.appendChild(card('Sunucuya aktarılan', liveNum(c.transferred), 'Merkezde kayıtlı (mükerrersiz)', null, 'transferred'));
      cards.appendChild(card('Aktarım bekleyen', liveNum(c.pending.value), c.pending.value === null ? 'Çevrimiçi bilgisayar bildirimi yok'
        : c.pending.reporting + ' bilgisayar bildirdi' + (c.pending.offlineLastKnown ? ' — çevrimdışı (son bilinen): ' + c.pending.offlineLastKnown : ''),
        c.pending.value > 0 ? 'warn' : null, 'pending'));
      cards.appendChild(card('Geçerli sporcu geçişi', liveNum(c.validPasses), c.validPasses === null ? 'YBT bilgisi yok' : 'Chip ' + liveNum(c.chipPasses) + ', manuel ' + liveNum(c.manualPasses) + ' (YBT resmi)', null, 'valid'));
      cards.appendChild(card('Bilinmeyen chip', liveNum(c.unknownChips), c.unknownChips === null ? 'YBT bilgisi yok' : liveNum(c.unknownReads) + ' okuma', c.unknownChips > 0 ? 'bad' : null, 'unknown'));
      cards.appendChild(card('Bağlı bilgisayar', c.computers.online + ' / ' + c.computers.total, 'Son 30 sn içinde heartbeat', c.computers.online < c.computers.total ? 'bad' : null, 'computers'));
      cards.appendChild(card('Bağlı reader', c.readers.connected + ' / ' + c.readers.total, 'Güncel durum bildirimi', c.readers.connected < c.readers.total ? 'bad' : null, 'readers'));
      cards.appendChild(card('Son 1 dakikadaki okuma', liveNum(c.lastMinute), 'Merkeze son 60 sn\'de ulaşan', null, 'lastminute'));
      cards.appendChild(card('Aktarım hatası', liveNum(c.transferErrors.value), c.transferErrors.value === null ? 'Çevrimiçi bilgisayar bildirimi yok'
        : c.transferErrors.computers + ' bilgisayarda sorun', c.transferErrors.value > 0 || c.transferErrors.computers > 0 ? 'bad' : null, 'errors'));

      notesBox.textContent = '';
      (s.notes || []).forEach(function (n) { notesBox.appendChild(el('div', { text: '\u2022 ' + n })); });
      compBox.textContent = '';
      compBox.appendChild(table(['Bilgisayar', 'Durum', 'Yerel okuma', 'Gönderilen', 'Bekleyen', 'Reddedilen', 'Merkezdeki okuma', 'Geçen sporcu (yerel)', 'Son aktarım', 'Not'],
        s.computers.map(function (p) {
          const tr = el('tr', p.current ? null : { cls: 'stale' }, td(p.name), td(badge(p.online ? '\u25CF Çevrimiçi' : '\u25CF Çevrimdışı', p.online ? 'ok' : 'bad')),
            td(p.localTotal), td(p.sent), td(p.pending), td(p.rejected), td(p.serverReads),
            td(p.passedLocal ? (p.passedLocal.total === null ? 'sayılamadı' : p.passedLocal.total) + (p.passedLocal.current ? '' : ' (son bilinen)') : '—'),
            td(fmtTime(p.lastTransferUtc)), td((p.message ? p.message + ' ' : '') + (p.note || '')));
          return tr;
        }), 'Bu yarışa atanmış ya da okuma göndermiş saha bilgisayarı yok.'));
      stamp.textContent = 'Son güncelleme: ' + fmtTime(s.generatedUtc) + (st.paused ? ' — EKRAN DURDURULDU (veri toplama sürüyor)' : ' — 3 sn\'de bir');
    }

    function drawAlerts(a) {
      alertsBox.textContent = '';
      if (!a.alerts.length) { alertsBox.appendChild(el('div', { cls: 'muted', text: 'Uyarı yok.' })); return; }
      alertsBox.appendChild(table(['Nokta', 'Durum', 'Açıklama', 'Son okuma', 'Okuma'], a.alerts.map(function (x) {
        const kind = x.level === 'bad' ? 'bad' : x.level === 'warn' ? 'warn' : 'info';
        return el('tr', { 'data-alert': x.kind }, td(x.point), td(badge(x.level === 'bad' ? 'Arıza' : x.level === 'warn' ? 'Uyarı' : 'Bilgi', kind)), td(x.text),
          td(fmtTime(x.lastReadUtc)), td(x.reads));
      })));
    }

    function drawDensity(d) {
      densityBox.textContent = '';
      const max = Math.max(1, Math.max.apply(null, d.series.map(function (s) { return Math.max.apply(null, s.counts.concat([0])); })));
      d.series.forEach(function (s) {
        const ns = 'http://www.w3.org/2000/svg';
        const svg = document.createElementNS(ns, 'svg');
        svg.setAttribute('viewBox', '0 0 ' + (d.minutes * 6) + ' 40');
        svg.setAttribute('preserveAspectRatio', 'none');
        svg.setAttribute('class', 'spark');
        s.counts.forEach(function (n, i) {
          if (!n) return;
          const h = Math.max(2, Math.round(38 * n / max));
          const r = document.createElementNS(ns, 'rect');
          r.setAttribute('x', String(i * 6)); r.setAttribute('y', String(40 - h)); r.setAttribute('width', '5'); r.setAttribute('height', String(h));
          const t = document.createElementNS(ns, 'title');
          t.textContent = new Date(new Date(d.startUtc).getTime() + i * 60000).toLocaleTimeString('tr-TR', { hour: '2-digit', minute: '2-digit' }) + ' — ' + n + ' okuma';
          r.appendChild(t);
          svg.appendChild(r);
        });
        densityBox.appendChild(el('div', { cls: 'density-row' }, el('span', { cls: 'density-name', text: s.name }), svg, el('span', { cls: 'density-total', text: String(s.total) })));
      });
      densityBox.appendChild(el('div', { cls: 'muted', text: d.note }));
    }

    function statusBadge(r) {
      const s = LIVE_STATUS[r.status] || [r.status, 'muted'];
      return el('span', { cls: 'badge ' + s[1], title: r.statusText, text: s[0] });
    }

    function drawTable() {
      tableBox.textContent = '';
      tableBox.appendChild(table(['Sıra No', 'Chip No', 'Göğüs No', 'Ad Soyad', 'Mesafe', 'Kontrol Noktası', 'Bilgisayar', 'Reader', 'Gerçek Geçiş Saati',
        'Gun Time Geçiş Derecesi', 'Sunucuya Ulaşma Saati', 'Aktarım Gecikmesi', 'Veri Durumu'], st.rows.map(function (r, i) {
        return el('tr', { 'data-status': r.status }, td(String(i + 1)), td(r.chip, 'mono'), td(r.bib), td(r.name), td(r.distance), td(r.point), td(r.computer), td(r.reader),
          td(r.readerTime, 'mono'), td(r.degree, 'mono'), td(fmtTime(r.storedUtc)), td(r.delaySeconds === null || r.delaySeconds === undefined ? '' : String(r.delaySeconds).replace('.', ',') + ' sn'),
          td(statusBadge(r)));
      }), st.tab === 'valid' ? 'Geçerli geçiş yok.' : 'Okuma yok.'));
      moreBtn.classList.toggle('hidden', st.next === null || st.next === undefined);
    }

    function loadTable(append) {
      if (!st.raceId) return Promise.resolve();
      const extra = { limit: '200' };
      if (append && st.next !== null && st.next !== undefined) extra.before = String(st.next);
      return api('GET', '/api/v1/live/' + st.raceId + '/reads?' + query(extra)).then(function (d) {
        if (!st.options) {
          st.options = d.options;
          fillSelect(f.distance, d.options.distances, 'Bütün mesafeler', function (x) { return x.uid; }, function (x) { return x.name; });
          fillSelect(f.point, d.options.points, 'Bütün noktalar', function (x) { return x.uid; }, function (x) { return x.name; });
          fillSelect(f.computer, d.options.computers, 'Bütün bilgisayarlar', function (x) { return x.id; }, function (x) { return x.name; });
          fillSelect(f.reader, d.options.readers, "Bütün reader'lar", function (x) { return x.uid; }, function (x) { return x.name; });
        }
        st.rows = append ? st.rows.concat(d.rows) : d.rows;
        st.next = d.next;
        tableNote.textContent = d.note || '';
        drawTable();
      });
    }

    function refresh(force) {
      if (!st.raceId || (st.paused && !force) || (window.location.hash || '') !== '#canli') return;
      const jobs = [
        api('GET', '/api/v1/live/' + st.raceId + '/summary').then(drawSummary),
        api('GET', '/api/v1/live/' + st.raceId + '/alerts').then(drawAlerts),
        loadTable(false)
      ];
      if (force || Date.now() - st.densityAt > 30000) {
        st.densityAt = Date.now();
        jobs.push(api('GET', '/api/v1/live/' + st.raceId + '/density?minutes=60').then(drawDensity));
      }
      Promise.all(jobs).catch(function (err) { snapNote.textContent = ''; snapNote.appendChild(errorNote(err)); });
    }

    function setTab(tab) {
      st.tab = tab;
      tabRaw.classList.toggle('active', tab === 'raw');
      tabValid.classList.toggle('active', tab === 'valid');
      f.status.disabled = tab === 'valid';
      st.next = null;
      loadTable(false).catch(function (err) { tableBox.textContent = ''; tableBox.appendChild(errorNote(err)); });
    }

    function download(format) {
      if (!st.raceId) return;
      const a = el('a', { href: '/api/v1/live/' + st.raceId + '/export?' + query({ format: format, tz: String(new Date().getTimezoneOffset()) }), download: '' });
      document.body.appendChild(a);
      a.click();
      a.remove();
      toast((format === 'xlsx' ? 'Excel' : 'CSV') + ' dosyası hazırlanıyor (süzgeçteki bütün kayıtlar).');
    }

    tabRaw.addEventListener('click', function () { setTab('raw'); });
    tabValid.addEventListener('click', function () { setTab('valid'); });
    applyBtn.addEventListener('click', function () { st.next = null; loadTable(false).catch(function (err) { toast(err.message, true); }); });
    clearBtn.addEventListener('click', function () { Object.keys(f).forEach(function (k) { f[k].value = ''; }); st.next = null; loadTable(false); });
    moreBtn.addEventListener('click', function () { loadTable(true).catch(function (err) { toast(err.message, true); }); });
    csvBtn.addEventListener('click', function () { download('csv'); });
    xlsxBtn.addEventListener('click', function () { download('xlsx'); });
    pauseBtn.addEventListener('click', function () {
      st.paused = !st.paused;
      pauseBtn.textContent = st.paused ? 'Ekran akışını sürdür' : 'Ekran akışını durdur';
      pauseBtn.classList.toggle('primary', st.paused);
      if (!st.paused) refresh(true);
      else stamp.textContent = 'EKRAN DURDURULDU — veri toplama ve aktarım sürüyor.';
    });
    raceSel.addEventListener('change', function () { st.raceId = raceSel.value; st.options = null; st.rows = []; st.next = null; refresh(true); });

    api('GET', '/api/v1/races').then(function (list) {
      if (!list.length) { view.appendChild(el('div', { cls: 'note warn', text: 'Merkezi sunucuda yarış yok. YBT.exe\'den yarışı sunucuya gönderin.' })); return; }
      const order = { running: 0, active: 1, stored: 2, finished: 3 };
      list.slice().sort(function (a, b) { return (order[a.state] - order[b.state]) || (b.id - a.id); }).forEach(function (r) {
        raceSel.appendChild(el('option', { value: String(r.id), text: r.name + ' (' + r.stateName + ')' }));
      });
      st.raceId = raceSel.value;
      refresh(true);
      refreshTimer = setInterval(refresh, 3000);
    }).catch(function (err) { view.appendChild(errorNote(err)); });
  }

  // ------------------------------------------------------------------ Uzaktan Yönetim (Revizyon 96, 2. aşama)
  // Komutlar YALNIZCA sunucunun tanımlı listesinden; Agent'a heartbeat ile gider (saha bilgisayarında port açılmaz). "Başarılı" yalnızca Agent
  // işlemi tamamlayıp bildirdiğinde yazılır. Riskli işlemler uyarı + açık onay ister; yarış sırasında yasak işlemi sunucu reddeder.
  function newRequestId() {
    if (window.crypto && window.crypto.randomUUID) return window.crypto.randomUUID();
    const b = new Uint8Array(16);
    window.crypto.getRandomValues(b);
    return Array.prototype.map.call(b, function (x) { return ('0' + x.toString(16)).slice(-2); }).join('');
  }

  function remoteLight(r) {
    // Turuncu yalnızca sunucu "startReady" dediğinde (reader yeşil + YBT.exe'de START hazırlığı etkin). Diğer renkler ortak standarttan.
    const color = r.color === 'orange' ? 'orange' : r.color === 'green' ? 'green' : r.color === 'red' ? 'red' : 'black';
    return el('span', { cls: 'reader-light ' + color, title: r.colorName + (r.status && r.status.detail ? ' — ' + r.status.detail : '') }, el('i'), r.name);
  }

  function pctText(v) { return v === null || v === undefined ? '—' : String(v).replace('.', ',') + ' %'; }
  function mbText(used, total) {
    if (used === null || used === undefined || !total) return '—';
    return (used / 1024).toFixed(1).replace('.', ',') + ' / ' + (total / 1024).toFixed(1).replace('.', ',') + ' GB';
  }
  function gbText(mb) { return mb === null || mb === undefined ? '—' : (mb / 1024).toFixed(1).replace('.', ',') + ' GB'; }
  function numText(v) { return v === null || v === undefined ? '—' : Number(v).toLocaleString('tr-TR'); }
  // Kart için kısa zaman: bugünse yalnızca saat, değilse tarih + saat.
  function fmtShort(iso) {
    if (!iso) return '—';
    const d = new Date(iso);
    if (isNaN(d)) return '—';
    return d.toDateString() === new Date().toDateString() ? d.toLocaleTimeString('tr-TR') : d.toLocaleString('tr-TR');
  }

  function commandBadge(c) {
    const kind = c.state === 'succeeded' ? 'ok' : c.state === 'failed' || c.state === 'timeout' ? 'bad' : c.state === 'cancelled' ? 'muted' : 'info';
    return badge(c.stateName, kind);
  }

  function resultNode(c) {
    const box = el('div');
    box.appendChild(el('div', { text: c.message || '—' }));
    const r = c.result;
    if (!r || typeof r !== 'object') return box;
    if (Array.isArray(r.lines)) {
      box.appendChild(el('pre', { cls: 'log-lines', text: r.lines.join('\n') }));
      return box;
    }
    if (Array.isArray(r.reads)) {
      box.appendChild(table(['No', 'Chip', 'Reader saati', 'Alınma', 'Aktarım'], r.reads.map(function (x) {
        return el('tr', null, td(String(x.no)), td(x.chip, 'mono'), td(x.readerTime, 'mono'), td(fmtTime(x.receivedUtc)),
          td(x.transfer === 'sent' ? 'Aktarıldı' : x.transfer === 'rejected' ? 'Reddedildi' : 'Bekliyor'));
      }), 'Okuma yok.'));
      return box;
    }
    const kv = el('div', { cls: 'kv' });
    Object.keys(r).forEach(function (k) {
      const v = r[k];
      kv.appendChild(el('div', { text: k }));
      kv.appendChild(el('div', { cls: 'mono', text: v === null || v === undefined ? '—' : typeof v === 'object' ? JSON.stringify(v) : String(v) }));
    });
    box.appendChild(kv);
    return box;
  }

  function showResult(c) {
    openForm(c.commandName + ' — ' + c.computer + (c.reader ? ' / ' + c.reader : ''), [
      { type: 'node', node: el('div', { cls: 'kv' },
        el('div', { text: 'Durum' }), el('div', null, commandBadge(c)),
        el('div', { text: 'Gönderen' }), el('div', { text: c.createdBy }),
        el('div', { text: 'Gönderilme' }), el('div', { text: fmtTime(c.createdUtc) }),
        el('div', { text: 'Cihaza ulaşma' }), el('div', { text: fmtTime(c.deliveredUtc) }),
        el('div', { text: 'Başlama' }), el('div', { text: fmtTime(c.startedUtc) }),
        el('div', { text: 'Tamamlanma' }), el('div', { text: fmtTime(c.completedUtc) }),
        el('div', { text: 'Geçerlilik sonu' }), el('div', { text: fmtTime(c.expiresUtc) })) },
      { type: 'node', node: el('h3', { cls: 'section-title', text: 'Sonuç' }) },
      { type: 'node', node: resultNode(c) }
    ], null, { cancelText: 'Kapat' });
  }

  function remote() {
    const st = { data: null, selected: null, detail: null, catalog: [], filter: '', busy: false };
    const search = el('input', { type: 'search', placeholder: 'Ara (bilgisayar, reader, yarış)…', 'data-remote': 'search' });
    const stamp = el('span', { cls: 'muted', 'data-remote': 'stamp' });
    view.appendChild(el('div', { cls: 'toolbar' }, search, el('span', { cls: 'grow' }), stamp));
    view.appendChild(el('div', { cls: 'note', text: 'Komutlar saha bilgisayarındaki YBT Agent\'a mevcut güvenli sunucu bağlantısıyla (heartbeat) iletilir; saha bilgisayarında yeni port açılmaz. '
      + 'Yalnızca tanımlı YBT komutları gönderilebilir. Bir işlem yalnızca Agent onu tamamlayıp sonucunu bildirdiğinde "Başarılı" görünür. '
      + 'Çevrimdışı bilgisayarın bilgileri "son bilinen" olarak soluk gösterilir ve güncel değildir.' }));
    if (!isAdmin()) view.appendChild(el('div', { cls: 'note warn', text: 'Komut göndermek yalnızca yönetici rolündeki kullanıcılara açıktır. Bu ekranı yalnızca görüntüleyebilirsiniz.' }));
    const grid = el('div', { cls: 'remote-grid', 'data-remote': 'grid' });
    const detailBox = el('div', { 'data-remote': 'detail' });
    view.appendChild(grid);
    view.appendChild(detailBox);
    search.addEventListener('input', function () { st.filter = search.value.trim().toLocaleLowerCase('tr-TR'); renderGrid(); });

    function computerCard(c) {
      const h = c.health;
      const stale = c.connection !== 'online';
      const card = el('button', { type: 'button', cls: 'remote-card' + (stale ? ' stale' : '') + (st.selected === c.id ? ' selected' : ''), 'data-pc': String(c.id),
        onclick: function () { st.selected = c.id; renderGrid(); loadDetail(); } });
      card.appendChild(el('div', { cls: 'remote-card-head' }, el('b', { text: c.name }),
        badge(c.connectionName, c.connection === 'online' ? 'ok' : c.connection === 'offline' ? 'bad' : 'muted')));
      card.appendChild(el('div', { cls: 'muted', text: (c.ip || 'IP bilinmiyor') + ' · son bağlantı ' + fmtShort(c.lastSeenUtc) }));
      card.appendChild(el('div', { cls: 'remote-line', text: c.race ? c.race.name + ' (' + c.race.stateName + ')' + (c.points.length ? ' · ' + c.points.join(', ') : '') : 'Atanmış etkin yarış yok' }));
      const lights = el('div', { cls: 'remote-readers' });
      c.readers.forEach(function (r) { lights.appendChild(remoteLight(r)); });
      if (!c.readers.length) lights.appendChild(el('span', { cls: 'muted', text: 'Atanmış reader yok' }));
      card.appendChild(lights);
      if (h) {
        card.appendChild(el('div', { cls: 'remote-line muted', text: 'CPU ' + pctText(h.cpuPercent) + ' · RAM ' + mbText(h.memoryUsedMb, h.memoryTotalMb) + ' · Disk ' + gbText(h.diskFreeMb) + ' boş' }));
        card.appendChild(el('div', { cls: 'remote-line muted', text: 'Agent ' + (h.agentVersion || '—') + ' · Client ' + (h.clientVersion || '—')
          + ' (' + (h.clientRunning === true ? 'açık' : h.clientRunning === false ? 'kapalı' : 'bilinmiyor') + ')' }));
      } else {
        card.appendChild(el('div', { cls: 'remote-line muted', text: 'Sağlık bilgisi yok (Agent uzaktan yönetimi desteklemiyor ya da hiç bağlanmadı).' }));
      }
      if (c.counters) {
        card.appendChild(el('div', { cls: 'remote-line' + (c.counters.current ? '' : ' muted'),
          text: (c.counters.current ? '' : 'Son bilinen: ') + 'okunan ' + numText(c.counters.localTotal) + ' · aktarılan ' + numText(c.counters.sent) + ' · bekleyen ' + numText(c.counters.pending) }));
      }
      if (c.activeCommands) card.appendChild(badge(c.activeCommands + ' komut sürüyor', 'info'));
      return card;
    }

    function renderGrid() {
      grid.textContent = '';
      if (!st.data) return;
      const list = st.data.computers.filter(function (c) {
        if (!st.filter) return true;
        return [c.name, c.ip, c.race ? c.race.name : '', c.readers.map(function (r) { return r.name; }).join(' ')].join(' ').toLocaleLowerCase('tr-TR').indexOf(st.filter) >= 0;
      });
      if (!list.length) grid.appendChild(el('div', { cls: 'note', text: 'Bilgisayar yok.' }));
      list.forEach(function (c) { grid.appendChild(computerCard(c)); });
    }

    function load() {
      return api('GET', '/api/v1/remote/computers').then(function (d) {
        st.data = d;
        st.catalog = d.catalog;
        stamp.textContent = 'Güncellendi: ' + fmtTime(d.generatedUtc);
        renderGrid();
      }).catch(function (err) { grid.textContent = ''; grid.appendChild(errorNote(err)); });
    }

    function spec(code) { return st.catalog.find(function (s) { return s.code === code; }); }

    function send(pc, readerUid, code, readerName) {
      const s = spec(code);
      const body = { requestId: newRequestId(), computerId: pc.id, readerUid: readerUid || null, command: code, confirm: false };
      return api('POST', '/api/v1/remote/commands/check', body).then(function (chk) {
        const needModal = chk.needsConfirm || !chk.allowed || chk.warnings.length > 0;
        if (!needModal) return post(body);
        const fields = [
          { type: 'info', text: 'Hedef: ' + (chk.target || pc.name) + (readerName ? '' : '') },
          { type: 'info', text: 'Yarış durumu: ' + ({ running: 'yarış sürüyor', active: 'yarış etkin (start bekliyor)', stored: 'etkin yarış yok', finished: 'yarış bitti' }[chk.raceState] || chk.raceState) }
        ];
        if (chk.blocker) fields.push({ type: 'info', kind: 'bad', text: chk.blocker });
        chk.warnings.forEach(function (w) { fields.push({ type: 'info', kind: 'warn', text: w }); });
        let confirmBox = null;
        if (chk.allowed && chk.needsConfirm) {
          confirmBox = el('input', { type: 'checkbox', 'data-remote': 'confirm' });
          fields.push({ type: 'node', node: el('label', { cls: 'check' }, confirmBox, 'Uyarıları okudum; bu işlemi onaylıyorum.') });
        }
        fields.push({ type: 'info', text: 'Geçerlilik: ' + Math.round(chk.expiresSeconds / 60 * 10) / 10 + ' dk. Bilgisayar bu sürede almazsa komut zaman aşımına uğrar ve SONRADAN UYGULANMAZ.' });
        openForm((s ? s.name : chk.commandName), fields, chk.allowed ? function () {
          if (confirmBox && !confirmBox.checked) throw new Error('Riskli işlem için onay kutusunu işaretleyin.');
          body.confirm = !!confirmBox;
          return post(body);
        } : null, { submitText: chk.needsConfirm ? 'Onayla ve Gönder' : 'Gönder', cancelText: chk.allowed ? 'Vazgeç' : 'Kapat' });
      }).catch(function (err) { toast(err.message, true); });
    }

    function post(body) {
      return api('POST', '/api/v1/remote/commands', body).then(function (c) {
        toast('"' + c.commandName + '" gönderildi (' + c.stateName + ').');
        loadDetail();
      });
    }

    function cancel(c) {
      api('POST', '/api/v1/remote/commands/' + c.uid + '/cancel').then(function () { toast('Komut iptal edildi.'); loadDetail(); })
        .catch(function (err) { toast(err.message, true); });
    }

    function cmdButton(pc, code, readerUid, readerName) {
      const s = spec(code);
      if (!s) return null;
      return el('button', { cls: 'btn small' + (s.risky ? ' danger' : ''), type: 'button', text: s.name, 'data-cmd': code, title: s.risky ? 'Riskli işlem: onay ister' : null,
        disabled: !isAdmin() || !pc.supportsCommands, onclick: function () { send(pc, readerUid, code, readerName); } });
    }

    function renderDetail() {
      detailBox.textContent = '';
      const d = st.detail;
      if (!d) return;
      const pc = d.computer;
      const h = pc.health;
      detailBox.appendChild(el('h2', { cls: 'section-title', text: pc.name + ' — yönetim paneli' }));
      if (!pc.supportsCommands) detailBox.appendChild(el('div', { cls: 'note warn', text: 'Bu bilgisayardaki Agent uzaktan komutu desteklemiyor (eski sürüm) ya da henüz bağlanmadı. Komut gönderilemez.' }));
      if (pc.connection !== 'online') detailBox.appendChild(el('div', { cls: 'note warn', text: 'Bilgisayar çevrimdışı: aşağıdaki bilgiler son bilinen değerlerdir. Gönderilen komut yalnızca geçerlilik süresi içinde bağlanırsa uygulanır.' }));
      const kv = el('div', { cls: 'kv' });
      function row(k, v) { kv.appendChild(el('div', { text: k })); kv.appendChild(el('div', { text: v === null || v === undefined || v === '' ? '—' : String(v) })); }
      row('Bağlantı', pc.connectionName + ' (son ' + fmtTime(pc.lastSeenUtc) + ')');
      row('IP / Windows adı', (pc.ip || '—') + ' / ' + (pc.machineName || '—'));
      row('Yarış', pc.race ? pc.race.name + ' (' + pc.race.stateName + ')' : null);
      row('Mesafe / kontrol noktası', (pc.distances.join(', ') || '—') + ' / ' + (pc.points.join(', ') || '—'));
      if (h) {
        row('İşletim sistemi', h.os);
        row('Agent', (h.agentVersion || '—') + ' · ' + h.serviceState + (h.agentStartedUtc ? ' · başlangıç ' + fmtTime(h.agentStartedUtc) : ''));
        row('Client', (h.clientVersion || '—') + ' · ' + (h.clientRunning === true ? 'çalışıyor' : h.clientRunning === false ? 'çalışmıyor' : 'bilinmiyor')
          + (h.clientSeenUtc ? ' (son bildirim ' + fmtTime(h.clientSeenUtc) + ')' : ''));
        row('İşlemci / bellek', pctText(h.cpuPercent) + ' · ' + mbText(h.memoryUsedMb, h.memoryTotalMb));
        row('Disk (' + (h.diskDrive || '—') + ')', gbText(h.diskFreeMb) + ' boş / ' + gbText(h.diskTotalMb));
        row('Sağlık bildirimi', fmtTime(h.reportedUtc) + (h.current ? '' : ' (güncel değil)'));
      }
      if (pc.counters) row((pc.counters.current ? '' : 'Son bilinen ') + 'chip sayaçları', 'okunan ' + numText(pc.counters.localTotal) + ' · aktarılan ' + numText(pc.counters.sent)
        + ' · bekleyen ' + numText(pc.counters.pending) + ' · reddedilen ' + numText(pc.counters.rejected) + ' · son aktarım ' + fmtTime(pc.counters.lastTransferUtc));
      detailBox.appendChild(kv);

      detailBox.appendChild(el('h3', { cls: 'section-title', text: 'Agent ve Client' }));
      const bar = el('div', { cls: 'toolbar remote-buttons' });
      st.catalog.filter(function (s) { return s.group !== 'reader'; }).forEach(function (s) { bar.appendChild(cmdButton(pc, s.code, null, null)); });
      detailBox.appendChild(bar);

      detailBox.appendChild(el('h3', { cls: 'section-title', text: 'Reader\'lar' }));
      const readerCmds = st.catalog.filter(function (s) { return s.group === 'reader'; });
      detailBox.appendChild(table(['Reader', 'IP · veri / kontrol portu', 'Durum', 'İşlem'], pc.readers.map(function (r) {
        const sel = el('select', { 'data-reader-cmd': r.uid });
        readerCmds.forEach(function (s) { sel.appendChild(el('option', { value: s.code, text: s.name + (s.risky ? ' (onay ister)' : '') })); });
        const go = el('button', { cls: 'btn small primary', type: 'button', text: 'Uygula', disabled: !isAdmin() || !pc.supportsCommands,
          onclick: function () { send(pc, r.uid, sel.value, r.name); } });
        return el('tr', null, td(remoteLight(r)), td((r.ip || '—') + ' · veri ' + (r.dataPort || r.port || 10000) + ' · kontrol ' + (r.controlPort || 9999), 'mono'),
          td(r.colorName + (r.paused ? ' · bağlantı Web Admin\'den kesildi' : '') + (r.status && r.status.text ? ' · ' + r.status.text : '')),
          td(el('span', { cls: 'remote-reader-actions' }, sel, go), 'actions'));
      }), 'Bu bilgisayara atanmış reader yok.'));

      detailBox.appendChild(el('h3', { cls: 'section-title', text: 'Son komutlar' }));
      detailBox.appendChild(table(['Komut', 'Hedef', 'Durum', 'Gönderen', 'Gönderilme', 'Tamamlanma', 'Sonuç', ''], d.commands.map(function (c) {
        return el('tr', null, td(c.commandName), td(c.reader || 'Bilgisayar'), td(commandBadge(c)), td(c.createdBy), td(fmtTime(c.createdUtc)), td(fmtTime(c.completedUtc)),
          td(c.message), td(el('span', null,
            el('button', { cls: 'btn small', type: 'button', text: 'Ayrıntı', onclick: function () { showResult(c); } }),
            c.state === 'pending' && isAdmin() ? el('button', { cls: 'btn small danger', type: 'button', text: 'İptal', onclick: function () { cancel(c); } }) : null), 'actions'));
      }), 'Bu bilgisayara henüz komut gönderilmedi.'));
    }

    function loadDetail() {
      if (!st.selected) return Promise.resolve();
      return api('GET', '/api/v1/remote/computers/' + st.selected).then(function (d) {
        st.detail = d;
        renderDetail();
      }).catch(function (err) { detailBox.textContent = ''; detailBox.appendChild(errorNote(err)); });
    }

    load();
    let tick = 0;
    refreshTimer = setInterval(function () {
      tick++;
      // Etkin komut varken ayrıntı 3 sn'de, liste 9 sn'de bir yenilenir; açık pencere (onay) varken ekran yeniden çizilmez.
      if (!modal.classList.contains('hidden')) return;
      const active = st.detail && st.detail.commands.some(function (c) { return !c.final; });
      if (active || tick % 3 === 0) loadDetail();
      if (tick % 3 === 0) load();
    }, 3000);
  }

  // ------------------------------------------------------------------ Bilgisayarlar
  function filterBar(onChange, addLabel, onAdd) {
    const search = el('input', { type: 'search', placeholder: 'Ara (ad, adres, açıklama)…' });
    const showOff = el('input', { type: 'checkbox' });
    search.addEventListener('input', onChange);
    showOff.addEventListener('change', onChange);
    const bar = el('div', { cls: 'toolbar' },
      isAdmin() && onAdd ? el('button', { cls: 'btn primary', type: 'button', text: addLabel, onclick: onAdd }) : null,
      search, el('label', { cls: 'check' }, showOff, 'Devre dışı olanları göster'), el('span', { cls: 'grow' }));
    return { bar: bar, text: function () { return search.value.trim().toLocaleLowerCase('tr-TR'); }, showOff: function () { return showOff.checked; } };
  }

  function matches(text, values) {
    if (!text) return true;
    return values.some(function (v) { return v && String(v).toLocaleLowerCase('tr-TR').indexOf(text) >= 0; });
  }

  function shortUid(uid) { return el('span', { cls: 'mono', title: uid, text: uid.slice(0, 8) + '…' }); }

  // Revizyon 70: merkezi bağlantı durumu (gerçek heartbeat): yeşil çevrimiçi, kırmızı çevrimdışı, gri henüz eşleştirilmemiş.
  function linkBadge(link) {
    const kind = link.connection === 'online' ? 'ok' : link.connection === 'offline' ? 'bad' : 'muted';
    return el('span', { cls: 'badge ' + kind, text: '\u25CF ' + link.connectionName });
  }

  function linkDetails(link) {
    if (!link.paired) {
      return link.pendingCodeExpiresUtc ? el('span', { cls: 'muted', text: 'Kod bekleniyor (bitiş ' + fmtTime(link.pendingCodeExpiresUtc) + ')' }) : '';
    }
    return el('span', null,
      el('strong', { text: link.machineName || '—' }),
      el('div', { cls: 'muted mono', text: link.localIps || 'IP bildirilmedi' }),
      el('div', { cls: 'muted', text: 'Agent ' + (link.agentVersion || '?') }));
  }

  function computers() {
    view.appendChild(el('div', { cls: 'note', text: 'Bağlantı durumu eşleştirilmiş YBT Agent\'ın kimliği doğrulanmış heartbeat\'inden gelir (10 sn\'de bir; 30 sn gelmezse çevrimdışı). '
      + 'Bilgisayar adı / IP aynı diye cihaz yetkilendirilmez; IP değişmesi eşleştirmeyi bozmaz. Liste 10 sn\'de bir yenilenir.' }));
    const holder = el('div');
    let list = [];
    const f = filterBar(draw, '+ Bilgisayar Ekle', function () { computerForm(null); });
    view.appendChild(f.bar);
    view.appendChild(holder);

    function draw() {
      holder.textContent = '';
      const rows = list.filter(function (c) {
        return (f.showOff() || c.enabled) && matches(f.text(), [c.name, c.address, c.description, c.deviceUid, c.link.machineName, c.link.localIps]);
      }).map(function (c) {
        const actions = el('td', { cls: 'actions' });
        if (isAdmin()) {
          if (c.enabled) {
            actions.appendChild(el('button', { cls: 'btn small primary', type: 'button', text: 'Eşleştir', onclick: function () { pairingCode(c); } }));
          }
          if (c.link.paired || c.link.pendingCodeExpiresUtc) {
            actions.appendChild(el('button', { cls: 'btn small danger', type: 'button', text: 'Eşleştirmeyi Kaldır', onclick: function () { unpair(c); } }));
          }
          actions.appendChild(el('button', { cls: 'btn small', type: 'button', text: 'Düzenle', onclick: function () { computerForm(c); } }));
          actions.appendChild(el('button', { cls: 'btn small danger', type: 'button', text: c.enabled ? 'Devre Dışı Bırak' : 'Etkinleştir',
            onclick: function () { setEnabled('/api/v1/computers/' + c.id + '/enabled', c, load); } }));
          // Revizyon 59: yalnizca hic baglanmamis ve reader'i olmayan bilgisayar silinebilir (sunucu da denetler).
          if (!c.lastSeenUtc && c.readers.length === 0) {
            actions.appendChild(el('button', { cls: 'btn small danger', type: 'button', text: 'Sil',
              onclick: function () { removeDevice('/api/v1/computers/' + c.id, c, 'Bilgisayar', load); } }));
          }
        }
        // Revizyon 60: bağlı reader sayısı + adları (devre dışı olanlar soluk).
        const readersCell = c.readers.length === 0 ? '0' : el('span', null, el('strong', { text: c.readers.length + ': ' }), c.readers.map(function (r, i) {
          return el('span', { cls: r.enabled ? null : 'muted' }, i > 0 ? ', ' : null, readerLight(r.status, r.name + (r.enabled ? '' : ' (devre dışı)')));
        }));
        return el('tr', { cls: c.enabled ? null : 'disabled' },
          td(el('span', null, c.name, c.enabled ? null : el('span', null, ' ', badge('Devre dışı')))),
          td(shortUid(c.deviceUid)), td(linkBadge(c.link)), td(linkDetails(c.link)), td(fmtTime(c.link.lastHeartbeatUtc || c.lastSeenUtc)),
          td(c.address, 'mono'), td(readersCell), td(c.description), actions);
      });
      holder.appendChild(table(['Bilgisayar adı', 'Cihaz kimliği', 'Bağlantı', 'Eşleşen cihaz (ad / yerel IP / Agent)', 'Son bağlantı', 'Kayıtlı adres',
        "Bağlı reader'lar (sayı)", 'Açıklama', ''], rows, 'Gösterilecek bilgisayar yok.'));
      const online = list.filter(function (c) { return c.link.connection === 'online'; }).length;
      holder.appendChild(el('div', { cls: 'muted', text: list.length + ' kayıt (' + list.filter(function (c) { return c.enabled; }).length + ' etkin, '
        + online + ' çevrimiçi).' }));
    }

    function load() {
      api('GET', '/api/v1/computers').then(function (data) { list = data; draw(); })
        .catch(function (err) { holder.textContent = ''; holder.appendChild(errorNote(err)); });
    }

    function computerForm(c) {
      openForm(c ? 'Bilgisayarı düzenle: ' + c.name : 'Bilgisayar ekle', [
        { name: 'name', label: 'Bilgisayar adı', value: c ? c.name : '', maxlength: 64 },
        { name: 'address', label: 'IP veya bağlantı adresi (bilinmiyorsa boş bırakın)', value: c ? c.address : '', maxlength: 253, placeholder: 'ör. 10.0.0.21' },
        { name: 'description', label: 'Açıklama', type: 'textarea', value: c ? c.description : '', maxlength: 500 },
        c ? { type: 'info', text: 'Cihaz kimliği: ' + c.deviceUid + ' (değiştirilemez).' } : { type: 'info', text: 'Benzersiz cihaz kimliği sunucu tarafından otomatik oluşturulur.' }
      ], function (v) {
        const body = { name: v.name, address: v.address, description: v.description, rowVersion: c ? c.rowVersion : 0 };
        return (c ? api('PUT', '/api/v1/computers/' + c.id, body) : api('POST', '/api/v1/computers', body)).then(function () {
          toast(c ? 'Bilgisayar güncellendi.' : 'Bilgisayar eklendi.');
          load();
        });
      });
    }

    // Revizyon 70: tek kullanımlık eşleştirme kodu (10 dk). Kod yalnızca bu pencerede gösterilir; sunucuda saklanmaz.
    function pairingCode(c) {
      const warn = c.link.paired
        ? 'Bu bilgisayar zaten eşleştirilmiş (' + (c.link.machineName || 'ad bilinmiyor') + '). Yeni kodla eşleştirme yapılırsa önceki cihazın erişimi iptal edilir.'
        : null;
      openForm('Eşleştir: ' + c.name, [
        { type: 'info', text: 'Yalnızca "' + c.name + '" kaydı için tek kullanımlık kod oluşturulur. Kod 10 dakika geçerlidir; kullanıldığında ya da yeni kod oluşturulduğunda geçersiz olur.' },
        warn ? { type: 'info', kind: 'warn', text: warn } : null
      ].filter(Boolean), function () {
        return api('POST', '/api/v1/computers/' + c.id + '/pairing-code').then(function (r) {
          showCode(c, r);
          load();
          return true;
        });
      }, { submitText: 'Kod Oluştur' });
    }

    function showCode(c, r) {
      const codeBox = el('div', { cls: 'pair-code mono', text: r.code });
      const left = el('div', { cls: 'muted' });
      const copyBtn = el('button', { cls: 'btn primary', type: 'button', text: 'Kodu Kopyala' });
      copyBtn.onclick = function () {
        const done = function () { toast('Kod kopyalandı.'); };
        if (navigator.clipboard && window.isSecureContext) {
          navigator.clipboard.writeText(r.code).then(done, function () { selectCode(); });
        } else {
          selectCode();
        }
      };
      function selectCode() {
        const range = document.createRange();
        range.selectNodeContents(codeBox);
        const sel = window.getSelection();
        sel.removeAllRanges();
        sel.addRange(range);
        toast('Kod seçildi: Ctrl+C ile kopyalayın.');
      }
      const expires = new Date(r.expiresUtc).getTime();
      function tick() {
        const ms = expires - Date.now();
        if (ms <= 0 || modal.classList.contains('hidden')) {
          left.textContent = ms <= 0 ? 'Kodun süresi doldu. Yeni kod oluşturun.' : '';
          codeBox.classList.add('expired');
          clearInterval(timer);
          return;
        }
        const m = Math.floor(ms / 60000), sec = Math.floor((ms % 60000) / 1000);
        left.textContent = 'Kalan süre: ' + m + ':' + (sec < 10 ? '0' : '') + sec;
      }
      const timer = setInterval(tick, 1000);
      openForm('Eşleştirme kodu: ' + c.name, [
        { type: 'node', node: codeBox },
        { type: 'node', node: left },
        { type: 'node', node: el('div', { cls: 'modal-actions' }, copyBtn) },
        { type: 'info', text: 'Saha bilgisayarında yetkili teknik personel YBT Client kurulum ekranında ("Cihazı Eşleştir" düğmesi) bu kodu girip "Eşleştir"e basın. Kod tek kullanımlıktır ve yalnızca ' + c.name + ' için geçerlidir.' }
      ], null, { cancelText: 'Kapat' });
      tick();
    }

    function unpair(c) {
      openForm('Eşleştirmeyi kaldır: ' + c.name, [
        { type: 'info', kind: 'warn', text: 'Bu bilgisayardaki YBT Agent\'ın erişim anahtarı iptal edilir (' + (c.link.machineName || 'eşleşmiş cihaz yok') + '). '
          + 'Kullanılmamış eşleştirme kodu da geçersiz olur. Cihaz yeniden bağlanmak için yeni kodla eşleştirilmelidir. İşlem kaydına yazılır.' }
      ], function () {
        return api('POST', '/api/v1/computers/' + c.id + '/unpair').then(function () {
          toast('Eşleştirme kaldırıldı.');
          load();
        });
      }, { submitText: 'Eşleştirmeyi Kaldır' });
    }

    load();
    refreshTimer = setInterval(load, 10000);
  }

  function setEnabled(url, item, reload) {
    const enabling = !item.enabled;
    openForm((enabling ? 'Etkinleştir: ' : 'Devre dışı bırak: ') + item.name, [
      { type: 'info', kind: enabling ? null : 'warn', text: enabling ? 'Kayıt yeniden etkinleştirilecek.'
        : 'Kayıt silinmez; devre dışı olarak saklanır ve daha sonra yeniden etkinleştirilebilir. İşlem kaydına yazılır.' }
    ], function () {
      return api('POST', url, { enabled: enabling, rowVersion: item.rowVersion }).then(function () {
        toast(enabling ? 'Etkinleştirildi.' : 'Devre dışı bırakıldı.');
        reload();
      });
    }, { submitText: enabling ? 'Etkinleştir' : 'Devre Dışı Bırak' });
  }

  function removeDevice(url, item, kind, reload) {
    openForm(kind + ' sil: ' + item.name, [
      { type: 'info', kind: 'warn', text: 'Kayıt kalıcı olarak silinir (cihaz kimliği: ' + item.deviceUid + '). Yalnızca hiç bağlantı kurmamış cihaz silinebilir; '
        + 'bağlantı geçmişi olan cihazı devre dışı bırakın. Silme işlem kaydına cihazın bilgileriyle yazılır.' }
    ], function () {
      return api('DELETE', url + '?rowVersion=' + encodeURIComponent(item.rowVersion)).then(function () {
        toast(kind + ' silindi.');
        reload();
      });
    }, { submitText: 'Sil' });
  }

  // ------------------------------------------------------------------ Reader'lar
  function readers() {
    view.appendChild(el('div', { cls: 'note', text: 'Durum, reader\'ın bağlı olduğu YBT Client / YBT programından gelir: SİYAH bağlı değil; KIRMIZI bağlı, saati eşit değil ya da doğrulanmadı; YEŞİL bağlı ve saati doğrulandı. '
      + 'Güncel bilgi yoksa son renk gösterilmez (siyah). Bu panel reader\'a komut göndermez.' }));
    const holder = el('div');
    let list = [], computersList = [], methods = [];
    const f = filterBar(draw, "+ Reader Ekle", function () { readerForm(null); });
    view.appendChild(f.bar);
    view.appendChild(holder);

    function draw() {
      holder.textContent = '';
      const rows = list.filter(function (r) {
        return (f.showOff() || r.enabled) && matches(f.text(), [r.name, r.ip, r.description, r.computerName, r.connectionMethodName, r.deviceUid]);
      }).map(function (r) {
        const actions = el('td', { cls: 'actions' });
        if (isAdmin()) {
          actions.appendChild(el('button', { cls: 'btn small', type: 'button', text: 'Düzenle', onclick: function () { readerForm(r); } }));
          actions.appendChild(el('button', { cls: 'btn small danger', type: 'button', text: r.enabled ? 'Devre Dışı Bırak' : 'Etkinleştir',
            onclick: function () { setEnabled('/api/v1/readers/' + r.id + '/enabled', r, load); } }));
          if (!r.lastSeenUtc) {
            actions.appendChild(el('button', { cls: 'btn small danger', type: 'button', text: 'Sil',
              onclick: function () { removeDevice('/api/v1/readers/' + r.id, r, 'Reader', load); } }));
          }
        }
        const comp = r.computerName ? el('span', null, r.computerName, r.computerEnabled === false ? el('span', { cls: 'muted', text: ' (devre dışı)' }) : null) : '—';
        return el('tr', { cls: r.enabled ? null : 'disabled' },
          td(el('span', null, r.name, r.enabled ? null : el('span', null, ' ', badge('Devre dışı')))),
          td(shortUid(r.deviceUid)), td(r.ip, 'mono'),
          td(r.tcpPort === r.controlPort ? el('span', null, String(r.tcpPort) + ' ', badge('Kontrol portuyla aynı — chip verisi gelmez', 'bad'))
            : (r.tcpPort === null ? '10000 (varsayılan)' : r.tcpPort), 'mono'),
          td(r.controlPort === undefined || r.controlPort === null ? '—' : r.controlPort, 'mono'), td(comp),
          td(r.connectionMethod === 'unset' ? el('span', { cls: 'muted', text: r.connectionMethodName }) : r.connectionMethodName),
          td(readerLight(r.status)), td(r.status && r.status.driftMs !== null ? (r.status.driftMs > 0 ? '+' : '') + Math.round(r.status.driftMs) + ' ms ± ' + Math.round(r.status.uncertaintyMs || 0) : ''),
          td(fmtTime(r.lastSeenUtc)), td(r.description), actions);
      });
      holder.appendChild(table(['Reader adı', 'Cihaz kimliği', 'IP adresi', 'Veri Portu', 'Kontrol Portu', 'Bağlı bilgisayar', 'Bağlantı yöntemi', 'Durum', 'Saat farkı', 'Son bağlantı', 'Açıklama', ''], rows,
        'Gösterilecek reader yok.'));
      holder.appendChild(el('div', { cls: 'muted', text: list.length + ' kayıt (' + list.filter(function (r) { return r.enabled; }).length + ' etkin).' }));
    }

    function load() {
      Promise.all([api('GET', '/api/v1/readers'), api('GET', '/api/v1/computers'), api('GET', '/api/v1/readers/methods')]).then(function (res) {
        list = res[0]; computersList = res[1]; methods = res[2]; draw();
      }).catch(function (err) { holder.textContent = ''; holder.appendChild(errorNote(err)); });
    }

    function readerForm(r) {
      const compOptions = [{ value: '', text: '— atanmadı —' }].concat(computersList.filter(function (c) {
        return c.enabled || (r && r.computerId === c.id);
      }).map(function (c) { return { value: c.id, text: c.name + (c.enabled ? '' : ' (devre dışı)') + (c.address ? ' — ' + c.address : '') }; }));
      openForm(r ? 'Reader\'ı düzenle: ' + r.name : 'Reader ekle', [
        { name: 'name', label: 'Reader adı', value: r ? r.name : '', maxlength: 64 },
        { name: 'ip', label: 'IP adresi (henüz bilinmiyorsa boş bırakın)', value: r ? r.ip : '', maxlength: 45, placeholder: 'ör. 10.0.0.101' },
        { type: 'pair', fields: [
          { name: 'port', label: 'Veri portu', type: 'number', value: r ? (r.tcpPort !== null ? r.tcpPort : 10000) : 10000, min: '1', max: '65535' },
          { name: 'controlPort', label: 'Kontrol portu', type: 'number', value: r && r.controlPort ? r.controlPort : 9999, min: '1', max: '65535' }],
          help: 'Veri portu: ham chip okumaları (IPICO varsayılanı 10000). Kontrol portu: saat okuma, NTP eşitleme ve cihaz komutları (IPICO varsayılanı 9999). İkisi aynı olamaz.' },
        { name: 'computer', label: 'Bağlı olduğu bilgisayar', type: 'select', value: r && r.computerId !== null ? r.computerId : '', options: compOptions },
        { name: 'method', label: 'Bağlantı yöntemi', type: 'select', value: r ? r.connectionMethod : 'unset',
          options: methods.map(function (m) { return { value: m.code, text: m.name }; }),
          help: '"Saha bilgisayarı üzerinden" seçilirse bilgisayar zorunludur. Bilgisayara atanan etkin reader\'a o bilgisayardaki YBT Agent kendiliğinden bağlanır.' },
        { name: 'description', label: 'Açıklama', type: 'textarea', value: r ? r.description : '', maxlength: 500 },
        r ? { type: 'info', text: 'Cihaz kimliği: ' + r.deviceUid + ' (değiştirilemez).' } : { type: 'info', text: 'Benzersiz cihaz kimliği sunucu tarafından otomatik oluşturulur.' }
      ], function (v) {
        const port = v.port.trim();
        const controlPort = v.controlPort.trim();
        if (port && !/^\d+$/.test(port)) throw new Error('Veri portu sayı olmalı.');
        if (!/^\d+$/.test(controlPort)) throw new Error('Kontrol portu sayı olmalı (IPICO varsayılanı 9999).');
        if (port && Number(port) === Number(controlPort)) throw new Error('Veri portu ile kontrol portu aynı olamaz.');
        const body = { name: v.name, ip: v.ip, tcpPort: port ? Number(port) : null, controlPort: Number(controlPort), computerId: v.computer ? Number(v.computer) : null,
          connectionMethod: v.method, description: v.description, rowVersion: r ? r.rowVersion : 0 };
        return (r ? api('PUT', '/api/v1/readers/' + r.id, body) : api('POST', '/api/v1/readers', body)).then(function () {
          toast(r ? 'Reader güncellendi.' : 'Reader eklendi.');
          load();
        });
      });
    }

    load();
    refreshTimer = setInterval(load, 10000);
  }

  // ------------------------------------------------------------------ Yarislar (Revizyon 71)
  function races() {
    view.appendChild(el('div', { cls: 'note', text: 'Yarışlar YBT programındaki "Yarışı Sunucuya Gönder" düğmesiyle gelir; saha görevleri kendiliğinden dağıtılır. '
      + '"Görev alındı" yalnızca saha bilgisayarının kendi onayıdır. Yarış sürerken görev, reader ve saat değiştirilemez.' }));
    const holder = el('div');
    view.appendChild(holder);
    let list = [], pcs = [];

    function roleName(role) { return role === 'start' ? 'Start' : role === 'finish' ? 'Finish' : 'Kontrol noktası'; }

    function draw() {
      holder.textContent = '';
      if (list.length === 0) {
        holder.appendChild(el('div', { cls: 'note', text: 'Henüz yarış gönderilmedi. YBT programında yarışı açıp üst menüdeki "Yarışı Sunucuya Gönder" düğmesini kullanın (yarış gönderme yetkili anahtar gerekir; Ayarlar bölümü).' }));
        return;
      }
      list.forEach(function (r) { holder.appendChild(raceCard(r)); });
    }

    function connectionBadge(c) {
      return c.connection === 'online' ? badge('Çevrimiçi', 'ok') : c.connection === 'offline' ? badge('Çevrimdışı', 'warn') : badge('Eşleştirilmemiş', 'muted');
    }

    function taskBadge(c) {
      if (c.task === 'received') return badge('Görev alındı', 'ok');
      if (c.task === 'sent' && c.connection === 'online') return badge('Gönderildi, onay bekleniyor', 'warn');
      if (c.task === 'none') return badge('Görev dağıtılmadı', 'muted');
      return badge('Bekliyor', 'warn');
    }

    // Revizyon 73: gorev dagitimi - sunucuya ulasmak ile saha bilgisayarinin gorevi almasi AYRIDIR.
    function distribution(r) {
      const got = r.computers.filter(function (c) { return c.task === 'received'; }).length;
      const rows = r.computers.map(function (c) {
        const readers = el('td');
        if (c.readers.length === 0) readers.appendChild(el('span', { cls: 'muted', text: 'reader yok' }));
        c.readers.forEach(function (x) { readers.appendChild(el('div', { cls: 'assign-line' }, readerLight(x.status, x.name), el('span', { cls: 'muted', text: x.status ? x.status.text : '' }))); });
        return el('tr', null, td(el('strong', { text: c.name })), td(connectionBadge(c)), td(taskBadge(c)), td(c.receivedUtc ? fmtTime(c.receivedUtc) : '—'),
          td(c.points.map(function (p) { return p.name; }).join(', ')), readers, td(fmtTime(c.lastHeartbeatUtc)));
      });
      return el('div', null,
        el('h3', { text: 'Görev dağıtımı' + (r.computers.length ? ': ' + got + ' / ' + r.computers.length + ' bilgisayar görevi aldı' : '') }),
        table(['Bilgisayar', 'Bağlantı', 'Yarış görevi', 'Alındı', 'Kontrol noktası', 'Reader\'lar', 'Son bağlantı'], rows, 'Saha bilgisayarı görevi yok.'));
    }

    function raceCard(r) {
      const buttons = el('div', { cls: 'race-buttons' });
      function stateButton(text, target, warn, danger) {
        buttons.appendChild(el('button', { cls: 'btn' + (danger ? ' danger' : ' primary'), type: 'button', text: text, onclick: function () { changeState(r, text, target, warn); } }));
      }
      if (isAdmin()) {
        if (r.state === 'stored' || r.state === 'finished') stateButton('Etkinleştir', 'active', 'Atanmış bilgisayarlardaki YBT Client bu yarışı gösterecek.');
        if (r.state === 'active') {
          stateButton('Yarış Başladı', 'running', 'Yarış sürerken görev ve reader atamaları kilitlenir, reader saatleri değiştirilemez.');
          stateButton('Etkinliği Kaldır', 'stored', 'Atanmış bilgisayarların görevi kaldırılır.', true);
        }
        if (r.state === 'running') stateButton('Yarışı Bitir', 'finished', 'Yarış tamamlandı olarak işaretlenir ve saha görevleri kaldırılır.', true);
      }
      const kind = r.state === 'active' ? 'info' : r.state === 'running' ? 'ok' : 'muted';
      const locked = r.state === 'running';
      const rows = r.points.map(function (p) {
        const cell = el('td');
        const direct = (r.mainMachine || []).filter(function (x) { return x.pointUid === p.uid; });
        direct.forEach(function (x) { cell.appendChild(el('div', { cls: 'assign-line' }, el('strong', { text: 'Ana makine' }), el('span', { cls: 'muted', text: (x.readers || []).join(', ') || 'doğrudan bağlantı' }))); });
        if (p.assignments.length === 0 && direct.length === 0) cell.appendChild(el('span', { cls: 'muted', text: 'Bilgisayar atanmadı' }));
        p.assignments.forEach(function (a) {
          const line = el('div', { cls: 'assign-line' }, el('strong', { text: a.computerName || '?' }));
          if (a.readers.length === 0) line.appendChild(el('span', { cls: 'muted', text: 'reader yok' }));
          a.readers.forEach(function (x) { line.appendChild(readerLight(x.status, x.name)); });
          if (isAdmin() && !locked) {
            line.appendChild(el('button', { cls: 'btn small danger', type: 'button', text: 'Kaldır', onclick: function () { unassign(r, p, a); } }));
          }
          cell.appendChild(line);
        });
        return el('tr', null, td(p.name), td(roleName(p.role)), td(p.distances.join(', ')), cell,
          el('td', { cls: 'actions' }, isAdmin() && !locked ? el('button', { cls: 'btn small primary', type: 'button', text: '+ Bilgisayar Ata', onclick: function () { assign(r, p); } }) : null));
      });
      return el('section', { cls: 'race' },
        el('div', { cls: 'race-head' },
          el('div', null, el('h2', { text: r.name }), el('div', { cls: 'muted', text: [r.date, r.organization].filter(Boolean).join(' · ') }),
            el('div', { cls: 'muted', text: 'Mesafeler: ' + r.distances.map(function (d) { return d.name + ' (' + Number(d.meters).toLocaleString('tr-TR') + ' m)' + (d.sharedStartFinish ? ' ortak Start/Finish' : ''); }).join(', ') }),
            el('div', { cls: 'muted', text: 'Yapılandırma revizyonu: ' + (r.revision || '—') + ' · Son güncelleme: ' + fmtTime(r.uploadedUtc) })),
          badge(r.stateName, kind), buttons),
        distribution(r), el('h3', { text: 'Kontrol noktaları' }),
        table(['Kontrol noktası', 'Tür', 'Mesafe', 'Bilgisayar ve reader\'lar', ''], rows, 'Kontrol noktası yok.'));
    }

    function load() {
      Promise.all([api('GET', '/api/v1/races'), api('GET', '/api/v1/computers')]).then(function (res) { list = res[0]; pcs = res[1]; draw(); })
        .catch(function (err) { holder.textContent = ''; holder.appendChild(errorNote(err)); });
    }

    function changeState(r, title, target, warn) {
      openForm(title + ': ' + r.name, [{ type: 'info', kind: 'warn', text: warn }], function () {
        return api('POST', '/api/v1/races/' + r.id + '/state', { state: target, rowVersion: r.rowVersion }).then(function () { toast('Yarış durumu güncellendi.'); load(); });
      }, { submitText: title });
    }

    function assign(r, p) {
      const options = pcs.filter(function (c) { return c.enabled && !p.assignments.some(function (a) { return a.computerId === c.id; }); })
        .map(function (c) { return { value: c.id, text: c.name + (c.readers.length ? ' — ' + c.readers.map(function (x) { return x.name; }).join(', ') : ' — reader yok') }; });
      if (options.length === 0) { toast('Atanabilecek bilgisayar yok.', true); return; }
      openForm(p.name + ' noktasına bilgisayar ata', [
        { name: 'computer', label: 'Saha bilgisayarı', type: 'select', value: options[0].value, options: options },
        { type: 'info', text: 'Reader\'lar, bilgisayara Reader\'lar ekranında yapılan atamadan gelir.' }
      ], function (v) {
        return api('POST', '/api/v1/races/' + r.id + '/assignments', { pointUid: p.uid, computerId: Number(v.computer) }).then(function () { toast('Bilgisayar atandı.'); load(); });
      }, { submitText: 'Ata' });
    }

    function unassign(r, p, a) {
      openForm('Atamayı kaldır', [{ type: 'info', kind: 'warn', text: a.computerName + ' → ' + p.name + ' ataması kaldırılacak.' }], function () {
        return api('DELETE', '/api/v1/races/' + r.id + '/assignments/' + a.id).then(function () { toast('Atama kaldırıldı.'); load(); });
      }, { submitText: 'Kaldır' });
    }

    load();
    refreshTimer = setInterval(load, 10000);
  }

  // ------------------------------------------------------------------ Kullanicilar
  function users() {
    const holder = el('div');
    view.appendChild(el('div', { cls: 'toolbar' },
      el('button', { cls: 'btn primary', type: 'button', text: '+ Kullanıcı Ekle', onclick: function () { userForm(null); } }), el('span', { cls: 'grow' })));
    view.appendChild(holder);
    const roleOptions = [{ value: 'viewer', text: 'İzleyici (yalnızca görüntüler)' }, { value: 'admin', text: 'Yönetici (her işlemi yapar)' }];

    function load() {
      api('GET', '/api/v1/users').then(function (list) {
        holder.textContent = '';
        holder.appendChild(table(['Kullanıcı adı', 'Görünen ad', 'Rol', 'Durum', 'Son giriş', 'Açık oturum', ''], list.map(function (u) {
          const status = !u.enabled ? badge('Devre dışı', 'bad') : u.locked ? badge('Geçici kilitli', 'warn') : u.mustChangePassword ? badge('Parola değişimi bekliyor', 'info') : badge('Etkin', 'ok');
          const actions = el('td', { cls: 'actions' },
            el('button', { cls: 'btn small', type: 'button', text: 'Düzenle', onclick: function () { userForm(u); } }),
            u.id === me.id ? null : el('button', { cls: 'btn small', type: 'button', text: 'Parola Sıfırla', onclick: function () { resetForm(u); } }));
          return el('tr', { cls: u.enabled ? null : 'disabled' }, td(u.userName + (u.id === me.id ? ' (siz)' : '')), td(u.displayName), td(u.roleName), td(status),
            td(fmtTime(u.lastLoginUtc)), td(u.activeSessions === null ? '' : u.activeSessions), actions);
        })));
      }).catch(function (err) { holder.textContent = ''; holder.appendChild(errorNote(err)); });
    }

    function userForm(u) {
      openForm(u ? 'Kullanıcıyı düzenle: ' + u.userName : 'Kullanıcı ekle', u ? [
        { name: 'displayName', label: 'Görünen ad', value: u.displayName, maxlength: 100 },
        { name: 'role', label: 'Rol', type: 'select', value: u.role, options: roleOptions },
        { name: 'enabled', label: 'Durum', type: 'select', value: u.enabled ? '1' : '0', options: [{ value: '1', text: 'Etkin' }, { value: '0', text: 'Devre dışı (oturumları kapatılır)' }] }
      ] : [
        { name: 'userName', label: 'Kullanıcı adı (harf, rakam, . _ -)', maxlength: 64 },
        { name: 'displayName', label: 'Görünen ad', maxlength: 100 },
        { name: 'role', label: 'Rol', type: 'select', value: 'viewer', options: roleOptions },
        { name: 'password', label: 'Başlangıç parolası (en az 12 karakter)', type: 'password', maxlength: 256 },
        { type: 'info', text: 'Kullanıcı ilk girişte parolasını değiştirmek zorundadır.' }
      ], function (v) {
        const req = u ? api('PUT', '/api/v1/users/' + u.id, { displayName: v.displayName, role: v.role, enabled: v.enabled === '1' })
          : api('POST', '/api/v1/users', { userName: v.userName, displayName: v.displayName, role: v.role, password: v.password });
        return req.then(function () { toast(u ? 'Kullanıcı güncellendi.' : 'Kullanıcı eklendi.'); load(); });
      });
    }

    function resetForm(u) {
      openForm('Parola sıfırla: ' + u.userName, [
        { name: 'password', label: 'Yeni başlangıç parolası (en az 12 karakter)', type: 'password', maxlength: 256 },
        { type: 'info', kind: 'warn', text: 'Kullanıcının açık oturumları kapatılır, kilit kaldırılır ve ilk girişte parolayı değiştirmesi istenir.' }
      ], function (v) {
        return api('POST', '/api/v1/users/' + u.id + '/password', { password: v.password }).then(function () { toast('Parola sıfırlandı.'); load(); });
      }, { submitText: 'Sıfırla' });
    }

    load();
  }

  // ------------------------------------------------------------------ Log kayitlari
  function auditLog() {
    const search = el('input', { type: 'search', placeholder: 'Ara (kullanıcı, işlem, hedef, ayrıntı)…' });
    const holder = el('div');
    view.appendChild(el('div', { cls: 'toolbar' }, search, el('button', { cls: 'btn', type: 'button', text: 'Yenile', onclick: load }), el('span', { cls: 'grow' })));
    view.appendChild(holder);
    let timer = null;
    search.addEventListener('input', function () { clearTimeout(timer); timer = setTimeout(load, 300); });

    function load() {
      const q = search.value.trim();
      api('GET', '/api/v1/audit?limit=300' + (q ? '&q=' + encodeURIComponent(q) : '')).then(function (list) {
        holder.textContent = '';
        holder.appendChild(table(['Zaman', 'Kullanıcı', 'İşlem', 'Hedef', 'Ayrıntı', 'IP', 'Sonuç'], list.map(function (a) {
          return el('tr', null, td(fmtTime(a.atUtc)), td(a.user), td(a.action, 'mono'), td(a.target), td(a.detail), td(a.clientIp, 'mono'),
            td(a.success ? badge('Başarılı', 'ok') : badge('Başarısız', 'bad')));
        }), 'Kayıt yok.'));
        holder.appendChild(el('div', { cls: 'muted', text: 'En yeni ' + list.length + ' kayıt gösteriliyor. İşlem kayıtları silinmez ve değiştirilemez.' }));
      }).catch(function (err) { holder.textContent = ''; holder.appendChild(errorNote(err)); });
    }
    load();
  }

  // ------------------------------------------------------------------ Ayarlar
  function settings() {
    const info = el('div');
    const keys = el('div');
    view.appendChild(el('div', { cls: 'note', text: 'Sunucu ayarları güvenlik nedeniyle buradan değiştirilmez (dinleme adresi, veritabanı ve parola dosyası sunucudaki /etc/ybt-server altında).' }));
    view.appendChild(info);
    const clock = el('div');
    view.appendChild(el('h2', { cls: 'section-title', text: 'Reader saat denetimi' }));
    view.appendChild(clock);
    function loadClock() {
      api('GET', '/api/v1/settings/clock').then(function (c) {
        clock.textContent = '';
        clock.appendChild(el('div', { cls: 'toolbar' }, el('span', { text: 'Denetim aralığı ' + c.checkSeconds + ' sn · Tolerans ±' + c.toleranceMs + ' ms' }),
          el('button', { cls: 'btn', type: 'button', text: 'Değiştir', onclick: function () {
            openForm('Reader saat denetimi', [
              { name: 'check', label: 'Denetim aralığı (10–600 sn)', type: 'number', value: c.checkSeconds, min: '10', max: '600' },
              { name: 'tolerance', label: 'Tolerans (50–5000 ms)', type: 'number', value: c.toleranceMs, min: '50', max: '5000',
                help: 'Saha bilgisayarlarındaki reader yalnızca fark + ölçüm belirsizliği bu sınırın içindeyse yeşil olur.' }
            ], function (v) {
              return api('PUT', '/api/v1/settings/clock', { checkSeconds: Number(v.check), toleranceMs: Number(v.tolerance) }).then(function () { toast('Kaydedildi.'); loadClock(); });
            });
          } })));
      }).catch(function (err) { clock.textContent = ''; clock.appendChild(errorNote(err)); });
    }
    loadClock();
    view.appendChild(el('h2', { cls: 'section-title', text: 'YBT entegrasyon anahtarları' }));
    view.appendChild(el('div', { cls: 'note', text: 'Windows YBT programı merkezi envanteri ve reader durumlarını bu anahtarla okur. Yarış aktarma yetkisi verilen anahtar ayrıca yarış aktarabilir; yarışı etkinleştiremez ve bilgisayar atayamaz.' }));
    view.appendChild(el('div', { cls: 'toolbar' }, el('button', { cls: 'btn primary', type: 'button', text: '+ Anahtar Oluştur', onclick: createKey }), el('span', { cls: 'grow' })));
    view.appendChild(keys);

    api('GET', '/api/v1/settings').then(function (s) {
      const rows = [['Dinleme adresi', s.listen + ' (yalnızca bu sunucu)'], ['Veritabanı', s.database], ['Veritabanı şeması', 'Sürüm ' + s.schemaLatest],
        ['Günlük klasörü', s.logDirectory], ['Oturum hareketsizlik süresi', s.sessionIdleMinutes + ' dakika'], ['Oturum en uzun süre', s.sessionAbsoluteHours + ' saat'],
        ['Hesap kilidi', s.maxFailedLogins + ' hatalı denemede ' + s.lockoutMinutes + ' dakika']];
      const kv = el('div', { cls: 'kv' });
      rows.forEach(function (r) { kv.appendChild(el('div', { text: r[0] })); kv.appendChild(el('div', { text: String(r[1]) })); });
      info.appendChild(kv);
    }).catch(function (err) { info.appendChild(errorNote(err)); });

    function loadKeys() {
      api('GET', '/api/v1/api-keys').then(function (list) {
        keys.textContent = '';
        keys.appendChild(table(['Ad', 'Önek', 'Kapsam', 'Oluşturan', 'Oluşturma', 'Son kullanım', 'Durum', ''], list.map(function (k) {
          return el('tr', { cls: k.revokedUtc ? 'disabled' : null }, td(k.name), td(k.prefix + '…', 'mono'), td(k.scope, 'mono'), td(k.createdBy), td(fmtTime(k.createdUtc)),
            td(fmtTime(k.lastUsedUtc)), td(k.revokedUtc ? badge('İptal edildi', 'bad') : badge('Geçerli', 'ok')),
            el('td', { cls: 'actions' }, k.revokedUtc ? null : el('button', { cls: 'btn small danger', type: 'button', text: 'İptal Et', onclick: function () { revoke(k); } })));
        }), 'Henüz anahtar yok.'));
      }).catch(function (err) { keys.textContent = ''; keys.appendChild(errorNote(err)); });
    }

    function createKey() {
      openForm('Entegrasyon anahtarı oluştur', [
        { name: 'name', label: 'Anahtar adı (ör. "Ana makine YBT")', maxlength: 64 },
        { name: 'scope', label: 'Yetki', type: 'select', value: '0', options: [{ value: '0', text: 'Yalnızca envanter ve durum okuma' }, { value: '2', text: 'Yalnızca yarış gönderme ve görev dağıtma (ana makine YBT)' }, { value: '1', text: 'Okuma + yarış aktarma (eski)' }] },
        { type: 'info', text: 'Anahtar yalnızca bir kez gösterilir; sunucuda yalnızca özeti saklanır. Kaybolursa iptal edip yenisini oluşturun.' }
      ], function (v) {
        return api('POST', '/api/v1/api-keys', { name: v.name, allowRaces: v.scope === '1', publishOnly: v.scope === '2' }).then(function (res) {
          loadKeys();
          openForm('Anahtar oluşturuldu', [
            { type: 'info', kind: 'warn', text: 'Bu anahtarı şimdi güvenli bir yere kaydedin. Pencere kapandıktan sonra yeniden gösterilemez.' },
            { type: 'node', node: el('div', { cls: 'secret mono', text: res.secret }) }
          ], null, { cancelText: 'Kaydettim, Kapat' });
          return true;
        });
      }, { submitText: 'Oluştur' });
    }

    function revoke(k) {
      openForm('Anahtarı iptal et: ' + k.name, [{ type: 'info', kind: 'warn', text: 'Bu anahtarı kullanan program artık envanteri okuyamaz. İşlem geri alınamaz.' }], function () {
        return api('POST', '/api/v1/api-keys/' + k.id + '/revoke').then(function () { toast('Anahtar iptal edildi.'); loadKeys(); });
      }, { submitText: 'İptal Et' });
    }

    loadKeys();
  }

  // ------------------------------------------------------------------ baslangic
  document.getElementById('btn-logout').addEventListener('click', function () {
    api('POST', '/api/v1/auth/logout').catch(function () { return null; }).then(function () { window.location.replace('/giris.html'); });
  });
  document.getElementById('btn-password').addEventListener('click', function () { passwordForm(false); });
  window.addEventListener('hashchange', route);

  Promise.all([api('GET', '/api/v1/auth/me'), fetch('/api/v1/server/info').then(function (r) { return r.json(); }).catch(function () { return null; })])
    .then(function (res) {
      me = res[0];
      const info = res[1];
      document.getElementById('who').textContent = (me.displayName || me.userName) + ' — ' + me.roleName;
      if (info) document.getElementById('version').textContent = 'YBT.Server ' + info.version + ' · Revizyon ' + info.revision;
      if (me.mustChangePassword) { renderMenu(''); document.getElementById('title').textContent = 'Parola değişimi'; passwordForm(true); return; }
      route();
    })
    .catch(function (err) { view.textContent = ''; view.appendChild(errorNote(err)); });
})();
