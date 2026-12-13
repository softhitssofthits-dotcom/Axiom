// Внутренний модуль Electron IDE; состояние принадлежит экземпляру AxiomIDE.
(function (window) {
  'use strict';
  const FALLBACK_DICTS = window.AxiomFallbackDictionary;
  const lexical = window.AxiomLexicalRules;

  function dictList(value, fallback) {
    return Array.isArray(value) && value.length > 0 && value.every((x) => typeof x === 'string') ? value.slice() : fallback;
  }

  function setupLanguage() {
    const monaco = this.monaco;
    monaco.languages.register({ id: 'axiom' });

    const meta = this.langMeta;
    const keywords = dictList(meta && meta.keywords, FALLBACK_DICTS.keywords);
    const typeKeywords = dictList(meta && meta.typeNames, FALLBACK_DICTS.typeNames);
    const builtins = dictList(
      meta && Array.isArray(meta.builtins) ? meta.builtins.map((b) => (b && typeof b.name === 'string' ? b.name : null)).filter(Boolean) : null,
      FALLBACK_DICTS.builtins
    );

    const codeTokens = [
      [/^([ \t]*)(DATA|READ|RESTORE)\b(?![ \t]*[=(.\[])/, ['white','keyword']],
      ...lexical.numeric,
      ...lexical.operators,
      [/[()[\]]/, '@brackets'],
      // После точки стоит имя члена: совпадение с именем самостоятельной
      // встроенной функции не меняет его категорию (например, Contains).
      [/(\.)(\s*)([a-zA-Z_][a-zA-Z0-9_]*)/, ['delimiter', 'white', 'identifier']],
      [/[,;:.]/, 'delimiter'],
      [lexical.invalid, 'invalid'],
      [/[^\x00-\x7F\s]+/, 'invalid'],
      [lexical.identifier, {
        cases: {
          '@keywords': 'keyword',
          '@typeKeywords': 'type',
          '@builtins': 'support.function',
          '@default': 'identifier',
        },
      }],
    ];

    // BASIC: case-insensitive; ' and REM comments; "..." with "" escapes; $"..." with
    // {expression} holes; &H and &B integer literals; decimal numbers.
    const languageDefinition = {
      ignoreCase: true,
      defaultToken: '',
      keywords,
      typeKeywords,
      builtins,
      includeLF: true,
      tokenizer: lexical.monarchStringStates(codeTokens),
    };
    // Один разбор языка, два контекста оформления: редактор и справочные фрагменты.
    monaco.languages.register({ id: 'axiom-reference' });
    monaco.languages.setMonarchTokensProvider('axiom-reference', { ...languageDefinition, tokenPostfix: '.axiom-reference' });
    monaco.languages.setMonarchTokensProvider('axiom', languageDefinition);

    monaco.languages.registerDocumentSemanticTokensProvider('axiom', {
      getLegend: () => window.AxiomSemanticColors.legend,
      provideDocumentSemanticTokens: async (model, lastResultId, cancellation) => {
        const version = model.getVersionId(), source = model.getValue();
        const symbols = await window.LangFeatures?.getSemanticHovers?.(model);
        if (model.isDisposed() || model.getVersionId() !== version || cancellation?.isCancellationRequested) return null;
        return window.AxiomSemanticColors.classify(source, monaco.editor.tokenize(source, 'axiom'), symbols || []);
      },
      releaseDocumentSemanticTokens() {},
    });

    // Вызовы/группировка и массивы имеют собственные пары для сопоставления и раскраски.
    monaco.languages.setLanguageConfiguration('axiom', {
      comments: { lineComment: "'" },
      brackets: [['(', ')'], ['[', ']']],
      colorizedBracketPairs: [['(', ')'], ['[', ']']],
      folding: { markers: { start: /^\s*'\s*#region\s+\S.*$/i, end: /^\s*'\s*#endregion\s*$/i } },
      indentationRules: {
        increaseIndentPattern: /^\s*(?:(?:If|ElseIf)\b.*\bThen|Else|For\b.*|While\b.*|Do(?:\s+(?:While|Until)\b.*)?|(?:Sub|Function|Type)\b.*|Select\s+Case\b.*|Case\b.*|Try|Catch\b.*|Finally)\s*(?:'.*)?$/i,
        decreaseIndentPattern: /^\s*(?:End\s+(?:If|While|Sub|Function|Type|Select|Try)\b|Next\b|Loop\b|Else(?:If)?\b|Case\b|Catch\b|Finally\b)/i,
      },
      autoClosingPairs: [
        { open: '(', close: ')' },
        { open: '[', close: ']' },
        { open: '"', close: '"' },
      ],
      surroundingPairs: [
        { open: '(', close: ')' },
        { open: '[', close: ']' },
        { open: '"', close: '"' },
      ],
    });

    // Themes are generated from the shared registry (themes.js): one description
    // per theme instead of separate copies in Monaco, xterm and the CSS preview.
    for (const def of window.AxiomThemes.list) {
      monaco.editor.defineTheme('axiom-' + def.id, window.AxiomThemes.monacoTheme(def.id));
    }

    // Completion + signature help + hover — builtins from the language registry
    // (ide.langMeta, loaded from `axiom metadata`), document locals from a light model scan.
    if (window.LangFeatures) LangFeatures.register(monaco, this);
  }
  window.AxiomMonarchGrammar = { setupLanguage, FALLBACK_DICTS };
})(window);
