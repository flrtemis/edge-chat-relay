(() => {
  if (window.top !== window || window.__openDialogueInstalled) return;
  window.__openDialogueInstalled = true;

  const assistantSelectors = [
    '[data-message-author-role="assistant"]',
    '[data-message-author-role="model"]',
    '[data-role="assistant"]',
    '[data-author="assistant"]',
    '[data-sender="assistant"]',
    '[data-testid*="assistant-message"]',
    '[class*="assistant-message"]',
    '[class*="model-response"]',
    'message-content'
  ];

  let armed = false;
  let sent = false;
  let baseline = '';
  let candidate = '';
  let changedAt = 0;
  let lastNotified = '';

  function visible(el) {
    if (!el || !el.getClientRects || el.getClientRects().length === 0) return false;
    const style = getComputedStyle(el);
    return style.display !== 'none' && style.visibility !== 'hidden' && Number(style.opacity) !== 0;
  }

  function clean(el) {
    return (el?.innerText || el?.textContent || '').replace(/\r/g, '').trim();
  }

  function assistantElements() {
    const found = new Set();
    for (const selector of assistantSelectors) {
      try {
        for (const el of document.querySelectorAll(selector)) {
          if (visible(el) && clean(el)) found.add(el);
        }
      } catch (_) { }
    }
    return [...found].sort((a, b) => {
      if (a === b) return 0;
      return a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING ? -1 : 1;
    });
  }

  function latestAssistantText() {
    const elements = assistantElements();
    // Prefer the deepest/latest element if selectors matched nested wrappers.
    for (let i = elements.length - 1; i >= 0; i--) {
      const value = clean(elements[i]);
      if (value) return value;
    }
    return '';
  }

  function stopIsVisible() {
    const stops = document.querySelectorAll(
      'button[aria-label*="Stop" i],button[title*="Stop" i],[data-testid*="stop"]'
    );
    return [...stops].some(visible);
  }

  function post(message) {
    try {
      if (window.chrome?.webview?.postMessage) window.chrome.webview.postMessage(message);
    } catch (_) { }
  }

  function scan() {
    if (!armed || !sent) return;
    const latest = latestAssistantText();
    if (!latest || latest === baseline) return;
    if (latest !== candidate) {
      candidate = latest;
      changedAt = Date.now();
    }
    if (stopIsVisible()) {
      changedAt = Date.now();
      return;
    }
    if (Date.now() - changedAt >= 1800 && candidate !== lastNotified) {
      armed = false;
      sent = false;
      lastNotified = candidate;
      post({ type: 'assistant-reply', text: candidate });
    }
  }

  const observer = new MutationObserver(scan);
  function startObserver() {
    if (document.body) observer.observe(document.body, { childList: true, subtree: true, characterData: true });
  }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', startObserver, { once: true });
  else startObserver();
  setInterval(scan, 300);

  function isEditable(el) {
    if (!visible(el) || el.disabled || el.readOnly) return false;
    const tag = (el.tagName || '').toLowerCase();
    if (tag === 'textarea') return true;
    if (tag === 'input') {
      const type = (el.type || 'text').toLowerCase();
      return ['text', 'search', 'url', ''].includes(type);
    }
    return el.isContentEditable === true || el.getAttribute('role') === 'textbox';
  }

  function findComposer() {
    const candidates = [...document.querySelectorAll('textarea,input,[contenteditable="true"],[role="textbox"]')]
      .filter(isEditable);
    candidates.sort((a, b) => {
      const ar = a.getBoundingClientRect(), br = b.getBoundingClientRect();
      const aScore = (a.isContentEditable ? 100000 : 0) + ar.width * ar.height + ar.bottom;
      const bScore = (b.isContentEditable ? 100000 : 0) + br.width * br.height + br.bottom;
      return aScore - bScore;
    });
    return candidates[candidates.length - 1] || null;
  }

  function setComposer(el, text) {
    el.focus();
    if (el.isContentEditable || el.getAttribute('role') === 'textbox') {
      try {
        document.execCommand('selectAll', false, null);
        document.execCommand('insertText', false, text);
      } catch (_) {
        el.textContent = text;
      }
    } else {
      const proto = el.tagName.toLowerCase() === 'textarea'
        ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
      const setter = Object.getOwnPropertyDescriptor(proto, 'value')?.set;
      if (setter) setter.call(el, text); else el.value = text;
    }
    el.dispatchEvent(new InputEvent('input', { bubbles: true, inputType: 'insertText', data: text }));
    el.dispatchEvent(new Event('change', { bubbles: true }));
  }

  function findSendButton() {
    const candidates = [...document.querySelectorAll(
      'button[data-testid*="send" i],button[aria-label*="Send" i],button[title*="Send" i]'
    )].filter(el => visible(el) && !el.disabled);
    return candidates[candidates.length - 1] || null;
  }

  window.__openDialogueSend = function(text) {
    const value = String(text || '').trim();
    if (!value) return false;
    const composer = findComposer();
    if (!composer) return false;

    baseline = latestAssistantText();
    candidate = '';
    changedAt = 0;
    lastNotified = '';
    armed = true;
    sent = false;
    setComposer(composer, value);

    window.setTimeout(() => {
      if (!armed) return;
      const button = findSendButton();
      if (button) button.click();
      else {
        composer.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', code: 'Enter', bubbles: true }));
        composer.dispatchEvent(new KeyboardEvent('keyup', { key: 'Enter', code: 'Enter', bubbles: true }));
      }
      sent = true;
    }, 150);
    return true;
  };

  window.__openDialogueSelectedText = function() {
    return String(window.getSelection?.() || '').trim();
  };
})();
