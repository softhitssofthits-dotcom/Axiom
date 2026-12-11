// IPC accepts a closed set of options; the template path is never supplied by the renderer.
const path = require('node:path');
const runnerNames = Object.freeze({standard:'axiom-runner.exe',compressed:'axiom-runner-compressed.exe'});
const allowed = new Set(['runner','applicationMode','embedResources','name','company','version','iconPath']);

function validateStandaloneOptions(value, hasProject) {
  if (value === undefined) value = {};
  if (!value || typeof value !== 'object' || Array.isArray(value) || Object.keys(value).some(key=>!allowed.has(key)))
    throw new Error('Недопустимые параметры экспорта EXE.');
  const runner = value.runner === undefined ? 'standard' : value.runner;
  const applicationMode = value.applicationMode === undefined ? 'console' : value.applicationMode;
  const embedResources = value.embedResources === undefined ? false : value.embedResources;
  if (typeof runner !== 'string' || !Object.hasOwn(runnerNames, runner) ||
      !['auto','console','gui'].includes(applicationMode) || typeof embedResources !== 'boolean')
    throw new Error('Неизвестный режим экспорта EXE.');
  if (embedResources && !hasProject) throw new Error('Для встраивания ресурсов нужен проект .axproj.');
  const optionalText = key => {
    const text = value[key];
    if (text == null) return null;
    if (typeof text !== 'string' || text.length > 256 || /[\u0000-\u001f\u007f-\u009f]/.test(text))
      throw new Error('Метаданные EXE: не более 256 символов без управляющих символов.');
    return text;
  };
  const name = optionalText('name'), company = optionalText('company'), version = optionalText('version');
  if (version !== null && (!/^\d{1,5}(\.\d{1,5}){3}$/.test(version) || version.split('.').some(part=>Number(part)>65535)))
    throw new Error('Версия EXE должна содержать четыре числа от 0 до 65535.');
  const iconPath = value.iconPath ?? null;
  if (iconPath !== null && (typeof iconPath !== 'string' || iconPath.includes('\0') ||
      !path.isAbsolute(iconPath) || path.extname(iconPath).toLowerCase() !== '.ico'))
    throw new Error('Ожидался полный путь файла .ico.');
  return {runner, applicationMode, embedResources, name, company, version, iconPath};
}

module.exports = { validateStandaloneOptions, runnerNames };
