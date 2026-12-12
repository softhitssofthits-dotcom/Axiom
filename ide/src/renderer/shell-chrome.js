// Тематический модуль renderer. Состояние остаётся у экземпляра AxiomIDE.
(function (window) {
  'use strict';
  const API = window.axiom;
  window.AxiomShellChrome = {
    setupMenubar() {
      let openMenu = null;
      const closeSubmenus = () => document.querySelectorAll('.menu-item-submenu.open').forEach(item => {
        item.classList.remove('open');
        UIControls.setExpanded(item.querySelector('.submenu-trigger'), false);
      });
      const closeAll = () => {
        closeSubmenus();
        document.querySelectorAll('.menu-item.open').forEach(item => item.classList.remove('open'));
        openMenu = null;
        document.querySelectorAll('.menu-item > .menu-label').forEach(label=>UIControls.setExpanded(label,false));
      };
      const openMenuFor = item => { closeAll(); item.classList.add('open'); openMenu = item; UIControls.setExpanded(item.querySelector('.menu-label'),true); };
      const rows=item=>[...item.querySelectorAll('.menu-dropdown-item')].filter(el=>el.offsetWidth&&el.getAttribute('aria-disabled')!=='true');
      document.getElementById('menu-settings').addEventListener('click', () => {
        closeAll(); this.handleAction('editor-settings');
      });
      document.querySelectorAll('.menu-item').forEach(item => {
        const label = item.querySelector('.menu-label'); if (!label) return;
        label.tabIndex=0;label.setAttribute('role','button');label.setAttribute('aria-haspopup','menu');UIControls.setExpanded(label,false);
        label.addEventListener('keydown',e=>{if(['Enter',' ','ArrowDown','ArrowUp'].includes(e.key)){e.preventDefault();openMenuFor(item);const items=rows(item);(e.key==='ArrowUp'?items.at(-1):items[0])?.focus();}});
        label.addEventListener('mousedown', e => { e.preventDefault(); item === openMenu ? closeAll() : openMenuFor(item); });
        label.addEventListener('mouseenter', () => { if (openMenu && openMenu !== item) openMenuFor(item); });
      });
      document.querySelectorAll('.menu-item-submenu').forEach(item => {
        const trigger = item.querySelector('.submenu-trigger'); const dropdown = item.querySelector('.submenu-dropdown');
        trigger.tabIndex = 0; trigger.setAttribute('aria-haspopup', 'menu'); UIControls.setExpanded(trigger, false);
        const open = () => {
          closeSubmenus(); item.classList.add('open'); UIControls.setExpanded(trigger, true);
          const anchor = trigger.getBoundingClientRect(); const size = dropdown.getBoundingClientRect();
          dropdown.style.position = 'fixed';
          const right = anchor.right; const left = right + size.width <= innerWidth - 8 ? right : anchor.left - size.width;
          dropdown.style.left = Math.max(8, Math.min(left, innerWidth - size.width - 8)) + 'px';
          dropdown.style.top = Math.max(8, Math.min(anchor.top, innerHeight - size.height - 8)) + 'px';
        };
        trigger.addEventListener('mouseenter', open);
        trigger.addEventListener('click', e => { e.stopPropagation(); open(); });
        trigger.addEventListener('keydown', e => { if (['Enter', ' ', 'ArrowRight'].includes(e.key)) { e.preventDefault(); open(); rows(dropdown)[0]?.focus(); } });
      });
      document.querySelectorAll('.menu-dropdown-item').forEach(item => {item.tabIndex=-1;if(!item.hasAttribute('role'))item.setAttribute('role','menuitem');item.addEventListener('click', () => {
        if(item.getAttribute('aria-disabled')==='true')return;
        const action = item.dataset.action; if (!action) return;
        closeAll(); this.handleAction(action);
      });});
      document.addEventListener('keydown',e=>{
        if(e.defaultPrevented||!openMenu||!openMenu.contains(document.activeElement))return;
        const active=document.activeElement,submenu=active.closest('.submenu-dropdown');
        if(e.key==='Escape'){e.preventDefault();const label=openMenu.querySelector('.menu-label');closeAll();label.focus();return;}
        if(e.key==='ArrowLeft'&&submenu){e.preventDefault();const parent=submenu.parentElement;parent.classList.remove('open');UIControls.setExpanded(parent.querySelector('.submenu-trigger'),false);parent.querySelector('.submenu-trigger').focus();return;}
        if(['ArrowDown','ArrowUp','Home','End'].includes(e.key)){
          e.preventDefault();const items=rows(submenu||openMenu),index=items.indexOf(active);
          const next=e.key==='Home'?0:e.key==='End'?items.length-1:(index+(e.key==='ArrowDown'?1:-1)+items.length)%items.length;
          items[next]?.focus();return;
        }
        if((e.key==='Enter'||e.key===' ')&&active.matches('.menu-dropdown-item')){e.preventDefault();active.click();if(!openMenu)this.focusEditor();}
      });
      document.addEventListener('mousedown', e => { if (openMenu && !openMenu.contains(e.target)) closeAll(); });
      document.addEventListener('click', e => { if (openMenu?.contains(e.target) && e.target.closest('.recent-item')) closeAll(); });
      document.addEventListener('keydown', e => { if (e.key === 'Escape') closeAll(); });
      window.addEventListener('resize', () => {
        const label=openMenu?.contains(document.activeElement)?openMenu.querySelector('.menu-label'):null;
        closeAll(); if(label?.getClientRects().length)label.focus();
      });
    },

    setupToolbar() {
      document.getElementById('tb-new').onclick = () => this.handleAction('new');
      document.getElementById('tb-open').onclick = () => this.handleAction('open');
      document.getElementById('tb-save').onclick = () => this.handleAction('save');
      document.getElementById('tb-run').onclick = () => this.handleAction('run');
      document.getElementById('tb-stop').onclick = () => this.handleAction('stop');
      document.getElementById('tb-check').onclick = () => this.handleAction('check');
      document.getElementById('tb-format').onclick = () => this.handleAction('format');
      document.getElementById('tb-find').onclick = () => this.handleAction('find');
      document.getElementById('tb-toggle-output').onclick = () => this.handleAction('toggle-output');
      const refreshHistory = () => queueMicrotask(() => this.updateHistoryButtons());
      this.editor.onDidChangeModel(refreshHistory);
      this.editor.onDidChangeModelContent(refreshHistory);
      this.editor.onDidChangeConfiguration(refreshHistory);
      this.updateHistoryButtons();
    },

    updateHistoryButtons() {
      const model = this.editor.getModel();
      const editable = model && !this.editor.getOption(this.monaco.editor.EditorOption.readOnly);
      UIControls.setEnabled(document.getElementById('tb-undo'), editable && model.canUndo());
      UIControls.setEnabled(document.getElementById('tb-redo'), editable && model.canRedo());
    },

    setupPanelTabs() {
      document.querySelectorAll('.panel-tab').forEach((tab) => {
        tab.addEventListener('click', (e) => {
            const name = tab.dataset.tab;
          if (name) this.switchPanel(name);
        });
      });
    },

    // Both panels use the same pointer, cancellation and size constraints.
    setupPanelResizer() {
      const {PanelSplitter} = window.PanelSplitters;
      this.bottomSplitter = new PanelSplitter({handle: document.getElementById('panel-resizer'), panel: document.getElementById('bottom-panel'), container: document.getElementById('main-content'), axis: 'y', minimum: 64, reserve: 140, defaultSize: 200, savedSize: this.settings.consoleHeight, onCommit: size => this.saveSettings({consoleHeight: size})});
      this.sidebarSplitter = new PanelSplitter({handle: document.getElementById('sidebar-resizer'), panel: document.getElementById('shell-sidebar'), container: document.getElementById('workspace'), axis: 'x', minimum: 180, reserve: 160, maximum: 480, defaultSize: 300, savedSize: this.settings.sidebarWidth, onCommit: size => this.saveSettings({sidebarWidth: size})});
      document.getElementById('sidebar-close').onclick = () => this.setSidebarVisible(false);
      document.getElementById('tb-toggle-sidebar').onclick = () => this.setSidebarVisible(this.settings.sidebarVisible === false);
      this.setSidebarVisible(this.settings.sidebarVisible !== false);
      this.setBottomPanelVisible(this.settings.bottomPanelVisible !== false);
    },

    setSidebarVisible(visible) {
      if (!visible && document.getElementById('shell-sidebar').contains(document.activeElement)) this.focusEditor();
      this.sidebarSplitter?.cancel();
      this.projectSplitter?.cancel();
      document.getElementById('shell-sidebar').hidden = !visible;
      document.getElementById('sidebar-resizer').hidden = !visible;
      this.saveSettings({sidebarVisible: visible});
      UIControls.setMenuChecked(document.querySelector('[data-check="sidebarVisible"]'), visible);
      UIControls.setPressed(document.getElementById('tb-toggle-sidebar'), visible);
      UIControls.setPressed(document.getElementById('tb-toggle-project'), visible && this.settings.projectExplorer !== false);
      this.sidebarSplitter?.layout();
      this.studio?.render();
      requestAnimationFrame(()=>this.editor?.layout());
    },

    setToolbarVisible(visible) {
      document.getElementById('toolbar').hidden = !visible;
      this.saveSettings({toolbarVisible: visible});
      UIControls.setMenuChecked(document.querySelector('[data-check="toolbarVisible"]'), visible);
      requestAnimationFrame(() => { this.editor?.layout(); this.fitAddon?.fit(); });
    },

    setStatusBarVisible(visible) {
      document.getElementById('status-bar').style.display = visible ? '' : 'none';
      this.saveSettings({ statusBarVisible: visible });
      const check = document.querySelector('.menu-check[data-check="statusBarVisible"]');
      UIControls.setMenuChecked(check, visible);
      setTimeout(() => this.editor?.layout(), 0);
    },

    switchPanel(name) {
      if(name==='structure'&&this.studio){this.studio.select('outline');return;}
      document.getElementById('diagnostic-filters').hidden = name !== 'diagnostics';
      this.log('panel.switch', { name, focus: this.focusState() });
      document.querySelectorAll('.panel-tab').forEach((t) => {
        t.classList.toggle('active', t.dataset.tab === name);
      });
      document.querySelectorAll('.tab-content').forEach((c) => {
        c.classList.toggle('active', c.id === `${name}-content`);
      });
      // The terminal measures itself against a visible container: after the tab becomes
      // visible, refit so xterm and the pty agree on cols/rows.
      if (name === 'console') setTimeout(() => this.fitConsole(), 0);
      this.saveSettings({bottomPanelTab:name});
      this.studio?.updateBottomTabs(name);
    },

    setBottomPanelVisible(visible) {
      this.bottomSplitter?.cancel();
      document.getElementById('bottom-panel').style.display = visible ? 'flex' : 'none';
      document.getElementById('panel-resizer').hidden = !visible;
      this.saveSettings({bottomPanelVisible: visible});
      this.bottomSplitter?.layout(); this.updateOutputMenuCheck();
      if(!visible&&document.getElementById('bottom-panel').contains(document.activeElement))this.focusEditor();
    },

    // View menu affordance: "Нижняя панель" shows its ✓ exactly when the panel is visible.
    updateOutputMenuCheck() {
      const visible = document.getElementById('bottom-panel').style.display !== 'none';
      UIControls.setPressed(document.getElementById('tb-toggle-output'), visible);
      const check = document.querySelector('.menu-check[data-check="outputPanel"]');
      UIControls.setMenuChecked(check, visible);
      this.studio?.bottomVisible(visible);
    },

    // Applies both the CSS theme attribute and the classic/modern chrome marker so the
    // stylesheet can target a theme family instead of listing every theme id.
    applyDocumentTheme(theme) {
      document.documentElement.setAttribute('data-theme', theme);
      document.documentElement.setAttribute('data-chrome', window.AxiomThemes.kind(theme));
    },

    updateThemeMenuChecks() {
      for (const def of window.AxiomThemes.list) {
        UIControls.setMenuChecked(document.querySelector(`.menu-check[data-check="theme-${def.id}"]`), this.settings.theme === def.id);
      }
    },

    setTheme(theme) {
      if (!window.AxiomThemes.has(theme)) return;
      this.saveSettings({ theme });
      this.applyDocumentTheme(theme);
      this.monaco?.editor.setTheme('axiom-' + theme);
      if (this.term) this.term.options.theme = this.consoleTheme();
      this.updateThemeMenuChecks();
    },

    setLanguage(lang) {
      this.saveSettings({ language: lang });
      I18N.setLocale(lang);
      this.applyLocale();
      // Diagnostic texts (markers, Problems, error details) are re-inked immediately:
      // re-render the last diagnostics list and re-check the active buffer so the switch
      // is visible without any restart.
      if (this._lastDiagnostics) this.applyDiagnostics(this._lastDiagnostics, this._lastDiagnosticsOnlyActive, this._lastDiagnosticsTargetFile);
      this.scheduleLiveCheck();
    },

    applyLocale() {
      I18N.apply();
      this.refreshDirtyIndicators();
      this.projectSession?.render();
      this.assistant?.localize();
      this.setDebugVariables(this.execution?.variables ?? null, this.execution?.callFrames ?? [], this.execution?.frameError);
      UIControls.setLabel(document.getElementById('menu-settings'), I18N.t('menu.settings'));
      this.applyMenuMnemonics();
      document.querySelectorAll('.xs-context-menu [data-translation]').forEach(row => {
        UIControls.setLabel(row, I18N.t(row.dataset.translation), { tooltip: false });
      });
      for (const direction of ['left', 'right']) {
        const button = document.getElementById('tabs-scroll-' + direction);
        const label = this.settings.language === 'en'
          ? 'Scroll tabs ' + direction
          : 'Прокрутить вкладки ' + (direction === 'left' ? 'влево' : 'вправо');
        UIControls.setLabel(button, label);
      }
      this.rebuildOutline();
      if(this.studio)this.studio.render();else this.setProjectExplorerVisible(this.settings.projectExplorer !== false);
      this.setStatusBarVisible(this.settings.statusBarVisible !== false);
    },

    setDebugVariables(view, frames = [], frameError = null) {
      const panel = document.getElementById('variables-content');
      if (!panel) return;
      const restoreFocus = document.activeElement?.id === 'debug-frame-select';
      panel.replaceChildren();
      const text = (tag, content) => {
        const element = document.createElement(tag);
        element.textContent = content;
        return element;
      };
      if (!view) {
        panel.append(text('p', I18N.t('debug.variables.empty')));
        return;
      }
      if (frames.length) {
        const label = text('label', I18N.t('debug.frames.label'));
        label.htmlFor = 'debug-frame-select';
        const select = document.createElement('select');
        select.id = 'debug-frame-select';
        for (const frame of frames) {
          const location = frame.sourceFilePath ? frame.sourceFilePath + ':' + (frame.line ?? '—') : (frame.line ?? '—');
          const option = text('option', '#' + frame.index + '  ' + frame.routineName + '  —  ' + location);
          option.value = String(frame.index);
          select.append(option);
        }
        select.value = String(view.frameIndex ?? 0);
        select.addEventListener('change', () => this.execution.selectDebugFrame(Number(select.value)));
        const bar = document.createElement('div');
        bar.className = 'debug-frame-selector';
        bar.append(label, select);
        panel.append(bar);
        if (restoreFocus) select.focus();
      }
      if (frameError) {
        const message = text('p', frameError);
        message.setAttribute('role','alert');panel.append(message);
      }
      panel.append(text('p', I18N.t(view.lexicalVisibility ? 'debug.variables.scope' : 'debug.variables.routine', view.routineName)));
      if (!view.lexicalVisibility) panel.append(text('p', I18N.t('debug.variables.legacyScope')));
      const watch = document.createElement('section');
      watch.className = 'debug-watch';
      watch.append(text('h4', I18N.t('debug.watch.title')));
      const form = document.createElement('form');
      const input = document.createElement('input');
      input.id = 'debug-watch-expression'; input.maxLength = 512; input.type = 'text';
      input.placeholder = I18N.t('debug.watch.placeholder');
      UIControls.setLabel(input, I18N.t('debug.watch.placeholder'), {tooltip:false});
      const add = text('button', I18N.t('debug.watch.add')); add.type = 'submit';
      form.append(input,add);
      const results = document.createElement('div');
      results.className = 'debug-watch-results';
      const expressions = this.execution.watchExpressions ||= [];
      const renderWatch = () => {
        results.replaceChildren();
        UIControls.setEnabled(add, expressions.length < 16);
        for (const expression of expressions) {
          const line = document.createElement('div');
          line.className = 'debug-watch-row';
          line.dataset.expression = expression;
          const name = text('code',expression);
          const value = text('span',I18N.t('debug.children.loading'));
          value.className = 'debug-watch-value'; value.setAttribute('aria-live','polite');
          const remove = text('button',I18N.t('debug.watch.remove'));
          remove.type = 'button'; remove.addEventListener('click',() => {
            const index = expressions.indexOf(expression);
            if (index >= 0) expressions.splice(index,1);
            renderWatch();
          });
          line.append(name,value,remove);
          results.append(line);
          this.execution.evaluateDebugWatch(view, expression).then(result => {
            if (!result || !line.isConnected) return;
            const item = result.payload?.watch;
            value.textContent = item?.error || result.error?.message
              || (item ? item.value + (item.truncated ? '…' : '') + ' (' + item.type + ')' : I18N.t('debug.variables.unavailable'));
            value.dataset.error = String(!result.ok || !!item?.error);
          });
        }
      };
      form.addEventListener('submit',event => {
        event.preventDefault();
        const expression = input.value.trim();
        if (expression && expressions.length < 16 && !expressions.includes(expression)) {
          expressions.push(expression);
          input.value = '';
          renderWatch();
        }
      });
      watch.append(form,results); panel.append(watch);
      renderWatch();
      const table = document.createElement('table');
      table.className = 'debug-variable-table';
      const head = table.createTHead().insertRow();
      for (const key of ['name','type','kind','value']) {
        const cell = text('th', I18N.t('debug.variables.' + key));
        cell.scope = 'col'; head.append(cell);
      }
      const body = table.createTBody();
      const detail = document.createElement('section');
      detail.className = 'debug-children';
      detail.hidden = true;
      let currentRequest;
      const button = (label, action) => {
        const control = text('button', label);
        control.type = 'button';
        control.addEventListener('click', action);
        return control;
      };
      const inspect = async (variable, path, names, offset) => {
        const request = currentRequest = {};
        detail.hidden = false;
        detail.replaceChildren(text('p', I18N.t('debug.children.loading')));
        detail.scrollIntoView?.({block:'nearest'});
        const result = await this.execution.inspectDebugChildren(view, variable.kind, variable.slot, path, offset);
        if (!result || currentRequest !== request || !detail.isConnected) return;
        const heading = text('h4', [variable.name, ...names].join(' / '));
        const navigation = document.createElement('div');
        navigation.className = 'debug-children-navigation';
        navigation.append(button(I18N.t('debug.children.close'), () => {
          currentRequest = null; detail.hidden = true; detail.replaceChildren();
        }));
        if (path.length) navigation.append(button(I18N.t('debug.children.parent'), () =>
          inspect(variable, path.slice(0,-1), names.slice(0,-1), 0)));
        detail.replaceChildren(heading, navigation);
        const page = result.payload?.page;
        if (!result.ok || !page || page.unavailable) {
          detail.append(text('p', result.error?.message || I18N.t('debug.variables.unavailable')));
          return;
        }
        detail.append(text('p', I18N.t('debug.children.count', page.count)));
        const childTable = document.createElement('table');
        childTable.className = 'debug-variable-table debug-child-table';
        const header = childTable.createTHead().insertRow();
        for (const key of ['name','type','value']) {
          const cell = text('th', I18N.t('debug.variables.' + key));
          cell.scope = 'col'; header.append(cell);
        }
        const childBody = childTable.createTBody();
        for (const child of page.children) {
          const row = childBody.insertRow();
          row.dataset.index = String(child.index);
          row.append(text('td',child.name), text('td',child.type));
          const cell = row.insertCell();
          const preview = child.value == null ? I18N.t('debug.variables.unavailable')
            : child.value + (child.truncated ? '…' : '');
          if (child.expandable) cell.append(button(preview, () =>
            inspect(variable, [...path,child.index], [...names,child.name], 0)));
          else cell.textContent = preview + (child.cycle ? ' — ' + I18N.t('debug.children.cycle') : '');
        }
        detail.append(childTable);
        if (page.offset > 0) navigation.append(button(I18N.t('debug.children.previous'), () =>
          inspect(variable,path,names,Math.max(0,page.offset-64))));
        if (page.nextOffset != null) navigation.append(button(I18N.t('debug.children.next'), () =>
          inspect(variable,path,names,page.nextOffset)));
      };
      for (const variable of view.variables) {
        const row = body.insertRow();
        row.dataset.kind = variable.kind;
        row.dataset.name = variable.name;
        const kind = I18N.t('debug.variables.' + variable.kind);
        const value = variable.value == null ? I18N.t('debug.variables.unavailable')
          : variable.value + (variable.truncated ? '…' : '');
        for (const item of [variable.name, variable.type, kind]) row.append(text('td', item));
        const cell = row.insertCell();
        if (variable.expandable) cell.append(button(value, () => inspect(variable, [], [], 0)));
        else cell.textContent = value;
      }
      panel.append(table, detail);
      if (view.omittedCount) panel.append(text('p', I18N.t('debug.variables.omitted', view.omittedCount)));
    },

    setDebugCurrentElement(item) {
      const element = document.getElementById('status-current-element');
      if (!element) return;
      if (!item) {
        element.textContent = '';
        element.title = '';
        element.hidden = true;
        return;
      }
      const summary = I18N.t('trace.currentElement', item.name, item.type, item.value);
      element.textContent = summary;
      element.title = summary;
      element.hidden = false;
    },

    applyMenuMnemonics() {
      document.querySelectorAll('.menu-label, .menu-dropdown-item .menu-text, .recent-item .recent-name').forEach(element => {
        if (element.querySelector('.menu-mnemonic')) return;
        const text = element.textContent;
        if (!text) return;
        const letter = document.createElement('span');
        letter.className = 'menu-mnemonic';
        letter.textContent = Array.from(text)[0];
        element.replaceChildren(letter, document.createTextNode(text.slice(letter.textContent.length)));
      });
    },

    openEventLog() {
      this.eventLogDialog ||= new window.EventLogDialog(this);
      this.eventLogDialog.show();
    },

    async openLogFolder() {
      this.log('logs.open.request');
      try {
        const result = await API.openLogFolder?.();
        if (!result || !result.ok) {
          this.log('logs.open.failed', { error: result?.error || 'unknown' }, 'error');
          this.setStatus(I18N.t('status.error'));
          return;
        }
        this.log('logs.opened', { directory: result.directory });
      } catch (e) {
        this.log('logs.open.exception', { message: e?.message || String(e) }, 'error');
        this.setStatus(I18N.t('status.error'));
      }
    }
  };
})(window);
