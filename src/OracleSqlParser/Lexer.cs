using System.Text;

namespace OracleSqlParser;

/// <summary>The category of a <see cref="Token"/>.</summary>
public enum TokenType
{
    /// <summary>A bare word: a keyword or an unquoted identifier. Keywords are recognised by <see cref="Token.Value"/>.</summary>
    Identifier,

    /// <summary>A double-quoted identifier, such as <c>"My Name"</c>.</summary>
    QuotedIdentifier,

    /// <summary>A numeric literal.</summary>
    Number,

    /// <summary>A character literal, including q-quoted and national-character forms.</summary>
    String,

    /// <summary>A bind variable such as <c>:name</c>.</summary>
    Bind,

    /// <summary>A SQL*Plus substitution variable such as <c>&amp;name</c> or <c>&amp;&amp;name</c>.</summary>
    Substitution,

    /// <summary>An optimizer hint, <c>/*+ ... */</c>. Hints are tokens rather than trivia.</summary>
    Hint,

    /// <summary>An operator or punctuation mark, such as <c>(</c>, <c>,</c>, <c>||</c> or <c>;</c>.</summary>
    Operator,

    /// <summary>The end of input. Always the last token; its span is empty.</summary>
    EOF,
}

/// <summary>The category of a <see cref="Trivia"/> piece.</summary>
public enum TriviaKind
{
    /// <summary>Spaces, tabs or line breaks.</summary>
    Whitespace,

    /// <summary>A <c>--</c> comment up to the end of the line.</summary>
    LineComment,

    /// <summary>A <c>/* ... */</c> comment.</summary>
    BlockComment,
}

/// <summary>
/// Source text that is not a token: whitespace or a comment. <see cref="Start"/> and <see cref="End"/> are offsets into
/// the source; <see cref="Text"/> is the source substring.
/// </summary>
/// <param name="Kind">Whether the piece is whitespace, a line comment or a block comment.</param>
/// <param name="Text">The source text of the piece.</param>
/// <param name="Start">0-based offset of the first character.</param>
/// <param name="End">0-based offset one past the last character.</param>
public readonly record struct Trivia(TriviaKind Kind, string Text, int Start, int End);

/// <summary>
/// One lexical token. <see cref="Start"/> and <see cref="End"/> are 0-based source offsets (<see cref="End"/> is exclusive),
/// and <see cref="Line"/> and <see cref="Column"/> are 1-based.
/// </summary>
/// <param name="Type">The token category.</param>
/// <param name="Text">The source text of the token, exactly as written.</param>
/// <param name="Start">0-based offset of the first character.</param>
/// <param name="End">0-based offset one past the last character.</param>
/// <param name="Line">1-based line of the first character.</param>
/// <param name="Column">1-based column of the first character, counted in characters.</param>
public readonly record struct Token(TokenType Type, string Text, int Start, int End, int Line, int Column)
{
    /// <summary>Normalized value: unquoted identifiers upper-cased, quotes/escapes stripped.</summary>
    public string Value { get; init; } = Text;

    /// <summary>
    /// Whitespace and comments between the previous token and this one, in source order. Optimizer hints are
    /// tokens, not trivia. Concatenating every token's trivia and <c>source[Start..End]</c> reproduces the source.
    /// </summary>
    public IReadOnlyList<Trivia> LeadingTrivia { get; init; } = [];

    /// <summary>Index of this token in <c>ParseResult.Tokens</c>, or -1 when the token is not part of one.</summary>
    internal int TokenIndex { get; init; } = -1;
}

/// <summary>
/// Tokenizer for Oracle SQL. Comments are skipped except optimizer hints (/*+ ... */).
/// Lexical errors (unterminated string, quoted identifier, comment) are recorded in <see cref="Errors"/> and
/// tokenising continues: an unterminated string or quoted identifier ends at end-of-line (followed by a
/// synthetic ';' so the damaged statement is delimited), an unterminated comment ends at end-of-input.
/// </summary>
internal sealed class Lexer
{
    private readonly string _s;
    private int _i, _line = 1, _lineStart;
    private bool _pendingRest;
    private bool _javaBody;
    private readonly List<string> _words = [];
    private bool _pendingSemi;
    private readonly List<Trivia> _trivia = [];
    // Substitution variables: '&' (or the character set by SQL*Plus "SET DEFINE <char>") starts one while _define is on.
    private bool _define;
    private readonly bool _sqlPlusScript; // ParseOptions.SqlPlusScript: '-' at a line end continues; a blank line can end a statement
    private bool _blankLineEnds;          // SET SQLBLANKLINES OFF (the default in a script) makes a blank line end an unterminated statement
    // SQL*Plus keeps blank lines inside a PL/SQL unit (DECLARE/BEGIN block, CREATE PACKAGE/PROCEDURE/FUNCTION/TRIGGER/TYPE)
    // until its lone '/' line. _headWords holds the first identifiers of the current statement, to recognise those units.
    private bool _plsqlUnit;
    private readonly List<string> _headWords = [];
    private char _prefix = '&';
    private int _setState; // SQL*Plus SET DEFINE detection: 1 = saw SET at line start, 2 = saw SET DEFINE
    private Token _prev; // the previous token returned by Next(), for context-sensitive ':'
    private Token _lineHead; // the first token of the line holding _prev (SQL*Plus commands are recognised by their first word)
    private int _lineHeadLine = -1;

    /// <summary>Lexical errors recorded so far (the lexer recovers and keeps going).</summary>
    public List<ParseError> Errors { get; } = [];

    /// <param name="sql">The text to tokenise.</param>
    /// <param name="substitutionEnabled">False when substitution variables are off from the start (<see cref="ParseOptions.SubstitutionEnabled"/>).</param>
    /// <param name="sqlPlusScript">True to apply the SQL*Plus line rules (<see cref="ParseOptions.SqlPlusScript"/>).</param>
    public Lexer(string sql, bool substitutionEnabled = true, bool sqlPlusScript = false)
    {
        _s = sql;
        _define = substitutionEnabled;
        _sqlPlusScript = sqlPlusScript;
        _blankLineEnds = sqlPlusScript;
    }

    /// <summary>Tokenises the whole input; throws <see cref="ParseException"/> for the first lexical error.</summary>
    public static List<Token> Tokenize(string sql, bool substitutionEnabled = true)
    {
        var lx = new Lexer(sql, substitutionEnabled);
        var list = new List<Token>();
        while (true)
        {
            var t = lx.Next();
            list.Add(t);
            if (lx.Errors.Count > 0) throw new ParseException(lx.Errors[0]);
            if (t.Type == TokenType.EOF) return list;
        }
    }

    private char Cur => _i < _s.Length ? _s[_i] : '\0';
    private char Peek(int n = 1) => _i + n < _s.Length ? _s[_i + n] : '\0';

    private void Error(string msg, int at, int line, int col) =>
        Errors.Add(new ParseError(msg, at, line, col, Math.Max(0, _i - at), ParseErrorCodes.UnterminatedLiteral));

    private void Advance()
    {
        if (_s[_i] == '\n') { _line++; _lineStart = _i + 1; }
        _i++;
    }

    private Token Make(TokenType type, int start, int line, int col, string? value = null)
    {
        var text = _s.Substring(start, _i - start);
        return new Token(type, text, start, _i, line, col) { Value = value ?? text };
    }

    /// <summary>Returns the next token; whitespace and comments skipped before it are attached as its <see cref="Token.LeadingTrivia"/>.</summary>
    public Token Next()
    {
        var t = NextCore();
        ObserveSetDefine(t);
        if (_trivia.Count > 0)
        {
            t = t with { LeadingTrivia = _trivia.ToArray() };
            _trivia.Clear();
        }
        // The first real token of a line is its head. A synthesized ';' (zero width) takes the line of the text after it, so it is skipped here.
        if (t.End > t.Start && t.Line != _lineHeadLine) { _lineHead = t; _lineHeadLine = t.Line; }
        if (_sqlPlusScript) TrackStatement(t);
        _prev = t;
        return t;
    }

    private Token NextCore()
    {
        if (_pendingSemi)
        {
            _pendingSemi = false;
            return new Token(TokenType.Operator, ";", _i, _i, _line, _i - _lineStart + 1);
        }
        if (_javaBody)
        {
            _javaBody = false;
            _words.Clear();
            ScanWhitespace(stopAtNewline: false);
            int js = _i, jl = _line, jc = _i - _lineStart + 1;
            while (_i < _s.Length)
            {
                bool atLineStart = _s.AsSpan(_lineStart, _i - _lineStart).Trim().IsEmpty;
                if (atLineStart && Cur == '/' && (_i + 1 >= _s.Length || _s.AsSpan(_i + 1).TrimStart(' ').StartsWith("\n") || _s.AsSpan(_i + 1).Trim().IsEmpty)) break;
                Advance();
            }
            return Make(TokenType.String, js, jl, jc, _s.Substring(js, _i - js).TrimEnd());
        }
        if (_pendingRest)
        {
            _pendingRest = false;
            ScanWhitespace(stopAtNewline: true);
            if (_i < _s.Length && Cur != '\n')
            {
                int rs = _i, rl = _line, rc = _i - _lineStart + 1;
                while (_i < _s.Length && Cur != '\n') Advance();
                return Make(TokenType.String, rs, rl, rc, _s.Substring(rs, _i - rs).TrimEnd());
            }
        }
        SkipTrivia(out var hint);
        if (_pendingSemi) { _pendingSemi = false; return new Token(TokenType.Operator, ";", _i, _i, _line, _i - _lineStart + 1); }
        // SQL*Plus: a blank line after a statement that has no terminator ends it (the ';' is synthesized here).
        if (_blankLineEnds && !_plsqlUnit && _prev.Text is not null && _prev is not { Type: TokenType.Operator, Text: ";" or "/" } && BlankLineBetween(_prev.End, _i))
            return new Token(TokenType.Operator, ";", _i, _i, _line, _i - _lineStart + 1);
        if (hint is { } h) return h;
        int start = _i, line = _line, col = _i - _lineStart + 1;
        if (_i >= _s.Length) return new Token(TokenType.EOF, "", _i, _i, line, col);
        char c = Cur;

        // SQL*Plus host command: '$ cmd' (Windows) or '! cmd' (Unix) at the start of a command line runs the rest of the line.
        if ((c == '!' && Peek() != '=' || c == '$' && Peek() is ' ' or '\t')
            && _s.AsSpan(_lineStart, _i - _lineStart).Trim().IsEmpty
            && (_prev.Text is null || _prev.Type == TokenType.String || _prev is { Type: TokenType.Operator, Text: ";" or "/" }
                || (_lineHead.Text is not null && SqlParser.SqlPlusCommands.Contains(_lineHead.Value))))
        {
            Advance();
            _pendingRest = true;
            return Make(TokenType.Operator, start, line, col);
        }
        // SQL*Plus '@file' / '@@file' at the start of a line: the rest of the line is the file name, taken verbatim.
        // Read it as one raw string (like PROMPT) so that '/*' or '--' in a path is not lexed as a comment. Only where a
        // command can start: after ';', '/', a raw string, or a SQL*Plus command line. After an SQL line, '@' starts a
        // database link (FROM emp <newline> @remote), which stays SQL.
        if (c == '@' && _s.AsSpan(_lineStart, _i - _lineStart).Trim().IsEmpty
            && (_prev.Text is null || _prev.Type == TokenType.String || _prev is { Type: TokenType.Operator, Text: ";" or "/" }
                || (_lineHead.Text is not null && SqlParser.SqlPlusCommands.Contains(_lineHead.Value))))
        {
            Advance();
            if (Cur == '@') Advance();
            _pendingRest = true;
            return Make(TokenType.Operator, start, line, col);
        }
        // q'[...]' / nq'[...]' alternative quoting, n'...' national strings
        if ((c is 'q' or 'Q') && Peek() == '\'' ) return QuoteString(start, line, col, 1);
        if ((c is 'n' or 'N') && (Peek() is 'q' or 'Q') && Peek(2) == '\'') return QuoteString(start, line, col, 2);
        if ((c is 'n' or 'N') && Peek() == '\'') { Advance(); return PlainString(start, line, col); }

        if (char.IsLetter(c) || c == '_')
        {
            bool lineStart = _s.AsSpan(_lineStart, _i - _lineStart).Trim().IsEmpty;
            while (char.IsLetterOrDigit(Cur) || Cur is '_' or '$' or '#') Advance();
            var text = _s.Substring(start, _i - start);
            var up = text.ToUpperInvariant();
            if (lineStart && up is "REM" or "REMARK" or "PROMPT" && (Cur == '\n' || Cur == '\r' || Cur == ' ' || Cur == '\t' || _i >= _s.Length))
            {
                _pendingRest = true;
            }
            _words.Add(up);
            if (up is "AS" or "IS" && _words.Count > 3 && _words[0] == "CREATE")
            {
                int ji = _words.IndexOf("JAVA");
                if (ji >= 0 && ji + 1 < _words.Count && _words[ji + 1] == "SOURCE" && _words.IndexOf("NAMED") > ji) _javaBody = true;
            }
            return Make(TokenType.Identifier, start, line, col, up);
        }
        if (c == '"')
        {
            Advance();
            var sb = new StringBuilder();
            bool reportedDoubled = false, reportedNul = false;
            // Oracle refuses an empty name (ORA-01741 on 18c, 21c and 23ai). An empty name is refused here, at the closing quote.
            if (Cur == '"' && Peek() != '"') Error("A quoted identifier cannot be empty", start, line, col);
            while (true)
            {
                if (_i >= _s.Length || Cur == '\n')
                {
                    Error("Unterminated quoted identifier", start, line, col);
                    _pendingSemi = true;
                    return Make(TokenType.QuotedIdentifier, start, line, col, sb.ToString().TrimEnd('\r'));
                }
                if (Cur == '"')
                {
                    if (Peek() == '"')
                    {
                        // Oracle has no escape inside a quoted identifier (ORA-25716 on 23ai, ORA-03001 on 18c and 21c), so a
                        // doubled quote is refused. The token still spans the whole name, so parsing carries on, once per name.
                        if (!reportedDoubled) Error("A double quotation mark cannot appear inside a quoted identifier", start, line, col);
                        reportedDoubled = true;
                        sb.Append('"'); Advance(); Advance(); continue;
                    }
                    Advance(); break;
                }
                // Oracle reports a NUL inside the name as a missing closing quote (ORA-01740 on 18c, 21c and 23ai).
                if (Cur == '\0' && !reportedNul)
                {
                    Error("A NUL character cannot appear inside a quoted identifier", start, line, col);
                    reportedNul = true;
                }
                sb.Append(Cur); Advance();
            }
            return Make(TokenType.QuotedIdentifier, start, line, col, sb.ToString());
        }
        if (c == '\'') return PlainString(start, line, col);
        if (char.IsAsciiDigit(c) || (c == '.' && char.IsAsciiDigit(Peek()))) return Number(start, line, col);
        if (c == ':')
        {
            if (Peek() == '=') { Advance(); Advance(); return Make(TokenType.Operator, start, line, col); }
            // 'key':value (JSON_OBJECT) and (expr):value: a colon right after a string, quoted name or ')' is the key/value
            // separator, never the start of a bind. Identifiers are excluded: INTO :x and RETURN :x are real binds.
            if (_prev.Type is TokenType.String or TokenType.QuotedIdentifier || _prev is { Type: TokenType.Operator, Text: ")" })
            {
                Advance();
                return Make(TokenType.Operator, start, line, col);
            }
            Advance();
            if (Cur == '"') { /* :"name" */ Advance(); while (_i < _s.Length && Cur != '"') Advance(); if (_i < _s.Length) Advance(); }
            else while (char.IsLetterOrDigit(Cur) || Cur is '_' or '$' or '#') Advance();
            return Make(TokenType.Bind, start, line, col);
        }

        // PL/SQL conditional compilation: $IF/$THEN/$ELSIF/$ELSE/$END/$ERROR directives, and $$name inquiry directives
        if (c == '$' && Peek() == '$' && (char.IsLetter(Peek(2)) || Peek(2) == '_'))
        {
            Advance(); Advance();
            while (char.IsLetterOrDigit(Cur) || Cur is '_' or '$' or '#') Advance();
            return Make(TokenType.Identifier, start, line, col, _s.Substring(start, _i - start).ToUpperInvariant());
        }
        if (c == '$' && char.IsLetter(Peek()))
        {
            int e = start + 1;
            while (e < _s.Length && char.IsLetterOrDigit(_s[e])) e++;
            var word = _s.Substring(start + 1, e - start - 1).ToUpperInvariant();
            if (word is "IF" or "THEN" or "ELSIF" or "ELSE" or "END" or "ERROR")
            {
                while (_i < e) Advance();
                return Make(TokenType.Identifier, start, line, col, "$" + word);
            }
        }

        // SQL*Plus: a '.' alone on its line ends the statement in the buffer (it is read as a ';' here).
        if (_sqlPlusScript && c == '.' && IsAtLineStart(start) && LineEndsAt(_i + 1))
        {
            Advance();
            return new Token(TokenType.Operator, ";", start, _i, line, col);
        }
        // SQL*Plus line continuation: a '-' that ends its line joins the next line (both the hyphen and the line break go).
        if (c == '-' && _sqlPlusScript && !_plsqlUnit && LineEndsAt(_i + 1))
        {
            Advance();
            return NextCore();
        }

        string[] two = ["||", "**", "<>", "!=", "^=", "~=", "<=", ">=", "=>", "..", "->", "<<", ">>"];
        foreach (var op in two)
            if (c == op[0] && Peek() == op[1]) { Advance(); Advance(); return Make(TokenType.Operator, start, line, col); }
        if (_define && c == _prefix && (char.IsLetterOrDigit(Peek()) || Peek() == _prefix || Peek() == '_'))
        {
            Advance();
            bool persistent = Cur == _prefix;
            if (persistent) Advance();
            int ns = _i;
            while (char.IsLetterOrDigit(Cur) || Cur is '_' or '$' or '#') Advance();
            if (Cur == '.' ) Advance(); // optional terminator
            var nm = _s.Substring(ns, _i - ns).TrimEnd('.');
            return Make(TokenType.Substitution, start, line, col, (persistent ? "&" : "") + nm);
        }
        if ("()[],;.+-*/=<>@%|&!^~?{}$".Contains(c))
        {
            Advance();
            if (c == ';') _words.Clear();
            return Make(TokenType.Operator, start, line, col);
        }
        Advance();
        return Make(TokenType.Operator, start, line, col); // unknown character: let the parser decide (SQL*Plus lines may contain any text)
    }

    /// <summary>
    /// Recognises a SQL*Plus <c>SET DEFINE ON | OFF | &lt;char&gt;</c> (also <c>DEF</c>) that is the first thing on its
    /// line and is followed only by the end of the line or ';'. Later tokens are lexed with the new setting.
    /// </summary>
    private void ObserveSetDefine(Token t)
    {
        switch (_setState)
        {
            case 1 when t.Type == TokenType.Identifier && t.Value is "DEFINE" or "DEF":
                _setState = 2;
                return;
            case 1 when t.Type == TokenType.Identifier && t.Value == "SQLBLANKLINES":
                _setState = 3;
                return;
            case 3:
                _setState = 0;
                if (!IsRestOfLineBlank(t.End)) return;
                if (t.Type == TokenType.Identifier && t.Value == "ON") _blankLineEnds = false;
                else if (t.Type == TokenType.Identifier && t.Value == "OFF") _blankLineEnds = _sqlPlusScript;
                return;
            case 2:
                _setState = 0;
                if (!IsRestOfLineBlank(t.End)) return;
                if (t.Type == TokenType.Identifier && t.Value == "OFF") _define = false;
                else if (t.Type == TokenType.Identifier && t.Value == "ON") { _define = true; _prefix = '&'; }
                else if (t.Type == TokenType.Operator && t.Text.Length == 1 && t.Text != ";") { _define = true; _prefix = t.Text[0]; }
                return;
        }
        _setState = t.Type == TokenType.Identifier && t.Value == "SET" && IsAtLineStart(t.Start) ? 1 : 0;
    }

    private bool IsAtLineStart(int start)
    {
        int i = start;
        while (i > 0 && _s[i - 1] is ' ' or '\t') i--;
        return i == 0 || _s[i - 1] == '\n';
    }

    /// <summary>Notes a returned token for the PL/SQL-unit rule: which statement it starts, and where a unit ends.</summary>
    private void TrackStatement(Token t)
    {
        if (t.Type == TokenType.EOF) return;
        // A SQL*Plus command line has no ';': the next line starts a new statement.
        if (_headWords.Count > 0 && SqlParser.SqlPlusCommands.Contains(_headWords[0]) && t.Line > _prev.Line) EndStatement();
        bool stmtStart = _headWords.Count == 0;
        if (t is { Type: TokenType.Operator, Text: ";" })
        {
            EndStatement();
            return;
        }
        if (t is { Type: TokenType.Operator, Text: "/" } && IsAtLineStart(t.Start) && LineEndsAt(t.End))
        {
            _plsqlUnit = false; // the lone '/' line runs the unit
            EndStatement();
            return;
        }
        if (stmtStart && t is { Type: TokenType.Operator, Text: "<<" }) _plsqlUnit = true; // a labelled PL/SQL block
        if (t.Type == TokenType.Identifier)
        {
            if (stmtStart && t.Value is "DECLARE" or "BEGIN") _plsqlUnit = true;
            // CREATE [OR REPLACE] [EDITIONABLE|NONEDITIONABLE] [FORCE] PACKAGE|PROCEDURE|FUNCTION|TRIGGER|TYPE|JAVA ...
            if (_headWords.Count > 0 && _headWords[0] == "CREATE" && _headWords.TrueForAll(IsCreateModifierOrHead)
                && t.Value is "PACKAGE" or "PROCEDURE" or "FUNCTION" or "TRIGGER" or "TYPE" or "JAVA")
                _plsqlUnit = true;
            if (_headWords.Count < 8) _headWords.Add(t.Value);
        }
    }

    private static bool IsCreateModifierOrHead(string word) =>
        word is "CREATE" or "OR" or "REPLACE" or "EDITIONABLE" or "NONEDITIONABLE" or "FORCE" or "NOFORCE" or "EDITIONING";

    private void EndStatement() => _headWords.Clear();

    /// <summary>True when only blanks follow <paramref name="i"/> before the line break (or the end of input).</summary>
    private bool LineEndsAt(int i)
    {
        while (i < _s.Length && _s[i] is ' ' or '\t' or '\r') i++;
        return i >= _s.Length || _s[i] == '\n';
    }

    /// <summary>True when the text from <paramref name="from"/> to <paramref name="to"/> has a line with nothing but blanks in it.</summary>
    private bool BlankLineBetween(int from, int to)
    {
        bool afterNewline = false;
        for (int k = from; k < to; k++)
        {
            char ch = _s[k];
            if (ch == '\n')
            {
                if (afterNewline) return true;
                afterNewline = true;
            }
            else if (ch is not (' ' or '\t' or '\r')) afterNewline = false;
        }
        return false;
    }

    private bool IsRestOfLineBlank(int end)
    {
        int i = end;
        while (i < _s.Length && _s[i] is ' ' or '\t' or '\r') i++;
        return i >= _s.Length || _s[i] is '\n' or ';' || (_s[i] == '-' && i + 1 < _s.Length && _s[i + 1] == '-');
    }

    private void AddTrivia(TriviaKind kind, int start) =>
        _trivia.Add(new Trivia(kind, _s.Substring(start, _i - start), start, _i));

    private void ScanWhitespace(bool stopAtNewline)
    {
        int ws = _i;
        while (_i < _s.Length && char.IsWhiteSpace(Cur) && !(stopAtNewline && Cur == '\n')) Advance();
        if (_i > ws) AddTrivia(TriviaKind.Whitespace, ws);
    }

    private void SkipTrivia(out Token? hint)
    {
        hint = null;
        while (_i < _s.Length)
        {
            char c = Cur;
            if (char.IsWhiteSpace(c)) { ScanWhitespace(stopAtNewline: false); continue; }
            if (c == '-' && Peek() == '-')
            {
                int cs = _i;
                while (_i < _s.Length && Cur != '\n') Advance();
                AddTrivia(TriviaKind.LineComment, cs);
                continue;
            }
            if (c == '/' && Peek() == '*')
            {
                int start = _i, line = _line, col = _i - _lineStart + 1;
                bool isHint = Peek(2) == '+';
                Advance(); Advance();
                while (true)
                {
                    if (_i >= _s.Length) { Error("Unterminated comment", start, line, col); AddTrivia(TriviaKind.BlockComment, start); return; }
                    if (Cur == '*' && Peek() == '/') { Advance(); Advance(); break; }
                    Advance();
                }
                if (isHint)
                {
                    var text = _s.Substring(start, _i - start);
                    hint = new Token(TokenType.Hint, text, start, _i, line, col) { Value = text[3..^2].Trim() };
                    return;
                }
                AddTrivia(TriviaKind.BlockComment, start);
                continue;
            }
            break;
        }
    }

    private Token PlainString(int start, int line, int col)
    {
        Advance(); // opening quote
        // Oracle string literals may span lines. Only when no closing quote follows at all do we stop at the line end,
        // so an unterminated literal does not swallow the rest of the script (recovery resumes on the next line).
        bool terminated = HasClosingQuote(_i);
        var sb = new StringBuilder();
        while (true)
        {
            if (_i >= _s.Length || (Cur == '\n' && !terminated))
            {
                Error("Unterminated string literal", start, line, col);
                _pendingSemi = true;
                return Make(TokenType.String, start, line, col, sb.ToString().TrimEnd('\r'));
            }
            if (Cur == '\'') { if (Peek() == '\'') { sb.Append('\''); Advance(); Advance(); continue; } Advance(); break; }
            sb.Append(Cur); Advance();
        }
        return Make(TokenType.String, start, line, col, sb.ToString());
    }

    private bool HasClosingQuote(int from)
    {
        for (int k = from; k < _s.Length; k++)
        {
            if (_s[k] != '\'') continue;
            if (k + 1 < _s.Length && _s[k + 1] == '\'') { k++; continue; }
            return true;
        }
        return false;
    }

    private Token QuoteString(int start, int line, int col, int prefixLen)
    {
        for (int k = 0; k < prefixLen; k++) Advance();
        Advance(); // opening '
        if (_i >= _s.Length) { Error("Unterminated q-quote literal", start, line, col); return Make(TokenType.String, start, line, col, ""); }
        char open = Cur; Advance();
        char close = open switch { '[' => ']', '(' => ')', '{' => '}', '<' => '>', _ => open };
        var sb = new StringBuilder();
        while (true)
        {
            if (_i >= _s.Length) { Error("Unterminated q-quote literal", start, line, col); return Make(TokenType.String, start, line, col, sb.ToString()); }
            if (Cur == close && Peek() == '\'') { Advance(); Advance(); break; }
            sb.Append(Cur); Advance();
        }
        return Make(TokenType.String, start, line, col, sb.ToString());
    }

    private Token Number(int start, int line, int col)
    {
        while (char.IsAsciiDigit(Cur)) Advance();
        if (Cur == '.' && Peek() != '.') { Advance(); while (char.IsAsciiDigit(Cur)) Advance(); }
        if (Cur is 'e' or 'E' && (char.IsAsciiDigit(Peek()) || (Peek() is '+' or '-' && char.IsAsciiDigit(Peek(2)))))
        {
            Advance(); if (Cur is '+' or '-') Advance();
            while (char.IsAsciiDigit(Cur)) Advance();
        }
        if (Cur is 'f' or 'F' or 'd' or 'D' && !(char.IsLetterOrDigit(Peek()) || Peek() == '_')) Advance();
        else if (Cur is 'K' or 'k' or 'M' or 'm' or 'G' or 'g' or 'T' or 't' or 'P' or 'p' or 'E' or 'e' && !(char.IsLetterOrDigit(Peek()) || Peek() == '_')) Advance(); // size suffix: 64K, 1M
        return Make(TokenType.Number, start, line, col);
    }
}
