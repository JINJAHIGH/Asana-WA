(() => {
    'use strict';
    if (window.top !== window || location.origin !== '__ORIGIN__' || !window.chrome?.webview) return;
    const key = '__asanaWaPageTools';
    if (window[key]) { window[key].refresh(); return; }

    let pending = null, last = '', timer;
    const cards = '.CopilotInputObjectiveCard-container';
    const editors = '.CopilotInputObjectiveCard-input [contenteditable="true"],.CopilotInputObjectiveCard-input textarea';
    function visible(el) { return el?.isConnected && el.getClientRects().length > 0; }
    function taskName() {
        const el = document.querySelector('.TaskPane .TaskPaneTitle textarea, .TaskPane textarea[aria-label="タスク名"], .TaskPane textarea[aria-label="Task name"], .TaskPaneTitle [contenteditable="true"]');
        if (!visible(el) || document.activeElement === el) return '';
        return (el.value || el.innerText || '').trim().slice(0, 512);
    }
    const contents = el => el instanceof HTMLTextAreaElement ? el.value : el.innerText;
    function begin(button) {
        const card = button.closest(cards);
        const editor = card?.querySelector(editors);
        if (!visible(editor)) return;
        const s = window.getSelection();
        const range = s.rangeCount && editor.contains(s.anchorNode) && editor.contains(s.focusNode) ? s.getRangeAt(0).cloneRange() : null;
        pending = { editor, card, range, url: location.href, text: contents(editor), start: editor.selectionStart, end: editor.selectionEnd };
        window.chrome.webview.postMessage('awa.templates');
    }
    function decorate(card) {
        const at = card.querySelector('.CopilotInputObjectiveCard-inputActions .AtMentionIcon')?.closest('button,[role="button"]') ||
            card.querySelector('.CopilotInputObjectiveCard-inputActions [aria-label="@メンション"], .CopilotInputObjectiveCard-inputActions [aria-label*="@mention" i]');
        if (!at || !card.querySelector(editors)) return;
        const old = card.querySelector('[data-awa-dash]');
        if (old && old.previousElementSibling === at) return;
        if (old) old.remove();
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.dataset.awaDash = 'templates';
        btn.title = 'プロンプトテンプレート';
        btn.setAttribute('aria-label', btn.title);
        btn.setAttribute('aria-haspopup','dialog');
        const size = at.offsetWidth || 28;
        const glyph = Math.round(at.querySelector('svg')?.getBoundingClientRect().width || 16);
        Object.assign(btn.style,{display:'inline-flex',flex:'0 0 auto',alignItems:'center',justifyContent:'center',
            width:size+'px',height:(at.offsetHeight || size)+'px',border:'none',borderRadius:'6px',padding:'0',
            cursor:'pointer',backgroundColor:'transparent',boxSizing:'border-box'});
        const mark = document.createElement('img');
        mark.alt = ''; mark.width = glyph; mark.height = glyph; mark.src = '__ICON__';
        btn.append(mark);
        btn.onmouseenter = () => btn.style.backgroundColor = 'rgba(127,127,145,.15)';
        btn.onmouseleave = () => btn.style.backgroundColor = 'transparent';
        btn.onmousedown = e => e.preventDefault();
        btn.onclick = e => {e.preventDefault();e.stopPropagation();if(e.isTrusted)begin(btn);};
        at.insertAdjacentElement('afterend',btn);
    }
    function inspect() {
        timer = undefined;
        document.querySelectorAll(cards).forEach(decorate);
        const state = location.pathname + '|' + taskName();
        if (state !== last) { last = state; window.chrome.webview.postMessage('awa.task'); }
    }
    function refresh() { if (timer === undefined) timer = setTimeout(inspect, 140); }
    function insert(text) {
        const p = pending;
        if (!p || p.url !== location.href || !visible(p.editor) || !p.card.contains(p.editor) ||
            contents(p.editor) !== p.text || !p.editor.matches(editors)) return false;
        const el = p.editor;
        el.focus();
        if (el instanceof HTMLTextAreaElement) {
            el.setSelectionRange(p.start,p.end);
        } else {
            const sel = getSelection();
            let range = p.range;
            if (!range || !el.contains(range.commonAncestorContainer)) {
                range = document.createRange();
                range.selectNodeContents(el);
                range.collapse(false);
            }
            sel.removeAllRanges();sel.addRange(range);
        }
        const old = el instanceof HTMLTextAreaElement ? el.value : el.innerText;
        // Give ProseMirror a plain text paste so it owns the edit and its undo step.
        const transfer = new DataTransfer();
        transfer.setData('text/plain',text);
        const paste = new ClipboardEvent('paste',{clipboardData:transfer,bubbles:true,cancelable:true});
        if (el.dispatchEvent(paste) && (el instanceof HTMLTextAreaElement ? el.value : el.innerText) === old)
            document.execCommand('insertText', false, text);
        const changed = (el instanceof HTMLTextAreaElement ? el.value : el.innerText) !== old;
        if (changed) pending = null;
        return changed;
    }
    const api = {refresh,taskName,insert,hasTarget:()=>pending?.url===location.href&&!!visible(pending.editor)};
    Object.defineProperty(window,key,{value:api});
    new MutationObserver(refresh).observe(document.documentElement,{childList:true,subtree:true});
    document.addEventListener('focusout',refresh,true);
    document.addEventListener('change',refresh,true);
    window.addEventListener('popstate',refresh);
    inspect();
})();
