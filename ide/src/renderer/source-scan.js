// Axiom IDE — лёгкий разбор строк Axiom: маска кода и форма объявлений.
// Единственная реализация грамматики объявлений для lang-features.js (структура
// документа, дополнение, подписи, наведение) и semantic-colors.js (предварительная
// раскраска). Подключается раньше обоих; сборка руководства встраивает этот файл
// в начало своей копии semantic-colors.js.
(function (root, factory) {
  const lexical = root.AxiomLexicalRules || (typeof module === 'object' && module.exports ? require('./lexical-rules.js') : undefined);
  const api = factory(lexical);
  if (typeof module === 'object' && module.exports) module.exports = api;
  root.AxiomSourceScan = api;
})(typeof window === 'undefined' ? globalThis : window, function (lexical) {
  'use strict';
  if (!lexical) throw new Error('lexical-rules.js must be loaded before source-scan.js');


  // Strips trailing comments ('... and REM ...) and line continuations are not a thing in
  // Axiom, so a purely line-based scan is enough for the outline and completion locals.
  function codeOf(line) {
    const { commentStart } = lexicalCode(line);
    return line.slice(0, commentStart);
  }

  // Preserve offsets while hiding literal text, comments and interpolation formats.
  function lexicalCode(line) {
    // No quotes or comment introducers: the code is already its own mask.
    if (!/["']|REM(?=\s|$)/i.test(line)) return {mask:line,commentStart:line.length};
    const mask = line.split('');
    const nextSpecial = /["'$@\r\n}:]|REM(?=\s|$)/ig;
    let commentStart = line.length;
    lexical.walkStrings(line, (start,end,type)=>{
      if (type === 'comment') commentStart = Math.min(commentStart,start);
      if (type === 'comment' || type === 'formatColon' || type.startsWith('string'))
        mask.fill(' ',start,end);
    }, (source,position) => {
      // Only a state-changing character can alter the mask; skip code runs.
      nextSpecial.lastIndex = position+1;
      const next = nextSpecial.exec(source);
      return (next ? next.index : source.length)-position;
    });
    return { mask: mask.join(''), commentStart };
  }

  // Protect physical-line consumers from declarations and comments inside a
  // multiline string. Preserve offsets and EOLs, and keep ordinary code intact.
  function maskMultiline(source) {
    if (!source.includes('@"')) return source;
    const parts = source.split('');
    lexical.walkStrings(source, (start, end, type, state, transition) => {
      if (state !== 'multilineString' && transition !== 'push:multilineString') return;
      for (let i = start; i < end; i++) {
        if (parts[i] !== '\r' && parts[i] !== '\n') parts[i] = ' ';
      }
    }, () => 1);
    return parts.join('');
  }

  function closingDelimiter(text, start) {
    const stack = [], pairs = {')': '(', ']': '['};
    const code = lexicalCode(text).mask;
    for (let i = start; i < code.length; i++) {
      const ch = code[i];
      if (ch === '(' || ch === '[') stack.push(ch);
      else if (ch === ')' || ch === ']') {
        if (stack.pop() !== pairs[ch]) return -1;
        if (!stack.length) return i;
      }
    }
    return -1;
  }

  function splitTopLevel(text, separator = ',') {
    const parts = [], code = lexicalCode(text).mask;
    let depth = 0, start = 0;
    for (let i = 0; i < code.length; i++) {
      if ('([{'.includes(code[i])) depth++;
      else if (')]}'.includes(code[i])) depth--;
      else if (code[i] === separator && depth === 0) { parts.push(text.slice(start, i)); start = i + 1; }
    }
    parts.push(text.slice(start));
    return parts;
  }

  // Суффикс массива в тексте типа: INTEGER[,] → {elementType, rank, square}.
  // Массивный результат функции сам массивом не является.
  function arraySuffix(type) {
    if (typeof type !== 'string' || /^FUNCTION\b/i.test(type)) return null;
    const match = type.trim().match(/^(.*?)\s*(?:\[([\s,]*)\]|\(([\s,]*)\))$/);
    if (!match) return null;
    return {elementType: match[1].trim(), rank: ((match[2] ?? match[3]).match(/,/g) || []).length + 1, square: match[2] !== undefined};
  }

  // Элемент и ранг массива; пустой элемент (тип из одной пары скобок) не является типом.
  function arrayType(type) {
    const suffix = arraySuffix(type);
    return suffix && suffix.elementType ? {elementType: suffix.elementType, rank: suffix.rank} : null;
  }

  // Начало объявления: необязательный BYREF/BYVAL, имя и текст после имени.
  function head(text) {
    const match = text.trim().match(/^(?:(?:BYREF|BYVAL)\s+)?([A-Za-z_]\w*)\b/i);
    return match ? {name: match[1], rest: text.trim().slice(match[0].length).trim()} : null;
  }

  // Скобка массива сразу после имени, даже незакрытая: раскраске важна форма
  // объявления, а ранг незакрытого массива неизвестен.
  function nameBracket(text) {
    const ch = head(text)?.rest[0];
    return ch === '[' || ch === '(' ? ch : null;
  }

  // Эти средства читают только форму объявления, не выводят тип начального выражения.
  function declaration(text) {
    const start = head(text);
    if (!start) return null;
    const label = text.trim();
    let rest = start.rest, arrayRank = 0, suffix = '';
    if (rest[0] === '[' || rest[0] === '(') {
      const end = closingDelimiter(rest, 0);
      if (end < 0) return {name: start.name, type: null, arrayRank: 0, label};
      arrayRank = splitTopLevel(rest.slice(1, end)).length;
      suffix = rest[0] + ','.repeat(arrayRank - 1) + rest[end];
      rest = rest.slice(end + 1).trim();
    }
    const typeText = /^AS\s+/i.test(rest) ? splitTopLevel(rest.replace(/^AS\s+/i, ''), '=')[0].trim() : null;
    const type = typeText ? typeText.replace(/\s*\[([\s,]*)\]\s*$/, (_, rank) => '[' + rank.replace(/\s/g, '') + ']')
      .replace(/\s*\(([\s,]*)\)\s*$/, (_, rank) => '(' + rank.replace(/\s/g, '') + ')') + suffix : null;
    const typeSuffix = arraySuffix(type);
    const typeRank = typeSuffix ? typeSuffix.rank : 0;
    return {name: start.name, type, arrayRank: arrayRank || typeRank,
      squareArray: suffix.startsWith('[') || (!suffix && typeSuffix?.square === true),
      arraySuffix: suffix,
      label, initializer: splitTopLevel(rest, '=')[1]?.trim() || null};
  }

  // DIM и параметры используют общую часть AS после группы имён.
  // DIM допускает ещё общий инициализатор; параметр — нет. Не переносим
  // тип через завершённую группу и не выдумываем его для незакрытых скобок.
  function declarationGroups(text, variables) {
    const items = [], pending = [];
    for (const segment of splitTopLevel(String(text || ''))) {
      const label = segment.trim();
      if (!label) continue;
      const item = declaration(label);
      if (!item) {
        pending.length = 0;
        if (!variables) items.push({name: label, type: '', label});
        continue;
      }
      items.push(item);
      if (item.arraySuffix === undefined) { pending.length = 0; continue; }
      const hasInitializer = splitTopLevel(label, '=').length > 1;
      if (!item.type && !hasInitializer) { pending.push(item); continue; }
      const sharedType = item.type && (item.arraySuffix
        ? item.type.slice(0, -item.arraySuffix.length) : item.type);
      for (const earlier of pending.splice(0)) {
        if (sharedType) {
          earlier.type = sharedType + earlier.arraySuffix;
          const suffix = arraySuffix(earlier.type);
          earlier.arrayRank = earlier.arrayRank || suffix?.rank || 0;
          earlier.squareArray = earlier.squareArray || (!earlier.arraySuffix && suffix?.square === true);
        }
        if (hasInitializer) earlier.initializer = item.initializer;
      }
    }
    return items;
  }

  function parseParams(text) { return declarationGroups(text, false); }
  function parseVariables(text) { return declarationGroups(text, true); }

  // Тип кортежа сохраняет порядок и общий AS у группы имён.
  function tupleFields(type) {
    if (typeof type !== 'string') return null;
    type = type.trim();
    if (type[0] !== '(' || closingDelimiter(type, 0) !== type.length - 1) return null;
    const parts = splitTopLevel(type.slice(1, -1)).map(p => p.trim());
    if (parts.length < 2 || parts.some(p => !p)) return null;
    const named = parts.some(p => /^[A-Za-z_]\w*\s+AS\s+/i.test(p));
    const fields = [], pending = [];
    for (const part of parts) {
      const match = /^([A-Za-z_]\w*)\s+AS\s+(.+)$/i.exec(part);
      if (named && match) {
        pending.push(match[1]);
        for (const name of pending.splice(0)) fields.push({name, type: match[2].trim()});
      } else if (named && /^[A-Za-z_]\w*$/.test(part)) pending.push(part);
      else if (!named) fields.push({name: 'Item' + (fields.length + 1), type: part});
      else return null;
    }
    if (pending.length || fields.length < 2) return null;
    if (named) for (const [index, field] of [...fields].entries())
      fields.push({name: 'Item' + (index + 1), type: field.type});
    return fields;
  }

  // Строка без внешних пробелов и одного начального PUBLIC/PRIVATE.
  function withoutModifier(line) {
    return line.trim().replace(/^(?:PUBLIC|PRIVATE)\s+/i, '');
  }

  // Строка объявления: подпрограмма, TYPE или DIM/CONST после необязательного
  // PUBLIC/PRIVATE. Какую строку передать, решает потребитель: без комментария
  // (codeOf) или с замаскированными строками и комментариями.
  function declarationLine(line) {
    const code = withoutModifier(line);
    let m;
    if ((m = code.match(/^(SUB|FUNCTION)\s+([A-Za-z_]\w*)\s*\(/i))) {
      const open = m[0].length - 1, close = closingDelimiter(code, open);
      return {routine: {kind: m[1].toUpperCase(), name: m[2],
        paramText: close < 0 ? null : code.slice(open + 1, close).trim(),
        result: close < 0 ? null : code.slice(close + 1).trim().match(/^AS\s+(.+)$/i)?.[1] || null}};
    }
    if ((m = code.match(/^TYPE\s+([A-Za-z_]\w*)/i))) return {type: m[1]};
    if ((m = code.match(/^(DIM|CONST)\s+(.+)$/i))) return {variable: {kind: m[1].toUpperCase(), text: m[2]}};
    return null;
  }


  // Общие лексические границы подпрограмм и блоков. Это терпимый
  // предварительный анализ, а не проверка допустимости исходника.
  function routineScopes(lines) {
    const root = {kind: 'ROOT', name: '', lineNo: 0, parent: null};
    const at = [];
    let frame = root;
    const enter = (kind, name, lineNo, implicit = null) => {
      frame = {kind, name, lineNo, endLineNo: null, parent: frame, implicit};
    };
    const close = (kind, lineNo) => {
      if (frame.kind !== kind) return false;
      frame.endLineNo = lineNo;
      frame = frame.parent;
      return true;
    };
    for (const [index, raw] of lines.entries()) {
      const lineNo = index + 1, code = withoutModifier(raw);
      const start = /^(SUB|FUNCTION|TYPE)\s+([A-Za-z_]\w*)/i.exec(code);
      const end = /^END\s+(SUB|FUNCTION|TYPE|IF|WHILE|TRY|SELECT)\b/i.exec(code);
      if (start) enter(start[1].toUpperCase(), start[2], lineNo);
      else if (/^IF\b.*\bTHEN\s*$/i.test(code)) enter('IF', '', lineNo);
      else if (/^(ELSEIF\b.*\bTHEN\s*$|ELSE\s*$)/i.test(code)) {
        if (close('IF', lineNo - 1)) enter('IF', '', lineNo);
      } else if (/^WHILE\b/i.test(code)) enter('WHILE', '', lineNo);
      else if (/^DO(?:\s+(?:WHILE|UNTIL)\b.*)?\s*$/i.test(code)) enter('DO', '', lineNo);
      else if (/^FOR\b/i.test(code)) {
        const name = /^FOR\s+(?:EACH\s+(?:BYREF\s+|BYVAL\s+)?)?([A-Za-z_]\w*)(?:\s+IN\b|\s*=)/i.exec(code)?.[1];
        enter('FOR', '', lineNo, name ? {name, type:null} : null);
      } else if (/^TRY\s*$/i.test(code)) enter('TRY', '', lineNo);
      else if (/^(CATCH\b|FINALLY\s*$)/i.test(code)) {
        if (close('TRY', lineNo - 1)) {
          const name = /^CATCH\s+([A-Za-z_]\w*)/i.exec(code)?.[1];
          enter('TRY', '', lineNo, name ? {name,type:"ERROR",readonly:true} : null);
        }
      } else if (/^SELECT\s+CASE\b/i.test(code)) enter('SELECT', '', lineNo);
      else if (/^CASE\b/i.test(code)) {
        close('CASE', lineNo - 1);
        if (frame.kind === 'SELECT') enter('CASE', '', lineNo);
      }
      at.push(frame);
      if (end) {
        const kind = end[1].toUpperCase();
        if (kind === 'SELECT') close('CASE', lineNo);
        close(kind, lineNo);
      } else if (/^NEXT\b/i.test(code)) close('FOR', lineNo);
      else if (/^LOOP\b/i.test(code)) close('DO', lineNo);
    }
    return {root, at};
  }

  // Binder связывает глобальные операторы до тел подпрограмм. Вложенное
  // тело видит переменные родителя, объявленные до входа в это тело; имена
  // соседней подпрограммы не входят в цепочку. TYPE не является замыканием.
  function scopeChain(frame, lineNo) {
    const chain = [];
    let before = lineNo, inRoutine = false;
    for (let current = frame; current; current = current.parent) {
      if (current.kind === 'TYPE') continue;
      if (current.kind === 'SUB' || current.kind === 'FUNCTION') inRoutine = true;
      chain.push({frame: current, before: current.kind === 'ROOT' && inRoutine ? Infinity : before});
      before = current.lineNo;
    }
    return chain;
  }
  return { routineScopes, scopeChain, codeOf, lexicalCode, maskMultiline, closingDelimiter, splitTopLevel, arrayType, declaration, nameBracket, withoutModifier, parseParams, parseVariables, tupleFields, declarationLine };
});
