// Tasks › «إضافة سجل»: record a voice note in the browser (MediaRecorder) and send it with the log form as the
// «voice» file (+ VoiceSeconds) — the recording alone, without a written statement. The modal calls taskVoiceInit() through data-modal-init.
(function () {
    var MAX = 300; // seconds — matches TaskVoice.MaxSeconds on the server

    function pickType() {
        if (!window.MediaRecorder || !MediaRecorder.isTypeSupported) return '';
        // mp4/AAC first: it plays everywhere (iPhone included); webm/opus where mp4 recording isn't available.
        var types = ['audio/mp4', 'audio/webm;codecs=opus', 'audio/webm', 'audio/ogg;codecs=opus'];
        for (var i = 0; i < types.length; i++) if (MediaRecorder.isTypeSupported(types[i])) return types[i];
        return '';
    }
    function ext(type) { return type.indexOf('mp4') >= 0 ? 'm4a' : type.indexOf('ogg') >= 0 ? 'ogg' : 'webm'; }
    function fmt(s) { return Math.floor(s / 60) + ':' + ('0' + (s % 60)).slice(-2); }

    window.taskVoiceInit = function () {
        var form = document.querySelector('#appModalBody #appModalForm');
        var box = form && form.querySelector('.tvoice');
        if (!box || box.dataset.ready) return;
        box.dataset.ready = '1';
        var idle = box.querySelector('.tvoice-idle'), live = box.querySelector('.tvoice-live'), done = box.querySelector('.tvoice-done');
        var timeEl = box.querySelector('.tvoice-time'), audio = box.querySelector('.tvoice-audio'), err = box.querySelector('.tvoice-err');
        var fileIn = form.querySelector('.tvoice-file'), secsIn = form.querySelector('.tvoice-secs');
        var rec = null, stream = null, chunks = [], started = 0, timer = null, cancelled = false, url = null;

        var textBox = form.querySelector('.tvoice-textbox');
        // A voice log is the recording alone: the statement box hides while recording / once recorded.
        function show(state) {
            idle.hidden = state !== 'idle'; live.hidden = state !== 'live'; done.hidden = state !== 'done';
            if (textBox) textBox.hidden = state !== 'idle';
        }
        function release() {
            clearInterval(timer); timer = null;
            if (stream) stream.getTracks().forEach(function (t) { t.stop(); });
            stream = null;
        }
        function clearVoice() {
            fileIn.value = ''; secsIn.value = '';
            if (url) { URL.revokeObjectURL(url); url = null; }
            audio.removeAttribute('src');
            show('idle');
        }

        box.querySelector('.tvoice-rec').addEventListener('click', function () {
            err.textContent = '';
            if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia || !window.MediaRecorder) {
                err.textContent = 'المتصفح لا يدعم التسجيل الصوتي (يلزم اتصال آمن https).';
                return;
            }
            navigator.mediaDevices.getUserMedia({ audio: true }).then(function (s) {
                stream = s; chunks = []; cancelled = false;
                var type = pickType();
                rec = type ? new MediaRecorder(s, { mimeType: type }) : new MediaRecorder(s);
                rec.ondataavailable = function (e) { if (e.data && e.data.size) chunks.push(e.data); };
                rec.onstop = function () {
                    var secs = Math.max(1, Math.round((Date.now() - started) / 1000));
                    release();
                    if (cancelled || !chunks.length) { clearVoice(); return; }
                    var mime = (rec.mimeType || type || 'audio/webm').split(';')[0];
                    var blob = new Blob(chunks, { type: mime });
                    var file = new File([blob], 'voice.' + ext(mime), { type: mime });
                    var dt = new DataTransfer(); dt.items.add(file); fileIn.files = dt.files;
                    secsIn.value = Math.min(secs, MAX);
                    url = URL.createObjectURL(blob); audio.src = url;
                    show('done');
                };
                rec.start(1000);
                started = Date.now(); timeEl.textContent = '0:00'; show('live');
                timer = setInterval(function () {
                    var s = Math.floor((Date.now() - started) / 1000);
                    timeEl.textContent = fmt(s);
                    if (s >= MAX && rec.state === 'recording') rec.stop();
                }, 250);
            }).catch(function () { err.textContent = 'لم يُسمح باستخدام الميكروفون.'; });
        });
        box.querySelector('.tvoice-stop').addEventListener('click', function () { if (rec && rec.state === 'recording') rec.stop(); });
        box.querySelector('.tvoice-cancel').addEventListener('click', function () { cancelled = true; if (rec && rec.state === 'recording') rec.stop(); else clearVoice(); });
        box.querySelector('.tvoice-del').addEventListener('click', clearVoice);

        // Stop the mic if the modal closes mid-recording; don't send while still recording.
        var obs = new MutationObserver(function () {
            if (!document.body.contains(form)) { cancelled = true; if (rec && rec.state === 'recording') rec.stop(); release(); obs.disconnect(); }
        });
        obs.observe(document.body, { childList: true, subtree: true });
        form.addEventListener('submit', function (e) {
            if (rec && rec.state === 'recording') { e.preventDefault(); e.stopImmediatePropagation(); err.textContent = 'أوقف التسجيل أولًا.'; }
        }, true);
    };
})();
