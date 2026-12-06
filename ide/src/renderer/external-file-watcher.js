// Внутренний модуль Electron IDE; состояние принадлежит экземпляру AxiomIDE.
(function (window) {
  'use strict';
  const API = window.axiom;
  async function handleExternalChange(ev) {
    const p = ev && ev.path;
    if (!p || !this.openFiles.has(p) || p.startsWith('untitled')) return;
    this.fileChangeEvents.set(p, ev);
    if (this.fileChangePrompts.has(p)) return;
    const entry = this.openFiles.get(p);
    const documentId = entry.documentId;
    const revision = entry.revision;
    this.fileChangePrompts.add(p);
    try {
      const name = p.split(/[/\\]/).pop();
      let approved = false;
      for (;;) {
        const event = this.fileChangeEvents.get(p);
        const f = this.openFiles.get(p);
        if (f !== entry || f.documentId !== documentId || f.revision !== revision || f.path !== p) return;
        if (!event.exists) {
          f.missing = true;
          this.markDirty(p, true);
          this.setStatus(I18N.t('dialog.fileDeleted', name));
          return;
        }
        if (!approved && !confirm(I18N.t('dialog.fileChangedReload', name))) return;
        approved = true;
        const content = await API.readFileContent(p);
        if (this.openFiles.get(p) !== entry || entry.documentId !== documentId || entry.revision !== revision || entry.path !== p) return;
        if (this.fileChangeEvents.get(p) !== event) continue;
        f.model.setValue(content);
        this.markDirty(p, false);
        this.setStatus(I18N.t('status.reloaded'));
        if (this.activeFile === p) this.editor.focus();
        return;
      }
    } catch {
      alert(I18N.t('dialog.openFailed', p));
    } finally {
      this.fileChangePrompts.delete(p);
      this.fileChangeEvents.delete(p);
    }
  }
  window.AxiomExternalFileWatcher = { handleExternalChange };
})(window);
