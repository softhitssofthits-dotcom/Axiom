// Тематический модуль renderer. Состояние остаётся у экземпляра AxiomIDE.
(function (window) {
  'use strict';
  const API = window.axiom;
  window.AxiomConsoleView = {
    // The xterm palette is described once in themes.js; surface colours (background,
    // text, cursor, selection) still come from the shared CSS variables.
    consoleTheme() {
      return window.AxiomThemes.consoleTheme(this.settings.theme);
    },

    // Lazy xterm.js setup: the Terminal exists only after the first console run (or tab
    // switch), so startup stays cheap.
    ensureConsole() {
      if (this.term) return true;
      if (!window.Terminal || !window.FitAddon) {
        this.showIdeProblem('console.unavailable');
        this.setStatus(I18N.t('status.error'));
        return false;
      }
      this.term = new window.Terminal({
        convertEol: false, // ConPTY supplies real CR/LF — converting would double-break
        cursorBlink: true,
        fontSize: 13,
        fontFamily: 'Consolas, "Cascadia Mono", "Courier New", monospace',
        theme: this.consoleTheme(),
      });
      this.fitAddon = new window.FitAddon.FitAddon();
      this.term.loadAddon(this.fitAddon);
      this.term.open(document.getElementById('terminal'));
      this.log('terminal.created');
      let consoleSelection = '';
      const consoleMenu = UIControls.createContextMenu(document.getElementById('ax-console-context-menu'), {
        translate: I18N.t, onClose: () => this.term.focus(), onAction: async action => {
          if (action === 'copy' && consoleSelection) await API.writeClipboardText(consoleSelection);
          if (action === 'clear') {
            if (this.execution) this.execution.clearConsole();
            else this.term.reset();
          }
        },
      });
      document.getElementById('terminal').addEventListener('contextmenu', event => {
        event.preventDefault();
        event.stopPropagation();
        consoleSelection = this.term.getSelection();
        consoleMenu.show([
          {id: 'copy', translation: 'menu.edit.copy', icon: 'codicon-copy', enabled: !!consoleSelection},
          {separator: true}, {id: 'clear', translation: 'console.clear', icon: 'codicon-clear-all'},
        ], event.clientX, event.clientY);
      });
      this.fitConsole();
      this.term.onData((d) => this.consoleInput(d)); // keystrokes go through the type-ahead hold
      // INKEY, KEYPRESS, KEYDOWN и SLEEP должны видеть клавиши консоли и отпускание модификаторов.
      const heldProgramKeys = new Map();
      const sendProgramKey = data => {
        const session = this.execution?.sessionId;
        if (!session) return;
        this._programKeyWrites = (this._programKeyWrites || Promise.resolve())
          .then(() => API.programKey(session, data)).catch(() => {});
      };
      this.term.textarea.addEventListener('keydown', event => {
        if (!this.running) return;
        const data = programKey(event);
        if (!data) return;
        heldProgramKeys.set(event.code, data.key);
        sendProgramKey({ action: 'down', ...data });
      }, true);
      window.addEventListener('keyup', event => {
        const key = heldProgramKeys.get(event.code);
        heldProgramKeys.delete(event.code);
        if (key && ![...heldProgramKeys.values()].includes(key)) sendProgramKey({ action: 'up', key });
      }, true);
      window.addEventListener('blur', () => { heldProgramKeys.clear(); sendProgramKey({ action: 'clear' }); });
      // Paste guard: any DOM paste into the terminal (Ctrl+V, context menu, Shift+Insert)
      // goes through the sanitizer — control characters in raw clipboard data once
      // terminated the program through ConPTY.
      this.term.textarea.addEventListener('paste', (e) => {
        e.preventDefault();
        e.stopPropagation();
        const text = e.clipboardData ? e.clipboardData.getData('text/plain') : '';
        this.queueConsoleWrite(() => this.writeConsolePaste(text));
      }, true);
      if (this._consoleResizeObs) this._consoleResizeObs.disconnect();
      this._consoleResizeObs = new ResizeObserver(() => this.fitConsole());
      this._consoleResizeObs.observe(document.getElementById('terminal'));
      return true;
    },

    // Console input path with silent type-ahead. While the program is starting (the dotnet
    // spawn takes a second or two) ConPTY echoes typed keys onto the empty screen, so the
    // first prompt appeared a few rows below the tabs and looked like a broken layout.
    // Input typed before the first program output is held here (no echo) and flushed when
    // that output arrives, or after 2s for programs that print nothing before reading.
    consoleInput(d) {
      if (this.execution) { this.queueConsoleWrite(() => this.execution.input(d)); return; }
      this.log('terminal.input', { length: String(d ?? '').length, control: /[\u0000-\u001f\u007f]/.test(String(d ?? '')) });
      if (this._consoleHold) {
        if (d === '\u0003') { this.queueConsoleWrite(() => API.ptyWrite(d)); return; }
        this._consoleHold.chunks.push(d);
        if (this._consoleHold.chunks.length === 1) {
          this._consoleHold.timer = setTimeout(() => this.flushConsoleHold(), 2000);
        }
        return;
      }
      this.queueConsoleWrite(() => API.ptyWrite(d));
    },

    flushConsoleHold() {
      const hold = this._consoleHold;
      if (!hold) return;
      this._consoleHold = null;
      clearTimeout(hold.timer);
      for (const chunk of hold.chunks) this.queueConsoleWrite(() => API.ptyWrite(chunk));
    },

    // All console input writes go through one promise chain. A paste resolves its clipboard
    // read asynchronously; without the chain an Enter pressed right after Ctrl+V would
    // overtake the pasted text and reach the program as an empty line first.
    queueConsoleWrite(write) {
      const execution = this.execution;
      const session = execution?.sessionId;
      const snapshot = execution?.sourceSnapshot;
      const current = () => this.execution === execution &&
        execution?.sessionId === session && execution?.sourceSnapshot === snapshot;
      // Preserve order inside one execution, but a delayed IPC of a previous
      // execution must neither receive new input nor block a new queue.
      const owner = this._consoleWriteOwner;
      if (!owner || owner.execution !== execution || owner.session !== session || owner.snapshot !== snapshot) {
        this._consoleWriteOwner = { execution, session, snapshot };
        this._consoleWriteChain = Promise.resolve();
      }
      this._consoleWriteChain = (this._consoleWriteChain || Promise.resolve())
        .then(() => current() ? write(current) : undefined).catch(() => {});
    },

    // Only sanitized plain text ever reaches the pty: control characters and escape
    // sequences are stripped, newlines become Enter; an image-only clipboard pastes
    // nothing and says so.
    writeConsolePaste(text) {
      if (!this.term) return;
      const clean = String(text ?? '')
        .replace(/\r\n?/g, '\r')
        .replace(/[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F]/g, '')
        .slice(0, 100000);
      if (clean) { return this.execution.input(clean); }
      this.setStatus(I18N.t('console.pasteNoText'));
    },

    fitConsole() {
      if (!this.term || !this.fitAddon) return;
      const panel = document.getElementById('console-content');
      if (!panel || panel.offsetParent === null) return; // hidden tab — nothing to fit yet
      try {
        this.fitAddon.fit();
        API.ptyResize(this.term.cols, this.term.rows);
        this.log('terminal.resize', { cols: this.term.cols, rows: this.term.rows });
      } catch {}
    },

    async runInConsole() {
      this.running = true;
      this._stopRequested = false;
      this.clearDiagnostics();
      this.showPanel();
      this.switchPanel('console');
      this.setStatus(I18N.t('status.running'));
      if (!this.ensureConsole()) {
        this.running = false;
        return;
      }
      this.term.reset();
      this._consoleHold = { chunks: [], timer: null }; // silent type-ahead until first output
      const t0 = performance.now();
      const r = await API.runConsole(this._runFile || this.activeFile);
      if (!r || !r.ok) {
        const why = r && r.reason === 'axiom-not-found'
          ? I18N.t('console.axiomNotFound')
          : I18N.t('console.failed') + (r && r.detail ? ` (${r.detail})` : r && r.reason ? ` (${r.reason})` : '');
        this.term.write('\x1b[31m' + why + '\x1b[0m\r\n');
        this.setStatus(I18N.t('status.error'));
        this.running = false;
        return;
      }
      this.fitConsole();
      this.term.focus();
      // The exit event (wired once in setupConsoleEvents) finalizes status/time/running.
      this._consoleT0 = t0;
    },

    // Wired once: pty data streams into the terminal; the exit event finalizes the run
    // (status, execution time) and releases the Run button.
    setupConsoleEvents() {
      API.onPtyData((d) => {
        if (!this.term || !this.running) return;
        this.flushConsoleHold(); // typed-ahead input flushes on the first program output
        this.term.write(d);
      });
      API.onPtyExit(({ exitCode, diagnostics }) => {
        if (!this.running) return;
        this.running = false;
        this._consoleHold = null; // the program is gone — held type-ahead is meaningless now
        const hasDiagnostics = Array.isArray(diagnostics) && diagnostics.length > 0;
        if (this.term && !hasDiagnostics) {
          this.term.write(`\r\n\x1b[2m[${exitCode === 0 ? I18N.t('status.finished') : I18N.t('status.exited') + ' ' + exitCode}]\x1b[0m\r\n`);
        }
        if (this._stopRequested) {
          this.setStatus(I18N.t('status.stopped'));
          this._stopRequested = false;
        } else if (exitCode === 0) {
          this.setStatus(I18N.t('status.finished'));
        } else {
          this.setStatus(`${I18N.t('status.exited')} ${exitCode}`);
        }
        if (hasDiagnostics) {
          // Diagnostics never enter xterm. Preserve program output preceding a runtime
          // diagnostic; compile failures naturally leave the console empty.
          this.applyDiagnostics(diagnostics, true);
          this.switchPanel('diagnostics');
        }
        if (this._consoleT0) {
          I18N.setText(document.getElementById('status-execution-time'), 'status.totalTimeElapsed', Math.round(performance.now() - this._consoleT0));
          this._consoleT0 = null;
        }
        this.focusEditor();
      });
    }
  };
})(window);
