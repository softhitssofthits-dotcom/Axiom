(function(root, factory) {
  if (typeof module === 'object' && module.exports) module.exports = factory();
  else Object.assign(root, factory());
})(typeof window !== 'undefined' ? window : globalThis, function() {
  const pathKey = path => String(path).replace(/\//g, '\\').toLowerCase();
  function saveError(localeKey, message, ...localeArgs) {
    return Object.assign(new Error(message), {localeKey, localeArgs});
  }
  class DocumentSaver {
    constructor(store, api) { this.store = store; this.api = api; this.pending = new WeakSet(); this.pendingTargets = new Set(); }
    hasPendingTarget(path) { return this.pendingTargets.has(pathKey(path)); }
    async save(path, saveAs = false, defaultPath = null, validateTarget = null) {
      const entry = this.store.get(path);
      if (!entry || entry.readonly || this.pending.has(entry)) return null;
      this.pending.add(entry);
      let targetKey = null;
      try {
        let target = entry.path;
        if (saveAs || target.startsWith('untitled')) {
          target = await this.api.saveFileDialog(defaultPath || (target.startsWith('untitled') ? undefined : target));
          if (!target) return null;
        }
        if (this.store.get(path) !== entry || entry.path !== path) return null;
        validateTarget?.(target, entry.path);
        const other = this.store.get(target);
        if (other && other !== entry) throw saveError('dialog.saveTargetOpen', 'Этот файл уже открыт в другой вкладке.');
        // Reserve the destination before yielding to the write IPC. Different
        // documents can select the same path while the first write is pending.
        const candidateKey = pathKey(target);
        if (this.pendingTargets.has(candidateKey)) throw saveError('dialog.saveTargetBusy', 'Этот файл уже сохраняется в другой вкладке.');
        this.pendingTargets.add(candidateKey);
        targetKey = candidateKey;
        const text = entry.model.getValue();
        const sameTarget = this.store.get(target) === entry;
        const saved = await this.api.writeFile(target, text, sameTarget ? (entry.missing ? null : entry.savedText) : undefined);
        if (saved === null) return null;
        if (!saved) throw saveError('dialog.saveFailed', 'Не удалось сохранить файл: ' + target, target);
        if (this.store.get(path) !== entry || entry.path !== path) return null;
        this.store.rename(path, target);
        this.store.markSaved(target, text);
        return { oldPath: path, path: target, entry };
      } finally { if (targetKey !== null) this.pendingTargets.delete(targetKey); this.pending.delete(entry); }
    }
  }
  return { DocumentSaver };
});
