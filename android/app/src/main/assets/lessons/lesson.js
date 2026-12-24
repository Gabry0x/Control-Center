'use strict';
// The lessons screen of Aurora OS. Data, voice, microphone and files come from the app (window.Aurora); every text
// that comes from a model or a web page is escaped or set as text.
const bridge = window.Aurora;
const app = document.getElementById('app');
const $ = id => document.getElementById(id);
const esc = t => String(t ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const tex = (t, block) => window.katex ? katex.renderToString(String(t), { displayMode: !!block, throwOnError: false, trust: false, maxExpand: 200 }) : esc(t);
const rich = t => String(t ?? '').split('$').map((x, k) => k % 2 ? tex(x) : esc(x)).join('');

// ---- the app --------------------------------------------------------------------------------------------------
let seq = 0; const waiting = new Map();
window.__done = (id, ok, value) => { const w = waiting.get(id); if (!w) return; waiting.delete(id); ok ? w.yes(value) : w.no(new Error(value || 'Non riuscito')); };
const later = start => new Promise((yes, no) => { const id = String(++seq); waiting.set(id, { yes, no }); start(id); });
const api = (method, path, body) => later(id => bridge.call(id, method, path, body ? JSON.stringify(body) : '')).then(r => r ? JSON.parse(r) : {});

// ---- icons ----------------------------------------------------------------------------------------------------
const icon = (name, size = 22) => `<svg width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${ICONS[name]}</svg>`;
const ICONS = {
  back: '<path d="M15 5l-7 7 7 7"/>', next: '<path d="M9 5l7 7-7 7"/>', pause: '<path d="M9 5v14M15 5v14"/>', play: '<path d="M8 5l11 7-11 7z"/>',
  mic: '<rect x="9" y="3" width="6" height="11" rx="3"/><path d="M5 11a7 7 0 0014 0M12 18v3"/>', cam: '<path d="M4 8h3l2-3h6l2 3h3v11H4z"/><circle cx="12" cy="13" r="3.5"/>',
  clip: '<path d="M20 11l-8.5 8.5a5 5 0 01-7-7L13 4a3.3 3.3 0 014.7 4.7L9.5 17a1.7 1.7 0 01-2.4-2.4L15 7"/>', voice: '<path d="M4 9v6h4l5 4V5L8 9zM16 9a4 4 0 010 6"/>',
  mute: '<path d="M4 9v6h4l5 4V5L8 9zM16 9.5l5 5M21 9.5l-5 5"/>', full: '<path d="M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5"/>',
  trash: '<path d="M5 7h14M10 7V4h4v3M7 7l1 13h8l1-13"/>', send: '<path d="M4 12l16-8-6 16-2.5-6.5z"/>',
  mate: '<circle cx="9" cy="8" r="3"/><path d="M3 19c0-3 3-5 6-5s6 2 6 5M16 5a3 3 0 010 6M17 14c2.5.3 4 2.2 4 5"/>',
};
const round = (id, name, label, extra = '') => `<button class="rb ${extra}" id="${id}" aria-label="${label}">${icon(name)}</button>`;
const head = (title, right = '') => `<header>${round('bk', 'back', 'Indietro')}<h1 id="hd">${esc(title)}</h1><span class="lab">${esc(right)}</span></header>`;

// ---- state ----------------------------------------------------------------------------------------------------
let view = 'home', token = 0, timer = 0, poll = 0;
let lesson = null, slides = [], i = 0, playing = false, voice = true, full = false, mate = true, classmate = true, picture = '';
const pos = { slide: -1, part: 0, word: 0 };
const stop = () => { token++; clearInterval(timer); clearTimeout(timer); bridge.stopSpeaking(); };
// The app draws Aurora's hologram under the page, next to the sentence she is saying.
// "script" is everything she says on this slide, a sentence per line: a tap on the sentence shows it all.
let caption = '', script = '';
const mode = (m, text, whole) => {
  if (text !== undefined) caption = text; if (whole !== undefined) script = whole;
  const quiet = m === 'thinking' || m === 'listening';
  bridge.mode(view === 'lesson' || view === 'ask', m, quiet ? '' : caption, quiet ? '' : script);
};
const spokenText = s => [...s.steps.map(x => x.say), ...(mate && s.mate ? ['Compagno: ' + s.mate, s.reply || ''] : [])].filter(Boolean).join('\n').replace(/\$/g, '');
function show(name, html) { view = name; app.innerHTML = html; window.scrollTo(0, 0); mode('idle', '', ''); bridge.keepOn(name === 'lesson' || name === 'ask'); }

// ---- home -----------------------------------------------------------------------------------------------------
async function home(error) {
  stop(); playing = false; full = false; clearTimeout(poll);
  show('home', `${head('Lezioni', 'sul PC')}<div class="card new"><label class="lab" for="t">Nuova lezione</label>
<div class="line"><input id="t" maxlength="500" placeholder="Di cosa vuoi la lezione?">${round('dt', 'mic', "Detta l'argomento", 'cyan')}</div>
<button class="chip" id="m" aria-pressed="true">${icon('mate', 18)}Compagno di corso</button><button class="p" id="go">Prepara la lezione</button></div>
<div class="lab sec">Spiegami qualcosa</div><div class="line"><button class="tile" id="cam"><span class="cy">${icon('cam', 24)}</span>Scatta una foto</button><button class="tile" id="fil"><span class="vi">${icon('clip', 24)}</span>Scegli un file</button></div>
<p class="s hint">Foto, schermata, PDF o documento: un circuito, una pagina, un esercizio.</p>
<div class="err" id="err"></div><div id="due"></div><div id="list"></div>`);
  $('bk').onclick = () => bridge.close();
  $('dt').onclick = async () => { try { const heard = await later(x => bridge.listen(x)); if (view === 'home' && heard.trim()) $('t').value = heard.trim().slice(0, 500); } catch (e) { if (view === 'home') $('err').textContent = e.message; } };
  if (error) $('err').textContent = error;
  const label = () => { $('m').setAttribute('aria-pressed', classmate); };
  label(); $('m').onclick = () => { classmate = !classmate; label(); };
  const busy = on => ['go', 'cam', 'fil'].forEach(x => $(x) && ($(x).disabled = on));
  const start = async work => { busy(true); $('err').textContent = ''; try { await work(); } catch (e) { if (view === 'home') { $('err').textContent = e.message; busy(false); } return; } refresh(); busy(false); };
  $('go').onclick = () => { const topic = $('t').value.trim(); if (topic) start(async () => { await api('POST', '', { topic, classmate }); $('t').value = ''; }); };
  const send = kind => start(() => later(id => bridge.upload(id, kind, $('t').value.trim(), classmate)));
  $('cam').onclick = () => send('camera'); $('fil').onclick = () => send('file');
  refresh();
}

async function refresh() {
  clearTimeout(poll);
  let data;
  try { data = await api('GET', ''); } catch (e) { if (view === 'home') $('err').textContent = e.message; return; }
  if (view !== 'home') return;
  const due = data.due || [], items = data.items || [];
  $('due').innerHTML = due.length ? `<div class="due"><span>Da ripassare <b>${due.length} ${due.length === 1 ? 'domanda' : 'domande'}</b></span><button id="rv">Ripassa</button></div>` : '';
  if (due.length) $('rv').onclick = () => quiz(due.map(d => ({ ...d.question, lesson: d.lessonId, index: d.index })), true);
  $('list').innerHTML = '<div class="lab sec">Le tue lezioni</div>' + (items.length ? '<div id="rows"></div>' : '<p class="s">Ancora nessuna: qui ritrovi quelle che prepari.</p>');
  for (const l of items) {
    const row = document.createElement('div'); row.className = 'item';
    const state = l.state === 'preparing' ? (l.total ? `scrivo ${l.done + 1} di ${l.total}…` : 'in preparazione…') : l.state === 'failed' ? (l.error || 'non riuscita') : `${l.cards} ${l.cards === 1 ? 'diapositiva' : 'diapositive'}${l.score != null ? ` · quiz ${l.score}/${l.questions}` : ''}`;
    row.innerHTML = `<button class="open"><b></b><span></span></button><button class="del" aria-label="Elimina">${icon('trash', 18)}</button>`;
    if (l.state === 'preparing') row.classList.add('busy');
    row.querySelector('b').textContent = l.title; row.querySelector('span').textContent = state;
    row.querySelector('.open').disabled = l.state !== 'ready';
    row.querySelector('.open').onclick = () => open(l.id);
    const del = row.querySelector('.del');
    // A second tap deletes: the first one only asks.
    del.onclick = async () => { if (!del.dataset.sure) { del.dataset.sure = 1; del.textContent = 'Elimina?'; setTimeout(() => { delete del.dataset.sure; del.innerHTML = icon('trash', 18); }, 3000); return; } try { await api('DELETE', '/' + l.id); } catch (e) { $('err').textContent = e.message; } refresh(); };
    $('rows').append(row);
  }
  if (items.some(l => l.state === 'preparing')) poll = setTimeout(refresh, 5000);
}

async function open(id) {
  clearTimeout(poll);
  try { lesson = await api('GET', '/' + id); } catch (e) { return home(e.message); }
  picture = '';
  if (lesson.hasPicture) api('GET', `/${id}/picture`).then(r => { picture = 'data:image/jpeg;base64,' + r.jpeg; if ($('mine')) $('mine').src = picture; }).catch(() => {});
  slides = [{ title: lesson.title, cover: lesson.cards.length + ' diapositive · ' + lesson.quiz.length + ' domande d\'esame', steps: [{ say: lesson.title }] }, ...lesson.cards.map(card)];
  i = 0; pos.slide = -1; playing = false; showLesson();
}

/** A card of the PC as a slide: the explanation is a list of sentences, each with what to point at. */
function card(c) {
  const steps = (c.steps && c.steps.length ? c.steps : sentences(c.speech).map(say => ({ say })));
  return { ...c, steps };
}
const sentences = t => (String(t || '').match(/[^.!?]+[.!?]*\s*/g) || [String(t || '')]).map(s => s.trim()).filter(Boolean);

// ---- drawing --------------------------------------------------------------------------------------------------
const num = v => Math.abs(v) >= 1000 ? Math.round(v) : +v.toPrecision(3);
function chart(c) {
  const W = 360, H = 220, L = 40, B = 30, T = c.series.length > 1 ? 24 : 14, R = 8;
  const all = c.series.flatMap(q => q.values).filter(v => v != null);
  let lo = Math.min(0, ...all), hi = Math.max(0, ...all); if (hi === lo) hi = lo + 1; hi += (hi - lo) * .08;
  const X = (k, n) => L + (W - L - R) * k / (n - 1), Y = v => T + (H - T - B) * (1 - (v - lo) / (hi - lo)), colours = ['#22D3EE', '#A78BFA', '#FB7185'];
  let grid = '';
  for (let k = 0; k <= 4; k++) { const v = lo + (hi - lo) * k / 4, x = L + (W - L - R) * k / 4; grid += `<path d="M${L} ${Y(v)}H${W - R}" stroke="#222740" fill="none"/><text x="${L - 5}" y="${Y(v) + 4}" text-anchor="end">${num(v)}</text><text x="${x}" y="${H - B + 14}" text-anchor="${k === 4 ? 'end' : 'middle'}">${num(c.from + (c.to - c.from) * k / 4)}</text>`; }
  const lines = c.series.map((q, j) => {
    let d = '', pen = false;
    q.values.forEach((v, k) => { if (v == null) { pen = false; return; } d += (pen ? 'L' : 'M') + X(k, q.values.length).toFixed(1) + ' ' + Y(v).toFixed(1); pen = true; });
    return `<path class="ln" pathLength="1" stroke="${colours[j % 3]}" d="${d}"/><rect x="${L + j * 110}" y="6" width="10" height="3" fill="${colours[j % 3]}"/><text x="${L + 14 + j * 110}" y="12">${esc(q.name)}</text>`;
  }).join('');
  return `<div class="ch"><svg data-g="${[W, H, L, R, T, B, +c.from, +c.to, lo, hi].join()}" viewBox="0 0 ${W} ${H}" role="img" aria-label="${esc(c.title || c.y)}">${grid}${lines}<text x="${W - R}" y="${H - 3}" text-anchor="end">${esc(c.x)}</text><text x="4" y="${H - 3}">${esc(c.y)}</text></svg></div>`;
}

function slide(s, label) {
  const number = `<span class="num">${esc(label)}</span>`, head = `<h2>${rich(s.title)}</h2><div class="u"></div>`;
  if (s.cover) return `<div class="sl cover">${head.replace('<div class="u"></div>', '')}<div class="u"></div><p>${esc(s.cover)}</p>${number}</div>`;
  const flow = (s.flow || []).length ? `<div class="flow">${s.flow.map(x => `<b>${esc(x)}</b>`).join('<i>→</i>')}</div>` : '';
  const body = `<ul>${(s.points || []).map(p => `<li>${rich(p)}</li>`).join('')}</ul>${s.formula ? `<div class="f">${tex(s.formula, true)}</div>` : ''}`;
  // The schematic is drawn (and its texts escaped) by the PC.
  const drawing = s.schematic ? `<div class="sch">${s.schematic}</div>` : '';
  if (drawing && s.chart) return `<div class="sl">${head}${flow}<div class="cols mix"><div class="l">${drawing}</div><div class="r">${chart(s.chart)}</div></div>${body}${number}</div>`;
  const side = s.chart ? chart(s.chart) : drawing;
  return `<div class="sl">${head}${flow}${side ? `<div class="cols"><div class="l">${body}</div><div class="r">${side}</div></div>` : body}${number}</div>`;
}
/** Long slides shrink their letters a little before growing taller than 16:9. */
function fit(box) {
  const sl = box && box.querySelector('.sl'); if (!sl) return;
  for (let k = 1; k >= .72; k -= .07) { sl.style.setProperty('--k', k); if (sl.scrollHeight <= sl.clientWidth * .5625 + 2) break; }
}

const NS = 'http://www.w3.org/2000/svg';
function el(svg, tag, a, text) { const n = document.createElementNS(NS, tag); for (const k in a) n.setAttribute(k, a[k]); if (text != null) n.textContent = text; n.classList.add('pt'); svg.append(n); return n; }
/** Circles and lights what sentence k talks about; what stays is left alone, so it does not blink or draw again. */
function point(k, s, box) {
  if (!box) return; const c = s.steps[k] || {}; const stage = box.querySelector('.stage'); if (stage) stage.dataset.k = k;
  box.querySelectorAll('li').forEach((li, j) => li.classList.toggle('now', j === c.point - 1));
  box.querySelector('.f')?.classList.toggle('now', !!c.formula);
  const want = new Map();
  const part = c.part && [...box.querySelectorAll('.sch g[data-part]')].find(g => g.dataset.part === c.part);
  if (part) want.set('part:' + c.part, () => {
    const svg = part.ownerSVGElement, b = part.getBBox(), x = b.x + b.width / 2, y = b.y + b.height / 2, a = b.width / 2 * 1.25 + 14, d = b.height / 2 * 1.2 + 12;
    const ring = el(svg, 'path', { pathLength: 1, d: `M${x - a * .2} ${y - d}C${x + a * .9} ${y - d * 1.15} ${x + a * 1.2} ${y - d * .2} ${x + a} ${y + d * .35}C${x + a * .7} ${y + d * 1.15} ${x - a * .6} ${y + d * 1.15} ${x - a * .95} ${y + d * .3}C${x - a * 1.2} ${y - d * .55} ${x - a * .6} ${y - d * 1.1} ${x + a * .15} ${y - d * 1.05}` });
    ring.classList.add('hl'); ring.dataset.id = 'part:' + c.part;
  });
  const svg = box.querySelector('.ch svg');
  if (svg) {
    const [W, H, L, R, T, B, from, to, lo, hi] = svg.dataset.g.split(',').map(Number);
    const X = v => L + (W - L - R) * (v - from) / (to - from), Y = v => T + (H - T - B) * (1 - (v - lo) / (hi - lo));
    const add = (id, tag, cls, a, t) => want.set(id, () => { const e = el(svg, tag, a, t); e.classList.add(cls); e.dataset.id = id; });
    if (c.from != null && c.to != null) add(`band:${c.from}:${c.to}`, 'rect', 'band', { x: X(c.from), y: T, width: X(c.to) - X(c.from), height: H - T - B });
    else if (c.from != null) add('at:' + c.from, 'path', 'mk', { d: `M${X(c.from)} ${T}V${H - B}` });
    if (c.level != null && c.level >= lo && c.level <= hi) { add('level:' + c.level, 'path', 'mk', { d: `M${L} ${Y(c.level)}H${W - R}` }); add('label:' + c.level, 'text', 'mt', { x: W - R - 2, y: Y(c.level) - 4, 'text-anchor': 'end' }, String(c.level).replace('.', ',')); }
    if (c.axis) add('axis:' + c.axis, 'path', 'ax', { pathLength: 1, d: c.axis === 'x' ? `M${L} ${H - B}H${W - R}` : `M${L} ${H - B}V${T}` });
  }
  box.querySelectorAll('.pt').forEach(e => { if (want.has(e.dataset.id)) want.delete(e.dataset.id); else e.remove(); });
  want.forEach(draw => draw());
  follow(c, box, part, svg);
}
/** On a small screen a slide is taller than the window: it scrolls to what is being said. */
function follow(c, box, part, svg) {
  const target = part || (svg && (c.from != null || c.level != null || c.axis) ? svg : null)
    || (c.formula && box.querySelector('.f')) || (c.point && box.querySelectorAll('li')[c.point - 1]);
  if (!target) return;
  const r = target.getBoundingClientRect();
  const floor = innerHeight - (document.querySelector('.bottom')?.offsetHeight || 0);
  if (r.top < 8 || r.bottom > floor - 8) target.scrollIntoView({ block: 'center', behavior: 'smooth' });
}
// Points only ever appear: hidden once, before a slide that starts speaking by itself.
const hide = box => box.querySelectorAll('li').forEach(e => e.classList.add('wait'));
const all = box => box?.querySelectorAll('li').forEach(e => e.classList.remove('wait'));
function reveal(k, s, box) {
  if (!box) return; const li = box.querySelectorAll('li');
  const upTo = Math.max(Math.ceil(li.length * (k + 1) / s.steps.length), ...s.steps.slice(0, k + 1).map(x => x.point || 0));
  li.forEach((e, j) => { if (j < upTo) e.classList.remove('wait'); });
}

// ---- voice ----------------------------------------------------------------------------------------------------
/** One sentence, to the end. With the voice off it waits the time it takes to read it. */
function say(text, second, next) {
  const words = text.split(' ').length;
  if (!voice) return new Promise(done => { timer = setTimeout(done, 600 + words * 320); });
  return new Promise(done => {
    let over = false; const end = () => { if (!over) { over = true; clearTimeout(watch); done(); } };
    // Something else may have taken the voice (an answer of Aurora): never wait for ever.
    const watch = setTimeout(end, 15000 + words * 800);
    later(id => bridge.say(id, text.replace(/\$/g, ''), second, next || '')).then(end, end);
  });
}
/** A sentence at a time: what is pointed at changes when its sentence starts, and none is skipped. */
async function narrate(s, box, mine, from, mark) {
  for (let k = from; k < s.steps.length; k++) {
    mark?.(k); point(k, s, box); reveal(k, s, box);
    mode('speaking', s.steps[k].say.replace(/\$/g, ''));
    await say(s.steps[k].say, false, s.steps[k + 1]?.say);
    if (mine !== token) return false;
  }
  all(box); return true;
}

// ---- the lesson ------------------------------------------------------------------------------------------------
function showLesson() {
  stop(); const s = slides[i]; const fresh = pos.slide !== i; if (fresh) { pos.slide = i; pos.part = 0; pos.word = 0; }
  const sources = (s.sources || []).length ? `<div class="src">Fonti: ${s.sources.map((x, k) => `<button data-k="${k}">${esc(x.title || x.url)}</button>`).join('')}</div>` : '';
  const asked = (lesson.asked || []).length;
  show('lesson', `${head(lesson.title, `${i + 1} di ${slides.length}`)}<div class="bar"><div style="width:${(i + 1) / slides.length * 100}%"></div></div>
${i === 0 && lesson.warning ? '<div class="card warn" id="warn"></div>' : ''}
<div id="box"><div class="stage${fresh ? ' anim' : ''}">${slide(s, i ? `${i + 1} / ${slides.length}` : 'Lezione di Aurora')}</div><div class="row" id="fr" hidden><button id="fp">‹</button><button id="fl"></button><button id="fx">Chiudi schermo intero</button><button id="fn">›</button></div></div>
${sources}${lesson.hasPicture && (i === 0 || s.schematic) ? '<div class="card"><div class="s">La tua foto</div><img class="shot" id="mine" alt="La tua foto"></div>' : ''}<div id="mt"></div>
${asked ? `<div class="row"><button id="old">Le tue domande (${asked})</button></div>` : ''}
<div class="bottom"><div class="controls">${round('vo', 'voice', 'Voce', 'flat cyan')}${round('pv', 'back', 'Diapositiva precedente')}<button class="play" id="pl"></button>${round('nx', 'next', i < slides.length - 1 ? 'Diapositiva successiva' : 'Vai al quiz')}${round('fs', 'full', 'Schermo intero', 'flat')}</div>
<button class="p" id="ask">${icon('mic', 20)}Fai una domanda</button></div>`);
  $('pv').disabled = !i;
  if ($('warn')) $('warn').textContent = lesson.warning;
  if ($('mine') && picture) $('mine').src = picture;
  app.querySelectorAll('.src button').forEach(b => b.onclick = () => bridge.open(s.sources[b.dataset.k].url));
  const go = k => { if (k >= slides.length) return lesson.quiz.length ? quiz(lesson.quiz.map((q, n) => ({ ...q, lesson: lesson.id, index: n })), false) : home(); i = Math.max(0, k); pos.slide = -1; showLesson(); };
  const labels = () => {
    const what = playing ? 'Pausa' : pos.part || pos.word ? 'Riprendi' : 'Ascolta';
    $('pl').innerHTML = icon(playing ? 'pause' : 'play', 28); $('pl').setAttribute('aria-label', what); $('fl').textContent = what;
    $('vo').innerHTML = icon(voice ? 'voice' : 'mute'); $('vo').setAttribute('aria-label', voice ? 'Voce accesa' : 'Voce spenta'); $('vo').setAttribute('aria-pressed', voice);
  };
  const screen = () => { $('box').classList.toggle('full', full); $('fr').hidden = !full; fit($('box')); };
  const run = () => { stop(); mode('idle'); labels(); if (playing) play(go); };
  $('bk').onclick = () => home(); $('pv').onclick = () => go(i - 1); $('nx').onclick = $('fn').onclick = () => go(i + 1); $('fp').onclick = () => go(i - 1);
  $('pl').onclick = $('fl').onclick = () => { playing = !playing; run(); }; $('vo').onclick = () => { voice = !voice; run(); };
  $('fs').onclick = () => { full = true; screen(); }; $('fx').onclick = () => { full = false; screen(); };
  $('ask').onclick = () => { playing = false; ask(); };
  if (asked) $('old').onclick = () => { playing = false; past(); };
  screen(); restore(); mode('idle', '', spokenText(s));
  if (pos.word && !pos.part) point(pos.word, s, $('box')); else if (fresh && playing) hide($('box'));
  labels(); if (playing) play(go);
}
function mateCard(s) {
  if ($('mq')) return;
  $('mt').innerHTML = '<div class="card mate"><div class="s">Compagno di corso</div><div id="mq"></div><div class="s" style="margin-top:8px">Aurora</div><div id="mr"></div></div>';
  $('mq').textContent = s.mate; $('mr').textContent = s.reply || '';
}
function restore() { const s = slides[i]; if (mate && s.mate && pos.part) mateCard(s); }
/** Parts of a slide: Aurora's sentences, then the classmate's question and her reply. */
async function play(go) {
  const mine = token, s = slides[i];
  if (pos.part === 0) { if (!await narrate(s, $('box'), mine, pos.word, k => pos.word = k)) return; pos.part = 1; pos.word = 0; }
  if (mate && s.mate) {
    all($('box')); mateCard(s); $('mt').scrollIntoView({ block: 'nearest', behavior: 'smooth' });
    if (pos.part === 1) { mode('speaking', 'Compagno: ' + s.mate.replace(/\$/g, '')); await say(s.mate, true, s.reply); if (mine !== token) return; pos.part = 2; }
    if (pos.part === 2 && s.reply) { mode('speaking', s.reply.replace(/\$/g, '')); await say(s.reply, false); if (mine !== token) return; pos.part = 3; }
  }
  mode('idle');
  timer = setTimeout(() => { if (mine === token && i < slides.length - 1) go(i + 1); else if (mine === token) { playing = false; showLesson(); } }, 1400);
}

// ---- questions -------------------------------------------------------------------------------------------------
function answerView(question, s) {
  $('an').innerHTML = '<div class="me"></div><div id="ab"><div class="stage anim" style="margin-top:10px"></div></div><div class="src"></div><div class="row"><button class="g" id="rep">↻ Rispiega</button></div>';
  const ab = $('ab'); $('an').querySelector('.me').textContent = question;
  ab.firstChild.innerHTML = slide(s, 'Risposta alla tua domanda'); fit(ab);
  const src = $('an').querySelector('.src');
  for (const x of s.sources || []) { const b = document.createElement('button'); b.textContent = x.title || x.url; b.onclick = () => bridge.open(x.url); src.append(b); }
  const go = async () => {
    stop(); const mine = token; mode('idle', '', spokenText(s));
    for (let k = 0; k < s.steps.length; k++) {
      point(k, s, ab); reveal(k, s, ab); mode('speaking', s.steps[k].say.replace(/\$/g, ''));
      await say(s.steps[k].say, false, s.steps[k + 1]?.say);
      if (mine !== token) return;
    }
    all(ab); mode('idle');
  };
  $('rep').onclick = go; hide(ab); $('an').scrollIntoView({ behavior: 'smooth' }); go();
}

function ask() {
  stop(); full = false;
  show('ask', `${head('Domanda', 'in pausa')}<p class="s" id="wait">Chiedila a voce o scrivila: la risposta arriva in una diapositiva nuova.</p><div id="an"></div>
<div class="bottom"><div class="line"><input id="q" maxlength="500" placeholder="Oppure scrivila" aria-label="Scrivi la domanda">${round('snd', 'send', 'Invia')}${round('mic', 'mic', 'Chiedi a voce', 'solid')}</div>
<button class="ghost" id="bk2">Riprendi la lezione</button></div>`);
  const id = lesson.id, at = Math.max(0, i - 1);
  const send = async q => {
    stop(); $('an').innerHTML = ''; $('q').value = q; $('snd').disabled = $('mic').disabled = true;
    $('wait').textContent = 'Preparo la risposta: cerco le fonti e Qwen scrive la diapositiva. Può volerci qualche minuto.'; mode('thinking');
    const mine = token;
    try {
      const r = await api('POST', `/${id}/ask`, { card: at, question: q });
      if (view !== 'ask' || lesson.id !== id) return;
      (lesson.asked = lesson.asked || []).push({ question: q, slide: r.slide });
      $('wait').textContent = ''; if (mine === token) answerView(q, card(r.slide));
    } catch (e) { if (view === 'ask') { $('wait').textContent = e.message; mode('idle'); } }
    if ($('snd')) $('snd').disabled = $('mic').disabled = false;
  };
  $('mic').onclick = async () => {
    stop(); mode('listening');
    try { const heard = await later(x => bridge.listen(x)); if (view === 'ask' && heard.trim()) return send(heard.trim().slice(0, 500)); } catch (e) { if ($('wait')) $('wait').textContent = e.message; }
    mode('idle');
  };
  $('snd').onclick = () => { const q = $('q').value.trim(); if (q) send(q); };
  $('bk').onclick = $('bk2').onclick = () => { playing = true; showLesson(); };
}

/** The questions already asked in this lesson, with their slides: nothing is written again. */
function past() {
  stop(); full = false;
  show('ask', `${head('Le tue domande')}<div id="qs"></div><div id="an"></div><div class="bottom"><button class="ghost" id="bk2">Riprendi la lezione</button></div>`);
  for (const d of [...lesson.asked].reverse()) { const b = document.createElement('button'); b.className = 'opt'; b.textContent = d.question; b.onclick = () => answerView(d.question, card(d.slide)); $('qs').append(b); }
  $('bk').onclick = $('bk2').onclick = () => { playing = false; showLesson(); };
}

// ---- quiz and review -------------------------------------------------------------------------------------------
function quiz(set, review) {
  stop(); full = false; playing = false; clearTimeout(poll);
  let n = 0, right = 0; const given = [];
  const finish = async () => {
    let problem = '';
    try {
      const byLesson = {};
      for (const g of given) (byLesson[g.lesson] = byLesson[g.lesson] || []).push({ question: g.index, choice: g.choice });
      for (const [id, answers] of Object.entries(byLesson)) await api('POST', `/${id}/quiz`, { answers });
    } catch (e) { problem = 'Risultato non salvato: ' + e.message; }
    show('quiz', `<header><h1>Fatto</h1></header><div class="card"><div style="font-size:34px;font-weight:800">${right} su ${set.length}</div><div class="s">${right < set.length ? 'Le domande sbagliate tornano dopo 1, 3 e 7 giorni.' : 'Tutto giusto.'}</div><div class="err" id="err"></div></div><div class="bottom"><button class="p" id="hm">Torna alle lezioni</button></div>`);
    $('err').textContent = problem; $('hm').onclick = () => home();
  };
  const step = () => {
    const q = set[n];
    show('quiz', `${head(review ? 'Ripasso' : "Quiz d'esame", `${n + 1} di ${set.length}`)}<div class="bar"><div style="width:${(n + 1) / set.length * 100}%"></div></div><div class="card ask">${rich(q.question)}</div><div id="os"></div><div class="card why" id="why" hidden></div><div class="bottom"><button class="p" id="nx" disabled>Avanti</button></div>`);
    q.options.forEach((o, k) => {
      const b = document.createElement('button'); b.className = 'opt'; b.innerHTML = `<i>${'ABCDEF'[k]}</i><span>${rich(o)}</span>`;
      b.onclick = () => {
        if (!$('nx').disabled) return;
        const options = $('os').children; options[q.answer].classList.add('ok'); options[q.answer].firstChild.textContent = '✓';
        if (k === q.answer) right++; else { b.classList.add('no'); b.firstChild.textContent = '✕'; }
        given.push({ lesson: q.lesson, index: q.index, choice: k }); $('why').innerHTML = rich(q.why); $('why').hidden = !q.why; $('nx').disabled = false;
      };
      $('os').append(b);
    });
    $('bk').onclick = () => home(); $('nx').onclick = () => { if (++n < set.length) step(); else finish(); };
  };
  step();
}

/** The phone's back button; false = the screen can close. */
window.__back = () => {
  if (full) { full = false; showLesson(); return true; }
  if (view === 'ask') { playing = false; showLesson(); return true; }
  if (view === 'lesson' || view === 'quiz') { home(); return true; }
  return false;
};
window.__pause = () => { if (view === 'lesson' && playing) { playing = false; showLesson(); } else stop(); };
// Keeps Qwen ready for a question while a lesson is open.
setInterval(() => { if (view === 'lesson' || view === 'ask') api('POST', '/warm', {}).catch(() => {}); }, 60000);
home();

// ---- zoom -------------------------------------------------------------------------------------------------------
/** Two fingers enlarge a slide (also an answer's), one finger then moves it; a double tap puts it back. */
(() => {
  const views = new WeakMap();
  let from = null, tapped = 0;
  const view = sl => views.get(sl) || { k: 1, x: 0, y: 0 };
  const apply = (sl, k, x, y) => {
    k = Math.min(4, Math.max(1, k));
    x = Math.min(0, Math.max(sl.offsetWidth * (1 - k), x)); y = Math.min(0, Math.max(sl.offsetHeight * (1 - k), y));
    views.set(sl, { k, x, y });
    sl.style.transformOrigin = '0 0'; sl.style.transform = k > 1 ? `translate(${x}px,${y}px) scale(${k})` : '';
    sl.style.touchAction = k > 1 ? 'none' : 'pan-y';
    sl.parentElement.style.overflow = k > 1 ? 'hidden' : '';
  };
  const grab = (e, sl) => {
    const box = sl.parentElement.getBoundingClientRect(), t = [...e.touches];
    const x = t.reduce((s, p) => s + p.clientX, 0) / t.length - box.left, y = t.reduce((s, p) => s + p.clientY, 0) / t.length - box.top;
    const apart = t.length > 1 ? Math.hypot(t[0].clientX - t[1].clientX, t[0].clientY - t[1].clientY) : 0;
    return { sl, n: t.length, x, y, apart, at: view(sl) };
  };
  addEventListener('touchstart', e => {
    const sl = e.target.closest?.('.sl'); from = null; if (!sl) return;
    if (e.touches.length === 1) {
      const now = Date.now();
      if (view(sl).k > 1 && now - tapped < 300) { apply(sl, 1, 0, 0); tapped = 0; return; }
      tapped = now;
    }
    from = grab(e, sl);
  }, { passive: true });
  addEventListener('touchmove', e => {
    if (!from) return;
    if (e.touches.length !== from.n) { from = grab(e, from.sl); return; }
    if (from.n < 2 && from.at.k <= 1) return; // one finger on a slide of normal size scrolls the page
    e.preventDefault();
    const now = grab(e, from.sl), k = Math.min(4, Math.max(1, from.at.k * (from.apart ? now.apart / from.apart : 1)));
    // The point under the fingers stays under them.
    apply(from.sl, k, now.x - (from.x - from.at.x) * k / from.at.k, now.y - (from.y - from.at.y) * k / from.at.k);
  }, { passive: false });
  addEventListener('touchend', e => { if (from) from = e.touches.length ? grab(e, from.sl) : null; }, { passive: true });
})();
