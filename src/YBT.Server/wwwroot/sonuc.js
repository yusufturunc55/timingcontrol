// Revizyon 91: herkese açık, salt okunur sonuç sayfası. Veri yalnızca /api/v1/public/races/<kimlik> uç noktasından okunur;
// metinler textContent ile yazılır (HTML olarak yorumlanmaz). Sayfa hiçbir veri göndermez.
(function () {
  'use strict';
  const $ = (id) => document.getElementById(id);
  const id = (location.pathname.match(/^\/(\d+)\/?$/) || [])[1];
  let doc = null;

  const STATUS = { registered: 'Kayıtlı', running: 'Yarışta', finished: 'Bitirdi', dnf: 'DNF', dns: 'DNS', dq: 'DQ' };

  function genderName(g) {
    const v = (g || '').toUpperCase();
    if (v === 'M' || v === 'E' || v === 'ERKEK' || v === 'MALE') return 'Erkek';
    if (v === 'F' || v === 'K' || v === 'KADIN' || v === 'FEMALE' || v === 'W') return 'Kadın';
    return g || '';
  }

  function time(ms) {
    if (ms === null || ms === undefined) return '';
    const s = Math.floor(ms / 1000);
    const h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60), r = s % 60;
    return String(h).padStart(2, '0') + ':' + String(m).padStart(2, '0') + ':' + String(r).padStart(2, '0');
  }

  function el(tag, text, cls) {
    const e = document.createElement(tag);
    if (text !== undefined && text !== null) e.textContent = String(text);
    if (cls) e.className = cls;
    return e;
  }

  function show(msg) {
    $('message').textContent = msg;
    $('message').classList.remove('hidden');
  }

  function fullName(a) { return [a.firstName, a.middleName, a.lastName].filter(Boolean).join(' '); }

  function fillSelect(sel, values, keepFirst) {
    while (sel.options.length > (keepFirst ? 1 : 0)) sel.remove(sel.options.length - 1);
    values.forEach(([value, label]) => { const o = el('option', label); o.value = value; sel.appendChild(o); });
  }

  function render() {
    const dist = doc.distances.find((d) => d.uid === $('distance').value) || doc.distances[0];
    if (!dist) return;
    const gender = $('gender').value, cat = $('category').value, q = $('search').value.trim().toLocaleLowerCase('tr');
    let list = doc.athletes.filter((a) => a.distance === dist.uid);
    const cats = [...new Set(list.map((a) => a.category).filter(Boolean))].sort();
    const genders = [...new Set(list.map((a) => a.gender).filter(Boolean))].sort();
    const curCat = cat, curGender = gender;
    fillSelect($('category'), cats.map((c) => [c, c]), true);
    $('category').value = cats.includes(curCat) ? curCat : '';
    fillSelect($('gender'), genders.map((g) => [g, genderName(g)]), true);
    $('gender').value = genders.includes(curGender) ? curGender : '';
    if ($('gender').value) list = list.filter((a) => a.gender === $('gender').value);
    if ($('category').value) list = list.filter((a) => a.category === $('category').value);
    if (q) list = list.filter((a) => (a.bib + ' ' + fullName(a) + ' ' + (a.club || '')).toLocaleLowerCase('tr').includes(q));
    const rankKey = $('category').value ? 'rankCategory' : $('gender').value ? 'rankGender' : 'rankOverall';
    list.sort((x, y) => (x[rankKey] || 1e9) - (y[rankKey] || 1e9) || (x.gunMs ?? 1e15) - (y.gunMs ?? 1e15) || String(x.bib).localeCompare(String(y.bib), 'tr', { numeric: true }));

    // Geçişler mesafenin nokta sırasıyla hizalıdır (nokta başına bir öğe; ortak Start / Finish iki yuvada).
    const points = dist.points;
    const thead = $('results').tHead, tbody = $('results').tBodies[0];
    thead.textContent = ''; tbody.textContent = '';
    const hr = document.createElement('tr');
    const head = [['Sıra', 'num'], ['Göğüs No', ''], ['Ad Soyad', ''], ['Cinsiyet', ''], ['Kategori', ''], ['Kulüp / Kurum', ''], ['Ülke', '']];
    points.forEach((p) => head.push([p.name, 'num']));
    head.push(['Gun Time', 'num'], ['Mat Time', 'num'], ['Cins. Sıra', 'num'], ['Kat. Sıra', 'num'], ['Durum', '']);
    head.forEach(([t, c]) => hr.appendChild(el('th', t, c)));
    thead.appendChild(hr);

    const frag = document.createDocumentFragment();
    list.forEach((a) => {
      const tr = document.createElement('tr');
      const out = a.status === 'dnf' || a.status === 'dns' || a.status === 'dq';
      tr.appendChild(el('td', out ? '' : (a[rankKey] || ''), 'num'));
      tr.appendChild(el('td', a.bib));
      tr.appendChild(el('td', fullName(a), 'strong'));
      tr.appendChild(el('td', genderName(a.gender)));
      tr.appendChild(el('td', a.category));
      tr.appendChild(el('td', a.club));
      tr.appendChild(el('td', a.country));
      points.forEach((p, i) => {
        const s = a.splits[i];
        const td = el('td', '', 'num time');
        if (s && s.gunMs !== null && s.point === p.uid) {
          td.appendChild(document.createTextNode(time(s.gunMs)));
          if (s.source === 'manual' || s.source === 'recalculated') td.appendChild(el('span', '*', 'src-manual'));
          if (s.source === 'estimated') td.appendChild(el('span', '~', 'src-estimated'));
        }
        tr.appendChild(td);
      });
      const gun = el('td', out ? '' : time(a.gunMs), 'num time strong');
      if (!out && a.gunMs !== null && a.finishSource === 'manual') gun.appendChild(el('span', '*', 'src-manual'));
      tr.appendChild(gun);
      tr.appendChild(el('td', out ? '' : time(a.matMs), 'num time'));
      tr.appendChild(el('td', out ? '' : (a.rankGender || ''), 'num'));
      tr.appendChild(el('td', out ? '' : (a.rankCategory || ''), 'num'));
      tr.appendChild(el('td', STATUS[a.status] || a.status, out ? 'status-out' : ''));
      frag.appendChild(tr);
    });
    tbody.appendChild(frag);
    const all = doc.athletes.filter((a) => a.distance === dist.uid);
    $('counts').textContent = `${list.length} sporcu gösteriliyor · ${all.length} kayıtlı · ${all.filter((a) => a.status === 'finished').length} bitirdi`;
  }

  async function load() {
    if (!id) { $('race-name').textContent = 'YBT Sonuçlar'; show('Geçersiz sonuç adresi.'); return; }
    let res;
    try {
      res = await fetch('/api/v1/public/races/' + id, { cache: 'no-store', credentials: 'omit' });
    } catch (e) {
      $('race-name').textContent = 'YBT Sonuçlar'; show('Sunucuya ulaşılamadı. Daha sonra yeniden deneyin.'); return;
    }
    if (res.status === 404) { $('race-name').textContent = 'YBT Sonuçlar'; show('Bu yarışın sonuçları yayında değil.'); return; }
    if (!res.ok) { $('race-name').textContent = 'YBT Sonuçlar'; show('Sonuçlar alınamadı (' + res.status + ').'); return; }
    doc = await res.json();
    document.title = doc.name + ' — YBT Sonuçlar';
    $('race-name').textContent = doc.name;
    $('race-meta').textContent = [doc.date, doc.organization, 'Yarış ID ' + doc.webId].filter(Boolean).join(' · ');
    const badge = $('badge');
    badge.textContent = doc.publicationName;
    badge.className = 'badge ' + doc.publication;
    $('updated').textContent = doc.updatedUtc ? 'Son güncelleme ' + new Date(doc.updatedUtc).toLocaleString('tr-TR') : '';
    fillSelect($('distance'), doc.distances.map((d) => [d.uid, d.name]), false);
    $('filters').classList.remove('hidden');
    ['distance', 'gender', 'category'].forEach((k) => $(k).addEventListener('change', render));
    $('search').addEventListener('input', render);
    render();
  }

  load();
})();
