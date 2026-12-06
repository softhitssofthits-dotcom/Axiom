// Внутренний модуль Electron IDE; состояние принадлежит экземпляру AxiomIDE.
(function (window) {
  'use strict';
  const API = window.axiom;
  function createTab(p) {
    const name = p.split(/[/\\]/).pop();
    const tab = document.createElement('div');
    tab.className = 'editor-tab';
    tab.dataset.path = p;
    tab.innerHTML = '<span class="tab-name"></span><span class="dirty-indicator" style="display:none">*</span><span class="missing-indicator" style="display:none" role="img">!</span><button class="tab-close" aria-label="Закрыть вкладку"><span class="codicon codicon-close"></span></button>';
    tab.querySelector('.tab-name').textContent = name;
    tab.addEventListener('click', (e) => {
      if (!e.target.classList.contains('tab-close')) this.switchToFile(tab.dataset.path);
    });
    tab.querySelector('.tab-close').addEventListener('click', (e) => {
      e.stopPropagation();
      this.closeFile(tab.dataset.path);
    });
    document.getElementById('editor-tabs').appendChild(tab);
    this.updateTabIndicators(p, tab);
  }

  function setupDocumentTabs() {
    const tabs = document.getElementById('editor-tabs');
    const left = document.getElementById('tabs-scroll-left');
    const right = document.getElementById('tabs-scroll-right');
    const update = () => {
      UIControls.setEnabled(left, tabs.scrollLeft > 1);
      UIControls.setEnabled(right, tabs.scrollLeft + tabs.clientWidth < tabs.scrollWidth - 1);
    };
    const scrollBy = (left) => {
      tabs.scrollBy({ left });
      update();
    };
    this.updateDocumentTabControls = update;
    left.addEventListener('click', () => scrollBy(-Math.max(100, tabs.clientWidth * 0.7)));
    right.addEventListener('click', () => scrollBy(Math.max(100, tabs.clientWidth * 0.7)));
    tabs.addEventListener('scroll', update);
    this.tabResizeObserver = new ResizeObserver(update);
    this.tabResizeObserver.observe(tabs);
    this.tabMutationObserver = new MutationObserver(update);
    this.tabMutationObserver.observe(tabs, { childList: true, subtree: true, characterData: true });
    update();
  }

  function switchToFile(p) {
    const f = this.openFiles.get(p);
    if (!f) return;
    if (this.activeFile) {
      const cur = this.openFiles.get(this.activeFile);
      if (cur) cur.viewState = this.editor.saveViewState();
    }
    this.editor.setModel(f.model);
    this.applyModelPreferences(f.model);
    if (f.viewState) this.editor.restoreViewState(f.viewState);
    this.activeFile = p;
    this.trace?.update();
    document.getElementById('status-file-path').textContent = p;
    document.querySelectorAll('.editor-tab').forEach((t) => t.classList.toggle('active', t.dataset.path === p));
    const tabs = document.getElementById('editor-tabs');
    const activeTab = tabs.querySelector('.editor-tab.active');
    if (activeTab) {
      const bounds = tabs.getBoundingClientRect();
      const tabBounds = activeTab.getBoundingClientRect();
      if (activeTab === tabs.firstElementChild) tabs.scrollLeft = 0;
      else if (tabBounds.left < bounds.left) tabs.scrollLeft += tabBounds.left - bounds.left;
      else if (tabBounds.right > bounds.right) tabs.scrollLeft += tabBounds.right - bounds.right;
    }
    this.updateDocumentTabControls?.();
    document.querySelectorAll('.project-file').forEach((t) => t.classList.toggle('active', t.dataset.path === p || t.title === p));
    this.updateSaveButton();
    this.editor.focus();
    this.rebuildOutline();
    this.persistRecovery();
    this.projectSession?.render();
    this.studio?.updateDocument();
  }

  async function closeFile(p, approved = false) {
    if (this.running && p === this._runFile) return false;
    const f = this.openFiles.get(p);
    if (!f || f.closing) return false;
    f.closing = true;
    try {
    if (!approved && !await this.prepareClose(p)) return false;
    p = f.path;
    if (this.openFiles.get(p) !== f) return false;
    if (!this.persistRecovery(new Set([f]))) return false;
    this.monaco.editor.setModelMarkers(f.model, 'axiom', []);
    this._lastDiagnostics = (this._lastDiagnostics || []).filter(d => d.file !== p);
    f.model.dispose();
    this.openFiles.delete(p);
    this.dirty.delete(p);
    API.unwatchFile(p).catch(() => {});
    const closedProjectFile = this.isProjectFile(p);
    // Drop the closed file's rows from the Problems list so a stale click can't
    // reference a dead editor.
    document.querySelectorAll('#diagnostics-content .diagnostic-item').forEach((it) => {
      if (it.dataset.file === p) it.remove();
    });
    this.updateDiagnosticFilters();
    document.querySelectorAll('.editor-tab').forEach((t) => { if (t.dataset.path === p) t.remove(); });
    if (this.activeFile === p) {
      const rest = [...this.openFiles.keys()];
      if (rest.length) this.switchToFile(rest[rest.length - 1]);
      else {
        this.activeFile = null;
        this.editor.setModel(null);
        document.getElementById('status-file-path').textContent = '';
        // Последняя вкладка не проходит через switchToFile: очищаем её структуру явно.
        this.rebuildOutline();
      }
    }
    if (this.projectDir) this.refreshProjectFiles();
    this.projectSession?.render();
    this.studio?.updateDocument();
    return true;
    } finally { f.closing = false; }
  }
  window.AxiomTabs = { createTab, setupDocumentTabs, switchToFile, closeFile };
})(window);
