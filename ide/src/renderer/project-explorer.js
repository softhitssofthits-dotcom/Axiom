// Тематический модуль renderer. Состояние остаётся у экземпляра AxiomIDE.
(function (window) {
  'use strict';
  const API = window.axiom;
  window.AxiomProjectExplorer = {
    async openProjectDialog() {
      try {
        const dir = await API.openProjectDialog(undefined, true);
        if (dir) return await this.openProject(dir);
      } catch(error) { this.showIdeProblem('project.failed',error.message||String(error)); }
      return false;
    },

    async openProjectFileDialog() {
      try {
        const file = await API.openProjectFileDialog();
        if (file) return await this.openProject(file);
      } catch(error) { this.showIdeProblem('project.failed',error.message||String(error)); }
      return false;
    },

    // Сеанс проекта открывает документы и хранит выбранную точку входа.
    async openProject(dir) {
      if(this.running){this.setStatus(I18N.t('project.stopFirst'));return false;}
      try { return await this.projectSession.open(dir); }
      catch(error){this.showIdeProblem('project.failed',error.message||String(error));return false;}
    },

    projectFolderContains(file) {
      const key=value=>String(value||'').replace(/\\/g,'/').replace(/\/$/,'').toLowerCase();
      return !!this.projectDir&&key(file).startsWith(key(this.projectDir)+'/');
    },

    async addExistingProjectFile() {
      if(!this.projectDir)return;
      const folder=this.projectDir;
      const selected=await API.openFileDialog();if(!selected||this.projectDir!==folder)return;
      try {
        if(/^\d+\.axm$/i.test(selected.split(/[/\\]/).pop()))throw new Error(I18N.t('project.numericSourceName'));
        let target=selected;
        if(!this.projectFolderContains(selected)){
          target=folder+'/'+selected.split(/[/\\]/).pop();
          const document=this.openFiles.get(selected);
          const text=document?document.model.getValue():await API.readFileContent(selected);
          if(this.projectDir!==folder)return;
          const response=await API.createProjectFile(folder,target,text);
          if(!response.ok)throw new Error(response.message);
        }
        if(this.projectDir!==folder)return;
        await this.refreshProjectFiles();
        if(!this.projectSession.isSource(target))throw new Error(I18N.t('project.fileExcluded'));
        await this.openFile(target);
      }catch(error){this.showIdeProblem('project.addFailed',error.message);}
    },

    async newProjectFile() {
      if (!this.projectDir) {
        alert('Сначала откройте папку проекта.');
        return;
      }
      const projectRoot = this.projectDir;
      const defaultPath = this.projectDir + '\\program.axm';
      const selectedPath = await API.saveFileDialog(defaultPath);
      if (!selectedPath) return;
      if (this.projectDir !== projectRoot) return;
      if (this.openFiles.has(selectedPath)) { alert(I18N.t('dialog.alreadyOpen', selectedPath)); return; }
      const result = await API.createProjectFile(projectRoot, selectedPath, '');
      if (!result.ok) { alert(result.message); return; }
      await this.refreshProjectFiles();
      await this.openFile(selectedPath);
    },

    async restoreProject() {
      const dir = this.settings.lastProjectFile || this.settings.lastProjectDir;
      if (typeof dir !== 'string' || !dir) return false;
      try {
        // Старый сеанс папки не должен заново выбирать axproj из её содержимого.
        const opened = await this.projectSession.open(dir,{restore:true,folder:!this.settings.lastProjectFile});
        this.log('project.restore', {path:dir,opened,entry:this.projectSession.entry});
        return opened;
      }
      catch(error){
        const detail = error.message || String(error);
        this.log('project.restore.failed',{path:dir,message:detail},'error');
        this.showIdeProblem('project.failed',detail);
        alert(I18N.t('project.failed')+' '+dir+'\n'+detail);
        return false;
      }
    },

    renderProjectFiles(files) {
      this.projectSession?.refresh(files);
      const title = document.getElementById('project-title');
      const list = document.getElementById('project-files');
      title.removeAttribute('data-i18n');
      title.textContent = this.projectDir.split(/[/\\]/).pop() || this.projectDir;
      if(this.projectSession?.descriptor)title.textContent=this.projectSession.descriptor.name;
      title.classList.remove('project-open');
      this.setProjectFilesExpanded(!this.projectFilesCollapsed);
      list.innerHTML = '';
      if(this.projectSession?.descriptor){window.ProjectView.render(this,list);return;}
      for (const file of files) {
        const button = document.createElement('button');
        button.className = 'project-file' + (file === this.activeFile ? ' active' : '');
        button.dataset.path = file;
        button.textContent = file.slice(this.projectDir.length + 1).replace(/\\/g, '/');
        button.title = file;
        button.onclick = () => this.openFile(file);
        list.appendChild(button);
      }
      this.projectSession?.render();
    },

    renderProjectEntry(files,entry,loading=false) {
      const container=document.getElementById('project-entry-controls');
      const select=document.getElementById('project-entry');
      if(!container||!select)return;
      container.classList.remove('hidden');
      const toggle=document.getElementById('project-files-toggle');
      if(toggle){toggle.hidden=!this.projectDir;UIControls.setLabel(toggle,I18N.t('project.files'));}
      select.replaceChildren();
      if(!this.projectDir){
        const current=document.createElement('option');current.value=this.activeFile||'';current.textContent=I18N.t('studio.currentFile');select.append(current);
        UIControls.prepareSelect(select);UIControls.setEnabled(select,false);this.studio?.updateExecution();return;
      }
      const empty=document.createElement('option');empty.value='';empty.textContent=I18N.t(files.length?'project.chooseEntry':'project.empty');select.appendChild(empty);
      for(const file of files){
        const option=document.createElement('option');option.value=file;
        option.textContent=this.projectSession.relative(file);select.appendChild(option);
      }
      const external=!this.projectSession.descriptor&&this.activeFile&&!this.projectSession.contains(this.activeFile)?this.activeFile:null;
      if(external){const option=document.createElement('option');option.value=external;option.textContent=I18N.t('studio.currentFile')+': '+external.split(/[\\/]/).pop();select.append(option);}
      UIControls.prepareSelect(select);
      select.value=external||entry||'';UIControls.setEnabled(select,!loading&&files.length>0);
      document.querySelectorAll('#project-files .project-file').forEach(button=>{
        button.classList.toggle('project-entry-file',!!entry&&button.dataset.path.toLowerCase()===entry.toLowerCase());
      });
      this.studio?.updateExecution();
    },

    promptProjectEntry() {
      if(this.projectSession?.descriptor)return window.ProjectView.properties(this);
      this.setProjectFilesExpanded(true);
      this.setStatus(I18N.t(this.projectSession?.loading?'project.loading':this.projectSession?.files.length?'project.chooseEntry':'project.empty'));
      document.getElementById('project-entry')?.focus();
    },

    setupProjectExplorer() {
      document.getElementById('project-files-toggle').onclick = () => this.setProjectFilesExpanded(!!this.projectFilesCollapsed);
      document.getElementById('project-entry').addEventListener('change',async event=>{
        const value=event.target.value,external=this.activeFile&&!this.projectSession.contains(this.activeFile);
        try { if(await this.projectSession.select(value)&&value&&external)this.switchToFile(value); }
        catch(error) { this.showIdeProblem('project.failed',error.message); this.projectSession.render(); }
      });
      document.getElementById('project-title').onclick = () => {
        if (!this.projectDir) this.openProjectFileDialog();
        else this.setProjectFilesExpanded(!!this.projectFilesCollapsed);
      };
      const close=document.getElementById('project-explorer-close');
      close.dataset.i18nTitle='project.close';UIControls.setLabel(close,I18N.t('project.close'));
      close.onclick = async () => {if(this.projectDir)await this.closeProject();if(!this.projectDir)this.setProjectExplorerVisible(false);};
      const add=document.getElementById('project-new-file');
      add.dataset.i18nTitle='project.addExisting';UIControls.setLabel(add,I18N.t('project.addExisting'));
      add.onclick = () => this.addExistingProjectFile();
      this.projectFiles.setup();
    },

    setProjectFilesExpanded(expanded) {
      this.projectFilesCollapsed=!expanded;
      const toggle=document.getElementById('project-files-toggle');
      if(!toggle)return;
      toggle.hidden=!this.projectDir;
      UIControls.setExpanded(toggle,expanded);
      UIControls.setLabel(toggle,I18N.t('project.files'));
      toggle.innerHTML=window.ShellIcons.markup(expanded?'chevron-down':'chevron-right');
      document.getElementById('project-files').hidden=!expanded;
      document.getElementById('project-entry-controls').classList.remove('hidden');
      document.getElementById('project-explorer').classList.toggle('project-collapsed',!!this.projectDir&&!expanded);
      this.updateProjectSplitterVisibility();
    },

    updateProjectSplitterVisibility() {
      const project=document.getElementById('project-explorer');
      const separator=document.getElementById('project-resizer');
      if(!project||!separator)return;
      this.projectSplitter?.cancel();
      separator.hidden=!!this.studio||project.classList.contains('hidden')||project.classList.contains('project-collapsed');
      if(!separator.hidden)this.projectSplitter?.layout();
    },

    isProjectFile(p) {
      if(this.projectSession?.descriptor)return this.projectSession.contains(p);
      if (!this.projectDir || typeof p !== 'string') return false;
      const root = this.projectDir.replace(/[\\/]+$/, '').toLowerCase();
      const file = p.toLowerCase();
      return file.startsWith(root + '\\') || file.startsWith(root + '/');
    },

    async closeProject() {
      if (!this.projectDir) { this.projectSession?.reset(); return; }
      // Take the membership snapshot before clearing projectDir: after closure the remaining
      // documents are no longer classified as project files. Confirm every dirty project
      // document first, so cancelling one confirmation leaves the project and all its tabs intact.
      const closingProjectDir = this.projectDir;
      const projectFiles = [...this.openFiles.keys()].filter((file) => this.isProjectFile(file));
      const approved = new Map();
      for (const file of projectFiles) {
        const entry = this.openFiles.get(file);
        if (!await this.prepareClose(file)) return;
        if (entry) approved.set(entry, entry.model.getValue());
      }
      if (this.projectDir !== closingProjectDir || [...approved].some(([entry, text]) => this.openFiles.get(entry.path) !== entry || entry.model.getValue() !== text)) return;
      this.projectDir = null;
      this.projectSession?.reset();
      this.projectFiles.reset();
      this.saveSettings({ lastProjectDir: null, lastProjectFile:null });
      const title = document.getElementById('project-title');
      title.setAttribute('data-i18n', 'project.open');
      title.textContent = I18N.t('project.open');
      title.classList.add('project-open');
      document.getElementById('project-files').innerHTML = '';
      // A project owns its open documents. Closing it releases their editor models and tabs,
      // while files opened from elsewhere deliberately remain available as independent files.
      for (const entry of approved.keys()) await this.closeFile(entry.path, true);
      // Without a project the distinction does not exist: the section hides itself.
    },

    toggleProjectExplorer() {
      if(this.studio){this.studio.toggleProject();return;}
      const visible = this.settings.sidebarVisible !== false && !document.getElementById('project-explorer').classList.contains('hidden');
      if (!visible) this.setSidebarVisible(true);
      this.setProjectExplorerVisible(!visible);
    },

    setProjectExplorerVisible(visible) {
      if(this.studio){if(visible)this.studio.select('project');else if(this.studio.tab==='project')this.setSidebarVisible(false);return;}
      document.getElementById('project-explorer').classList.toggle('hidden', !visible);
      this.updateProjectSplitterVisibility();
      this.saveSettings({ projectExplorer: visible });
      UIControls.setPressed(document.getElementById('tb-toggle-project'), visible && this.settings.sidebarVisible !== false);
      const check = document.querySelector('.menu-check[data-check="projectExplorer"]');
      UIControls.setMenuChecked(check, visible);
      setTimeout(() => this.editor?.layout(), 0);
    },

    async refreshProjectFiles() {
      if (!this.projectDir) return;
      if(this.projectSession?.descriptor)return this.projectSession.reload();
      const root=this.projectDir,request=this.projectSession?.sequence;
      const files = await API.listProjectFiles(root);
      if(this.projectDir!==root||this.projectSession?.sequence!==request)return;
      this.renderProjectFiles(files);
    }
  };
})(window);
