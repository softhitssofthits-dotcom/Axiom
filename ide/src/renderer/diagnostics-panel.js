// Тематический модуль renderer. Состояние остаётся у экземпляра AxiomIDE.
(function (window) {
  'use strict';
  window.AxiomDiagnosticsPanel = {
    findModelForFile(file) {
      if (!file) return this.activeFile ? this.openFiles.get(this.activeFile)?.model : null;
      const name = file.split(/[/\\]/).pop();
      for (const [p, { model }] of this.openFiles) {
        if (p === file || p.endsWith(file) || file.endsWith(p)) return model;
      }
      for (const [p, { model }] of this.openFiles) {
        if (p.split(/[/\\]/).pop() === name) return model;
      }
      return null;
    },

    clearDiagnostics() {
      this.log('diagnostics.clear');
      document.getElementById('diagnostics-content').innerHTML = '';
      this._lastDiagnostics = [];
      this.updateDiagnosticFilters();
    },

    diagnosticCategory(d) {
      return d.severity === 'error' ? 'error' : d.code === 'MB2047' ? 'advice' : 'warning';
    },

    updateDiagnosticFilters() {
      const diags = this._lastDiagnostics || [];
      for (const button of document.querySelectorAll('[data-diagnostic-filter]')) {
        const category = button.dataset.diagnosticFilter;
        const count = category === 'all' ? diags.length : diags.filter(d => this.diagnosticCategory(d) === category).length;
        button.textContent = I18N.t('problems.' + category) + ' (' + count + ')';
        UIControls.setPressed(button, category === this._diagnosticFilter);
      }
      const content = document.getElementById('diagnostics-content');
      content.querySelector('#diagnostic-empty')?.remove();
      const items = [...content.querySelectorAll('.diagnostic-item')];
      for (const item of items) item.hidden = this._diagnosticFilter !== 'all' && item.dataset.category !== this._diagnosticFilter;
      if (!items.some(item => !item.hidden)) {
        const empty = document.createElement('div'); empty.id = 'diagnostic-empty'; empty.className = 'recent-empty';
        empty.textContent = I18N.t(diags.length ? 'problems.filteredEmpty' : 'problems.empty');
        content.appendChild(empty);
      }
    },

    clearUsageAdvice() {
      const model = this.editor.getModel();
      if (!model || !this._lastDiagnostics?.some(d => d.code === 'MB2047' && d.file === this.activeFile)) return;
      const markers = this.monaco.editor.getModelMarkers({ owner: 'axiom', resource: model.uri });
      this.monaco.editor.setModelMarkers(model, 'axiom', markers.filter(m => m.code !== 'MB2047'));
      this.reconcileDiagnosticPeek(new Map([[model, markers.filter(m => m.code !== 'MB2047')]]));
      this._lastDiagnostics = this._lastDiagnostics.filter(d => d.code !== 'MB2047' || d.file !== this.activeFile);
      document.querySelectorAll('#diagnostics-content .diagnostic-item').forEach(item => {
        if (item.dataset.code === 'MB2047' && item.dataset.file === this.activeFile) item.remove();
      });
      this.updateDiagnosticFilters();
    },

    refreshExecutionDiagnostics(model) {
      if (this._lastDiagnostics?.some(d => d.executionSnapshot && this.openFiles.get(d.file)?.model === model))
        this.applyDiagnostics(this._lastDiagnostics, this._lastDiagnosticsOnlyActive, this._lastDiagnosticsTargetFile);
    },

    diagnosticMatchesSnapshot(d) {
      if (d.artifactOnly) return false;
      if (!d.executionSnapshot) return true;
      const entry = this.openFiles.get(d.file);
      return !!entry && (d.executionSnapshot.documentId==null || entry.documentId === d.executionSnapshot.documentId) && !entry.model.isDisposed?.() &&
        entry.model.getValue() === d.executionSnapshot.sourceText;
    },

    reconcileDiagnosticPeek(byModel) {
      const model=this.editor?.getModel();
      if(!model||!byModel.has(model))return;
      const controller=this.editor.getContribution?.('editor.contrib.markerController');
      if(!controller?._widget)return;
      const position=controller._widget.position;
      if(!position){controller.close(false);return;}
      const markers=byModel.get(model);
      const present=markers.some(m=>(position.lineNumber>m.startLineNumber||position.lineNumber===m.startLineNumber&&position.column>=m.startColumn)&&
        (position.lineNumber<m.endLineNumber||position.lineNumber===m.endLineNumber&&position.column<=m.endColumn));
      if(!present)controller.close(false);
    },

    applyDiagnostics(diags, onlyActive = false, targetFile = null) {
      this.log('diagnostics.apply.start', { count: Array.isArray(diags) ? diags.length : 0, onlyActive, focus: this.focusState() });
      const monaco = this.monaco;
      const byModel = new Map();
      if (targetFile) {
        // A full project check owns all project sources, including clean
        // background models. Other open documents retain their markers.
        for (const file of Array.isArray(targetFile) ? targetFile : [targetFile]) {
          const target = this.openFiles.get(file);
          if (target) byModel.set(target.model, []);
        }
      } else if (onlyActive) {
        const active = this.activeFile ? this.openFiles.get(this.activeFile) : null;
        if (active) byModel.set(active.model, []);
      } else {
        for (const { model } of this.openFiles.values()) byModel.set(model, []);
      }

      for (const diagnostic of diags) {
        const entry = this.openFiles.get(diagnostic.file);
        if (entry && !byModel.has(entry.model)) byModel.set(entry.model, []);
      }

      this.assistant?.acceptDiagnostics(byModel.keys());
      const el = document.getElementById('diagnostics-content');
      el.innerHTML = '';
      this._lastDiagnostics = diags;
      this.studio?.updateDiagnostics();
      this._lastDiagnosticsOnlyActive = onlyActive;
      this._lastDiagnosticsTargetFile = targetFile;

      if (!diags.length) {
        for (const model of byModel.keys()) monaco.editor.setModelMarkers(model, 'axiom', []);
        this.reconcileDiagnosticPeek(byModel);
        this.updateDiagnosticFilters();
        this.log('diagnostics.apply.end', { count: 0, focus: this.focusState() });
        return;
      }

      for (const d of diags) {
        const category = this.diagnosticCategory(d);
        const sev = category === 'advice' ? monaco.MarkerSeverity.Hint : d.severity === 'error' ? monaco.MarkerSeverity.Error : monaco.MarkerSeverity.Warning;
        const line = Math.max(1, d.line || 1);
        const col = Math.max(1, d.col || 1);
        const len = Math.max(1, d.length || 1);

        const model = this.findModelForFile(d.file);
        if (model && byModel.has(model) && this.diagnosticMatchesSnapshot(d)) {
          byModel.get(model).push({
            startLineNumber: line, startColumn: col,
            endLineNumber: line, endColumn: col + len,
            message: this.localizedDiagText(d),
            severity: sev,
            code: d.code,
            ...(category === 'advice' ? { tags: [monaco.MarkerTag.Unnecessary] } : {}),
          });
        }

        const item = document.createElement('div');
        item.className = 'diagnostic-item';
        item.dataset.category = category;
        item.dataset.code = d.code;
        const icon = document.createElement('span');
        icon.className = 'diagnostic-icon ' + category + (category === 'advice' ? ' codicon codicon-lightbulb' : '');
        icon.textContent = category === 'advice' ? '' : d.severity === 'error' ? '\u2716' : '\u26A0\uFE0E';
        const message = document.createElement('span');
        message.className = 'diagnostic-message';
        message.textContent = this.localizedDiagText(d);
        const location = document.createElement('span');
        location.className = 'diagnostic-location';
        location.textContent = `${d.file ? d.file.split(/[/\\]/).pop() : ''}:${line}:${col}`;
        item.dataset.file = d.file || ''; // lets closeFile prune stale rows
        item.appendChild(icon);
        item.appendChild(message);
        item.appendChild(location);
        item.addEventListener('click', () => this.jumpToDiagnostic(d));
        el.appendChild(item);
      }

      for (const [model, markers] of byModel) monaco.editor.setModelMarkers(model, 'axiom', markers);
      this.reconcileDiagnosticPeek(byModel);
      if ([...byModel.values()].some(markers => markers.some(marker => marker.severity === monaco.MarkerSeverity.Error))) {
        // Показываем ошибки сразу, даже если панель скрыта или выбран другой фильтр.
        // Фокус редактора сохраняется, чтобы пользователь мог продолжить набор.
        this._diagnosticFilter = 'all';
        this.showPanel();
        this.switchPanel('diagnostics');
      }
      this.updateDiagnosticFilters();
      this.log('diagnostics.apply.end', { count: diags.length, focus: this.focusState() });
    },

    jumpTo(file, line, col) {
      if(this.assistant){
        const target=this.findModelForFile(file);
        const entry=[...this.openFiles].find(([,doc])=>doc.model===target);
        if(entry)this.assistant.navigate(entry[0],line,col);
        return;
      }
      const model = this.findModelForFile(file);
      if (!model) return; // the file's editor is gone — do NOT move the caret of whatever is active
      for (const [p, f] of this.openFiles) {
        if (f.model === model && p !== this.activeFile) { this.switchToFile(p); break; }
      }
      if (!this.activeFile) return;
      this.editor.setPosition({ lineNumber: line, column: col });
      this.editor.revealLineInCenter(line);
      this.editor.focus();
    },

    localizedDiagText(d) {
      const text = window.DiagnosticLanguage.text(d, this.settings.language);
      if (d.artifactOnly) return text + (this.settings.language === 'en'
        ? ' [Compiled file; source navigation unavailable.]'
        : ' [Скомпилированный файл; переход к исходнику недоступен.]');
      if (this.diagnosticMatchesSnapshot(d)) return text;
      return text + (this.settings.language === 'en'
        ? ' [Error in the executed version; the current document has changed or was closed.]'
        : ' [Ошибка запущенной версии; текущий документ изменён или был закрыт.]');
    },

    findMarkerAt(pos) {
      const model = this.editor.getModel();
      if (!model || !pos) return null;
      const markers = this.monaco.editor.getModelMarkers({ owner: 'axiom', resource: model.uri });
      return markers.find((m) => m.startLineNumber <= pos.lineNumber && pos.lineNumber <= m.endLineNumber
        && m.startColumn <= pos.column && pos.column <= m.endColumn) || null;
    },

    // Alt+F8 entry point: the marker at the caret wins, then the next marker after the caret
    // (wrapping to the first), then the first marker. No-op when the file has no problems.
    showMarkerPeekAtCaret() {
      const model = this.editor.getModel();
      if (!model) return;
      const markers = this.monaco.editor.getModelMarkers({ owner: 'axiom', resource: model.uri });
      if (!markers.length) return;
      const sorted = markers.slice().sort((a, b) => (b.severity - a.severity)
        || (a.startLineNumber - b.startLineNumber) || (a.startColumn - b.startColumn));
      const pos = this.editor.getPosition();
      const at = pos && sorted.find((m) => m.startLineNumber <= pos.lineNumber && pos.lineNumber <= m.endLineNumber
        && m.startColumn <= pos.column && pos.column <= m.endColumn);
      const after = pos && sorted.find((m) => m.startLineNumber > pos.lineNumber
        || (m.startLineNumber === pos.lineNumber && m.startColumn > pos.column));
      this.showErrorDetailsForMarker(at || after || sorted[0]);
    },

    // Opens the same Monaco marker peek view as Alt+F8, anchored at the given marker.
    showErrorDetailsForMarker(marker) {
      const controller = this.editor.getContribution('editor.contrib.markerController');
      if (!controller || typeof controller.showAtMarker !== 'function') return;
      // Opening the error details also surfaces the Problems tab: the panel becomes
      // visible (if hidden) and "Проблемы" becomes its active tab.
      this.showPanel();
      this.switchPanel('diagnostics');
      this.editor.setPosition({ lineNumber: marker.startLineNumber, column: marker.startColumn });
      // Monaco's showAtMarker walks a severity-sorted marker list: with an error elsewhere
      // a WARNING click lands on the ERROR. Bootstrap the lazy peek widget, then show the
      // EXACT clicked marker through the widget with its own 1-based index in that same
      // sorted list — the clicked problem is always the one displayed.
      controller.showAtMarker(marker);
      const model = this.editor.getModel();
      const sorted = this.monaco.editor.getModelMarkers({ owner: 'axiom', resource: model ? model.uri : undefined })
        .slice()
        .sort((a, b) => (b.severity - a.severity) || (a.startLineNumber - b.startLineNumber) || (a.startColumn - b.startColumn) || a.message.localeCompare(b.message));
      const idx = sorted.findIndex((m) => m.startLineNumber === marker.startLineNumber && m.startColumn === marker.startColumn
        && m.endLineNumber === marker.endLineNumber && m.endColumn === marker.endColumn && m.message === marker.message);
      if (controller._widget && typeof controller._widget.showAtMarker === 'function' && idx >= 0) {
        controller._widget.showAtMarker(sorted[idx], idx + 1, sorted.length);
      }
      // The peek grabs focus asynchronously on show; make sure the editor wins the race.
      this.editor.focus();
      setTimeout(() => { if (!this.editor.hasTextFocus()) this.editor.focus(); }, 0);
    },

    // Problems panel: a click navigates AND opens the extended error details in the editor.
    jumpToDiagnostic(d) {
      if (d.artifactOnly) { this.setStatus(this.localizedDiagText(d)); return; }
      if(d.file && !this.openFiles.has(d.file) && this.openFile && (!d.executionSnapshot || d.executionSnapshot.documentId==null)) {
        return this.openFile(d.file).then(()=>{
          if(this.openFiles.has(d.file)) {
            this.applyDiagnostics(this._lastDiagnostics || [d],this._lastDiagnosticsOnlyActive,this._lastDiagnosticsTargetFile);
            this.jumpToDiagnostic(d);
          }
        }).catch(error=>this.log('diagnostics.document.failed',{message:error.message}));
      }
      if (!this.diagnosticMatchesSnapshot(d)) { this.setStatus(this.localizedDiagText(d)); return; }
      const line = Math.max(1, d.line || 1);
      const col = Math.max(1, d.col || 1);
      this.jumpTo(d.file, line, col);
      const marker = this.findMarkerAt({ lineNumber: line, column: col });
      if (marker) this.showErrorDetailsForMarker(marker);
    },

    // IDE-level failure (an IPC invoke threw / xterm.js failed to load): surface it as a
    // synthetic problem row in Problems. line/col 0 keep the row out of the editor
    // squiggles; the text carries the explanation.
    showIdeProblem(messageKey, detail) {
      const msg = I18N.t(messageKey) + (detail ? ' ' + detail : '');
      this.applyDiagnostics([{
        file: this.activeFile || '', line: 0, col: 0, severity: 'error', code: 'AXIOM-IDE',
        message: msg,
      }], true);
      this.showPanel();
      this.switchPanel('diagnostics');
    }
  };
})(window);
