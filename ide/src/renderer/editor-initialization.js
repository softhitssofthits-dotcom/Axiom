// Тематический модуль renderer. Состояние остаётся у экземпляра AxiomIDE.
(function (window) {
  'use strict';
  const API = window.axiom;
  window.AxiomEditorInitialization = {
    applyModelPreferences(model) {
      if (!model) return;
      const values = {...window.EditorPreferences.defaults(this.monaco), ...window.EditorPreferences.normalize(this.settings.editorPreferences)};
      if (values.detectIndentation) model.detectIndentation(values.insertSpaces, values.tabSize);
      else model.updateOptions({tabSize:values.tabSize, insertSpaces:values.insertSpaces});
      model.updateOptions({trimAutoWhitespace:values.trimAutoWhitespace});
      // Monaco renders bracket colors from model options, independently of editor options.
      model.updateOptions({bracketColorizationOptions:{
        enabled:values['bracketPairColorization.enabled'],
        independentColorPoolPerBracketType:values['bracketPairColorization.independentColorPoolPerBracketType'],
      }});
    },

    async applyEditorPreferences(preferences, theme, language) {
      const P=window.EditorPreferences;
      const normalized=P.normalize(preferences);
      const oldPreferences=this.settings.editorPreferences || {};
      const patch={editorPreferences:normalized, theme, language};
      const saved=await API.saveSettings(patch);
      if(saved?.ok === false) throw new Error('settings-write-failed');
      const changedLanguage=this.settings.language !== language;
      Object.assign(this.settings,patch);
      const defaults=P.defaults(this.monaco);
      this.editor.updateOptions(P.options(normalized,oldPreferences,defaults));
      for(const model of this.monaco.editor.getModels()) this.applyModelPreferences(model);
      // Порог Monarch меняется, но уже рассчитанные токены сам Monaco не сбрасывает.
      if((oldPreferences.maxTokenizationLineLength??defaults.maxTokenizationLineLength)!==(normalized.maxTokenizationLineLength??defaults.maxTokenizationLineLength)){
        for(const model of this.monaco.editor.getModels())model.tokenization?.resetTokenization();
      }
      // Эти параметры Monaco считывает при создании представления, но не обновляет
      // соответствующие расчёты при updateOptions. Модель и её история сохраняются.
      const rebuildKeys=['autoIndent','stickyTabStops','wordWrapBreakBeforeCharacters','wordWrapBreakAfterCharacters','wrapOnEscapedLineFeeds','scrollBeyondLastColumn','scrollPredominantAxis','scrollbar.alwaysConsumeMouseWheel','inertialScroll'];
      if(rebuildKeys.some(key=>(oldPreferences[key]??defaults[key])!==(normalized[key]??defaults[key]))){
        const model=this.editor.getModel(),state=this.editor.saveViewState(),wasFormatting=this._autoFormatting;
        if(model){
          this._autoFormatting=true;
          try {this.editor.setModel(null);this.editor.setModel(model);if(state)this.editor.restoreViewState(state);}
          finally {this._autoFormatting=wasFormatting;}
        }
      }
      this.applyDocumentTheme(theme);
      this.monaco.editor.setTheme('axiom-'+theme);
      if(this.term) this.term.options.theme=this.consoleTheme();
      this.updateThemeMenuChecks();
      I18N.setLocale(language);this.applyLocale();
      if(changedLanguage) { if(this._lastDiagnostics)this.applyDiagnostics(this._lastDiagnostics,this._lastDiagnosticsOnlyActive,this._lastDiagnosticsTargetFile);this.scheduleLiveCheck(); }
      this.log('settings.editor.applied',{count:Object.keys(normalized).length,theme,language});
    },

    createEditor() {
      this.editor = this.monaco.editor.create(document.getElementById('editor'), {
        value: '',
        language: 'plaintext',
        theme: window.AxiomThemes.byId(this.settings.theme).monacoBase,
        automaticLayout: true,
        'semanticHighlighting.enabled': true,
        fontSize: 14,
        fontFamily: "'Cascadia Code', Consolas, 'Courier New', monospace",
        minimap: { enabled: false },
        // Monaco выбирает место по границам окна. Фиксированное позиционирование
        // выводит подсказки за overflow:hidden редактора, в том числе поверх консоли.
        fixedOverflowWidgets: true,
        hover: { above: false },
        scrollBeyondLastLine: false,
        renderLineHighlight: 'none',
        tabSize: 4,
        insertSpaces: true,
        acceptSuggestionOnEnter: 'off',
        ...window.EditorPreferences.options(this.settings.editorPreferences || {}, {}, window.EditorPreferences.defaults(this.monaco)),
      }, {IWorkspaceEditService: window.EditorWorkspaceEdits.create(this)});

      // The IDE denies renderer-created windows. Monaco links explicitly use
      // the narrow HTTP(S) bridge; no navigation or arbitrary shell command.
      this.monaco.editor.registerLinkOpener({
        open: async resource => {
          if (!['http', 'https'].includes(resource.scheme)) return false;
          let opened = false;
          try { opened = await API.openEditorWebLink(resource.toString(true)); } catch {}
          if (!opened) this.setStatus(I18N.t('status.openWebLinkFailed'));
          return true;
        }
      });
      this.trace = new window.TraceController(this);
      this.editor.onDidChangeCursorPosition((e) => {
        document.getElementById('status-line-col').textContent = `Ln ${e.position.lineNumber}, Col ${e.position.column}`;
        this.outlinePanel?.updateCurrent();
        this.log('editor.cursor', { line: e.position.lineNumber, col: e.position.column, reason: e.reason });
        const model=this.editor.getModel(),previous=this._structuralLine;
        const sameModel=this._structuralModel===model;
        this._structuralLine=e.position.lineNumber;this._structuralModel=model;
        if(sameModel&&previous!==e.position.lineNumber&&this.editedLines.has(model,previous))this.editLineTransition(model,previous,e.position);
      });
      this.editor.onDidFocusEditorText(() => {
        this._lastEditorFocus = performance.now();
        this.log('editor.focus', this.focusState());
      });
      this.editor.onDidBlurEditorText(() => {
        if (this.settings.smartIdentifierEnabled) this.formatWholeDocument('ax-smart-blur', this.activeFile, 'document.normalizeIdentifiers');
      });
      this.editor.onDidChangeModelContent((event) => {
        this.clearUsageAdvice();
        this.refreshExecutionDiagnostics(this.editor.getModel());
        // Замена документа целиком (setValue, восстановление, откат) не является правкой строки:
        // отметки прежнего текста не должны запускать структурное завершение блока.
        this.editedLines.apply(this.editor.getModel(),event,!this._autoFormatting);
        if (this.activeFile) this.markDirty(this.activeFile, true);
        if (this.activeFile && !this.openFiles.isDirty(this.activeFile)) this.editedLines.clear(this.editor.getModel());
        this.scheduleLiveCheck();
        this.scheduleOutlineRebuild();
        this.log('editor.change', { length: this.editor.getValue().length, activeFile: this.activeFile });
      });
      // Double-click on an error squiggle opens the same details peek as Alt+F8.
      this.editor.onMouseDown((e) => {
        if (!e.target || !e.target.position) return;
        if ((e.event && e.event.detail ? e.event.detail : 1) < 2) return;
        const marker = this.findMarkerAt(e.target.position);
        if (marker) this.showErrorDetailsForMarker(marker);
      });
      // Alt+F8 (VS Code "Go to Problem"): show the details peek for the marker under the
      // caret, or the next one after it.
      this.editor.addCommand(this.monaco.KeyMod.Alt | this.monaco.KeyCode.F8, () => this.showMarkerPeekAtCaret());
      // Close Monaco context menu when clicking outside it. A real open menu has item
      // rows; the empty .context-view shell is permanently in the DOM and must never be
      // treated as an open menu (and never removed): detaching it kills Monaco's context
      // view for the whole session.
      document.addEventListener('mousedown', (e) => {
        // Меню может жить в shadow root внутри .context-view; ищем и там.
        const shadowHost = document.querySelector('.context-view .shadow-root-host');
        const menu = (shadowHost && shadowHost.shadowRoot && shadowHost.shadowRoot.querySelector('.monaco-menu'))
          || document.querySelector('.monaco-menu');
        if (menu && menu.children.length > 0 && !menu.contains(e.target)) {
          menu.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
          setTimeout(() => {
            if (menu.isConnected && menu.children.length > 0 && !menu.contains(document.activeElement)) menu.remove();
          }, 50);
        }
      }, true);
      this.rebuildOutline();
    },

    // Monaco 0.57 монтирует контекстное меню редактора и панель переполнения
    // строки меню в shadow root (div.shadow-root-host). Документные таблицы
    // стилей в shadow root не действуют, а собственная таблица Monaco не содержит
    // правил фона, текста и подсветки пунктов: отдельная сборка передаёт их
    // инлайн из темы, что в standalone-редакторе не срабатывает. Инъекция
    // восполняет ровно этот пробел и ссылается на --xs-menu-* напрямую: значения
    // наследуются через границу shadow DOM от html[data-theme], конкурирующих
    // правил в shadow-таблице нет, поэтому !important не требуется. Оформление
    // остаётся в единственном источнике — design-system.css.
    injectMenuShadowStyles(host) {
      const root = host && host.shadowRoot;
      if (!root || root.querySelector('style[data-ax-menu]') || !root.querySelector('.monaco-menu')) return;
      const style = document.createElement('style');
      style.setAttribute('data-ax-menu', '');
      style.textContent = [
        '.monaco-menu { background-color: var(--xs-menu-bg); color: var(--xs-menu-text); }',
        '.monaco-menu .monaco-action-bar.vertical .action-item.focused:not(.disabled),',
        '.monaco-menu .monaco-action-bar.vertical .action-item:hover:not(.disabled) { background-color: var(--xs-menu-hover-bg); }',
        '.monaco-menu .monaco-action-bar.vertical .keybinding { color: var(--xs-menu-muted); }',
        '.monaco-menu .monaco-action-bar.vertical .action-item.focused:not(.disabled) .action-label,',
        '.monaco-menu .monaco-action-bar.vertical .action-item.focused:not(.disabled) .keybinding,',
        '.monaco-menu .monaco-action-bar.vertical .action-item:hover:not(.disabled) .action-label,',
        '.monaco-menu .monaco-action-bar.vertical .action-item:hover:not(.disabled) .keybinding { color: var(--xs-menu-hover-text); }',
      ].join('\n');
      root.appendChild(style);
    },

    setupMenuShadowStyles() {
      // Наблюдатель по body с subtree: оболочка .context-view и панель
      // переполнения монтируются в разных местах, а обратные вызовы батчатся.
      const observer = new MutationObserver(() => {
        for (const host of document.querySelectorAll('.shadow-root-host')) {
          this.injectMenuShadowStyles(host);
        }
      });
      observer.observe(document.body, { childList: true, subtree: true });
    },

    setupEditorContextMenu() {
      const menu = document.getElementById('ax-context-menu');
      if (!menu) return;
      const items = [
        { id: 'change-all', translation: 'menu.editor.changeAll', key: 'Ctrl+F2', icon: 'codicon-edit' },
        { separator: true },
        { id: 'cut', translation: 'menu.edit.cut', icon: 'codicon-screen-cut' },
        { id: 'copy', translation: 'menu.edit.copy', icon: 'codicon-copy' },
        { id: 'paste', translation: 'menu.edit.paste', icon: 'codicon-files' },
        { separator: true },
        { id: 'trace-breakpoint', translation: 'trace.breakpoint', key: 'F9', icon: 'codicon-debug-breakpoint', trace: 'breakpoint' },
        { id: 'trace-condition', translation: 'trace.condition', icon: 'codicon-debug-breakpoint-conditional', trace: 'breakpoint' },
        { id: 'trace-clear', translation: 'trace.clear', key: 'Ctrl+Shift+F9', icon: 'codicon-clear-all', trace: 'clear' },
        { separator: true },
        { id: 'assistant-incoming', translation: 'assistant.incoming', icon: 'codicon-references' },
        { id: 'assistant-outgoing', translation: 'assistant.outgoing', icon: 'codicon-call-outgoing' },
        { id: 'assistant-preview', translation: 'assistant.preview', icon: 'codicon-preview' },
        { id: 'assistant-createRegion', translation: 'assistant.createRegion', icon: 'codicon-group-by-ref-type' },
        { separator: true },
        { id: 'command-palette', translation: 'menu.editor.commandPalette', key: 'F1', icon: 'codicon-symbol-misc' },
      ];
      let contextLine, contextItem, contextVersion;
      const popup = UIControls.createContextMenu(menu, {translate: I18N.t,
        onClose: () => this.editor?.focus(), onAction: id => run(id)});
      const run = (id) => {
        // The menu button temporarily owns focus. Restore Monaco first.
        this.editor?.focus();
        if (id === 'trace-breakpoint') { if (this.trace.allowed('breakpoint')) this.trace.toggle(contextLine); }
        else if (id === 'trace-condition') { if (this.trace.allowed('breakpoint')) this.trace.editCondition(contextLine); }
        else if (id === 'trace-clear') this.trace.command('clear');
        else if (id === 'change-all') this.editor?.trigger('ax-context', 'editor.action.changeAll');
        else if (id === 'command-palette') this.editor?.trigger('ax-context', 'editor.action.quickCommand');
        else if (id.startsWith('assistant-')) {
          if(this.editor.getModel().getVersionId()!==contextVersion)return;
          const action=id.slice('assistant-'.length);
          if(action==='createRegion')this.assistant.regionDialog(contextItem);
          else this.assistant.show(action,contextItem);
        }
        else this.handleAction(id);
      };
      document.addEventListener('contextmenu', (event) => {
        if (!document.getElementById('editor').contains(event.target)) return;
        event.preventDefault();
        event.stopPropagation();
        contextLine = this.editor.getTargetAtClientPoint(event.clientX, event.clientY)?.position?.lineNumber;
        contextVersion = this.editor.getModel().getVersionId();
        contextItem = this.outlinePanel?.items.findLast(item=>contextLine>=item.lineNo&&contextLine<=item.endLineNo)||null;
        popup.show(items.map(item => ({...item,
          enabled: item.id==='assistant-createRegion' ? !this.editor.getRawOptions().readOnly : item.id==='assistant-preview' ? !!contextItem : !item.trace || (this.trace.allowed(item.trace) && (item.trace !== 'breakpoint' || !!contextLine))
        })), event.clientX, event.clientY);
      }, true);
    }
  };
})(window);
