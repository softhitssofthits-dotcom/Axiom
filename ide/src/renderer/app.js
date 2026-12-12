const API = window.axiom;

class AxiomIDE {
  constructor() {
    this.monaco = null;
    this.langMeta = null; // language registry from `axiom metadata`; null until loaded
    this.editor = null;
    this._recoveryEnabled = false;
    this._restoringSession = true;
    this.openFiles = new window.DocumentStore(() => {
      this.refreshDirtyIndicators(); this.persistRecovery();
      if(this.editor) this.scheduleLiveCheck();
      this.assistant?.invalidate();
    });
    this.editedLines = new window.EditedLines();
    this.documentServices = new window.DocumentServices(this.openFiles, API, () => this.projectSession?.entry, path => this.projectSession?.descriptor?.sourceFiles.some(p=>p.toLowerCase()===path.toLowerCase()) ? this.projectSession.descriptor.projectFilePath : null, () => this.projectSession?.analysisContext());
    this.documentSaver = new window.DocumentSaver(this.openFiles, API);
    this.dirty = new Set();
    this.activeFile = null;
    this.projectDir = null;
    this.projectSession = new window.ProjectSession(this, API);
    this.untitled = 0;
    this.running = false;
    this.term = null; // xterm.js Terminal — created lazily by ensureConsole()
    this.fitAddon = null;
    this._stopRequested = false;
    this._consoleT0 = null;
    this.fileChangePrompts = new Set(); // paths with an open external-change prompt
    this.fileChangeEvents = new Map();
    this._diagnosticFilter = 'all';
    // The program always runs in the integrated ConPTY terminal — the console is the only run mode.
    this.settings = { theme: 'dark', language: 'ru', recentFiles: [], projectExplorer: true };
    this._autoFormatting = false; // Защищает от повторного форматирования и регистрации автоматических правок как пользовательских.
    // One coordination state for all background editor services. Requests are cheap to
    // abandon, but their results must never win after a newer edit or a focus transition.
    this._formatEpoch = new window.RequestEpoch();
    this._formatBusy = 0;
    this._liveCheckEpoch = new window.RequestEpoch();
    this._outlineEpoch = new window.RequestEpoch();
    this._lastEditorFocus = 0;
    this.execution = new window.ExecutionController(this, API);
    this.projectFiles = new window.ProjectFileController(this, API);
    this.init();
  }

  log(event, data, level = 'info') {
    try { API.log?.(event, data, level); } catch {}
  }

  focusState() {
    const active = document.activeElement;
    const name = active && (active.id || active.className || active.tagName);
    return {
      active: typeof name === 'string' ? name : String(name || ''),
      editor: !!this.editor?.hasTextFocus?.(),
      terminal: !!this.term && active === this.term.textarea,
      menu: !!active?.closest?.('.monaco-menu, .context-view, .monaco-hover, .suggest-widget, .parameter-hints-widget, .peekview-widget, .xs-context-menu'),
      modal: !!active?.closest?.('.modal-overlay'),
    };
  }

  // ================= boot =================

  async init() {
    this.log('init.start');
    window.addEventListener('error', (e) => this.log('window.error', { message: e.message, source: e.filename, line: e.lineno, col: e.colno }, 'error'));
    window.addEventListener('unhandledrejection', (e) => this.log('window.unhandledrejection', { reason: String(e.reason?.stack || e.reason || '') }, 'error'));
    try {
      this.fileDrop = new window.EditorFileDrop(this, API);
      this.fileDrop.setup(document);
      await this.loadSettings();
      if (!window.AxiomThemes.has(this.settings.theme)) this.settings.theme = window.AxiomThemes.defaultId;
      this.applyDocumentTheme(this.settings.theme);
      I18N.setLocale(this.settings.language);
      await this.loadMonaco();
      await this.loadLanguageMetadata();
      // Подключаем службы до регистрации языка: первый вызов Monaco фиксирует их.
      this.createEditor();
      this.setupLanguage();
      this.assistant = new window.ProgramAssistant(this);
      this.monaco.editor.setModelLanguage(this.editor.getModel(),'axiom');
      this.monaco.editor.setTheme('axiom-'+this.settings.theme);
      // При первом создании эта служба Monaco задаёт собственное значение
      // озвучивания продолжений. После её создания восстанавливаем профиль.
      this.editor.getContribution('editor.contrib.inlineCompletionsController');
      this.editor.updateOptions(window.EditorPreferences.options(this.settings.editorPreferences || {}, {}, window.EditorPreferences.defaults(this.monaco)));
      this.setupEditorContextMenu();
      this.setupMenuShadowStyles();
      this.setupMenubar();
      this.setupToolbar();
      this.setToolbarVisible(this.settings.toolbarVisible !== false);
      this.setupProjectExplorer();
      this.studio = new window.StudioLayout(this);
      this.setupPanelTabs();
      document.querySelectorAll('[data-diagnostic-filter]').forEach(button => button.addEventListener('click', () => {
        this._diagnosticFilter = button.dataset.diagnosticFilter;
        this.updateDiagnosticFilters();
      }));
      this.setupDocumentTabs();
      this.setupPanelResizer();
      this.updateOutputMenuCheck();
      this.setupKeyboardShortcuts();
      this.setupConsoleEvents();
      await this.restoreTabs();
      await this.restoreProject();
      this._restoringSession = false;
      this.scheduleLiveCheck();
      if (!this.openFiles.size) this.newFile();
      this._recoveryEnabled = true;
      this.persistRecovery();
      this.renderRecentFiles();
      this.applyLocale();
      this.switchPanel(['console','diagnostics','assistant','variables'].includes(this.settings.bottomPanelTab)?this.settings.bottomPanelTab:'console');
      API.onFileChanged((ev) => this.handleExternalChange(ev));
      document.getElementById('app')?.classList.add('ready');
      this.focusEditor();
      if (this._recoveryDamaged) {
        this.setStatus(I18N.t(this._recoveryFailed ? 'status.recoveryBackupFailed' : 'status.recoveryDamaged'));
        this.log('recovery.damaged', { fallback: 'settings', journalSaved: !this._recoveryFailed }, 'warn');
      }
      this.log('init.ready', { activeFile: this.activeFile });
    } catch (e) {
      this.log('init.failed', { message: e?.message || String(e) }, 'error');
      console.error('init failed', e);
      const problem=document.createElement('div');problem.style.cssText='padding:24px;font-family:Segoe UI,sans-serif;color:var(--text-primary)';
      problem.textContent='Не удалось открыть IDE: '+(e.message||String(e));document.body.replaceChildren(problem);
    }
  }

  async loadSettings() {
    try {
      const s = await API.getSettings();
      if (s) Object.assign(this.settings, s);
    } catch {}
    // Retired settings from earlier Electron profiles must not change editor behavior.
    for (const key of ['formatOnBlur', 'formatOnSave', 'checkOnChange']) delete this.settings[key];
    this.updateFormatMenuChecks();
    this.updateThemeMenuChecks();
  }

  saveSettings(patch) {
    Object.assign(this.settings, patch);
    API.saveSettings(patch).catch(() => {});
  }

  applyModelPreferences(...args) { return window.AxiomEditorInitialization.applyModelPreferences.apply(this, args); }

  applyEditorPreferences(...args) { return window.AxiomEditorInitialization.applyEditorPreferences.apply(this, args); }

  loadMonaco() {
    return new Promise((resolve, reject) => {
      let settled = false;
      const done = (ok) => { if (!settled) { settled = true; ok ? resolve() : reject(new Error('monaco load')); } };
      const timer = setTimeout(() => done(false), 15000);
      // Monaco's own UI strings intentionally stay English in both locales:
      // only compiler diagnostics and the IDE's own UI are localized.
      import('./monaco/monaco.js').then(({ monaco }) => {
        clearTimeout(timer); window.monaco = this.monaco = monaco; done(true);
      }, (error) => {
        clearTimeout(timer); this.log('monaco.load.failed', { message: String(error) }, 'error'); done(false);
      });
    });
  }

  // ================= language (highlighting) =================

  // Monarch dictionaries come from `axiom metadata` (the language registry of the CLI).
  // The generated dictionary is a fallback for missing metadata fields.
  static FALLBACK_DICTS = window.AxiomMonarchGrammar.FALLBACK_DICTS;

  async loadLanguageMetadata() {
    const result=await API.getLanguageMetadata();
    if(!result?.ok||!result.metadata)throw new Error(result?.error?.message||'Не получен реестр языка DesktopHost.');
    this.langMeta=result.metadata;
  }

  setupLanguage() { return window.AxiomMonarchGrammar.setupLanguage.call(this); }

  createEditor(...args) { return window.AxiomEditorInitialization.createEditor.apply(this, args); }

  injectMenuShadowStyles(...args) { return window.AxiomEditorInitialization.injectMenuShadowStyles.apply(this, args); }

  setupMenuShadowStyles(...args) { return window.AxiomEditorInitialization.setupMenuShadowStyles.apply(this, args); }

  setupEditorContextMenu(...args) { return window.AxiomEditorInitialization.setupEditorContextMenu.apply(this, args); }

  // ================= UI binding =================

  setupMenubar(...args) { return window.AxiomShellChrome.setupMenubar.apply(this, args); }

  setupToolbar(...args) { return window.AxiomShellChrome.setupToolbar.apply(this, args); }

  updateHistoryButtons(...args) { return window.AxiomShellChrome.updateHistoryButtons.apply(this, args); }

  setupPanelTabs(...args) { return window.AxiomShellChrome.setupPanelTabs.apply(this, args); }

  setupPanelResizer(...args) { return window.AxiomShellChrome.setupPanelResizer.apply(this, args); }

  setSidebarVisible(...args) { return window.AxiomShellChrome.setSidebarVisible.apply(this, args); }

  setToolbarVisible(...args) { return window.AxiomShellChrome.setToolbarVisible.apply(this, args); }

  static shortcutKey(event) { return window.AxiomShortcuts.shortcutKey(event); }
  static shellShortcut(event, key) { return window.AxiomShortcuts.shellShortcut(event, key); }
  static traceShortcut(event) { return window.AxiomShortcuts.traceShortcut(event); }
  setupKeyboardShortcuts() { return window.AxiomShortcuts.setupKeyboardShortcuts.call(this); }
  isTransientUiFocus() { return window.AxiomShortcuts.isTransientUiFocus.call(this); }

  handleAction(action) {
    if (action.startsWith('trace-')) return this.trace.command(action.slice(6));
    if (action === 'smart-identifier') {
      this.saveSettings({smartIdentifierEnabled:!this.settings.smartIdentifierEnabled});
      this.updateFormatMenuChecks();return;
    }
    const editor = this.editor;
    switch (action) {
      case 'new': this.newFile(); break;
      case 'new-project-file': this.newProjectFile(); break;
      case 'add-existing-project-file': return this.addExistingProjectFile();
      case 'open': this.openDialog(); break;
      case 'create-project': (this.projectCreateDialog ||= new ProjectCreateDialog(this)).show(); break;
      case 'open-project': this.openProjectDialog(); break;
      case 'close-project': this.closeProject(); break;
      case 'save': this.save(); break;
      case 'save-as': this.saveAs(); break;
      case 'save-all': this.saveAll(); break;
      case 'close-tab': if (this.activeFile) this.closeFile(this.activeFile); break;
      case 'exit': window.close(); break;
      case 'undo': editor?.trigger('menu', 'undo'); this.focusEditor(); break;
      case 'redo': editor?.trigger('menu', 'redo'); this.focusEditor(); break;
      case 'cut': editor?.trigger('menu', 'editor.action.clipboardCutAction'); this.focusEditor(); break;
      case 'copy': editor?.trigger('menu', 'editor.action.clipboardCopyAction'); this.focusEditor(); break;
      case 'paste': editor?.trigger('menu', 'editor.action.clipboardPasteAction'); this.focusEditor(); break;
      case 'find': editor?.getAction('actions.find')?.run(); break;
      case 'replace': editor?.getAction('editor.action.startFindReplaceAction')?.run(); break;
      case 'format': this.formatDocument(); break;
      case 'format-classic': this.setFormattingStyle('Classic'); break;
      case 'format-modern': this.setFormattingStyle('Modern'); break;
      case 'run': this.run(); break;
      case 'check': this.check(true); break;
      case 'export-bytecode': return this.exportBytecode();
      case 'export-executable': return this.exportBytecode(true);
      case 'run-bytecode': return this.runBytecode();
      case 'stop': this.stop(); break;
      case 'toggle-output': this.togglePanel(); break;
      case 'toggle-toolbar': this.setToolbarVisible(this.settings.toolbarVisible === false); break;
      case 'toggle-sidebar': this.setSidebarVisible(this.settings.sidebarVisible === false); break;
      case 'run-current-file': return this.run('run',true,true);
      case 'open-project-file': return this.openProjectFileDialog();
      case 'create-project-descriptor': return window.ProjectView.create(this);
      case 'project-properties': return window.ProjectView.properties(this);
      case 'toggle-project-explorer': this.toggleProjectExplorer(); break;
      case 'show-project': this.studio.select('project'); break;
      case 'show-outline': this.studio.select('outline'); break;
      case 'panel-console': this.showPanel(); this.switchPanel('console'); break;
      case 'panel-diagnostics': this.showPanel(); this.switchPanel('diagnostics'); break;
      case 'panel-variables': this.showPanel(); this.switchPanel('variables'); break;
      case 'panel-assistant': this.showPanel(); this.switchPanel('assistant'); break;
      case 'reset-layout': this.studio.reset(); break;
      case 'refresh-project': if(this.projectDir)this.refreshProjectFiles(); break;
      case 'choose-project-entry': if(this.projectSession.descriptor)return window.ProjectView.properties(this); this.setToolbarVisible(true); document.getElementById('project-entry').focus(); break;
      case 'use-current-entry': if(this.projectSession.isSource(this.activeFile))Promise.resolve(this.projectSession.select(this.activeFile)).catch(error=>this.showIdeProblem('project.failed',error.message)); break;
      case 'toggle-statusbar': this.setStatusBarVisible(this.settings.statusBarVisible === false); break;
      case 'theme-light': this.setTheme('light'); break;
      case 'theme-dark': this.setTheme('dark'); break;
      case 'theme-basic': this.setTheme('basic'); break;
      case 'theme-borland': this.setTheme('borland'); break;
      case 'lang-ru': this.setLanguage('ru'); break;
      case 'lang-en': this.setLanguage('en'); break;
      case 'open-log-folder': this.openLogFolder(); break;
      case 'manual': API.openManual(); break;
      case 'event-log': this.openEventLog(); break;
      case 'about': this.showAbout(); break;
      case 'editor-settings':
        this.editorSettingsDialog ||= new window.EditorSettingsDialog(this);
        this.editorSettingsDialog.open(); break;
    }
  }

  // ================= files / tabs =================

  newFile(...args) { return window.AxiomDocumentCommands.newFile.apply(this, args); }

  openDialog(...args) { return window.AxiomDocumentCommands.openDialog.apply(this, args); }

  openProjectDialog(...args) { return window.AxiomProjectExplorer.openProjectDialog.apply(this, args); }

  openProjectFileDialog(...args) { return window.AxiomProjectExplorer.openProjectFileDialog.apply(this, args); }

  openProject(...args) { return window.AxiomProjectExplorer.openProject.apply(this, args); }

  projectFolderContains(...args) { return window.AxiomProjectExplorer.projectFolderContains.apply(this, args); }

  addExistingProjectFile(...args) { return window.AxiomProjectExplorer.addExistingProjectFile.apply(this, args); }

  newProjectFile(...args) { return window.AxiomProjectExplorer.newProjectFile.apply(this, args); }

  restoreProject(...args) { return window.AxiomProjectExplorer.restoreProject.apply(this, args); }

  renderProjectFiles(...args) { return window.AxiomProjectExplorer.renderProjectFiles.apply(this, args); }

  renderProjectEntry(...args) { return window.AxiomProjectExplorer.renderProjectEntry.apply(this, args); }

  promptProjectEntry(...args) { return window.AxiomProjectExplorer.promptProjectEntry.apply(this, args); }

  setupProjectExplorer(...args) { return window.AxiomProjectExplorer.setupProjectExplorer.apply(this, args); }

  setProjectFilesExpanded(...args) { return window.AxiomProjectExplorer.setProjectFilesExpanded.apply(this, args); }

  updateProjectSplitterVisibility(...args) { return window.AxiomProjectExplorer.updateProjectSplitterVisibility.apply(this, args); }

  isProjectFile(...args) { return window.AxiomProjectExplorer.isProjectFile.apply(this, args); }

  closeProject(...args) { return window.AxiomProjectExplorer.closeProject.apply(this, args); }

  toggleProjectExplorer(...args) { return window.AxiomProjectExplorer.toggleProjectExplorer.apply(this, args); }

  setProjectExplorerVisible(...args) { return window.AxiomProjectExplorer.setProjectExplorerVisible.apply(this, args); }

  setStatusBarVisible(...args) { return window.AxiomShellChrome.setStatusBarVisible.apply(this, args); }

  openFile(...args) { return window.AxiomDocumentCommands.openFile.apply(this, args); }

  createTab(p) { return window.AxiomTabs.createTab.call(this, p); }
  setupDocumentTabs() { return window.AxiomTabs.setupDocumentTabs.call(this); }
  switchToFile(p) { return window.AxiomTabs.switchToFile.call(this, p); }
  async closeFile(p, approved = false) { return window.AxiomTabs.closeFile.call(this, p, approved); }

  refreshProjectFiles(...args) { return window.AxiomProjectExplorer.refreshProjectFiles.apply(this, args); }

  updateTabIndicators(...args) { return window.AxiomDocumentCommands.updateTabIndicators.apply(this, args); }

  refreshDirtyIndicators(...args) { return window.AxiomDocumentCommands.refreshDirtyIndicators.apply(this, args); }

  markDirty(...args) { return window.AxiomDocumentCommands.markDirty.apply(this, args); }

  save(...args) { return window.AxiomDocumentCommands.save.apply(this, args); }

  saveAll(...args) { return window.AxiomDocumentCommands.saveAll.apply(this, args); }

  prepareClose(...args) { return window.AxiomDocumentCommands.prepareClose.apply(this, args); }

  prepareWindowClose(...args) { return window.AxiomSessionRecovery.prepareWindowClose.apply(this, args); }

  saveFailed(...args) { return window.AxiomDocumentCommands.saveFailed.apply(this, args); }

  async saveAs() { return this.save(this.activeFile, true); }

  renameActive(...args) { return window.AxiomDocumentCommands.renameActive.apply(this, args); }

  updateSaveButton(...args) { return window.AxiomDocumentCommands.updateSaveButton.apply(this, args); }

  // ================= autoformat triggers =================

  formatWholeDocument(...args) { return window.AxiomEditorFormatting.formatWholeDocument.apply(this, args); }

  performWholeDocumentFormat(...args) { return window.AxiomEditorFormatting.performWholeDocumentFormat.apply(this, args); }

  lineDiffEdits(...args) { return window.AxiomEditorFormatting.lineDiffEdits.apply(this, args); }

  setFormattingStyle(...args) { return window.AxiomEditorFormatting.setFormattingStyle.apply(this, args); }

  updateFormatMenuChecks(...args) { return window.AxiomEditorFormatting.updateFormatMenuChecks.apply(this, args); }

  // ================= live diagnostics + outline =================

  scheduleLiveCheck(...args) { return window.AxiomEditorBackground.scheduleLiveCheck.apply(this, args); }

  runLiveCheck(...args) { return window.AxiomEditorBackground.runLiveCheck.apply(this, args); }

  rebuildOutline(...args) { return window.AxiomEditorBackground.rebuildOutline.apply(this, args); }

  scheduleOutlineRebuild(...args) { return window.AxiomEditorBackground.scheduleOutlineRebuild.apply(this, args); }

  // ================= run / check / format / stop =================

  // Внутри проекта запускается выбранная точка входа; отдельный файл запускается сам.
  runTarget() {
    return this.projectSession?.target() ?? (this.projectDir ? null : this.activeFile);
  }

  check(...args) { return window.AxiomEditorBackground.check.apply(this, args); }

  async exportBytecode(executable = false) {
    const exported = executable ? "status.exeExported" : "status.bytecodeExported";
    const exportedSnapshot = executable ? "status.exeExportedSnapshot" : "status.bytecodeExportedSnapshot";
    if (this.running || this._exportBytecodeBusy) return;
    this._exportBytecodeBusy = true;
    try {
      if (this.projectSession?.descriptor) await this.projectSession.reload();
      const target = this.runTarget();
      if (!target) { this.promptProjectEntry(); return; }
      if (!this.openFiles.has(target)) {
        const origin = this.editor?.getModel();
        await this.openFile(target, () => this.runTarget() === target && this.editor?.getModel() === origin);
        if (this.runTarget() !== target) return;
      }
      const entry = this.openFiles.get(target);
      if (this.running || !entry || entry.model.isDisposed?.()) return;
      const project = this.openFiles.captureProject(target);
      const projectFilePath = this.projectSession?.descriptor?.projectFilePath || null;
      const descriptorHash = this.projectSession?.descriptor?.contentHash || null;
      const context = this.projectSession?.analysisContext();
      const snapshot = { documentId:entry.documentId, documentRevision:entry.revision,
        sourceText:entry.model.getValue(), sourceFilePath:target.startsWith('untitled') ? null : target,
        projectDocuments:project.documents, projectFilePath };
      const current = () => this.openFiles.get(target) === entry && entry.path === target &&
        !entry.model.isDisposed?.() && entry.revision === snapshot.documentRevision &&
        entry.model.getValue() === snapshot.sourceText && project.isCurrent() &&
        this.projectSession?.analysisContext() === context && this.runTarget() === target;
      if (executable) {
        const options = await window.ExecutableExportDialog.choose(this.projectSession?.descriptor || null);
        if (!options || this.running) return;
        snapshot.executableOptions = options;
        snapshot.projectContentHash = descriptorHash;
      }
      const response = await API.documentCommand(executable ? 'document.exportExecutable' : 'document.exportBytecode', snapshot);
      if (!response.ok) throw new Error(response.error?.message || I18N.t('status.bytecodeExportFailed'));
      const r = response.payload;
      if (r.documentId !== snapshot.documentId || r.documentRevision !== snapshot.documentRevision)
        throw new Error(I18N.t('status.bytecodeExportFailed'));
      if (r.canceled) return;
      if (r.status === 'Success' && r.exportedPath) {
        this.setStatus(I18N.t(current() ? exported : exportedSnapshot, r.exportedPath));
        return r;
      }
      if (current() && Array.isArray(r.diagnostics) && r.diagnostics.some(d => d.severity === 'error')) {
        r.diagnostics.forEach(d => { d.file = d.sourceFilePath || target; d.col = d.column; });
        this.applyDiagnostics(r.diagnostics, true, target);
        this.switchPanel('diagnostics');
        this.setStatus(I18N.t('status.bytecodeExportFailed'));
      } else {
        this.showIdeProblem('status.bytecodeExportFailed', I18N.t('status.bytecodeMissing'));
      }
      return r;
    } catch (error) {
      this.showIdeProblem('status.bytecodeExportFailed', error?.message || String(error));
    } finally { this._exportBytecodeBusy = false; }
  }

  async runBytecode() {
    if (this.running || this._exportBytecodeBusy) return;
    this._exportBytecodeBusy = true;
    try {
      const result = await API.selectBytecodeFile();
      if (!result.ok) throw new Error(result.error?.message || I18N.t('status.runStartFailed'));
      if (!result.payload || this.running) return;
      this._runFile = result.payload;
      await this.execution.start(result.payload, 'run', [], false, null, true);
    } catch (error) {
      this.showIdeProblem('status.runStartFailed', error?.message || String(error));
    } finally { this._exportBytecodeBusy = false; }
  }

  async run(launchKind = 'run', stopFirst = true, currentFile = false) {
    if (this.running || this._exportBytecodeBusy) return;
    if(this.projectSession?.descriptor&&!currentFile){try{await this.projectSession.reload();}catch(error){this.showIdeProblem('project.failed',error.message);return;}}
    let target = currentFile?this.activeFile:this.runTarget();
    if (!target) { this.promptProjectEntry(); return; }
    if(!this.openFiles.has(target)) {
      const origin=this.editor?.getModel();
      await this.openFile(target,()=>this.runTarget()===target&&this.editor?.getModel()===origin);
      if(this.runTarget()!==target)return;
      this.projectSession?.navigation();
    }
    const entry = this.openFiles.get(target);
    if (!entry) return;
    if (target.startsWith('untitled') || this.dirty.has(target)) {
      if (!confirm('Перед запуском нужно сохранить документ. Сохранить и запустить?')) return;
      if (!await this.save(target)) return;
      target = entry.path;
    }
    if (this.running || this.openFiles.get(target) !== entry || entry.model.isDisposed?.() ||
        target.startsWith('untitled') || this.dirty.has(target)) return;
    if (this.activeFile !== target) this.switchToFile(target);
    this._runFile = target;
    // The integrated ConPTY console is the only run path: output, stderr and interactive
    // input all live in the terminal.
    document.getElementById('program-canvas')?.setAttribute('hidden', '');
    await this.execution.start(target, launchKind, launchKind === 'debug' ? (this.trace.unconditionalLines?.(this.openFiles.get(target).model) ?? this.trace.lines(this.openFiles.get(target).model)) : [], stopFirst, currentFile?null:this.projectSession?.descriptor?.projectFilePath||null);
  }

  stop() {
    this.trace?.cancelRestart();
    // Stop is silent when nothing is running — no misleading status.
    if (!this.running) return;
    this._stopRequested = true; // the pty exit event must not overwrite "Остановлено"
    return this.execution.stop();
  }

  // ================= integrated console =================

  consoleTheme(...args) { return window.AxiomConsoleView.consoleTheme.apply(this, args); }

  ensureConsole(...args) { return window.AxiomConsoleView.ensureConsole.apply(this, args); }

  consoleInput(...args) { return window.AxiomConsoleView.consoleInput.apply(this, args); }

  flushConsoleHold(...args) { return window.AxiomConsoleView.flushConsoleHold.apply(this, args); }

  queueConsoleWrite(...args) { return window.AxiomConsoleView.queueConsoleWrite.apply(this, args); }

  writeConsolePaste(...args) { return window.AxiomConsoleView.writeConsolePaste.apply(this, args); }

  fitConsole(...args) { return window.AxiomConsoleView.fitConsole.apply(this, args); }

  runInConsole(...args) { return window.AxiomConsoleView.runInConsole.apply(this, args); }

  setupConsoleEvents(...args) { return window.AxiomConsoleView.setupConsoleEvents.apply(this, args); }

  formatDocument(...args) { return window.AxiomEditorFormatting.formatDocument.apply(this, args); }

  editLineTransition(...args) { return window.AxiomEditorFormatting.editLineTransition.apply(this, args); }

  // ================= external file changes (watcher) =================

  async handleExternalChange(ev) { return window.AxiomExternalFileWatcher.handleExternalChange.call(this, ev); }

  // ================= diagnostics =================

  findModelForFile(...args) { return window.AxiomDiagnosticsPanel.findModelForFile.apply(this, args); }

  clearDiagnostics(...args) { return window.AxiomDiagnosticsPanel.clearDiagnostics.apply(this, args); }

  diagnosticCategory(...args) { return window.AxiomDiagnosticsPanel.diagnosticCategory.apply(this, args); }

  updateDiagnosticFilters(...args) { return window.AxiomDiagnosticsPanel.updateDiagnosticFilters.apply(this, args); }

  clearUsageAdvice(...args) { return window.AxiomDiagnosticsPanel.clearUsageAdvice.apply(this, args); }

  refreshExecutionDiagnostics(...args) { return window.AxiomDiagnosticsPanel.refreshExecutionDiagnostics.apply(this, args); }

  diagnosticMatchesSnapshot(...args) { return window.AxiomDiagnosticsPanel.diagnosticMatchesSnapshot.apply(this, args); }

  reconcileDiagnosticPeek(...args) { return window.AxiomDiagnosticsPanel.reconcileDiagnosticPeek.apply(this, args); }

  applyDiagnostics(...args) { return window.AxiomDiagnosticsPanel.applyDiagnostics.apply(this, args); }

  jumpTo(...args) { return window.AxiomDiagnosticsPanel.jumpTo.apply(this, args); }

  localizedDiagText(...args) { return window.AxiomDiagnosticsPanel.localizedDiagText.apply(this, args); }

  findMarkerAt(...args) { return window.AxiomDiagnosticsPanel.findMarkerAt.apply(this, args); }

  showMarkerPeekAtCaret(...args) { return window.AxiomDiagnosticsPanel.showMarkerPeekAtCaret.apply(this, args); }

  showErrorDetailsForMarker(...args) { return window.AxiomDiagnosticsPanel.showErrorDetailsForMarker.apply(this, args); }

  jumpToDiagnostic(...args) { return window.AxiomDiagnosticsPanel.jumpToDiagnostic.apply(this, args); }

  // ================= panels =================

  showIdeProblem(...args) { return window.AxiomDiagnosticsPanel.showIdeProblem.apply(this, args); }

  switchPanel(...args) { return window.AxiomShellChrome.switchPanel.apply(this, args); }

  togglePanel() { this.setBottomPanelVisible(document.getElementById('bottom-panel').style.display === 'none'); }

  setBottomPanelVisible(...args) { return window.AxiomShellChrome.setBottomPanelVisible.apply(this, args); }

  showPanel() { this.setBottomPanelVisible(true); }

  updateOutputMenuCheck(...args) { return window.AxiomShellChrome.updateOutputMenuCheck.apply(this, args); }

  // ================= theme / language =================

  applyDocumentTheme(...args) { return window.AxiomShellChrome.applyDocumentTheme.apply(this, args); }

  updateThemeMenuChecks(...args) { return window.AxiomShellChrome.updateThemeMenuChecks.apply(this, args); }

  setTheme(...args) { return window.AxiomShellChrome.setTheme.apply(this, args); }

  setLanguage(...args) { return window.AxiomShellChrome.setLanguage.apply(this, args); }

  applyLocale(...args) { return window.AxiomShellChrome.applyLocale.apply(this, args); }

  setStatus(t) { document.getElementById('status-text').textContent = t; }

  setDebugVariables(...args) { return window.AxiomShellChrome.setDebugVariables.apply(this, args); }
  setDebugCurrentElement(...args) { return window.AxiomShellChrome.setDebugCurrentElement.apply(this, args); }

  focusEditor() {
    this.editor?.focus();
  }

  // ================= recent files / about =================

  applyMenuMnemonics(...args) { return window.AxiomShellChrome.applyMenuMnemonics.apply(this, args); }

  renderRecentFiles(...args) { return window.AxiomDocumentCommands.renderRecentFiles.apply(this, args); }

  async showAbout() {
    let info = {};
    try { info = await API.getVersion(); } catch { /* show what we know */ }
    const overlay = document.createElement('div');
    overlay.className = 'modal-overlay';
    overlay.innerHTML = `
      <div class="modal about-dialog">
        <div class="about-head">
          <img class="brand-logo-lg logo-dark" src="assets/logo-dark.png" alt="Axiom" draggable="false">
          <img class="brand-logo-lg logo-light" src="assets/logo-light.png" alt="Axiom" draggable="false">
          <h3>${I18N.t('about.title')}</h3>
        </div>
        <div class="about-row"><span>${I18N.t('about.ide')}</span><code>${info.ide || I18N.t('about.notFound')}</code></div>
        <div class="about-row"><span>${I18N.t('about.lang')}</span><code>${info.language || I18N.t('about.notFound')}</code></div>
        <div class="about-row"><span>${I18N.t('about.cli')}</span><code>${info.compiler || I18N.t('about.notFound')}</code></div>
        <div class="about-row"><span>${I18N.t('about.vm')}</span><code>BytecodeVm</code></div>
        <div class="about-row"><span>${I18N.t('about.monaco')}</span><code>${info.monaco || I18N.t('about.notFound')}</code></div>
        <div class="about-row"><span>${I18N.t('about.electron')}</span><code>${info.electron || I18N.t('about.notFound')}</code></div>
        <button id="about-close">${I18N.t('about.ok')}</button>
      </div>`;
    document.body.appendChild(overlay);
    const closeButton = overlay.querySelector('#about-close');
    if (document.documentElement.dataset.theme === 'borland') {
      const chars = Array.from(closeButton.textContent || '');
      if (chars.length > 1) {
        closeButton.replaceChildren(
          Object.assign(document.createElement('span'), { className: 'about-button-default-text', textContent: chars[0] }),
          Object.assign(document.createElement('span'), { className: 'about-button-hotkey', textContent: chars[1] }),
          document.createTextNode(chars.slice(2).join('')),
        );
      }
    }
    closeButton.onclick = () => overlay.remove();
    overlay.onclick = (e) => { if (e.target === overlay) overlay.remove(); };
  }

  openEventLog(...args) { return window.AxiomShellChrome.openEventLog.apply(this, args); }

  openLogFolder(...args) { return window.AxiomShellChrome.openLogFolder.apply(this, args); }

  // ================= persistence =================

  persistRecovery(...args) { return window.AxiomSessionRecovery.persistRecovery.apply(this, args); }

  saveOpenTabs(...args) { return window.AxiomSessionRecovery.saveOpenTabs.apply(this, args); }

  restoreTabs(...args) { return window.AxiomSessionRecovery.restoreTabs.apply(this, args); }
}

window.__ide = new AxiomIDE();
