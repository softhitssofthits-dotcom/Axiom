// Тематический модуль renderer. Состояние остаётся у экземпляра AxiomIDE.
(function (window) {
  'use strict';
  const API = window.axiom;
  window.AxiomDocumentCommands = {
    newFile() {
      const model = this.monaco.editor.createModel('', 'axiom');
      let p;
      do { this.untitled++; p = `untitled${this.untitled}.axm`; } while (this.openFiles.has(p));
      this.openFiles.set(p, { model, viewState: null });
      this.createTab(p);
      this.switchToFile(p);
    },

    async openDialog() {
      const p = await API.openFileDialog();
      if (p) this.openFile(p);
    },

    async openFile(p, isCurrent = () => true, {activate=true} = {}) {
      if(/\.axproj$/i.test(p))return this.openProject(p);
      if (!isCurrent()) return;
      if (this.openFiles.has(p)) {
        if(activate)this.switchToFile(this.openFiles.get(p).path);
        // Re-opening an already-open file still bumps recency.
        if (!p.startsWith('untitled')) {
          API.addRecentFile(p).then((recent) => { this.settings.recentFiles = recent; this.renderRecentFiles(); }).catch(() => {});
        }
        return;
      }
      // Save As reserves its destination before the disk write. Opening a
      // second model here would make the subsequent store rename fail.
      if (this.documentSaver.hasPendingTarget(p)) {
        this.setStatus(I18N.t('status.openSaveTargetBusy', p));
        return false;
      }
      let content, readonly;
      try { content = await API.readFileContent(p); readonly = await API.fileReadonly(p); }
      catch { if (isCurrent()) alert(I18N.t('dialog.openFailed', p)); return; }
      if (!isCurrent()) return;
      // Пока читался файл, другая команда могла открыть его и получить правки.
      // Сохраняем уже созданную модель, не заменяя её повторным чтением с диска.
      if(this.openFiles.has(p)) {
        if(activate)this.switchToFile(this.openFiles.get(p).path);
        return;
      }
      // A save may have reserved this path while the read was in flight.
      if (this.documentSaver.hasPendingTarget(p)) {
        this.setStatus(I18N.t('status.openSaveTargetBusy', p));
        return false;
      }
      // После Save As старая модель сохраняет свой URI; исходный файл можно открыть отдельно.
      let uri=this.monaco.Uri.file(p);
      while(this.monaco.editor.getModel(uri))uri=uri.with({query:'axiomDocument='+String(this._modelSerial=(this._modelSerial||0)+1)});
      const model = this.monaco.editor.createModel(content.replace(/^\uFEFF/, ''), /\.axm$/i.test(p) ? 'axiom' : 'plaintext', uri);
      this.openFiles.set(p, { model, viewState: null, readonly });
      this.createTab(p);
      if(activate)this.switchToFile(p);
      // A freshly opened document is diagnosed right away (same debounced live check as
      // typing) — its squiggles must not wait for the first keystroke.
      this.scheduleLiveCheck();
      if (this.settings.smartIdentifierEnabled) await this.formatWholeDocument('ax-smart-open', p, 'document.normalizeIdentifiers');
      API.watchFile(p).catch(() => {});
      if (!p.startsWith('untitled')) {
        API.addRecentFile(p).then((recent) => { this.settings.recentFiles = recent; this.renderRecentFiles(); }).catch(() => {});
      }
    },

    updateTabIndicators(p, tab = null) {
      const entry = this.openFiles.get(p);
      if (!entry) return;
      if (!tab) tab = [...document.querySelectorAll(".editor-tab")].find(item => item.dataset.path === p);
      if (!tab) return;
      const changed = this.openFiles.hasTextChanges(p);
      const missing = !!entry.missing;
      tab.querySelector(".dirty-indicator").style.display = changed ? "inline" : "none";
      const warning = tab.querySelector(".missing-indicator");
      warning.style.display = missing ? "inline" : "none";
      warning.title = missing ? I18N.t("tab.fileUnavailable") : "";
      warning.setAttribute?.("aria-label", warning.title);
      tab.title = missing ? p + "\n" + warning.title : p;
    },

    refreshDirtyIndicators() {
      const open = new Set();
      for (const [p, entry] of this.openFiles) {
        open.add(p);
        const changed = p.startsWith('untitled') ? entry.model.getValue().length > 0 : this.openFiles.isDirty(p);
        if (changed) this.dirty.add(p); else this.dirty.delete(p);
        this.updateTabIndicators(p);
      }
      for (const p of [...this.dirty]) if (!open.has(p)) this.dirty.delete(p);
    },

    markDirty(p, d) {
      if (!d) this.openFiles.markSaved(p);
      else d = p.startsWith('untitled') ? this.openFiles.get(p)?.model.getValue().length > 0 : this.openFiles.isDirty(p);
      if (d) this.dirty.add(p); else this.dirty.delete(p);
      this.updateTabIndicators(p);
      this.persistRecovery();
    },

    async save(path = this.activeFile, saveAs = false, defaultPath = null) {
      const entry = this.openFiles.get(path);
      if (!entry) return false;
      path = entry.path;
      if (entry.readonly) { alert(I18N.t('dialog.readonly')); return false; }
      try {
        const result = await this.documentSaver.save(path, saveAs, defaultPath, (target,original)=>{
          if(target!==original&&this.projectFolderContains(target)&&/^\d+\.axm$/i.test(target.split(/[/\\]/).pop()))throw new Error(I18N.t('project.numericSourceName'));
        });
        if (!result) return false;
        if (result.path !== result.oldPath) await this.renameActive(result.path, result.oldPath);
        else if(this.projectFolderContains(result.path)){
          try{await this.refreshProjectFiles();}catch(error){this.showIdeProblem('project.failed',error.message);}
        }
        this.markDirty(result.path, this.openFiles.isDirty(result.path));
        this.setStatus(I18N.t('status.saved'));
        return !this.openFiles.isDirty(result.path);
      } catch (error) {
        this.setStatus(I18N.t('status.saveFailed'));
        alert(error.localeKey ? I18N.t(error.localeKey, ...(error.localeArgs || [])) : error.message);
        return false;
      }
    },

    async saveAll() {
      let allSaved = true;
      for (const entry of [...this.openFiles.values()]) {
        if (entry.path.startsWith('untitled') || this.openFiles.isDirty(entry.path)) {
          if (!await this.save(entry.path)) allSaved = false;
        }
      }
      return allSaved;
    },

    async prepareClose(path, discarded = null) {
      const entry = this.openFiles.get(path);
      if (!entry) return true;
      if (path.startsWith('untitled') && entry.model.getValue().length === 0) return true;
      if (!path.startsWith('untitled') && !this.openFiles.isDirty(path)) {
        let unavailable = false;
        try { await API.readFileContent(path); }
        catch { unavailable = true; }
        if (this.openFiles.get(path) !== entry || entry.path !== path) return false;
        if (unavailable) { entry.missing = true; this.markDirty(path, true); }
        if (!this.openFiles.isDirty(path)) return true;
      }
      const text = entry.model.getValue();
      const choice = await API.confirmDocumentClose(path.split(/[/\\]/).pop());
      if (this.openFiles.get(path) !== entry || entry.model.getValue() !== text) return false;
      if (choice === 'discard') { discarded?.add(entry); return true; }
      if (choice !== 'save') return false;
      return await this.save(path);
    },

    saveFailed(p) {
      // A failed disk write must be visible, keep the tab dirty and never rename it to
      // the unwritable path.
      this.setStatus(I18N.t('status.saveFailed'));
      alert(I18N.t('dialog.saveFailed', p));
      this.focusEditor();
    },

    async renameActive(newPath, old = this.activeFile) {
      const f = this.openFiles.get(old) || this.openFiles.get(newPath);
      if (!f) return;
      if (this.openFiles.has(old)) this.openFiles.rename(old, newPath);
      let projectError=null;
      try{await this.projectSession?.renamed(old,newPath);}catch(error){projectError=error;}
      if (this._runFile === old) this._runFile = newPath;
      this.dirty.delete(old);
      this.dirty.delete(newPath);
      if (this.activeFile === old) this.activeFile = newPath;
      API.unwatchFile(old).catch(() => {});
      API.watchFile(newPath).catch(() => {});
      const tab = [...document.querySelectorAll('.editor-tab')].find((t) => t.dataset.path === old);
      if (tab) {
        tab.dataset.path = newPath;
        tab.querySelector('.tab-name').textContent = newPath.split(/[/\\]/).pop();
      }
      // Rebind stale Problems rows to the new path so closeFile(newPath) prunes them too.
      document.querySelectorAll('#diagnostics-content .diagnostic-item').forEach((it) => {
        if (it.dataset.file === old) it.dataset.file = newPath;
      });
      // The file was just written to disk, so the renamed tab must not keep the dirty
      // marker visible.
      this.markDirty(newPath, this.openFiles.isDirty(newPath));
      document.getElementById('status-file-path').textContent = this.activeFile || '';
      document.querySelectorAll('.editor-tab').forEach((t) => t.classList.toggle('active', t.dataset.path === this.activeFile));
      this.updateSaveButton();
      this.rebuildOutline();
      this.assistant?.invalidate();
      this.assistant?.updateHistory();
      API.addRecentFile(newPath).then((recent) => { this.settings.recentFiles = recent; this.renderRecentFiles(); }).catch(() => {});
      if (this.projectDir && (this.projectFolderContains(old) || this.projectFolderContains(newPath))){
        try{await this.refreshProjectFiles();}catch(error){projectError ||= error;}
      }
      if(projectError)this.showIdeProblem('project.failed',I18N.t('project.savedEntryFailed',projectError.message));
    },

    updateSaveButton() {
      const normal = document.getElementById('tb-save-normal');
      const saveAs = document.getElementById('tb-save-as');
      if (!normal || !saveAs) return;
      const untitled = this.activeFile?.startsWith('untitled');
      normal.style.display = untitled ? 'none' : 'block';
      saveAs.style.display = untitled ? 'block' : 'none';
    },

    renderRecentFiles() {
      const container = document.getElementById('recent-files-list');
      container.innerHTML = '';
      if (!this.settings.recentFiles || !this.settings.recentFiles.length) {
        const empty = document.createElement('div');
        empty.className = 'recent-empty';
        empty.textContent = I18N.t('recent.empty');
        container.appendChild(empty);
        return;
      }
      for (const p of this.settings.recentFiles.slice(0, 12)) {
        if (typeof p !== 'string' || !p) continue; // skip corrupted entries
        const item = document.createElement('div');
        item.className = 'recent-item';
        const icon = document.createElement('span');
        icon.className = 'recent-icon codicon codicon-history';
        const name = document.createElement('span');
        name.className = 'recent-name';
        name.textContent = p.split(/[/\\]/).pop() || p;
        const dir = document.createElement('span');
        dir.className = 'recent-path';
        const parts = p.split(/[/\\]/);
        parts.pop();
        dir.textContent = parts.join('\\');
        item.appendChild(icon);
        item.appendChild(name);
        item.appendChild(dir);
        item.addEventListener('click', () => this.openFile(p));
        container.appendChild(item);
      }
      this.applyMenuMnemonics();
    }
  };
})(window);
