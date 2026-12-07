// Тематический модуль renderer. Состояние остаётся у экземпляра AxiomIDE.
(function (window) {
  'use strict';
  const API = window.axiom;
  window.AxiomSessionRecovery = {
    persistRecovery(excluded = null) {
      if (!this._recoveryEnabled) return true;
      const state = [];
      for (const [p, f] of this.openFiles) {
        if (excluded?.has(f)) continue;
        const discarded = !!this._discardedOnExit?.has(f);
        if (discarded && p.startsWith('untitled')) continue;
        state.push([f, p, f.documentId, f.revision, f.savedText, !!f.missing, !!f.readonly, p === this.activeFile, discarded]);
      }
      const previous = this._recoverySnapshotState;
      if (!this._recoveryFailed && previous?.length === state.length &&
          state.every((row, index) => row.every((value, column) => value === previous[index][column]))) return true;
      const tabs = [];
      for (const [p, f] of this.openFiles) {
        if (excluded?.has(f)) continue;
        const discarded = this._discardedOnExit?.has(f);
        if (discarded && p.startsWith('untitled')) continue;
        tabs.push({ path: p, isActive: p === this.activeFile, content: discarded ? f.savedText : f.model.getValue(),
          savedText: f.savedText, isDirty: !discarded && (p.startsWith('untitled') ? f.model.getValue().length > 0 : this.openFiles.isDirty(p)),
          missing: !!f.missing, readonly: !!f.readonly });
      }
      let result;
      try { result = API.saveRecoverySync(tabs); }
      catch (error) { result = { ok: false, message: error.message }; }
      if (!result?.ok) { this._recoveryFailed = true; this.setStatus('Не удалось сохранить данные восстановления: ' + (result?.message || 'Нет ответа')); }
      else { this._recoveryFailed = false; this._recoverySnapshotState = state; }
      return !!result?.ok;
    },

    saveOpenTabs(useSync = false) {
      const active = this.openFiles.get(this.activeFile);
      if (active && this.editor.getModel() === active.model) active.viewState = this.editor.saveViewState();
      this.persistRecovery();
      const tabs = [];
      for (const [p, f] of this.openFiles) {
        const discarded = this._discardedOnExit?.has(f);
        if (discarded && p.startsWith("untitled")) continue;
        const isDirty = !discarded && this.dirty.has(p);
        tabs.push({ path: p, isActive: p === this.activeFile, content: isDirty ? f.model.getValue() : undefined, viewState: f.viewState });
      }
      // On window teardown the async invoke loses the race with the renderer being
      // destroyed; the synchronous send guarantees the final openTabs snapshot reaches
      // the main process.
      const patch = { openTabs: tabs,
        lastProjectDir: this.projectDir || this.settings.lastProjectDir || null,
        lastProjectFile: this.projectSession.descriptor?.projectFilePath || this.settings.lastProjectFile || null };
      if (useSync && API.saveSettingsSync) API.saveSettingsSync(patch);
      else this.saveSettings(patch);
    },

    async restoreTabs() {
      const state = await API.getRecovery();
      const recovery = state.tabs;
      this._recoveryDamaged = state.damaged;
      const tabs = recovery ?? this.settings.openTabs;
      const views = new Map((this.settings.openTabs || []).map(tab => [tab.path, tab.viewState]));
      if (Array.isArray(tabs) && tabs.length) {
        for (const tab of tabs) {
          if (tab.path && !tab.path.startsWith('untitled')) {
            try {
              const disk = await API.readFileContent(tab.path);
              const restored = typeof tab.content === 'string' && (recovery ? tab.isDirty : tab.content !== disk);
              const model = this.monaco.editor.createModel(restored ? tab.content : disk.replace(/^\uFEFF/, ''), /\.axm$/i.test(tab.path) ? 'axiom' : 'plaintext', this.monaco.Uri.file(tab.path));
              this.openFiles.set(tab.path, { model, viewState: views.get(tab.path) || null, readonly: !!tab.readonly });
              this.openFiles.get(tab.path).savedText = restored ? (tab.savedText ?? disk.replace(/^\uFEFF/, '').replace(/\r\n?/g, model.getEOL())) : model.getValue();
              this.openFiles.get(tab.path).missing = !!(restored && tab.missing);
              this.createTab(tab.path);
              if (restored) this.markDirty(tab.path, true);
              if (tab.isActive) this.switchToFile(tab.path);
            } catch {
              if (typeof tab.content !== 'string') continue;
              const model = this.monaco.editor.createModel(tab.content, /\.axm$/i.test(tab.path) ? 'axiom' : 'plaintext', this.monaco.Uri.file(tab.path));
              this.openFiles.set(tab.path, { model, viewState: views.get(tab.path) || null, readonly: !!tab.readonly });
              const entry = this.openFiles.get(tab.path); entry.savedText = tab.savedText ?? tab.content; entry.missing = true;
              this.createTab(tab.path); this.markDirty(tab.path, true);
              if (tab.isActive) this.switchToFile(tab.path);
            }
            API.watchFile(tab.path).catch(() => {});
          } else if (tab.path && typeof tab.content === 'string') {
            const model = this.monaco.editor.createModel(tab.content, 'axiom');
            this.openFiles.set(tab.path, { model, viewState: views.get(tab.path) || null });
            this.openFiles.get(tab.path).savedText = tab.savedText ?? '';
            this.createTab(tab.path);
            this.markDirty(tab.path, true);
            if (tab.isActive) this.switchToFile(tab.path);
            const m = tab.path.match(/^untitled(\d+)\.axm$/);
            if (m) this.untitled = Math.max(this.untitled, parseInt(m[1], 10));
          }
        }
        if (!this.activeFile && this.openFiles.size) this.switchToFile([...this.openFiles.keys()][0]);
        if (this.settings.smartIdentifierEnabled) {
          for (const path of this.openFiles.keys()) await this.formatWholeDocument('ax-smart-restore', path, 'document.normalizeIdentifiers');
        }
        // The restored buffer must be re-checked so the diagnostics (markers + Problems)
        // reappear right away.
        if (this.activeFile) this.scheduleLiveCheck();
        if (this.openFiles.size) return;
      }
    },

    async prepareWindowClose() {
      if (this._closingWindow) return;
      this._closingWindow = true;
      try {
        const approved = new Map();
        const discarded = new Set();
        for (const entry of [...this.openFiles.values()]) {
          if (!await this.prepareClose(entry.path, discarded)) return;
          approved.set(entry, entry.model.getValue());
        }
        if (this.openFiles.size !== approved.size || [...this.openFiles.values()].some(e => !approved.has(e) || approved.get(e) !== e.model.getValue())) return;
        this._discardedOnExit = discarded;
        this.saveOpenTabs(true);
        if (this._recoveryFailed) { this._discardedOnExit = null; return; }
        API.approveWindowClose();
      } finally { this._closingWindow = false; }
    }
  };
})(window);
