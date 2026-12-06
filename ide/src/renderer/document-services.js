(function(root, factory) {
  if (typeof module === 'object' && module.exports) module.exports = factory(require('./request-epoch').RequestEpoch);
  else Object.assign(root, factory(root.RequestEpoch));
})(typeof window !== 'undefined' ? window : globalThis, function(RequestEpoch) {
  class DocumentServices {
    constructor(store, api, entryPath = () => null, projectPath = () => null, projectContext = () => null) { this.store = store; this.api = api; this.entryPath = entryPath; this.projectPath=projectPath; this.projectContext=projectContext; this.requests = new WeakMap(); }
    async request(path, method, options = {}) {
      const document = this.store.get(path);
      if (!document || document.model.isDisposed?.()) return null;
      let methods = this.requests.get(document);
      if (!methods) { methods = new Map(); this.requests.set(document, methods); }
      let epoch = methods.get(method);
      if (!epoch) { epoch = new RequestEpoch(); methods.set(method, epoch); }
      const token = epoch.next();
      const revision = document.revision;
      const canonicalPath = document.path;
      const projectOperation=['document.compile','document.analyse','document.hover','document.navigation'].includes(method);
      const project=projectOperation ? this.store.captureProject?.(canonicalPath) : null;
      const entryId=this.store.navigationEntryId;
      const usesEntry=['document.navigation','document.analyse','document.compile'].includes(method);
      const entry=usesEntry&&entryId ? [...this.store.values()].find(d=>d.documentId===entryId) : null;
      const selected=usesEntry&&method!=='document.navigation' ? this.entryPath() : null;
      const entryPath=selected||entry?.path;
      const sameFolder=entryPath&&!entryPath.startsWith('untitled')&&String(entryPath).replace(/\\/g,'/').split('/').slice(0,-1).join('/').toLowerCase()===String(canonicalPath).replace(/\\/g,'/').split('/').slice(0,-1).join('/').toLowerCase();
      const projectFilePath=projectOperation?this.projectPath(canonicalPath):null;
      const context=projectOperation?this.projectContext():null;
      const snapshot = { ...(projectFilePath?{projectFilePath}:{}), ...options, documentId: document.documentId, documentRevision: revision,
        sourceText: document.model.getValue(), sourceFilePath: document.path.startsWith('untitled') ? null : document.path,
        ...(project ? {projectDocuments:project.documents} : {}),
        ...(sameFolder ? {navigationEntryPath:entryPath} : {}) };
      const current = () => epoch.isCurrent(token) && this.store.get(canonicalPath) === document && document.path === canonicalPath &&
          document.documentId === snapshot.documentId && document.revision === revision && !document.model.isDisposed?.() &&
          (!project || project.isCurrent()) && (!projectOperation||(this.projectPath(canonicalPath)===projectFilePath&&this.projectContext()===context)) && (!usesEntry||this.store.navigationEntryId===entryId) &&
          (!usesEntry||method==='document.navigation'||this.entryPath()===selected);
      let response;
      try { response = await this.api.documentCommand(method, snapshot); }
      catch (error) { if (!current()) return null; throw error; }
      if (!current()) return null;
      if (!response.ok) throw new Error(response.error?.message || 'Ошибка обработки документа.');
      if (response.payload.documentId !== snapshot.documentId || response.payload.documentRevision !== revision)
        throw new Error('Ответ относится к другому снимку документа.');
      return response.payload;
    }
  }
  return { DocumentServices };
});
