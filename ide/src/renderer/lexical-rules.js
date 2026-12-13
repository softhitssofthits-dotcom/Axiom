// Common lexical boundaries for Monaco and the HTML manual. The C# Lexer
// remains the authority for language semantics and diagnostics.
(function(root) {
  'use strict';
  const numeric = [
    [/&H[0-9a-fA-F]+(?![a-zA-Z0-9_])/, 'number.hex'],
    [/&B[01]+(?![a-zA-Z0-9_])/, 'number.binary'],
    [/&[HB][a-zA-Z0-9_]*/, 'invalid'],
    [/\d+\.\d+/, 'number'],
    [/\d+/, 'number'],
  ];
  const operators = [
    [/=>|<>|<=|>=|<<|>>|:=|=|<|>/, 'operator'],
    [/\+|-|\*|\/|\\|\^|&/, 'operator'],
  ];
  const identifier = /[a-zA-Z_][a-zA-Z0-9_]*/;
  const rem = /REM(?=\s|$)[^\r\n]*/;
  const invalid = /[#%$@]/;
  const prefix = pattern => new RegExp('^(?:' + pattern.source + ')', 'i');
  const matchers = rules => rules.map(([pattern, type]) => [prefix(pattern), type]);
  const numbers = matchers(numeric), ops = matchers(operators);
  function matchFirst(rules, text) {
    for (const [pattern, type] of rules) {
      const match = pattern.exec(text);
      if (match) return {text:match[0], type};
    }
    return null;
  }

  // Both adapters use the same ordered transitions. At an incomplete line the
  // editor recovers to root; this is a display policy, not a parser diagnostic.
  const newline = [/\r\n|\r|\n/, 'white', 'reset'];
  const commentRules = [[/'[^\r\n]*/, 'comment'], [rem, 'comment']];
  const stringStart = [
    [/(\$)(")/, 'interpolatedOpen', 'push:interpolatedString'],
    [/"/, 'string.quote', 'push:string'],
  ];
  const stringRules = [
    newline,
    [/""/, 'string.escape'],
    [/"/, 'string.quote', 'pop'],
    [/[^"\r\n]+/, 'string'],
  ];
  const states = {
    root: [newline, ...commentRules, [/@"/, 'string.quote', 'push:multilineString'], ...stringStart],
    string: stringRules,
    multilineString: [[/\r\n|\r|\n/, 'string'], ...stringRules.slice(1)],
    interpolatedString: [
      newline,
      [/\{\{|\}\}/, 'string.escape'],
      [/""/, 'string.escape'],
      [/\{/, 'delimiter.interpolation', 'push:interpolation'],
      [/"/, 'string.quote', 'pop'],
      [/[^"{}\r\n]+/, 'string'],
      [/\}/, 'string'],
    ],
    interpolation: [
      newline, ...commentRules, [/@"/, 'string.quote', 'push:string'], ...stringStart,
      [/\}/, 'delimiter.interpolation', 'pop'],
      [/:(?!=)/, 'formatColon', 'switch:interpolationFormat'],
    ],
    interpolationFormat: [
      newline,
      [/\}/, 'delimiter.interpolation', 'pop'],
      [/"/, 'string.quote', 'rematchPop'],
      [/[^}"\r\n]+/, 'string'],
    ],
  };
  const compiledStates = Object.fromEntries(Object.entries(states).map(([name, rules]) =>
    [name, rules.map(([pattern, type, transition])=>[new RegExp(pattern.source, 'iy'), type, transition, pattern === rem])]));
  function walkStrings(source, emit, readCode) {
    const stack = ['root'];
    let position = 0;
    while (position < source.length) {
      const state = stack[stack.length - 1];
      let matched = false;
      for (const [pattern, type, transition, isRem] of compiledStates[state]) {
        // REM must start an identifier token, even in the character-wise mask.
        if (isRem && position > 0 && /[A-Za-z0-9_]/.test(source[position-1])) continue;
        pattern.lastIndex = position;
        const match = pattern.exec(source);
        if (!match) continue;
        matched = true;
        if (transition === 'rematchPop') { stack.pop(); break; }
        const end = position + match[0].length;
        if (type === 'interpolatedOpen') {
          emit(position, position+1, 'delimiter.interpolation');
          emit(position+1, end, 'string.quote');
        } else emit(position, end, type, state, transition);
        position = end;
        if (transition === 'reset') stack.length = 1;
        else if (transition === 'pop') stack.pop();
        else if (transition?.startsWith('push:')) stack.push(transition.slice(5));
        else if (transition?.startsWith('switch:')) stack[stack.length-1] = transition.slice(7);
        break;
      }
      if (!matched) {
        const length = readCode(source, position, state);
        if (!Number.isInteger(length) || length < 1 || position+length > source.length)
          throw new Error('Invalid code token length');
        position += length;
      }
    }
  }

  function monarchStringStates(codeTokens) {
    const result = {};
    for (const [name,rules] of Object.entries(states)) {
      result[name] = rules.map(([pattern,kind,transition])=>{
        if (kind === 'interpolatedOpen') return [pattern, ['delimiter.interpolation',
          {token:'string.quote', bracket:'@open', next:'@interpolatedString'}]];
        if (transition === 'rematchPop') return [pattern,{token:'@rematch',next:'@pop'}];
        const token = kind === 'formatColon' ? 'delimiter' : kind;
        if (!transition) return [pattern,token];
        const action = {token};
        if (transition === 'reset') action.next = '@popall';
        else if (transition === 'pop') action.next = '@pop';
        else if (transition.startsWith('push:')) action.next = '@'+transition.slice(5);
        else if (transition.startsWith('switch:')) action.switchTo = '@'+transition.slice(7);
        if (kind === 'string.quote' || kind === 'delimiter.interpolation')
          action.bracket = transition === 'pop' ? '@close' : '@open';
        return [pattern,action];
      });
      if (name === 'root' || name === 'interpolation') result[name].push(...codeTokens, [/[ \t]+/,'white']);
    }
    return result;
  }

  function isDataInstruction(source, position, word) {
    if (!/^(DATA|READ|RESTORE)$/i.test(word)) return false;
    const before = source.slice(Math.max(source.lastIndexOf('\n', position - 1), source.lastIndexOf('\r', position - 1)) + 1, position);
    return /^(?:[ \t]*|[ \t]*IF\b[^\r\n]*\b(?:THEN|ELSE)[ \t]*)$/i.test(before) && !/^[ \t]*[=(.\[]/.test(source.slice(position + word.length));
  }

  const api = {
    isDataInstruction,
    numeric, operators, identifier, rem, invalid, prefix, walkStrings, monarchStringStates,
    matchNumber:text=>matchFirst(numbers,text),
    matchOperator:text=>matchFirst(ops,text),
  };
  if (typeof module === 'object' && module.exports) module.exports = api;
  root.AxiomLexicalRules = api;
})(typeof window === 'undefined' ? globalThis : window);
