// Внутренний модуль Electron IDE; состояние принадлежит экземпляру AxiomIDE.
(function (window) {
  'use strict';
  const API = window.axiom;
  function shortcutKey(event) {
    return /^Key[A-Z]$/.test(event.code) ? event.code.slice(3).toLowerCase() : event.key.toLowerCase();
  }

  function shellShortcut(event, key) {
    if (!event.ctrlKey && !event.metaKey) return null;
    if (event.code === 'Comma') return 'editor-settings';
    if (event.shiftKey && event.altKey && key === 'f') return 'format';
    if (event.shiftKey) {
      switch (key) {
        case 's': return 'save-as';
        case 'c': return 'check';
        case 'e': return 'toggle-project-explorer';
        case 'o': return 'toggle-output';
      }
    }
    if (!event.shiftKey && key === 'b') return 'toggle-sidebar';
    switch (key) {
      case 's': return 'save';
      case 'n': return 'new';
      case 'o': return 'open';
      case 'w': return 'close-tab';
      default: return null;
    }
  }

  function traceShortcut(event) {
    if (event.altKey) return null;
    const mod = event.ctrlKey || event.metaKey;
    switch (event.key) {
      case 'F5':
        if (mod && !event.shiftKey) return 'run';
        return event.shiftKey ? (mod ? 'restart' : 'stop') : 'start';
      case 'F9': return mod && event.shiftKey ? 'clear' : 'breakpoint';
      case 'F10': return mod ? 'stepBack' : 'stepOver';
      case 'F11': return event.shiftKey ? 'stepOut' : 'stepInto';
      default: return null;
    }
  }

  function setupKeyboardShortcuts() {
    // Capture phase: the integrated terminal's keydown handling stops the event before
    // bubble-phase listeners once xterm has focus, so F5 / Ctrl chords would never reach
    // the IDE while the console is focused.
    window.addEventListener('keydown', (e) => {
      if (document.querySelector('.editor-settings-overlay, #project-create-dialog')) return;
      // `event.code` keeps physical shortcuts independent of the keyboard layout.
      const key = shortcutKey(e);
      const action = shellShortcut(e, key);
      const consume = () => { e.preventDefault(); e.stopPropagation(); };
      if (action === 'editor-settings') { consume(); this.handleAction(action); return; }
      const mod = e.ctrlKey || e.metaKey;
      this.log('keyboard.down', { key: e.key, code: e.code, target: e.target?.id || e.target?.className || e.target?.tagName, mod, shift: e.shiftKey, alt: e.altKey, state: this.focusState() });

      // IDE shortcuts are consumed in the capture phase: preventDefault alone still lets
      // xterm see the key and echo its escape sequence into the running program's stdin.
      if (action) { consume(); this.handleAction(action); return; }
      // Terminal clipboard: Ctrl+C copies selected text only; without a selection it is
      // consumed as a no-op. Ctrl+V pastes sanitized text. Both act only while the
      // terminal has focus — the editor keeps its own Monaco copy/paste.
      if (mod && !e.shiftKey && key === 'c' && this.term && document.activeElement === this.term.textarea) {
        if (this.term.hasSelection()) {
          consume();
          const selected = this.term.getSelection();
          this.log('terminal.copy.request', { length: selected.length });
          const write = API.writeClipboardText ? API.writeClipboardText(selected) : Promise.resolve(false);
          write.then((ok) => {
            if (!ok) this.log('terminal.copy.failed', {}, 'error');
          }).catch((error) => this.log('terminal.copy.exception', { message: error?.message || String(error) }, 'error'));
        } else {
          consume();
          this.log('terminal.copy.skipped', { reason: 'no-selection' });
        }
        return; // Ctrl+C is always consumed in the integrated console
      }
      if (mod && !e.shiftKey && key === 'v' && this.term && document.activeElement === this.term.textarea) {
        consume();
        // enqueued: the clipboard read is async, and keystrokes pressed right after
        // Ctrl+V (Enter!) must not overtake the pasted text.
        this.queueConsoleWrite(current =>
          API.readClipboardText()
            .then((t) => { if (current()) return this.writeConsolePaste(t); })
            .catch(() => {}));
        return;
      }
      const traceAction = traceShortcut(e);
      if (traceAction) {
        consume();
        if (traceAction === 'run') this.run('run');
        else this.trace.command(traceAction);
        return;
      }
    }, true);

    window.addEventListener('beforeunload', () => this.saveOpenTabs(true));
    API.onWindowCloseRequested(() => this.prepareWindowClose().catch(error => { this.setStatus(I18N.t("status.saveFailed")); alert(error.message); }));

    // When the window regains focus, put it back on the editor unless focus is
    // already on a real input.
    window.addEventListener('focus', () => {
      const state = this.focusState();
      this.log('window.focus.renderer', state);
      const a = document.activeElement;
      if (!this.isTransientUiFocus() && (!a || a === document.body || a.tagName === 'BODY')) this.focusEditor();
    });
  }

  function isTransientUiFocus() {
    const active = document.activeElement;
    if (!active) return false;
    if (this.term && active === this.term.textarea) return true;
    return !!active.closest?.('.monaco-menu, .context-view, .monaco-hover, .suggest-widget, .parameter-hints-widget, .peekview-widget, .modal-overlay');
  }
  window.AxiomShortcuts = { shortcutKey, shellShortcut, traceShortcut, setupKeyboardShortcuts, isTransientUiFocus };
})(window);
