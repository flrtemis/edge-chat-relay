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

  let siteProfile = null;
  let activeComposer = null;
  let lastProfileSignature = '';
  let armed = false;
  let sent = false;
  let baselineAssistant = '';
  let baselineTranscript = '';
  let sentNormalized = '';
  let sentSignature = '';
  let outgoingSeen = false;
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

  function normalize(text) {
    return String(text || '').replace(/\s+/g, ' ').trim();
  }

  function assistantElements() {
    const found = new Set();
    const selectors = [siteProfile?.assistantSelector, ...assistantSelectors].filter(Boolean);
    for (const selector of selectors) {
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
    for (let i = elements.length - 1; i >= 0; i--) {
      const value = clean(elements[i]);
      if (value) return value;
    }
    return '';
  }

  // Generic fallback for chat UIs that don't mark assistant messages with
  // recognizable roles: inspect only the rendered conversation text, not controls.
  function transcriptText() {
    const roots = [...document.querySelectorAll('main,[role="main"]')].filter(visible);
    roots.sort((a, b) => clean(a).length - clean(b).length);
    const source = roots[roots.length - 1] || document.body;
    if (!source) return '';
    const clone = source.cloneNode(true);
    clone.querySelectorAll(
      'button,input,textarea,select,nav,header,footer,[role="button"],[role="toolbar"],[role="navigation"],[role="textbox"],[contenteditable="true"]'
    ).forEach(el => el.remove());
    return clean(clone);
  }

  function appendedText(before, after) {
    const a = normalize(before);
    const b = normalize(after);
    let i = 0;
    const limit = Math.min(a.length, b.length);
    while (i < limit && a[i] === b[i]) i++;
    return b.slice(i).trim();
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

  function updateCandidate(text) {
    const value = String(text || '').trim();
    if (!value) return;
    if (value !== candidate) {
      candidate = value;
      changedAt = Date.now();
    }
  }

  function scan() {
    if (!armed || !sent) return;

    const assistantText = latestAssistantText();
    if (assistantText && assistantText !== baselineAssistant) {
      updateCandidate(assistantText);
      learnSiteProfile(activeComposer);
    } else {
      const currentTranscript = transcriptText();
      const normalizedCurrent = normalize(currentTranscript);
      if (!outgoingSeen) {
        const promptIndex = sentSignature ? normalizedCurrent.lastIndexOf(sentSignature) : -1;
        if (promptIndex < 0) return;
        outgoingSeen = true;
      }

      const delta = appendedText(baselineTranscript, currentTranscript);
      const normalizedDelta = normalize(delta);
      const promptIndex = sentNormalized ? normalizedDelta.lastIndexOf(sentNormalized) : -1;
      const replyText = promptIndex >= 0
        ? normalizedDelta.slice(promptIndex + sentNormalized.length).trim()
        : '';
      const statusOnly = /^(thinking|working|searching|reasoning|generating|loading)[. …]*$/i.test(replyText);
      if (!statusOnly) updateCandidate(replyText);
    }

    if (!candidate || candidate === lastNotified) return;
    if (stopIsVisible()) {
      changedAt = Date.now();
      return;
    }
    if (Date.now() - changedAt >= 1800) {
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

  function stableSelector(el) {
    if (!el) return '';
    const tag = el.tagName.toLowerCase();
    const attributes = ['data-testid', 'data-message-author-role', 'aria-label', 'name'];
    for (const attribute of attributes) {
      const value = el.getAttribute(attribute);
      if (!value) continue;
      const selector = `${tag}[${attribute}="${CSS.escape(value)}"]`;
      try { if (document.querySelectorAll(selector).length === 1) return selector; } catch (_) { }
    }
    if (el.id) {
      const selector = `#${CSS.escape(el.id)}`;
      try { if (document.querySelectorAll(selector).length === 1) return selector; } catch (_) { }
    }
    const parts = [];
    let node = el;
    while (node && node.nodeType === Node.ELEMENT_NODE && node !== document.body) {
      let part = node.tagName.toLowerCase();
      const parent = node.parentElement;
      if (parent) {
        const sameTag = [...parent.children].filter(child => child.tagName === node.tagName);
        if (sameTag.length > 1) part += `:nth-of-type(${sameTag.indexOf(node) + 1})`;
      }
      parts.unshift(part);
      const selector = parts.join(' > ');
      try { if (document.querySelectorAll(selector).length === 1) return selector; } catch (_) { }
      node = parent;
    }
    return parts.join(' > ');
  }

  function learnSiteProfile(composer) {
    const assistants = assistantElements();
    const assistant = assistants[assistants.length - 1];
    const profile = {
      host: location.host,
      composerSelector: stableSelector(composer),
      assistantSelector: siteProfile?.assistantSelector || stableSelector(assistant)
    };
    const signature = `${profile.composerSelector}|${profile.assistantSelector}`;
    if (profile.composerSelector && signature !== lastProfileSignature) {
      lastProfileSignature = signature;
      post({ type: 'site-profile', ...profile });
    }
  }

  window.__openDialogueSetProfile = function(profile) {
    if (profile && profile.host === location.host && profile.composerSelector) {
      siteProfile = profile;
      return true;
    }
    siteProfile = null;
    return false;
  };

  function findComposer() {
    if (siteProfile?.composerSelector) {
      try {
        const saved = document.querySelector(siteProfile.composerSelector);
        if (isEditable(saved)) return saved;
      } catch (_) { }
    }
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

    activeComposer = composer;
    learnSiteProfile(composer);
    baselineAssistant = latestAssistantText();
    baselineTranscript = transcriptText();
    sentNormalized = normalize(value);
    sentSignature = sentNormalized.slice(0, 120);
    outgoingSeen = false;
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

})();
