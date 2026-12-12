// Тематический модуль renderer. Состояние остаётся у экземпляра AxiomIDE.
(function (window) {
  'use strict';
  window.AxiomEditorBackground = {
    // The buffer is checked without saving (`axiom check --stdin --json`, debounced).
    // Its file path accompanies the buffer so the main process can run the CLI from the
    // active file's directory.
    scheduleLiveCheck() {
      const epoch = this._liveCheckEpoch.next();
      if (this._restoringSession) return;
      clearTimeout(this._liveCheckTimer);
      const seq = epoch.id;
      this._liveCheckTimer = setTimeout(() => this.runLiveCheck(epoch).catch((e) => this.log('check.live.exception', { message: e?.message || String(e) }, 'error')), 600);
      this.log('check.live.scheduled', { seq });
    },

    async runLiveCheck(epoch = this._liveCheckEpoch.current) {
      const seq = epoch.id;
      if (this._restoringSession || this.projectSession.loading) return;
      const model = this.editor.getModel();
      if (!model || model.getLanguageId() !== 'axiom' || !this._liveCheckEpoch.isCurrent(epoch)) return;
      if (this._formatBusy) { this.log('check.live.skipped-format', { seq, busy: this._formatBusy }); return; }
      const text = model.getValue();
      const filePath = this.activeFile; // keep diagnostics tied to their file
      this.log('check.live.start', { seq, length: text.length, filePath });
      let r;
      try { r = await this.documentServices.request(filePath, 'document.analyse'); }
      catch (error) {
        if (!this._liveCheckEpoch.isCurrent(epoch) || this.editor.getModel() !== model || model.isDisposed?.() || model.getValue() !== text) return;
        throw error;
      }
      if (!r || !Array.isArray(r.diagnostics)) { this.log('check.live.failed', { seq, reason: r?.reason }); return; }
      const m = this.editor.getModel();
      if (!this._liveCheckEpoch.isCurrent(epoch) || this._formatBusy || !m || m !== model) { this.log('check.live.stale', { seq }); return; }
      if (m.getValue() !== text) { this.log('check.live.stale-edit', { seq }); return; } // stale
      r.diagnostics.forEach((d) => { d.file = d.sourceFilePath || filePath; d.col = d.column; });
      // Ошибки исполнения относятся к тому же неизменённому снимку: фоновая
      // проверка, поставленная в очередь до запуска, не должна их стирать.
      // Действующая ошибка сохраняется независимо от файла происхождения: снимок
      // проверяется по документу самой диагностики, а не по активному файлу.
      // AXBC is not an editor snapshot: live source analysis cannot invalidate it.
      // Explicit checks and the next execution still replace/clear diagnostics.
      const runtime = (this._lastDiagnostics || []).filter((d) =>
        d.artifactOnly || (d.executionSnapshot && this.diagnosticMatchesSnapshot(d)));
      const diagnostics = runtime.length ? [...r.diagnostics, ...runtime] : r.diagnostics;
      this.applyDiagnostics(diagnostics, true);
      this.log('check.live.applied', { seq, diagnostics: diagnostics.length, runtime: runtime.length });
    },

    // Outline panel — the current file's top-level declarations (SUB / FUNCTION / TYPE)
    // using DesktopHost syntax structure, with an immediate local preview. Clicking an item jumps to
    // its line. The panel is rebuilt on content change (debounced) and when switching tabs.
    rebuildOutline() {
      if (this._formatBusy && this.editor.getModel()) { this.log('outline.skipped-format', { busy: this._formatBusy }); return; }
      if (!this.outlinePanel) this.outlinePanel = new window.OutlinePanel(this);
      this.studio?.compactOutline();
      this.outlinePanel.rebuild();
    },

    scheduleOutlineRebuild() {
      clearTimeout(this._outlineTimer);
      const epoch = this._outlineEpoch.next();
      const seq = epoch.id;
      this._outlineTimer = setTimeout(() => {
        if (!this._outlineEpoch.isCurrent(epoch)) return;
        this.log('outline.rebuild.start', { seq });
        this.rebuildOutline();
        this.log('outline.rebuild.end', { seq });
      }, 200);
    },

    async check(explicit = false) {
      if(this.projectSession?.descriptor)return window.ProjectView.check(this,explicit);
      const target = this.activeFile;
      if (!target) return;
      const startedAt = performance.now();
      try {
        const r = await this.documentServices.request(target, 'document.compile');
        if (!r || target !== this.activeFile) return;
        r.diagnostics.forEach(d => { d.file = d.sourceFilePath || target; d.col = d.column; });
        if (r.status === 'BackendFailure' && !r.diagnostics.some(d => String(d.severity || '').toLowerCase() === 'error')) throw new Error(I18N.t('status.bytecodeMissing'));
        this.applyDiagnostics(r.diagnostics, true);
        if (explicit) {
          const elapsed = Math.round(performance.now() - startedAt);
          const failed = (r.diagnostics || []).some((d) => String(d.severity || '').toLowerCase() === 'error');
          I18N.setText(document.getElementById('status-execution-time'), 'status.compileTimeElapsed', elapsed);
          if (failed) this.setStatus(I18N.t('status.error'));
        }
      } catch (e) {
        if (target !== this.activeFile) return;
        this.showIdeProblem('status.checkFailed', e && e.message ? e.message : String(e));
        const elapsed = Math.round(performance.now() - startedAt);
        if (explicit) {
          I18N.setText(document.getElementById('status-execution-time'), 'status.compileTimeElapsed', elapsed);
          this.setStatus(I18N.t('status.error'));
        }
      }
      // An explicit check always surfaces the Problems panel — both to show errors and to
      // visibly confirm "Проблем нет" on success.
      if (explicit) this.switchPanel('diagnostics');
      if (explicit) this.focusEditor();
    }
  };
})(window);
