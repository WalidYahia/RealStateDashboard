/*
 * In-app assistant widget: a floating launcher + chat panel on every signed-in page.
 *   POST /api/assistant/chat    → the answer (Markdown, page links, sources)
 *   POST /api/assistant/speech  → the answer with full tashkeel, read aloud by the device's Arabic voice (Shakir on Edge)
 * The conversation lives in sessionStorage, so it survives moving between pages (the app is server-rendered).
 * Voice in: the browser's speech recognition (Arabic, Egypt) — press the mic and speak; ✕ cancels, and the
 *   one send button works once the spoken words are complete.
 * Voice out: a WhatsApp-style bar (play / pause, seek, sentence skip, speed). Answers to spoken questions are read aloud.
 */
(function () {
    'use strict';
    if (window.__assistantWidget) return;
    window.__assistantWidget = true;

    const KEY = 'aw.chat.v1', OPEN = 'aw.open', AUTO = 'aw.autoSpeak', SPEED = 'aw.speed', SEEN = 'aw.seen';
    const H = { 'Content-Type': 'application/json', 'X-Requested-With': 'XMLHttpRequest' };
    const store = {
        get(k, d) { try { const v = sessionStorage.getItem(k); return v == null ? d : JSON.parse(v); } catch { return d; } },
        set(k, v) { try { sessionStorage.setItem(k, JSON.stringify(v)); } catch { } }
    };
    const local = {
        get(k, d) { try { const v = localStorage.getItem(k); return v == null ? d : JSON.parse(v); } catch { return d; } },
        set(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch { } }
    };
    const esc = s => String(s).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
    const md = s => esc(s)
        .replace(/\[([^\]]+)\]\((\/[^)\s]*|https?:\/\/[^)\s]+)\)/g, (m, t, u) =>
            `<a href="${u}"${u.startsWith('/') ? '' : ' target="_blank" rel="noopener"'}>${t}</a>`)
        .replace(/\*\*([^*]+)\*\*/g, '<b>$1</b>')
        .replace(/`([^`]+)`/g, '<code>$1</code>')
        .replace(/^\s*[-*]\s+/gm, '• ');

    const ICON = {
        chat: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M4 12a8 8 0 0 1 11.6-7.1A8 8 0 0 1 12 20H4l1.6-2.4A8 8 0 0 1 4 12z"/><path d="M12.2 8.2l.8 1.8 1.8.8-1.8.8-.8 1.8-.8-1.8-1.8-.8 1.8-.8z" fill="currentColor"/><path d="M16.4 12.6l.4.9.9.4-.9.4-.4.9-.4-.9-.9-.4.9-.4z" fill="currentColor"/></svg>',
        close: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"><path d="M6 6l12 12M18 6L6 18"/></svg>',
        spark: '<svg viewBox="0 0 24 24" fill="currentColor"><path d="M12 2.5l1.9 4.6 4.6 1.9-4.6 1.9L12 15.5l-1.9-4.6L5.5 9l4.6-1.9z"/><path d="M18.5 14l.9 2.1 2.1.9-2.1.9-.9 2.1-.9-2.1-2.1-.9 2.1-.9z" opacity=".8"/><path d="M6 15.5l.7 1.6 1.6.7-1.6.7L6 20.1l-.7-1.6-1.6-.7 1.6-.7z" opacity=".65"/></svg>',
        send: '<svg viewBox="0 0 24 24" fill="currentColor"><path d="M3.4 20.6l17.8-8a.7.7 0 0 0 0-1.2l-17.8-8a.7.7 0 0 0-1 .8L4.6 11 13 12l-8.4 1-2.2 6.8a.7.7 0 0 0 1 .8z" transform="scale(-1,1) translate(-24,0)"/></svg>',
        mic: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round"><rect x="9" y="3" width="6" height="11" rx="3"/><path d="M5.5 11a6.5 6.5 0 0 0 13 0M12 17.5V21"/></svg>',
        stop: '<svg viewBox="0 0 24 24" fill="currentColor"><rect x="7" y="7" width="10" height="10" rx="2"/></svg>',
        newChat: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><path d="M4 20h4L19 9a2.8 2.8 0 0 0-4-4L4 16z"/><path d="M13.5 6.5l4 4"/></svg>',
        speakOn: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><path d="M4 9.5h3.5L12 5.5v13l-4.5-4H4z"/><path d="M15.5 9a4 4 0 0 1 0 6M18 6.5a7.5 7.5 0 0 1 0 11"/></svg>',
        speakOff: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><path d="M4 9.5h3.5L12 5.5v13l-4.5-4H4z"/><path d="M16 9.5l5 5M21 9.5l-5 5"/></svg>',
        play: '<svg viewBox="0 0 24 24" fill="currentColor"><path d="M17 12L7 18V6z" transform="scale(-1,1) translate(-24,0)"/></svg>',
        pause: '<svg viewBox="0 0 24 24" fill="currentColor"><rect x="6.5" y="5" width="4" height="14" rx="1"/><rect x="13.5" y="5" width="4" height="14" rx="1"/></svg>'
    };

    // ── Markup ─────────────────────────────────────────────
    const root = document.createElement('div');
    root.className = 'aw-root';
    root.innerHTML = `
      <button type="button" class="aw-launch" aria-label="مساعد سينكرو" aria-expanded="false">
        <span class="aw-ico-chat">${ICON.chat}</span><span class="aw-ico-close">${ICON.close}</span>
      </button>
      <div class="aw-tip">اسأل مساعد سينكرو ✨</div>
      <section class="aw-panel" role="dialog" aria-label="مساعد سينكرو">
        <header class="aw-head">
          <div class="aw-avatar">${ICON.spark}</div>
          <div class="aw-title"><b>مساعد سينكرو</b><span>يرشدك خطوة بخطوة</span></div>
          <button type="button" class="aw-hbtn aw-auto" title="قراءة الردود صوتيًا"></button>
          <button type="button" class="aw-hbtn aw-new" title="محادثة جديدة">${ICON.newChat}</button>
          <button type="button" class="aw-hbtn aw-x" title="إغلاق">${ICON.close}</button>
        </header>
        <div class="aw-body" aria-live="polite"></div>
        <footer class="aw-foot">
          <div class="aw-box">
            <textarea class="aw-input" rows="1" placeholder="اكتب سؤالك… مثال: إزاي أسجل فاتورة مشتريات؟"></textarea>
            <button type="button" class="aw-ibtn aw-mic" title="تحدّث بدل الكتابة">${ICON.mic}</button>
            <button type="button" class="aw-ibtn aw-send" title="إرسال" disabled>${ICON.send}</button>
          </div>
          <div class="aw-note">المساعد يرشدك فقط ولا يسجّل أي عملية في النظام.</div>
        </footer>
      </section>`;

    const $ = s => root.querySelector(s);
    const launch = $('.aw-launch'), body = $('.aw-body'), input = $('.aw-input'), sendBtn = $('.aw-send'),
          micBtn = $('.aw-mic'), autoBtn = $('.aw-auto');
    let history = store.get(KEY, []);          // [{ role, text, links?, sources?, err? }]
    let busy = false;

    // ── Rendering ──────────────────────────────────────────
    const pageName = () => (document.body.dataset.visitTitle || document.title || '').replace(/\s*[-|–].*$/, '').trim();
    const SUGGEST = [
        'إزاي أسجل عقد بيع وحدة بالتقسيط؟',
        'إزاي أحصّل قسط من عميل؟',
        'إزاي أسجل فاتورة مشتريات؟',
        'إزاي أعمل كشف رواتب الشهر؟'
    ];
    function welcome() {
        const here = pageName();
        const chips = (here ? [`إيه اللي أقدر أعمله في صفحة «${here}»؟`] : []).concat(SUGGEST).slice(0, 4);
        body.innerHTML = `<div class="aw-welcome"><div class="aw-wicon">${ICON.spark}</div>
            <h4>أهلًا! أنا مساعد سينكرو</h4>
            <p>اسألني عن أي شاشة أو خطوة في النظام، وأنا أرشدك بالخطوات والروابط. تقدر تكتب أو تتكلم.</p>
            <div class="aw-chips">${chips.map(c => `<button type="button" class="aw-chip">${esc(c)}</button>`).join('')}</div></div>`;
        body.querySelectorAll('.aw-chip').forEach(b => b.addEventListener('click', () => ask(b.textContent)));
    }
    function bubble(cls, html) {
        const row = document.createElement('div'); row.className = 'aw-msg ' + cls;
        const b = document.createElement('div'); b.className = 'aw-bubble'; b.innerHTML = html;
        row.appendChild(b); body.appendChild(row); body.scrollTop = body.scrollHeight;
        return b;
    }
    function botHtml(m) {
        let html = md(m.text);
        if (m.links?.length) html += '<div class="aw-links">' + m.links.map(l => `<a href="${esc(l.url)}">${esc(l.title)}</a>`).join('') + '</div>';
        if (m.sources?.length) html += '<div class="aw-src">المصادر: ' + m.sources.map(s => `<a href="${esc(s.url)}" target="_blank" rel="noopener">${esc(s.title)}</a>`).join(' · ') + '</div>';
        return html;
    }
    function renderAll() {
        body.innerHTML = '';
        if (!history.length) { welcome(); return; }
        for (const m of history) {
            if (m.role === 'user') bubble('user', esc(m.text));
            else { const b = bubble('bot', botHtml(m)); addPlayer(b, m.text, false); }
        }
    }

    // ── Asking ─────────────────────────────────────────────
    async function ask(text, viaVoice) {
        text = (text || '').trim();
        if (!text || busy) return;
        stopMic(); stopSpeaking();
        if (!history.length) body.innerHTML = '';
        history.push({ role: 'user', text }); store.set(KEY, history);
        bubble('user', esc(text));
        input.value = ''; autosize(); setBusy(true);
        const wait = bubble('bot', '<span class="aw-typing"><i></i><i></i><i></i></span>');
        try {
            const r = await fetch('/api/assistant/chat', { method: 'POST', headers: H, credentials: 'same-origin', noLoader: true,
                body: JSON.stringify({ messages: history.slice(-20).map(m => ({ role: m.role, text: m.text })), currentPage: pageName() }) });
            const j = await r.json().catch(() => ({}));
            if (!r.ok) throw new Error(j.error || (r.status === 401 ? 'انتهت الجلسة. سجّل الدخول مرة أخرى.' : 'تعذّر الوصول إلى المساعد الآن.'));
            const m = { role: 'assistant', text: j.reply, links: j.links || [], sources: j.sources || [] };
            history.push(m); store.set(KEY, history);
            wait.innerHTML = botHtml(m);
            addPlayer(wait, m.text, viaVoice || autoSpeak);
        } catch (err) {
            history.pop(); store.set(KEY, history);
            wait.parentElement.className = 'aw-msg err';
            wait.innerHTML = esc(err.message || 'تعذّر الاتصال.') + '<br><button type="button" class="aw-retry">↻ إعادة المحاولة</button>';
            wait.querySelector('.aw-retry').addEventListener('click', () => {
                wait.parentElement.previousElementSibling?.remove(); wait.parentElement.remove(); ask(text, viaVoice);
            });
        } finally {
            setBusy(false); body.scrollTop = body.scrollHeight;
        }
    }
    // One send button for typed and spoken questions; while speaking it waits until the words are complete.
    let voiceMode = false, settled = false, finishing = false;
    const refreshSend = () => { sendBtn.disabled = busy || finishing || !input.value.trim() || (voiceMode && !settled); };
    const submit = () => { if (sendBtn.disabled) return; if (voiceMode) sendVoice(); else ask(input.value); };
    function setBusy(b) { busy = b; refreshSend(); }
    function autosize() { input.style.height = 'auto'; input.style.height = Math.min(input.scrollHeight, 120) + 'px'; input.style.overflowY = input.scrollHeight > 120 ? 'auto' : 'hidden'; refreshSend(); }

    // ── Open / close ───────────────────────────────────────
    function setOpen(open) {
        root.classList.toggle('open', open);
        launch.setAttribute('aria-expanded', open);
        store.set(OPEN, open);
        if (open) { local.set(SEEN, 1); root.classList.add('seen'); setTimeout(() => input.focus(), 250); body.scrollTop = body.scrollHeight; }
        else { stopMic(); stopSpeaking(); }
    }
    launch.addEventListener('click', () => setOpen(!root.classList.contains('open')));
    $('.aw-x').addEventListener('click', () => setOpen(false));
    $('.aw-new').addEventListener('click', () => { stopMic(); stopSpeaking(); history = []; store.set(KEY, history); welcome(); input.focus(); });
    document.addEventListener('keydown', e => { if (e.key === 'Escape' && root.classList.contains('open')) setOpen(false); });
    // On a phone the panel fills the screen: following a page link closes it, so the page is visible.
    body.addEventListener('click', e => { const a = e.target.closest('a[href^="/"]'); if (a && window.innerWidth <= 600) store.set(OPEN, false); });
    input.addEventListener('input', autosize);
    input.addEventListener('keydown', e => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); submit(); } });
    sendBtn.addEventListener('click', submit);

    // ── Voice in (speech recognition) ──────────────────────
    let stopMic = () => { }, sendVoice = () => { };
    const SR = window.SpeechRecognition || window.webkitSpeechRecognition;
    if (!SR) micBtn.disabled = true;
    else {
        const note = $('.aw-note'), noteText = note.textContent;
        let rec = null, listening = false, before = '', done = '', session = '', settleTimer = null, endTimer = null, pending = false;
        const show = () => {
            micBtn.classList.toggle('on', voiceMode); micBtn.innerHTML = voiceMode ? ICON.close : ICON.mic;
            micBtn.title = voiceMode ? 'إلغاء التسجيل' : 'تحدّث بدل الكتابة'; micBtn.disabled = finishing;
            input.readOnly = voiceMode; note.classList.toggle('rec', voiceMode);
            note.textContent = !voiceMode ? noteText : finishing ? 'جارٍ الإرسال…'
                : !(done + session).trim() ? 'أسمعك… تكلّم'
                : settled ? 'اضغط إرسال، أو ✕ للإلغاء، أو أكمل كلامك' : 'أسمعك… أكمل كلامك';
            refreshSend();
        };
        const settle = () => { clearTimeout(settleTimer); settled = true; show(); };
        const leave = () => { clearTimeout(settleTimer); clearTimeout(endTimer); voiceMode = listening = settled = finishing = false;
            const r = rec; rec = null; r?.abort(); show(); };
        // Cancel: drop the spoken words and bring back what was typed before them.
        stopMic = () => { if (!voiceMode) return; leave(); input.value = before; autosize(); };
        const finish = () => { if (!finishing) return; const text = input.value; leave(); ask(text, true); };
        // Send: close the mic, wait for its last words, then ask.
        sendVoice = () => {
            finishing = true; listening = false; show();
            if (!rec || !pending) { finish(); return; }   // every word is already confirmed
            endTimer = setTimeout(finish, 600);
            rec.stop();
        };
        const start = () => {
            const me = rec = new SR(); me.lang = 'ar-EG'; me.interimResults = true; me.continuous = true;
            session = ''; pending = false;
            me.onresult = e => {
                if (me !== rec) return;
                let fin = '', interim = '';
                for (const r of e.results) r.isFinal ? (fin += r[0].transcript + ' ') : (interim += r[0].transcript);
                session = fin + interim; pending = !!interim;
                input.value = (before + done + session).replace(/\s+/g, ' ').trimStart(); autosize();
                // Complete = the browser confirmed every word; some never confirm, so a quiet second counts too.
                clearTimeout(settleTimer); settled = false; settleTimer = setTimeout(settle, interim ? 1000 : 150);
                show();
            };
            me.onerror = e => {
                if (me !== rec || e.error === 'no-speech' || e.error === 'aborted') return;
                listening = false;
                window.appToast?.(e.error === 'not-allowed' || e.error === 'service-not-allowed' ? 'اسمح للمتصفح باستخدام الميكروفون.'
                    : 'تعذّر التعرّف على الكلام الآن. حاول مرة أخرى.', 'warning');
            };
            me.onend = () => {   // the browser ends a session after a long pause: keep listening until send or cancel
                if (me !== rec) return;
                done += session + ' '; session = '';
                if (listening) { start(); return; }
                rec = null;
                if (finishing) finish(); else if (done.trim()) settle(); else stopMic();
            };
            me.start();
        };
        micBtn.addEventListener('click', () => {
            if (voiceMode) { stopMic(); input.focus(); return; }
            if (busy) return;
            stopSpeaking();
            voiceMode = listening = true; settled = finishing = false; before = input.value.trim() ? input.value.trim() + ' ' : ''; done = session = '';
            show(); start();
        });
    }

    // ── Voice out (text-to-speech) ─────────────────────────
    const tts = window.speechSynthesis;
    // serverVoice: the server's male Arabic voice (same everywhere); the browser's own voice is only the fallback.
    let serverVoice = false;
    let voice = null, autoSpeak = !!local.get(AUTO, 0);
    const showAuto = () => { autoBtn.innerHTML = autoSpeak ? ICON.speakOn : ICON.speakOff; autoBtn.classList.toggle('off', !autoSpeak);
        autoBtn.title = autoSpeak ? 'قراءة كل الردود صوتيًا: مفعّلة' : 'قراءة كل الردود صوتيًا: متوقفة (ردود الأسئلة الصوتية تُقرأ دائمًا)'; };
    autoBtn.addEventListener('click', () => { autoSpeak = !autoSpeak; local.set(AUTO, autoSpeak ? 1 : 0); showAuto(); if (!autoSpeak) stopSpeaking(); });
    showAuto();

    // Shakir (Arabic, Egypt — Edge) always; elsewhere the best male Arabic voice.
    const MALE = /shakir|hamed|hamdan|ali\b|bassel|taim|omar|moaz|fahed|jamal|laith|rami|saleh|abdullah|hedi|ismael|maged|majed|tarik|\bmale\b/i;
    const FEMALE = /salma|zariyah|fatima|laila|amany|sana|rana|amina|iman|mouna|noura|layla|aysha|reem|seham|female|mariam/i;
    function pickVoice() {
        const ar = (tts?.getVoices() || []).filter(v => /^ar([-_]|$)/i.test(v.lang));
        const rank = v => (MALE.test(v.name) && !FEMALE.test(v.name) ? 0 : FEMALE.test(v.name) ? 2 : 1) * 10
            + (/ar[-_]EG/i.test(v.lang) ? 0 : 1) * 2 + (/natural|online|google/i.test(v.name) ? 0 : 1);
        ar.sort((x, y) => rank(x) - rank(y));
        voice = ar.find(v => /shakir/i.test(v.name)) || ar[0] || null;
    }
    if (tts) {
        pickVoice(); tts.addEventListener?.('voiceschanged', pickVoice);
        let n = 0; const t = setInterval(() => { pickVoice(); if ((voice && /shakir/i.test(voice.name)) || ++n > 20) clearInterval(t); }, 500);
    }

    const speechText = s => s
        .replace(/\[([^\]]+)\]\([^)]*\)/g, '$1')
        .replace(/https?:\/\/\S+|\/[A-Za-z][\w\/-]*/g, '')
        .replace(/[*_`#>|«»]/g, '')
        .replace(/[\u{1F300}-\u{1FAFF}\u{2600}-\u{27BF}\u2190-\u21FF\u2022\uFE0F]/gu, '')
        .replace(/\s*\n+\s*/g, '. ').replace(/([.:؟?!،])(\s*\.)+/g, '$1').replace(/\s+/g, ' ').trim();
    const chunks = s => s.split(/(?<=[.!؟?،:])\s+/).reduce((a, p) => { const last = a[a.length - 1];
        if (last && last.length < 40) a[a.length - 1] = last + ' ' + p; else a.push(p); return a; }, []).filter(Boolean);
    // Server voice: an answer is sent in parts of a few sentences (each part is one audio file, fetched just ahead of time).
    // The first part is kept short (~one sentence) so playback starts quickly; the next part is made while it plays.
    const voiceParts = s => s.split(/(?<=[.!؟?])\s+/).reduce((a, p) => { const last = a[a.length - 1];
        const max = a.length === 1 ? 140 : 320;
        if (last && last.length + p.length < max) a[a.length - 1] = last + ' ' + p; else a.push(p); return a; }, []).filter(Boolean);
    const audioCache = new Map();
    function audioFor(text) {
        if (!audioCache.has(text)) audioCache.set(text, (async () => {
            const r = await fetch('/api/assistant/voice', { method: 'POST', headers: H, credentials: 'same-origin', noLoader: true, body: JSON.stringify({ text }) });
            if (!r.ok) { let msg = ''; try { msg = (await r.json()).error || ''; } catch { } throw new Error(msg || 'تعذّر تشغيل الصوت الآن. حاول بعد قليل.'); }
            return URL.createObjectURL(await r.blob());
        })().catch(e => { audioCache.delete(text); throw e; }));
        return audioCache.get(text);
    }
    const prepared = new Map();
    // One request per answer (the early prepare and the play button share it); a failure is retried next time.
    function speechFor(text) {
        if (!prepared.has(text)) prepared.set(text, (async () => {
            try {
                const r = await fetch('/api/assistant/speech', { method: 'POST', headers: H, credentials: 'same-origin', noLoader: true, body: JSON.stringify({ text }) });
                if (r.ok) { const j = await r.json(); if (j.text) return j.text; }
            } catch { }
            prepared.delete(text);
            return text;
        })());
        return prepared.get(text);
    }

    const CPS = 13, SPEEDS = [1, 1.25, 1.5, 2, 0.75], RATE = { 0.75: 0.75, 1: 0.95, 1.25: 1.18, 1.5: 1.4, 2: 1.85 };
    let speed = SPEEDS.includes(+local.get(SPEED, 1)) ? +local.get(SPEED, 1) : 1;
    let active = null;
    const fmt = c => { const t = Math.round(c / (CPS * RATE[speed] / 0.95)); return Math.floor(t / 60) + ':' + String(t % 60).padStart(2, '0'); };
    function stopSpeaking() { active?.pause(); }

    function addPlayer(el, text, auto) {
        if (!tts && !serverVoice) return;
        const box = document.createElement('div'); box.className = 'aw-vp';
        box.innerHTML = `<button type="button" class="aw-vp-play" title="استماع">${ICON.play}</button>
            <button type="button" class="aw-vp-skip" data-d="-1" title="رجوع: الجملة السابقة">⏭</button>
            <input type="range" class="aw-vp-bar" min="0" max="1" value="0" step="1" aria-label="موضع القراءة">
            <button type="button" class="aw-vp-skip" data-d="1" title="تقديم: الجملة التالية">⏮</button>
            <span class="aw-vp-time">0:00</span>
            <button type="button" class="aw-vp-speed" title="السرعة">${speed}×</button>`;
        el.appendChild(box);
        // Prepare the spoken text (tashkeel) now, so pressing play only waits for the first short audio part.
        if (serverVoice) speechFor(text).catch(() => { });
        const playBtn = box.querySelector('.aw-vp-play'), bar = box.querySelector('.aw-vp-bar'), time = box.querySelector('.aw-vp-time');
        let parts = null, starts = [], total = 0, pos = 0, playing = false, gen = 0, dragging = false, tick = null;
        let useServer = serverVoice, audio = null;

        const show = () => { if (!dragging) bar.value = pos; time.textContent = total ? `${fmt(pos)} / ${fmt(total)}` : '0:00'; };
        const partAt = p => { let i = 0; while (i + 1 < starts.length && starts[i + 1] <= p) i++; return i; };
        const icon = s => { playBtn.innerHTML = s === 'play' ? ICON.play : s === 'pause' ? ICON.pause : '<span class="aw-spin"></span>'; };

        async function load() {
            if (parts) return parts.length > 0;
            icon('load');
            const spoken = speechText(await speechFor(text));
            parts = useServer ? voiceParts(spoken) : chunks(spoken);
            let c = 0; starts = parts.map(p => { const s = c; c += p.length + 1; return s; }); total = Math.max(c - 1, 1);
            bar.max = total; show();
            return parts.length > 0;
        }
        function playFrom(p) { if (useServer) audioPlayFrom(p); else ttsPlayFrom(p); }

        // Server voice: play part i from a fraction of it; the bar follows the audio's own clock.
        function audioPlayFrom(p) {
            const my = ++gen; tts?.cancel(); audio?.pause();
            playing = true; icon('load'); clearInterval(tick);
            const i0 = partAt(p), len = Math.max(parts[i0].length, 1);
            const play = async (i, frac) => {
                if (my !== gen) return;
                if (i >= parts.length) { playing = false; pos = 0; icon('play'); if (active === api) active = null; show(); return; }
                let url;
                try { url = await audioFor(parts[i]); }
                catch (e) {
                    // Never switch to another voice mid-answer: say why and let the user press play again later.
                    if (my !== gen) return;
                    playing = false; icon('play');
                    window.appToast?.(e?.message || 'تعذّر تشغيل الصوت الآن. حاول بعد قليل.', 'info');
                    return;
                }
                if (my !== gen) return;
                if (i + 1 < parts.length) audioFor(parts[i + 1]).catch(() => { });   // fetch the next part while this one plays
                const a = audio = new Audio(url); a.playbackRate = speed; a.preservesPitch = true;
                const L = Math.max(parts[i].length, 1);
                a.addEventListener('loadedmetadata', () => { if (frac > 0 && isFinite(a.duration)) a.currentTime = frac * a.duration; }, { once: true });
                a.addEventListener('timeupdate', () => { if (my === gen && a.duration) { pos = starts[i] + Math.round(a.currentTime / a.duration * L); show(); } });
                a.addEventListener('ended', () => { if (my === gen) { pos = starts[i] + L + 1; play(i + 1, 0); } });
                a.addEventListener('error', () => { if (my === gen) { playing = false; icon('play'); } });
                try { await a.play(); if (my === gen) icon('pause'); } catch { if (my === gen) { playing = false; icon('play'); } }
            };
            pos = p; show();
            play(i0, Math.min(Math.max((p - starts[i0]) / len, 0), 0.98));
        }

        function ttsPlayFrom(p) {
            const my = ++gen; tts.cancel();
            playing = true; icon('pause');
            const i0 = partAt(p); let off = Math.max(0, p - starts[i0]);
            if (off) { const sp = parts[i0].lastIndexOf(' ', off); off = sp < 0 ? 0 : sp + 1; }
            pos = starts[i0] + off; show();
            const say = (i, off) => {
                if (my !== gen) return;
                if (i >= parts.length) { playing = false; pos = 0; icon('play'); clearInterval(tick); if (active === api) active = null; show(); return; }
                const base = starts[i] + off, end = starts[i] + parts[i].length, t0 = performance.now();
                let heard = base;
                const u = new SpeechSynthesisUtterance(parts[i].slice(off));
                u.lang = voice.lang; u.voice = voice; u.rate = RATE[speed];
                u.onboundary = e => { if (my === gen) heard = base + e.charIndex; };
                u.onend = () => { if (my === gen) { pos = end + 1; say(i + 1, 0); } };
                u.onerror = e => { if (my === gen && e.error !== 'interrupted' && e.error !== 'canceled') { playing = false; icon('play'); clearInterval(tick); } };
                clearInterval(tick);
                tick = setInterval(() => { if (my !== gen || !playing) return;
                    pos = Math.min(end, Math.max(heard, base + (performance.now() - t0) / 1000 * CPS * RATE[speed] / 0.95)); show(); }, 150);
                tts.speak(u);
            };
            say(i0, off);
        }
        function pause() { gen++; tts?.cancel(); audio?.pause(); clearInterval(tick); playing = false; icon('play'); if (active === api) active = null; }
        async function toggle() {
            if (playing) { pause(); return; }
            if (active && active !== api) active.pause();
            if (!useServer) pickVoice();
            if (!useServer && !voice) { window.appToast?.('لا يوجد صوت عربي على هذا المتصفح. افتح النظام في Microsoft Edge لسماع الردود.', 'info'); return; }
            active = api;
            if (!await load()) { icon('play'); return; }
            if (active !== api) { icon('play'); return; }
            playFrom(pos >= total ? 0 : pos);
        }
        const api = { pause, toggle };

        playBtn.addEventListener('click', toggle);
        box.querySelectorAll('.aw-vp-skip').forEach(b => b.addEventListener('click', async () => {
            if (!await load()) return;
            const i = Math.min(Math.max(partAt(pos) + +b.dataset.d, 0), parts.length - 1);
            pos = starts[i]; show(); if (playing) playFrom(pos); else icon('play');
        }));
        bar.addEventListener('input', () => { dragging = true; pos = +bar.value; show(); });
        bar.addEventListener('change', async () => {
            dragging = false; pos = +bar.value;
            if (!await load()) return;
            show(); if (playing) playFrom(pos); else icon('play');
        });
        box.querySelector('.aw-vp-speed').addEventListener('click', () => {
            speed = SPEEDS[(SPEEDS.indexOf(speed) + 1) % SPEEDS.length]; local.set(SPEED, speed);
            root.querySelectorAll('.aw-vp-speed').forEach(b => b.textContent = speed + '×');
            show();
            if (playing && useServer && audio) audio.playbackRate = speed; else if (playing) playFrom(pos);
        });
        if (auto) toggle();
    }

    // ── Start: only when the assistant is on for this user ──
    fetch('/api/assistant/status', { headers: H, credentials: 'same-origin' })
        .then(r => r.ok ? r.json() : null)
        .then(s => {
            if (!s || !s.enabled || s.configured === false) return;
            serverVoice = !!s.voice;
            if (!tts && !serverVoice) autoBtn.style.display = 'none';
            document.body.appendChild(root);
            if (local.get(SEEN, 0)) root.classList.add('seen');
            renderAll();
            if (store.get(OPEN, false)) setOpen(true);
        })
        .catch(() => { });
})();
