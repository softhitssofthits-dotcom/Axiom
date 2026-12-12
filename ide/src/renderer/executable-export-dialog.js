(function(root) {
  function choose(project) {
    return new Promise(resolve => {
      const t = key => I18N.t('exe.' + key);
      const dialog = document.createElement('dialog');
      dialog.id = 'executable-export-dialog';
      dialog.className = 'project-properties executable-export-dialog';
      const form = document.createElement('form');
      form.method = 'dialog';
      dialog.append(form);
      const heading = document.createElement('h2');
      heading.id = 'exe-export-title';
      heading.textContent = t('title');
      form.append(heading);
      dialog.setAttribute('aria-labelledby', heading.id);

      const field = (key, control) => {
        const label = document.createElement('label');
        label.textContent = t(key);
        control.id = 'exe-export-' + key;
        label.htmlFor = control.id;
        label.append(control);
        form.append(label);
        return control;
      };
      function select(key, options) {
        const element = field(key, document.createElement('select'));
        for (const value of options) {
          const option = document.createElement('option');
          option.value = value;
          option.textContent = t(key + '.' + value);
          element.append(option);
        }
        return element;
      }
      const mode = select('mode', ['auto','console','gui']);
      const runner = select('runner', ['standard','compressed']);
      const hint = document.createElement('p');
      hint.className = 'exe-export-hint';
      hint.textContent = t('runnerHint');
      form.append(hint);
      const embedLabel = document.createElement('label');
      embedLabel.className = 'exe-export-check';
      const embed = document.createElement('input');
      embed.type = 'checkbox';
      embed.id = 'exe-export-embed';
      root.UIControls.setEnabled(embed, !!project?.assetFiles?.length);
      embedLabel.append(embed, document.createTextNode(t('embed')));
      form.append(embedLabel);
      const resources = document.createElement('p');
      resources.className = 'exe-export-hint';
      resources.textContent = project
        ? I18N.t('exe.resourceCount', project.assetFiles?.length || 0)
        : t('resourcesProject');
      form.append(resources);
      const name = field('name', document.createElement('input'));
      const company = field('company', document.createElement('input'));
      const version = field('version', document.createElement('input'));
      name.maxLength = company.maxLength = 256;
      name.placeholder = t('nameDefault');
      version.placeholder = t('nameDefault');
      version.maxLength = 23;
      version.pattern = '[0-9]{1,5}(\\.[0-9]{1,5}){3}';
      const metadataHint = document.createElement('p');
      metadataHint.className = 'exe-export-hint';
      metadataHint.textContent = t('metadataHint');
      form.append(metadataHint);
      const icon = field('icon', document.createElement('input'));
      icon.readOnly = true;
      icon.placeholder = t('iconDefault');
      const iconActions = document.createElement('div');
      iconActions.className = 'exe-export-icon-actions';
      form.append(iconActions);
      const browse = document.createElement('button');
      browse.type = 'button';
      browse.textContent = t('browse');
      browse.id = 'exe-export-browse';
      const clear = document.createElement('button');
      clear.type = 'button';
      clear.textContent = t('clear');
      clear.id = 'exe-export-clear';
      iconActions.append(browse, clear);
      const error = document.createElement('p');
      error.className = 'project-entry-error';
      error.setAttribute('role','alert');
      form.append(error);
      const actions = document.createElement('div');
      actions.className = 'project-properties-actions';
      const cancel = document.createElement('button');
      cancel.type = 'button';
      cancel.textContent = I18N.t('project.cancel');
      cancel.id = 'exe-export-cancel';
      const submit = document.createElement('button');
      submit.type = 'submit';
      submit.textContent = t('export');
      actions.append(cancel, submit);
      form.append(actions);

      let result = null;
      let browsing = false;
      cancel.onclick = () => dialog.close();
      clear.onclick = () => { icon.value = ''; };
      browse.onclick = async () => {
        browsing = true;
        root.UIControls.setEnabled(browse, false); root.UIControls.setEnabled(submit, false);
        error.textContent = '';
        try {
          const response = await root.axiom.selectExecutableIcon();
          if (!response.ok) throw new Error(response.error?.message || t('invalidIcon'));
          if (response.payload && dialog.isConnected) icon.value = response.payload;
        } catch (problem) {
          if (dialog.isConnected) error.textContent = problem.message;
        } finally {
          browsing = false;
          root.UIControls.setEnabled(browse, true); root.UIControls.setEnabled(submit, true);
        }
      };
      form.onsubmit = event => {
        event.preventDefault();
        if (browsing) return;
        error.textContent = '';
        if (version.value && (!/^\d{1,5}(\.\d{1,5}){3}$/.test(version.value) || version.value.split('.').some(p=>Number(p)>65535))) {
          error.textContent = t('invalidVersion');
          version.focus();
          return;
        }
        if ([name.value, company.value].some(value=>/[\u0000-\u001f\u007f-\u009f]/.test(value))) {
          error.textContent = t('invalidText');
          return;
        }
        result = {runner:runner.value, applicationMode:mode.value, embedResources:!embed.disabled && embed.checked,
          name:name.value || null, company:company.value || null, version:version.value || null, iconPath:icon.value || null};
        dialog.close();
      };
      dialog.onclose = () => { dialog.remove(); resolve(result); };
      document.body.append(dialog);
      dialog.showModal();
      mode.focus();
    });
  }
  root.ExecutableExportDialog = { choose };
})(window);
