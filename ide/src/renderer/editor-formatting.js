// Тематический модуль renderer. Состояние остаётся у экземпляра AxiomIDE.
(function (window) {
  'use strict';
  window.AxiomEditorFormatting = {
    async formatWholeDocument(owner, path = this.activeFile, method = 'document.format', saveCleanDocument = false) {
      const entry = this.openFiles.get(path);
      // Сохраняем только документы, которые были чистыми до постановки в очередь.
      const saveSnapshot = saveCleanDocument && entry && !entry.readonly && !entry.closing &&
        !path.startsWith('untitled') && !this.openFiles.isDirty(path)
        ? { entry, savedText: entry.savedText } : null;
      const previous = this._formatDocumentPending;
      let release;
      const pending = new Promise(resolve => { release = resolve; });
      this._formatDocumentPending = pending;
      try {
        if (previous) await previous;
        if (!entry || this.openFiles.get(path) !== entry || entry.model.isDisposed?.()) return false;
        return await this.performWholeDocumentFormat(owner, path, method, saveSnapshot);
      } finally {
        release();
        if (this._formatDocumentPending === pending) this._formatDocumentPending = null;
      }
    },

    async performWholeDocumentFormat(owner, path, method, saveSnapshot = null) {
      if (this.running && path === this._runFile) return false;
      const document = this.openFiles.get(path);
      const model = document?.model;
      if (!model) return;
      if (document.readonly || model.getLanguageId() !== "axiom") return true;
      if (this._formatBusy) {
        this.log('format.document.skipped-busy', { owner, busy: this._formatBusy });
        return;
      }
      const sel = this.editor.getModel() === model ? this.editor.getSelection() : null;
      const text = model.getValue();
      const saveFormatted = saveSnapshot?.entry === document && document.path === path &&
        !document.closing && !document.missing && document.savedText === saveSnapshot.savedText &&
        text === saveSnapshot.savedText;
      const formattingStyle = this.settings.formattingStyle || 'Classic';
      const smartIdentifierEnabled = !!this.settings.smartIdentifierEnabled;
      const epoch = this._formatEpoch.next();
      const request = epoch.id;
      clearTimeout(this._liveCheckTimer);
      this._liveCheckTimer = null;
      this._formatBusy++;
      this.log('format.document.start', { owner, length: text.length, request });
      try {
        let r;
        try { r = await this.documentServices.request(path, method, { formattingStyle, smartIdentifierEnabled }); }
        catch (error) {
          if (!this._formatEpoch.isCurrent(epoch) || this.openFiles.get(path) !== document || model.isDisposed?.() || model.getValue() !== text ||
              formattingStyle !== (this.settings.formattingStyle || 'Classic') ||
              smartIdentifierEnabled !== !!this.settings.smartIdentifierEnabled ||
              (this.running && this.openFiles.get(this._runFile)?.model === model)) return;
          throw error;
        }
        if (!r || typeof r.sourceText !== 'string') { this.log('format.document.failed', { owner, request, reason: r?.reason }); return; }
        const m = this.openFiles.get(path)?.model;
        if (this.running && path === this._runFile) return;
        if (formattingStyle !== (this.settings.formattingStyle || 'Classic')) return;
        if (smartIdentifierEnabled !== !!this.settings.smartIdentifierEnabled) return;
        if (!this._formatEpoch.isCurrent(epoch) || !m || m !== model) { this.log('format.document.stale', { owner, request }); return; }
        if (m.getValue() !== text) { this.log('format.document.stale-edit', { owner, request }); return; } // the buffer changed while the request was in flight — stale, skip
        const edits = this.lineDiffEdits(m, r.sourceText);
        if (!edits.length) { this.log('format.document.noop', { owner, request }); return true; }
        model.pushStackElement();
        this._autoFormatting = true;
        try {
          model.pushEditOperations([], edits, () => null);
        } finally {
          this._autoFormatting = false;
        }
        model.pushStackElement(); // the whole autoformat is a single undo step
        if (sel && this.editor.getModel() === model) this.editor.setSelection(sel);
        this.log('format.document.applied', { owner, request, edits: edits.length });
        if (saveFormatted && this.openFiles.get(path) === document && document.path === path &&
            !document.closing && document.savedText === saveSnapshot.savedText &&
            model.getValue().replace(/\r\n?/g, '\n') === r.sourceText.replace(/\r\n?/g, '\n')) {
          // save() записывает снимок; новые правки во время записи остаются несохранёнными.
          if (!await this.save(path)) return false;
        }
        return true;
      } catch (e) {
        this.log('format.document.exception', { owner, request, filePath: path, message: e?.message || String(e) }, 'error');
        if (this.activeFile === path) this.showIdeProblem('status.fmtFailed', e?.message || String(e));
        return false;
      } finally {
        this._formatBusy = Math.max(0, this._formatBusy - 1);
        if (!this._formatBusy) { this.scheduleLiveCheck(); this.scheduleOutlineRebuild(); }
      }
    },

    // Per-line diff against the formatter result. The formatter is line-preserving (one source
    // line = one output line), so only same-line replacements plus trailing-newline normalization
    // are expected; anything unexpected falls back to one full-range replace.
    lineDiffEdits(model, formatted) {
      const monaco = this.monaco;
      const cur = model.getValue().replace(/\r\n/g, '\n').split('\n');
      const want = formatted.replace(/\r\n/g, '\n').split('\n');
      const fullReplace = [{ range: model.getFullModelRange(), text: formatted, forceMoveMarkers: true }];
      const lineEdit = (i, text) => ({ range: new monaco.Range(i + 1, 1, i + 1, cur[i].length + 1), text, forceMoveMarkers: true });
      if (cur.length !== want.length) {
        if (want.length === cur.length + 1 && want[want.length - 1] === '') {
          const edits = [];
          for (let i = 0; i < cur.length; i++) if (cur[i] !== want[i]) edits.push(lineEdit(i, want[i]));
          edits.push({ range: new monaco.Range(cur.length, cur[cur.length - 1].length + 1, cur.length, cur[cur.length - 1].length + 1), text: '\n', forceMoveMarkers: true });
          return edits;
        }
        if (want.length === cur.length - 1 && cur[cur.length - 1] === '') {
          const edits = [];
          for (let i = 0; i < want.length; i++) if (cur[i] !== want[i]) edits.push(lineEdit(i, want[i]));
          edits.push({ range: new monaco.Range(cur.length - 1, cur[cur.length - 2].length + 1, cur.length, cur[cur.length - 1].length + 1), text: '', forceMoveMarkers: true });
          return edits;
        }
        return fullReplace;
      }
      const edits = [];
      for (let i = 0; i < cur.length; i++) if (cur[i] !== want[i]) edits.push(lineEdit(i, want[i]));
      return edits;
    },

    async setFormattingStyle(style) {
      if (!['Classic', 'Modern'].includes(style)) return;
      this.saveSettings({ formattingStyle: style });
      this.updateFormatMenuChecks();
      const previous = this._styleSwitchPending;
      let release;
      const pending = new Promise(resolve => { release = resolve; });
      this._styleSwitchPending = pending;
      try {
        if (previous) await previous;
        const documents = [...this.openFiles.keys()].map(path => [path, this.openFiles.get(path)]);
        for (const [path, entry] of documents) {
          if (this.openFiles.get(path) !== entry || entry.model.isDisposed?.()) continue;
          await this.formatWholeDocument('ax-style-switch', path, 'document.format', true);
        }
      } finally {
        release();
        if (this._styleSwitchPending === pending) this._styleSwitchPending = null;
      }
    },

    updateFormatMenuChecks() {
      UIControls.setMenuChecked(document.querySelector('.menu-check[data-check="smartIdentifier"]'), this.settings.smartIdentifierEnabled);
      for (const [key, style] of [['formatClassic', 'Classic'], ['formatModern', 'Modern']]) {
        UIControls.setMenuChecked(document.querySelector('.menu-check[data-check="' + key + '"]'), (this.settings.formattingStyle || 'Classic') === style);
      }
    },

    async formatDocument() {
      if (!this.activeFile) return;
      if (await this.formatWholeDocument('ax-format-command')) this.setStatus(I18N.t('status.formatted'));
      this.focusEditor();
    },

    async editLineTransition(model, previousLineNumber, position) {
      if(this.editor.getContribution('snippetController2')?.isInSnippet())return;
      if (this.running && this.openFiles.get(this._runFile)?.model === model) return;
      if (this._autoFormatting || this._formatBusy || !this.activeFile || model !== this.editor.getModel()) return;
      const document = this.openFiles.get(this.activeFile);
      if (!document || document.readonly || model.getLanguageId() !== 'axiom') return;
      const caretOffset = model.getOffsetAt(position);
      const smartIdentifierEnabled = !!this.settings.smartIdentifierEnabled;
      const indentMode=this.settings.editorPreferences?.autoIndent || window.EditorPreferences.defaults(this.monaco).autoIndent;
      const nativeIndent=/^[ \t]*/.exec(model.getLineContent(position.lineNumber))[0];
      const path = this.activeFile, text = model.getValue();
      const formattingStyle = this.settings.formattingStyle || 'Classic';
      const token = {};
      this._structuralRequests ||= new WeakMap();
      this._structuralRequests.set(model, token);
      const current = () => this._structuralRequests.get(model) === token && this.activeFile === path &&
        this.openFiles.get(path) === document && !model.isDisposed?.() && this.editor.getModel() === model &&
        model.getValue() === text && smartIdentifierEnabled === !!this.settings.smartIdentifierEnabled &&
        formattingStyle === (this.settings.formattingStyle || 'Classic') &&
        indentMode === (this.settings.editorPreferences?.autoIndent || window.EditorPreferences.defaults(this.monaco).autoIndent) &&
        !this.editor.getContribution('snippetController2')?.isInSnippet() &&
        !(this.running && this.openFiles.get(this._runFile)?.model === model) &&
        model.getOffsetAt(this.editor.getPosition()) === caretOffset;
      let applying = false;
      try {
        const result = await this.documentServices.request(this.activeFile, 'document.editTransition', {
          previousLineNumber, currentLineNumber: position.lineNumber, caretOffset,
          formattingStyle, smartIdentifierEnabled });
        if (!result || !current()) return;
        this.editedLines.consume(model,previousLineNumber);
        if (!result.edits.length) return;
        const edits = result.edits.map(e => {
          if (!Number.isInteger(e.start) || !Number.isInteger(e.length) || e.start < 0 || e.length < 0 ||
              e.start + e.length > model.getValueLength()) throw new Error('Некорректный диапазон правки.');
          const start=model.getPositionAt(e.start),end=model.getPositionAt(e.start+e.length);
          return {range:new this.monaco.Range(start.lineNumber,start.column,end.lineNumber,end.column),text:e.newText};
        });
        applying = true;
        this.editor.pushUndoStop();this._autoFormatting=true;
        try {
          this.editor.executeEdits('axiom-block-edit',edits);
          let caret=model.getPositionAt(result.newCaretOffset);
          // Простые режимы сохраняют отступ, который уже выбрал Monaco.
          // Структурный алгоритм Axiom задаёт отступы только в расширенных режимах.
          if(['none','keep','brackets'].includes(indentMode)){
            const actualIndent=/^[ \t]*/.exec(model.getLineContent(caret.lineNumber))[0];
            if(actualIndent!==nativeIndent){
              this.editor.executeEdits('axiom-native-indent',[{range:new this.monaco.Range(caret.lineNumber,1,caret.lineNumber,actualIndent.length+1),text:nativeIndent}]);
              caret={lineNumber:caret.lineNumber,column:Math.max(1,caret.column-actualIndent.length+nativeIndent.length)};
            }
          }
          this.editor.setPosition(caret);
        }
        finally {this._autoFormatting=false;}
        this.editor.pushUndoStop();
      } catch(e) {
        if (applying || current()) this.showIdeProblem('status.fmtFailed', e?.message || String(e));
      }
    }
  };
})(window);
