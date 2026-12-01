namespace OracleSqlParser;

/// <summary>
/// The outcome of <see cref="SqlParser.Parse(string)"/>: the script tree, every diagnostic, and the token stream.
/// Parsing never throws; check <see cref="Success"/> or <see cref="Errors"/>.
/// </summary>
public sealed class ParseResult
{
    /// <summary>
    /// The exact text that was parsed. Node <see cref="SqlNode.Start"/>/<see cref="SqlNode.End"/> offsets and
    /// <see cref="Token.Start"/>/<see cref="Token.End"/> index into this string. Empty for a result not produced by <see cref="SqlParser.Parse(string)"/>.
    /// </summary>
    public string Source { get; internal init; } = string.Empty;

    /// <summary>The statements that parsed. Statements that failed are omitted, so the script can be partial when <see cref="Errors"/> is not empty.</summary>
    public SqlScript Script { get; internal init; } = new();

    /// <summary>
    /// Every lexical, syntax and version diagnostic, in the order found. Lexical errors come first, then syntax
    /// errors, then version errors. Each carries a stable <see cref="ParseError.Code"/>.
    /// </summary>
    public IReadOnlyList<ParseError> Errors { get; internal init; } = [];

    /// <summary>
    /// Every token the lexer produced, in source order, including optimizer hints that the parser does not use and
    /// the final EOF token. Each token's <see cref="Token.LeadingTrivia"/> holds the whitespace and comments before it.
    /// Node <c>FirstTokenIndex</c>/<c>LastTokenIndex</c> are indexes into this list.
    /// </summary>
    public IReadOnlyList<Token> Tokens { get; internal init; } = [];

    /// <summary>True when there are no diagnostics at all, including version diagnostics.</summary>
    public bool Success => Errors.Count == 0;

    /// <summary>Created by the parser only, so a consumer cannot fabricate a result whose token indexes do not match its source.</summary>
    internal ParseResult() { }
}

/// <summary>Recursive-descent parser for Oracle SQL (queries and DML) producing an AST.</summary>
public sealed partial class SqlParser
{
    // ---- public API ----

    /// <summary>
    /// Parses a script of one or more statements separated by ';' (or '/'). Never throws; see Errors.
    /// Parsing is thread-safe (each call has its own state); the returned tree is mutable and not thread-safe.
    /// </summary>
    public static ParseResult Parse(string sql) => Parse(sql, null);

    /// <summary>Parses a script with explicit <see cref="ParseOptions"/>. Never throws; see Errors.</summary>
    public static ParseResult Parse(string sql, ParseOptions? options)
    {
        var errors = new List<ParseError>();
        var tokens = TokenizeLenient(sql, errors, options?.SubstitutionEnabled ?? true, options?.SqlPlusScript ?? false);
        var parser = new SqlParser(tokens, sql, options);
        parser._lexErrors = errors.ToList();
        var script = parser.ParseScript(errors);
        // Version diagnostics do not stop parsing, so they follow the syntax errors in source order of discovery.
        errors.AddRange(parser._versionErrors);
        return new ParseResult { Source = sql, Script = script, Errors = errors, Tokens = tokens };
    }

    /// <summary>
    /// Parses a single SQL expression; throws ParseException on error. The SQL context applies, so PL/SQL-only
    /// operators such as ** are rejected (see <see cref="Parse(string)"/>).
    /// </summary>
    public static Expression ParseExpression(string sql) => ParseExpression(sql, null);

    /// <summary>Parses a single expression with explicit options; throws ParseException on error.</summary>
    public static Expression ParseExpression(string sql, ParseOptions? options)
    {
        var p = new SqlParser(Lexer.Tokenize(sql, options?.SubstitutionEnabled ?? true), sql, options);
        var e = p.ParseExpr();
        if (p.Cur.Type != TokenType.EOF) throw p.Fail($"Unexpected '{p.Cur.Text}' after expression");
        if (p._versionErrors.Count > 0) throw new ParseException(p._versionErrors[0]);
        return e;
    }

    /// <summary>
    /// Parses a single statement; throws <see cref="ParseException"/> on error. Stops at the first error, so
    /// <see cref="ParseException.Errors"/> holds one diagnostic.
    /// </summary>
    public static Statement ParseStatement(string sql) => ParseStatement(sql, null);

    /// <summary>Parses a single statement with explicit options; throws <see cref="ParseException"/> on error (see <see cref="ParseStatement(string)"/>).</summary>
    public static Statement ParseStatement(string sql, ParseOptions? options)
    {
        var p = new SqlParser(Lexer.Tokenize(sql, options?.SubstitutionEnabled ?? true), sql, options);
        var s = p.ParseStatementCore();
        while (p.AcceptOp(";") || p.AcceptOp("/")) { }
        if (p.Cur.Type != TokenType.EOF) throw p.Fail($"Unexpected '{p.Cur.Text}' after statement");
        if (p._versionErrors.Count > 0) throw new ParseException(p._versionErrors[0]);
        return s;
    }

    /// <summary>
    /// Parses a script and reports diagnostics without throwing. Returns true when <paramref name="errors"/> is empty.
    /// <paramref name="script"/> is never null; when parsing failed it holds the statements that were recovered.
    /// This is <see cref="Parse(string, ParseOptions?)"/> in try-form.
    /// </summary>
    /// <param name="sql">The script to parse.</param>
    /// <param name="script">The parsed script (possibly partial when the method returns false).</param>
    /// <param name="errors">Every diagnostic, in the same order as <see cref="ParseResult.Errors"/>.</param>
    /// <param name="options">Parse options, or null for the defaults.</param>
    public static bool TryParse(string sql, out SqlScript script, out IReadOnlyList<ParseError> errors, ParseOptions? options = null)
    {
        var result = Parse(sql, options);
        script = result.Script;
        errors = result.Errors;
        return result.Success;
    }

    /// <summary>
    /// Parses input that must be exactly one SELECT statement and returns it. Throws <see cref="ParseException"/>
    /// when the script has any diagnostic, when it has no statement, when it has more than one, or when its single
    /// statement is not a SELECT (for example an INSERT). Trailing ';' and '/' are allowed. A non-SELECT statement
    /// yields a <see cref="ParseErrorCodes.NotSingleSelect"/> diagnostic.
    /// </summary>
    public static SelectStatement ParseSelect(string sql) => ParseSelect(sql, null);

    /// <summary>Parses exactly one SELECT statement with explicit options; throws <see cref="ParseException"/> (see <see cref="ParseSelect(string)"/>).</summary>
    public static SelectStatement ParseSelect(string sql, ParseOptions? options)
    {
        var result = Parse(sql, options);
        if (!result.Success) throw new ParseException(result.Errors);
        var select = FindSingleSelect(result.Script, out var error);
        return select ?? throw new ParseException(error!);
    }

    /// <summary>
    /// Non-throwing form of <see cref="ParseSelect(string)"/>. Returns true and sets <paramref name="select"/> when the
    /// input is exactly one SELECT statement; otherwise returns false, sets <paramref name="select"/> to null and
    /// reports the diagnostics in <paramref name="errors"/> (never empty when false).
    /// </summary>
    public static bool TryParseSelect(string sql, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SelectStatement? select,
        out IReadOnlyList<ParseError> errors, ParseOptions? options = null)
    {
        var result = Parse(sql, options);
        if (!result.Success)
        {
            select = null;
            errors = result.Errors;
            return false;
        }
        select = FindSingleSelect(result.Script, out var error);
        errors = error is null ? [] : [error];
        return select is not null;
    }

    /// <summary>Returns the script's only statement when it is a SELECT; otherwise null and a NotSingleSelect error.</summary>
    private static SelectStatement? FindSingleSelect(SqlScript script, out ParseError? error)
    {
        var statements = script.Statements;
        error = null;
        if (statements.Count == 1 && statements[0] is SelectStatement select) return select;
        if (statements.Count == 0)
        {
            error = new ParseError("Expected a SELECT statement but the input has no statement", 0, 1, 1, 0, ParseErrorCodes.NotSingleSelect);
        }
        else if (statements.Count > 1)
        {
            var at = statements[1];
            error = new ParseError($"Expected a single SELECT statement but found {statements.Count} statements",
                at.Start, at.Line, at.Column, at.End - at.Start, ParseErrorCodes.NotSingleSelect);
        }
        else
        {
            var only = statements[0];
            error = new ParseError($"Expected a SELECT statement but found {only.GetType().Name}",
                only.Start, only.Line, only.Column, only.End - only.Start, ParseErrorCodes.NotSingleSelect);
        }
        return null;
    }

    private static List<Token> TokenizeLenient(string sql, List<ParseError> errors, bool substitutionEnabled, bool sqlPlusScript)
    {
        var lx = new Lexer(sql, substitutionEnabled, sqlPlusScript);
        var list = new List<Token>();
        while (true)
        {
            var t = lx.Next() with { TokenIndex = list.Count };
            list.Add(t);
            if (t.Type == TokenType.EOF) break;
        }
        errors.AddRange(lx.Errors);
        return list;
    }

    // ---- token plumbing ----

    private readonly List<Token> _t;
    private readonly string _src;
    private int _p;

    private readonly int _maxDepth;
    private int _depth;
    private List<ParseError> _lexErrors = [];

    /// <summary>The release the input targets (<see cref="ParseOptions.OracleVersion"/>).</summary>
    private readonly OracleVersion _version;

    /// <summary>True for <see cref="ParseOptions.SqlPlusScript"/>: a '-' at a line end joins the lines (see <see cref="ContinuesFromPreviousLine"/>).</summary>
    private readonly bool _sqlPlusScript;

    /// <summary>
    /// True when the current token continues the previous token's line through a SQL*Plus line-end '-'. The lexer drops that
    /// hyphen and its line break, so the parser checks the source between the two tokens: the gap must hold a '-' right before
    /// its first line break, and not the '--' of a comment.
    /// </summary>
    private bool ContinuesFromPreviousLine()
    {
        if (!_sqlPlusScript || _p == 0 || Cur.Start <= Prev.End || Cur.Start > _src.Length) return false;
        var gap = _src.AsSpan(Prev.End, Cur.Start - Prev.End);
        int nl = gap.IndexOf('\n');
        if (nl < 0) return false;
        var before = gap[..nl].TrimEnd(" \t\r");
        return before.Length > 0 && before[^1] == '-' && (before.Length == 1 || before[^2] != '-');
    }

    /// <summary>
    /// Non-fatal version diagnostics (<see cref="RequireVersion"/>). They never abort a statement, so the tree is
    /// still built; <see cref="Parse(string, ParseOptions?)"/> reports them with the syntax errors.
    /// </summary>
    private readonly List<ParseError> _versionErrors = [];

    private SqlParser(List<Token> tokens, string src, ParseOptions? options = null)
    {
        _src = src;
        _sqlPlusScript = options?.SqlPlusScript ?? false;
        _maxDepth = options?.MaxNestingDepth ?? 200;
        _version = options?.OracleVersion ?? OracleVersion.Oracle23;
        // Keep optimizer hints only where they are meaningful (right after a statement keyword).
        _t = [];
        foreach (var tok in tokens)
        {
            if (tok.Type == TokenType.Hint &&
                !(_t.Count > 0 && _t[^1].Type == TokenType.Identifier &&
                  _t[^1].Value is "SELECT" or "INSERT" or "UPDATE" or "DELETE" or "MERGE"))
                continue;
            _t.Add(tok);
        }
    }

    /// <summary>Enters one nesting level; throws when the configured maximum depth is exceeded. Pair with <see cref="Leave"/>.</summary>
    private void Enter()
    {
        if (++_depth > _maxDepth) throw Fail($"nesting depth exceeds {_maxDepth}", ParseErrorCodes.NestingTooDeep);
        if (!System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw Fail($"nesting depth exceeds {_depth - 1} (insufficient stack space)", ParseErrorCodes.NestingTooDeep);
    }

    private void Leave() => _depth--;

    /// <summary>
    /// True while parsing PL/SQL procedural code, where the exponent operator ** is valid. SQL statements and SQL
    /// expressions (including subqueries and SQL embedded in PL/SQL) turn it off, so ** is rejected there.
    /// </summary>
    private bool _plsql;

    /// <summary>
    /// Sets <see cref="_plsql"/> until disposed: <c>using var _ = SetContext(true);</c> at the top of a method.
    /// Disposing restores the previous setting, so a parse error thrown inside does not leak the context.
    /// </summary>
    private PlsqlContext SetContext(bool plsql)
    {
        var saved = new PlsqlContext(this, _plsql);
        _plsql = plsql;
        return saved;
    }

    /// <summary>True while parsing the arguments of JSON_OBJECT / JSON_OBJECTAGG, where 'key':1 may lex as key and value.</summary>
    private bool _jsonObjectArgs;

    /// <summary>Sets <see cref="_jsonObjectArgs"/> until disposed; every function call sets it for its own arguments.</summary>
    private JsonArgsContext SetJsonObjectArgs(bool on)
    {
        var saved = new JsonArgsContext(this, _jsonObjectArgs);
        _jsonObjectArgs = on;
        return saved;
    }

    private readonly struct JsonArgsContext(SqlParser parser, bool saved) : IDisposable
    {
        public void Dispose() => parser._jsonObjectArgs = saved;
    }

    private readonly struct PlsqlContext(SqlParser parser, bool saved) : IDisposable
    {
        public void Dispose() => parser._plsql = saved;
    }

    /// <summary>
    /// Shared loop guard: call at the top of every iteration of an open-ended loop. Throws if the previous
    /// iteration did not advance the token position (which would otherwise spin forever).
    /// </summary>
    private bool Progress(ref int mark)
    {
        if (_p == mark) throw Fail($"parser made no progress at {Describe(Cur)}", ParseErrorCodes.InternalError);
        mark = _p;
        return true;
    }

    private Token Cur => _t[_p];
    private Token Prev => _t[Math.Max(_p - 1, 0)];
    private Token PeekTok(int n = 1) => _t[Math.Min(_p + n, _t.Count - 1)];
    private Token Next()
    {
        // Every recursion consumes tokens, so this is a universal last line of defence against stack exhaustion.
        if (!System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw Fail($"nesting depth exceeds {_depth} (insufficient stack space)", ParseErrorCodes.NestingTooDeep);
        var t = Cur;
        if (_p < _t.Count - 1) _p++;
        return t;
    }

    private bool IsKw(string kw) => Cur.Type == TokenType.Identifier && Cur.Value == kw;
    private bool IsKwAt(int n, string kw) => PeekTok(n) is { Type: TokenType.Identifier } t && t.Value == kw;
    private bool IsOp(string op) => Cur.Type == TokenType.Operator && Cur.Text == op;
    private bool IsOpAt(int n, string op) => PeekTok(n) is { Type: TokenType.Operator } t && t.Text == op;
    private bool AcceptKw(string kw) { if (IsKw(kw)) { Next(); return true; } return false; }
    private bool AcceptOp(string op) { if (IsOp(op)) { Next(); return true; } return false; }

    private void ExpectKw(string kw) { if (!AcceptKw(kw)) throw FailExpected($"Expected {kw} but found {Describe(Cur)}", kw); }
    private void ExpectOp(string op) { if (!AcceptOp(op)) throw FailExpected($"Expected '{op}' but found {Describe(Cur)}", op); }

    private static string Describe(Token t) => t.Type == TokenType.EOF ? "end of input" : $"'{t.Text}'";

    /// <summary>Builds a fatal diagnostic at the current token. The span is the token's length (zero at end of input).</summary>
    private ParseException Fail(string msg, string code = ParseErrorCodes.UnexpectedToken) =>
        new(new ParseError(msg, Cur.Start, Cur.Line, Cur.Column, Cur.End - Cur.Start, code));

    /// <summary>Builds a fatal ParseErrorCodes.ExpectedToken diagnostic at the current token, listing what was expected.</summary>
    private ParseException FailExpected(string msg, params string[] expected) =>
        new(new ParseError(msg, Cur.Start, Cur.Line, Cur.Column, Cur.End - Cur.Start, ParseErrorCodes.ExpectedToken, expected));

    /// <summary>
    /// Records a version diagnostic when <paramref name="feature"/> needs a release newer than the target. It never
    /// throws and never stops the parse: the construct stays in the tree, so tooling still sees it. A repeat at the
    /// same position with the same message (a speculative parse that was retried) is recorded once.
    /// </summary>
    private void RequireVersion(OracleVersion min, string feature, Token at)
    {
        if (_version >= min) return;
        var message = $"'{feature}' requires Oracle {(int)min} or later (targeting Oracle {(int)_version})";
        if (_versionErrors.Any(e => e.Offset == at.Start && e.Message == message)) return;
        _versionErrors.Add(new ParseError(message, at.Start, at.Line, at.Column, at.End - at.Start, ParseErrorCodes.VersionGated));
    }

    /// <summary>Accepts the keyword, recording a version diagnostic when the target predates <paramref name="min"/>.</summary>
    private bool AcceptVersioned(string kw, OracleVersion min, string feature)
    {
        if (!IsKw(kw)) return false;
        RequireVersion(min, feature, Cur);
        Next();
        return true;
    }

    private T Fin<T>(T node, Token start) where T : SqlNode
    {
        node.Start = start.Start;
        // A node that consumed no tokens is empty. It sits where the next token starts: Prev is the token before it,
        // so Prev.End would lie before Start.
        node.End = _p <= start.TokenIndex ? start.Start : Prev.End;
        node.Line = start.Line;
        node.Column = start.Column;
        node.FirstTokenIndex = start.TokenIndex;
        node.LastTokenIndex = Prev.TokenIndex;
        return node;
    }

    // ---- keyword sets ----

    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "ACCESS","ADD","ALL","ALTER","AND","ANY","AS","ASC","AUDIT","BETWEEN","BY","CHAR","CHECK","CLUSTER","COLUMN",
        "COLUMN_VALUE","COMMENT","COMPRESS","CONNECT","CREATE","CURRENT","DATE","DECIMAL","DEFAULT","DELETE","DESC",
        "DISTINCT","DROP","ELSE","EXCLUSIVE","EXISTS","FLOAT","FOR","FROM","GRANT","GROUP","HAVING","IDENTIFIED",
        "IMMEDIATE","IN","INCREMENT","INDEX","INITIAL","INSERT","INTEGER","INTERSECT","INTO","IS","LEVEL","LIKE","LOCK",
        "LONG","MAXEXTENTS","MINUS","MLSLABEL","MODE","MODIFY","NESTED_TABLE_ID","NOAUDIT","NOCOMPRESS","NOT","NOWAIT",
        "NULL","NUMBER","OF","OFFLINE","ON","ONLINE","OPTION","OR","ORDER","PCTFREE","PRIOR","PUBLIC","RAW","RENAME",
        "RESOURCE","REVOKE","ROW","ROWID","ROWNUM","ROWS","SELECT","SESSION","SET","SHARE","SIZE","SMALLINT","START",
        "SUCCESSFUL","SYNONYM","SYSDATE","TABLE","THEN","TO","TRIGGER","UID","UNION","UNIQUE","UPDATE","USER","VALIDATE",
        "VALUES","VARCHAR","VARCHAR2","VIEW","WHENEVER","WHERE","WITH",
    };

    /// <summary>Reserved in SQL but an ordinary name in PL/SQL (checked on Oracle 23: a PL/SQL variable may be called file).</summary>
    private static readonly HashSet<string> SqlOnlyReserved = new(StringComparer.Ordinal) { "FILE" };

    /// <summary>True when the word is reserved in the current context: <see cref="Reserved"/>, plus the SQL-only words outside PL/SQL.</summary>
    private bool IsReservedHere(string word) => Reserved.Contains(word) || (!_plsql && SqlOnlyReserved.Contains(word));

    /// <summary>Reserved words that nevertheless act as value expressions.</summary>
    private static readonly HashSet<string> ExpressionKeywords = new(StringComparer.Ordinal)
    {
        "LEVEL","ROWNUM","ROWID","SYSDATE","USER","UID","COLUMN_VALUE","NESTED_TABLE_ID","MODE",
    };

    /// <summary>Non-reserved words that begin a clause and so can't be implicit aliases.</summary>
    private static readonly HashSet<string> ClauseWords = new(StringComparer.Ordinal)
    {
        "NATURAL","INNER","LEFT","RIGHT","FULL","CROSS","OUTER","JOIN","USING","FETCH","OFFSET","WHEN","MATCHED",
        "RETURNING","RETURN","PIVOT","UNPIVOT","SAMPLE","PARTITION","APPLY","WINDOW","MODEL","LOG","OVER","WITHIN",
        "KEEP","VERSIONS","FLASHBACK","ESCAPE","LATERAL","COLUMNS","BULK","ONE","AFTER","PATTERN","INITIAL","SEEK","SUBSET","DEFINE","MEASURES","MATCH_RECOGNIZE","DIMENSION","RULES","CYCLE","SEARCH",
    };

    private bool CanBeImplicitAlias(Token t) =>
        t.Type == TokenType.QuotedIdentifier ||
        (t.Type == TokenType.Identifier && !IsReservedHere(t.Value) && !ClauseWords.Contains(t.Value));

    // ---- script & statements ----

    private SqlScript ParseScript(List<ParseError> errors)
    {
        var script = new SqlScript();
        var first = Cur;
        int prog1 = -1;
        while (Progress(ref prog1))
        {
            int prog103 = -1;
            while ((AcceptOp(";") || AcceptOp("/")) && Progress(ref prog103)) { }
            if (Cur.Type == TokenType.EOF) break;
            int startIdx = _p;
            _depth = 0;
            Exception? failure = null;
            try
            {
                var st = ParseStatementCore();
                // A statement that contains a lexical error (already reported) is unreliable: drop it.
                int from = _t[startIdx].Start, to = Prev.End;
                if (!_lexErrors.Any(e => e.Offset >= from && e.Offset <= to)) script.Statements.Add(st);
                if (st is not SqlPlusCommandStatement && !(st is ExecStatement && Cur.Line > Prev.Line) && Cur.Type != TokenType.EOF && !IsOp(";") && !IsOp("/"))
                    throw Fail($"Unexpected {Describe(Cur)}");
            }
            catch (ParseException ex) { failure = ex; }
            // Last-resort net for defects not yet found: Parse must never throw.
            catch (Exception ex) when (ex is not OutOfMemoryException) { failure = ex; }
            // Recover outside the catch block: a catch handler still runs on top of the throwing (possibly very deep) stack.
            if (failure is ParseException pe)
            {
                errors.Add(pe.Error);
                Resync(startIdx);
            }
            else if (failure != null)
            {
                errors.Add(new ParseError($"internal parser error: {failure.GetType().Name}", Cur.Start, Cur.Line, Cur.Column, Cur.End - Cur.Start, ParseErrorCodes.InternalError));
                Resync(startIdx);
            }
            if (_p == startIdx && Cur.Type != TokenType.EOF) Next();
        }
        return Fin(script, first);
    }

    /// <summary>
    /// Skips to a safe restart point after a syntax error. Inside PL/SQL blocks and stored program units
    /// (which contain ';' internally) the restart point is a '/' alone on its line, else the ';' that ends the
    /// outermost END; for everything else it is the next ';'.
    /// </summary>
    private void Resync(int startIdx)
    {
        if (IsProgramUnitStart(startIdx))
        {
            for (int i = _p; i < _t.Count - 1; i++)
                if (IsLoneSlash(i)) { _p = i; return; }
            for (int i = _p; i < _t.Count - 1; i++)
            {
                if (_t[i].Type != TokenType.Operator || _t[i].Text != ";" || i == 0) continue;
                bool afterEnd = IsEndToken(i - 1) || (i >= 2 && _t[i - 1].Type is TokenType.Identifier or TokenType.QuotedIdentifier && IsEndToken(i - 2));
                if (afterEnd) { _p = i; return; }
            }
            _p = _t.Count - 1;
            return;
        }
        while (Cur.Type != TokenType.EOF && !IsOp(";") && !IsLoneSlash(_p)) Next();
    }

    private bool IsEndToken(int i) => _t[i].Type == TokenType.Identifier && _t[i].Value == "END";

    private bool IsLoneSlash(int i) =>
        _t[i].Type == TokenType.Operator && _t[i].Text == "/" &&
        (i == 0 || _t[i - 1].Line < _t[i].Line) &&
        (i + 1 >= _t.Count || _t[i + 1].Type == TokenType.EOF || _t[i + 1].Line > _t[i].Line);

    private bool IsProgramUnitStart(int idx)
    {
        var t = _t[idx];
        if (t.Type == TokenType.Operator && t.Text == "<<") return true;
        if (t.Type != TokenType.Identifier) return false;
        if (t.Value is "DECLARE" or "BEGIN") return true;
        if (t.Value != "CREATE") return false;
        int i = idx + 1;
        while (i < _t.Count && _t[i].Type == TokenType.Identifier && _t[i].Value is "OR" or "REPLACE" or "EDITIONABLE" or "NONEDITIONABLE") i++;
        return i < _t.Count && _t[i].Type == TokenType.Identifier && _t[i].Value is "PROCEDURE" or "FUNCTION" or "PACKAGE" or "TRIGGER" or "TYPE";
    }

    private Statement ParseStatementCore()
    {
        using var _ = SetContext(false);
        if (IsKw("SELECT") || IsKw("WITH") || IsOp("(")) return ParseSelectStatement();
        if (IsKw("INSERT")) return ParseInsert();
        if (IsKw("UPDATE")) return ParseUpdate();
        if (IsKw("DELETE")) return ParseDelete();
        if (IsKw("MERGE")) return ParseMerge();
        return ParseOtherStatement();
    }

    // ---- queries ----

    private bool LooksLikeQuery()
    {
        int n = 0;
        while (IsOpAt(n, "(")) n++;
        return IsKwAt(n, "SELECT") || IsKwAt(n, "WITH");
    }

    private SelectStatement ParseSelectStatement()
    {
        using var _ = SetContext(false);
        Enter();
        var r = ParseSelectStatementCore();
        Leave();
        return r;
    }

    private ValuesQuery ParseValuesQuery()
    {
        var start = Next(); // VALUES
        var vq = new ValuesQuery();
        ParseValueRows(vq.Rows);
        return Fin(vq, start);
    }

    private SelectStatement ParseSelectStatementCore()
    {
        var start = Cur;
        // Body is required, so the statement is built once the WITH clause and the body are parsed; the optional parts follow below.
        WithClause? with = null;
        if (IsKw("WITH"))
        {
            var withKeyword = Next();
            var withDeclarations = new List<Declaration>();
            var ctes = new List<CommonTableExpression>();
            int prog104 = -1;
            while ((IsKw("FUNCTION") || IsKw("PROCEDURE")) && Progress(ref prog104)) { withDeclarations.Add(ParseSubprogram()); AcceptOp(";"); }
            // WITH FUNCTION declarations may be followed directly by the query; a bare WITH needs at least one CTE name.
            if (withDeclarations.Count == 0 && (IsKw("SELECT") || IsOp("(")))
                throw FailExpected("Expected a common table expression name after WITH", "a name");
            if (!(IsKw("SELECT") || IsOp("(")))
            do
            {
                var cs = Cur;
                var cteName = ParseIdentifier();
                var cteColumns = new List<Identifier>();
                if (AcceptOp("(")) { cteColumns = ParseIdentifierList(); ExpectOp(")"); }
                ExpectKw("AS");
                ExpectOp("(");
                var cteQuery = ParseSelectStatement();
                ExpectOp(")");
                var cte = new CommonTableExpression { Name = cteName, Columns = cteColumns, Query = cteQuery };
                if (IsKw("SEARCH") && (IsKwAt(1, "DEPTH") || IsKwAt(1, "BREADTH"))) cte.Search = ParseSearchClause();
                if (IsKw("CYCLE")) cte.Cycle = ParseCycleClause();
                ctes.Add(Fin(cte, cs));
            } while (AcceptOp(","));
            with = Fin(new WithClause { Declarations = withDeclarations, Ctes = ctes }, withKeyword);
        }

        // A bare VALUES list is a query body only in a CTE here (`WITH x AS (VALUES ...)`); elsewhere it is a table constructor.
        if (IsKw("VALUES")) RequireVersion(OracleVersion.Oracle23, "VALUES table constructor", Cur);
        var body = IsKw("VALUES") ? ParseValuesQuery() : ParseQueryExpression();
        var stmt = new SelectStatement { With = with, Body = body };

        if (IsKw("ORDER"))
        {
            var orderTok = Next();
            var order = new OrderByClause { Siblings = AcceptKw("SIBLINGS") };
            ExpectKw("BY");
            order.Items = ParseOrderByList();
            stmt.OrderBy = Fin(order, orderTok);
        }
        if (IsKw("OFFSET") && !IsOpAt(1, ",")) // OFFSET n ROWS
        {
            var offsetTok = Next();
            var count = ParseAdditive();
            if (!AcceptKw("ROWS") && !AcceptKw("ROW")) throw FailExpected("Expected ROW or ROWS after the OFFSET count", "ROW", "ROWS");
            stmt.Offset = Fin(new OffsetClause { Offset = count }, offsetTok);
        }
        if (IsKw("FETCH"))
        {
            var fs = Next();
            var f = new FetchClause();
            if (AcceptKw("EXACT")) f.Accuracy = FetchAccuracy.Exact;
            else if (IsKw("APPROX") || IsKw("APPROXIMATE"))
            {
                RequireVersion(OracleVersion.Oracle23, "FETCH APPROX", Cur);
                Next();
                f.Accuracy = FetchAccuracy.Approximate;
            }
            f.Next = IsKw("NEXT");
            if (!AcceptKw("FIRST") && !AcceptKw("NEXT")) throw FailExpected("Expected FIRST or NEXT after FETCH", "FIRST", "NEXT");
            if (!IsKw("ROW") && !IsKw("ROWS"))
            {
                f.Count = ParseAdditive();
                f.Percent = AcceptKw("PERCENT");
            }
            if (!AcceptKw("ROWS")) ExpectKw("ROW");
            if (AcceptKw("ONLY"))
            {
                if (IsKw("WITH") && IsKwAt(1, "TARGET"))
                {
                    RequireVersion(OracleVersion.Oracle23, "WITH TARGET ACCURACY", Cur);
                    Next(); Next(); ExpectKw("ACCURACY"); f.TargetAccuracy = ParseAdditive(); ExpectKw("PERCENT");
                }
            }
            else { ExpectKw("WITH"); ExpectKw("TIES"); f.WithTies = true; }
            stmt.Fetch = Fin(f, fs);
        }
        if (IsKw("FOR") && IsKwAt(1, "UPDATE"))
        {
            var us = Next(); Next();
            var fu = new ForUpdateClause();
            if (AcceptKw("OF"))
            {
                do fu.Of.Add(ParseColumnReferenceOnly()); while (AcceptOp(","));
            }
            if (AcceptKw("NOWAIT")) fu.Wait = LockWait.NoWait;
            else if (AcceptKw("WAIT")) { fu.Wait = LockWait.Wait; fu.WaitSeconds = ParseAdditive(); }
            else if (AcceptKw("SKIP")) { ExpectKw("LOCKED"); fu.Wait = LockWait.SkipLocked; }
            stmt.ForUpdate = Fin(fu, us);
        }
        return Fin(stmt, start);
    }

    private QueryExpression ParseQueryExpression()
    {
        var start = Cur;
        var left = ParseQueryTerm();
        int prog2 = -1;
        while (Progress(ref prog2))
        {
            SetOperator op;
            if (IsKw("UNION")) op = SetOperator.Union;
            else if (IsKw("INTERSECT")) op = SetOperator.Intersect;
            else if (IsKw("MINUS")) op = SetOperator.Minus;
            else break;
            Next();
            bool all = AcceptKw("ALL");
            if (!all) AcceptKw("DISTINCT");
            var right = ParseQueryTerm();
            left = Fin(new SetOperation { Left = left, Operator = op, All = all, Right = right }, start);
        }
        return left;
    }

    private QueryExpression ParseQueryTerm()
    {
        var start = Cur;
        if (IsOp("("))
        {
            Next();
            var q = ParseSelectStatement();
            ExpectOp(")");
            return Fin(new ParenthesizedQuery { Query = q }, start);
        }
        return ParseQuerySpecification();
    }

    /// <summary>
    /// The feature named by the bare-star diagnostic. Oracle 23ai 23.26 is the first build the live check accepted it on
    /// (XE 18.4 and 21.3 reject it), and <see cref="OracleVersion"/> cannot name a finer release than Oracle23.
    /// </summary>
    private const string BareStarFeature = "bare * beside other select items (Oracle 23ai 23.26 or later)";

    private QuerySpecification ParseQuerySpecification()
    {
        var start = Cur;
        ExpectKw("SELECT");
        var qs = new QuerySpecification();
        if (Cur.Type == TokenType.Hint) qs.Hint = ParseHint(Next());
        if (AcceptKw("ALL")) qs.Quantifier = QuantifierKind.All;
        else if (AcceptKw("DISTINCT")) qs.Quantifier = QuantifierKind.Distinct;
        else if (AcceptKw("UNIQUE")) qs.Quantifier = QuantifierKind.Unique;

        // A bare '*' is gated only when other items share the list; a lone '*' is accepted everywhere. The token of each
        // bare star is kept (allocated only when one appears), so the diagnostic points at the star.
        List<Token>? bareStars = null;
        do
        {
            var itemStart = Cur;
            var item = ParseSelectItem();
            if (item is StarSelectItem { Qualifier.Count: 0 }) (bareStars ??= []).Add(itemStart);
            qs.SelectList.Add(item);
        } while (AcceptOp(","));
        if (bareStars != null && qs.SelectList.Count > 1)
            foreach (var star in bareStars) RequireVersion(OracleVersion.Oracle23, BareStarFeature, star);

        if (IsIntoStart()) qs.Into = ParseInto();

        if (IsKw("FROM"))
        {
            var fromTok = Next();
            var from = new FromClause();
            do from.Tables.Add(ParseJoinedTable()); while (AcceptOp(","));
            qs.From = Fin(from, fromTok);
        }
        else RequireVersion(OracleVersion.Oracle23, "SELECT without FROM", start);

        // WHERE, hierarchical, GROUP BY, HAVING: Oracle permits hierarchical/GROUP BY in either order.
        int prog3 = -1;
        while (Progress(ref prog3))
        {
            if (IsKw("WHERE") && qs.Where == null)
            {
                var kw = Next();
                qs.Where = Fin(new WhereClause { Condition = ParseExpr() }, kw);
            }
            else if (IsKw("START") && IsKwAt(1, "WITH") && qs.StartWith == null)
            {
                var kw = Next(); Next();
                qs.StartWith = Fin(new StartWithClause { Condition = ParseExpr() }, kw);
            }
            else if (IsKw("CONNECT") && IsKwAt(1, "BY") && qs.ConnectBy == null)
            {
                var kw = Next(); Next();
                var connectBy = new ConnectByClause { NoCycle = AcceptKw("NOCYCLE"), Condition = ParseExpr() };
                qs.ConnectBy = Fin(connectBy, kw);
            }
            else if (IsKw("GROUP") && IsKwAt(1, "BY") && qs.GroupBy == null)
            {
                var kw = Next(); Next();
                var groupBy = new GroupByClause();
                do groupBy.Items.Add(ParseGroupingSpec(GroupingContext.Element)); while (AcceptOp(","));
                qs.GroupBy = Fin(groupBy, kw);
            }
            else if (IsKw("HAVING") && qs.Having == null)
            {
                var kw = Next();
                qs.Having = Fin(new HavingClause { Condition = ParseExpr() }, kw);
            }
            else if (IsKw("MODEL") && qs.Model == null) qs.Model = ParseModelClause();
            else break;
        }
        return Fin(qs, start);
    }


    /// <summary>True when the next tokens are <c>INTO</c> or <c>BULK COLLECT INTO</c>.</summary>
    private bool IsIntoStart() => IsKw("INTO") || (IsKw("BULK") && IsKwAt(1, "COLLECT"));

    /// <summary>
    /// An <c>INTO</c> or <c>BULK COLLECT INTO</c> clause with its targets. The span starts at <c>BULK</c> or <c>INTO</c>.
    /// </summary>
    private IntoClause ParseInto()
    {
        var start = Cur;
        bool bulk = IsKw("BULK") && IsKwAt(1, "COLLECT");
        if (bulk) { Next(); Next(); }
        ExpectKw("INTO");
        var into = new IntoClause { BulkCollect = bulk };
        do into.Targets.Add(ParsePostfix()); while (AcceptOp(","));
        return Fin(into, start);
    }

    /// <summary>Where a grouping spec is written. Oracle accepts different things in each place.</summary>
    private enum GroupingContext
    {
        /// <summary>An element of <c>GROUP BY</c>: any kind, including <c>ROLLUP</c>, <c>CUBE</c>, <c>GROUPING SETS</c> and <c>()</c>.</summary>
        Element,
        /// <summary>A grouping set inside <c>GROUPING SETS</c>: <c>ROLLUP</c>, <c>CUBE</c> and <c>()</c> are allowed, <c>GROUPING SETS</c> is not.</summary>
        Set,
        /// <summary>An item of <c>ROLLUP</c> or <c>CUBE</c>: a bare <c>ROLLUP(...)</c> here is a function call, as Oracle parses it, and neither <c>()</c> nor <c>GROUPING SETS</c> is allowed.</summary>
        Argument,
    }

    /// <summary>
    /// One grouping spec as Oracle's grammar allows it in <paramref name="context"/>. Parenthesized lists must hold plain
    /// expressions; a nested list, <c>()</c> inside a list, or <c>GROUPING SETS</c> inside a list or another set is a parse error.
    /// </summary>
    private GroupingSpec ParseGroupingSpec(GroupingContext context)
    {
        var start = Cur;
        if (context != GroupingContext.Argument && (IsKw("ROLLUP") || IsKw("CUBE")) && IsOpAt(1, "("))
        {
            bool rollup = IsKw("ROLLUP");
            Next(); Next();
            var items = new List<GroupingSpec>();
            do items.Add(ParseGroupingSpec(GroupingContext.Argument)); while (AcceptOp(","));
            ExpectOp(")");
            return rollup ? Fin(new RollupGrouping { Items = items }, start) : Fin(new CubeGrouping { Items = items }, start);
        }
        if (context == GroupingContext.Element && IsKw("GROUPING") && IsKwAt(1, "SETS"))
        {
            Next(); Next();
            ExpectOp("(");
            var sets = new List<GroupingSpec>();
            do sets.Add(ParseGroupingSpec(GroupingContext.Set)); while (AcceptOp(","));
            ExpectOp(")");
            return Fin(new GroupingSetsGrouping { Sets = sets }, start);
        }
        if (context != GroupingContext.Argument && IsOp("(") && IsOpAt(1, ")"))
        {
            Next(); Next();
            return Fin(new GrandTotalGrouping(), start);
        }
        if (IsKw("GROUPING") && IsKwAt(1, "SETS")) throw Fail("GROUPING SETS cannot be nested in another grouping");

        var e = ParseExpr();
        if (e is ExpressionList list) return ParseCompositeGrouping(list, start);
        if (e is ParenthesizedExpression { Inner: ExpressionList }) throw Fail("A parenthesized list cannot be grouped inside another list");
        return Fin(new ExpressionGrouping { Expression = e }, start);
    }

    /// <summary>A parenthesized expression list, which must hold plain expressions and at least one of them.</summary>
    private CompositeGrouping ParseCompositeGrouping(ExpressionList list, Token start)
    {
        if (list.Items.Count == 0) throw Fail("Expected an expression, not an empty list");
        var items = new List<GroupingSpec>();
        foreach (var item in list.Items)
        {
            bool nested = item is ExpressionList || item is ParenthesizedExpression { Inner: ExpressionList };
            bool routine = item is FunctionCall { Name: [var name] } && (name.Value.Equals("ROLLUP", StringComparison.OrdinalIgnoreCase) || name.Value.Equals("CUBE", StringComparison.OrdinalIgnoreCase));
            if (nested || routine) throw Fail("Only plain expressions can be grouped together in parentheses");
            items.Add(SpanOf(new ExpressionGrouping { Expression = item }, item));
        }
        return Fin(new CompositeGrouping { Items = items }, start);
    }

    /// <summary>Gives a wrapper node the span of the node it wraps, for a wrapper that adds no text of its own.</summary>
    private static T SpanOf<T>(T node, SqlNode source) where T : SqlNode
    {
        node.Start = source.Start;
        node.End = source.End;
        node.Line = source.Line;
        node.Column = source.Column;
        node.FirstTokenIndex = source.FirstTokenIndex;
        node.LastTokenIndex = source.LastTokenIndex;
        return node;
    }

    private SelectItem ParseSelectItem()
    {
        var start = Cur;
        if (IsOp("*")) { Next(); return Fin(new StarSelectItem(), start); }
        var e = ParseExpr();
        if (e is StarExpression star) return Fin(new StarSelectItem { Qualifier = star.Qualifier }, start);
        var item = new ExpressionSelectItem { Expression = e };
        item.Alias = ParseOptionalAlias();
        return Fin(item, start);
    }

    private Identifier? ParseOptionalAlias()
    {
        if (IsKw("AS") && !IsKwAt(1, "OF")) { Next(); return ParseIdentifier(); }
        if (CanBeImplicitAlias(Cur) || IsContextualAlias()) return ParseIdentifier();
        return null;
    }

    /// <summary>
    /// Non-reserved words that can also start a clause (LEFT, PIVOT, SAMPLE, FETCH, ...) are aliases when the clause
    /// they would start cannot begin at this point, judged by one token of lookahead.
    /// </summary>
    private bool IsContextualAlias() => Cur.Type == TokenType.Identifier && Cur.Value switch
    {
        "LEFT" or "RIGHT" or "FULL" => !IsKwAt(1, "JOIN") && !IsKwAt(1, "OUTER"),
        "PIVOT" => !IsOpAt(1, "(") && !IsKwAt(1, "XML"),
        "UNPIVOT" => !IsOpAt(1, "(") && !IsKwAt(1, "INCLUDE") && !IsKwAt(1, "EXCLUDE"),
        "SAMPLE" => !IsOpAt(1, "(") && !IsKwAt(1, "BLOCK"),
        "FETCH" => !(IsKwAt(1, "FIRST") || IsKwAt(1, "NEXT") || IsKwAt(1, "EXACT") || IsKwAt(1, "APPROX") || IsKwAt(1, "APPROXIMATE")),
        _ => false,
    };

    private List<OrderByItem> ParseOrderByList()
    {
        var list = new List<OrderByItem>();
        do
        {
            var s = Cur;
            var item = new OrderByItem { Expression = ParseExpr() };
            if (AcceptKw("DESC")) item.Descending = true; else AcceptKw("ASC");
            if (IsKw("NULLS"))
            {
                Next();
                if (AcceptKw("FIRST")) item.Nulls = NullsOrdering.First;
                else { ExpectKw("LAST"); item.Nulls = NullsOrdering.Last; }
            }
            list.Add(Fin(item, s));
        } while (AcceptOp(","));
        return list;
    }

    // ---- table references ----

    private TableReference ParseJoinedTable()
    {
        var start = Cur;
        var left = ParseTablePrimary(queryFrom: true);
        int prog4 = -1;
        while (Progress(ref prog4))
        {
            var js = Cur;
            bool natural = false;
            JoinKind kind;
            // PARTITION BY before the join keyword partitions the left operand of an outer join
            PartitionByClause? leftPartition = IsKw("PARTITION") && IsKwAt(1, "BY") ? ParseJoinPartitionBy() : null;
            if (IsKw("NATURAL")) { Next(); natural = true; }

            if (IsKw("CROSS") && IsKwAt(1, "APPLY")) { Next(); Next(); kind = JoinKind.CrossApply; }
            else if (IsKw("OUTER") && IsKwAt(1, "APPLY")) { Next(); Next(); kind = JoinKind.OuterApply; }
            else if (IsKw("CROSS")) { Next(); ExpectKw("JOIN"); kind = JoinKind.Cross; }
            else if (IsKw("INNER")) { Next(); ExpectKw("JOIN"); kind = JoinKind.Inner; }
            else if (IsKw("LEFT") || IsKw("RIGHT") || IsKw("FULL"))
            {
                kind = Cur.Value switch { "LEFT" => JoinKind.Left, "RIGHT" => JoinKind.Right, _ => JoinKind.Full };
                Next(); AcceptKw("OUTER"); ExpectKw("JOIN");
            }
            else if (IsKw("JOIN")) { Next(); kind = JoinKind.Inner; }
            else if (natural) throw FailExpected("Expected JOIN after NATURAL", "JOIN");
            else if (leftPartition is not null) throw FailExpected("Expected an outer join after PARTITION BY", "an outer join");
            else break;

            var right = ParseTablePrimary(queryFrom: true);
            var join = new JoinTable { Left = left, Right = right, Kind = kind, Natural = natural, LeftPartitionBy = leftPartition };
            if (IsKw("PARTITION") && IsKwAt(1, "BY")) join.RightPartitionBy = ParseJoinPartitionBy();
            // Oracle: a partitioned outer join is a LEFT or RIGHT join (never FULL), natural or not, on one side only.
            if (join.LeftPartitionBy is not null || join.RightPartitionBy is not null)
            {
                if (natural || kind is not (JoinKind.Left or JoinKind.Right)) throw Fail("PARTITION BY needs a LEFT or RIGHT outer join", ParseErrorCodes.InvalidCombination);
                if (join.LeftPartitionBy is not null && join.RightPartitionBy is not null) throw Fail("PARTITION BY may name one side of an outer join only", ParseErrorCodes.InvalidCombination);
            }
            if (kind is JoinKind.Inner or JoinKind.Left or JoinKind.Right or JoinKind.Full && !natural)
            {
                if (AcceptKw("ON")) join.On = ParseExpr();
                else if (AcceptKw("USING"))
                {
                    ExpectOp("("); join.Using = ParseIdentifierList(); ExpectOp(")");
                }
                else throw FailExpected($"Expected ON or USING but found {Describe(Cur)}", "ON", "USING");
            }
            left = Fin(join, start);
        }
        return left;
    }

    /// <summary>`(e, e), (e, e)`: the row list of a VALUES constructor.</summary>
    private void ParseValueRows(List<RowValue> rows)
    {
        do rows.Add(ParseRowValue()); while (AcceptOp(","));
    }

    /// <summary>One `(e, e)` row of a VALUES constructor, spanning its parentheses.</summary>
    private RowValue ParseRowValue()
    {
        var s = Cur;
        ExpectOp("(");
        var row = new RowValue { Values = [] };
        do row.Values.Add(ParseExpr()); while (AcceptOp(","));
        ExpectOp(")");
        return Fin(row, s);
    }

    /// <summary>`VALUES (e, e), (e, e)` or the PL/SQL `VALUES rec` of an INSERT; the clause spans its keyword through the last row.</summary>
    private ValuesClause ParseValuesClause()
    {
        var s = Next(); // VALUES
        var clause = new ValuesClause();
        if (!IsOp("(")) clause.Record = ParseExpr();
        else ParseValueRows(clause.Rows);
        return Fin(clause, s);
    }

    /// <summary>`PARTITION BY e, e` of a window, an analytic function or MATCH_RECOGNIZE: the clause spans PARTITION through its last expression.</summary>
    private PartitionByClause ParsePartitionByClause()
    {
        var start = Cur;
        ExpectKw("PARTITION");
        ExpectKw("BY");
        var clause = new PartitionByClause { Items = [] };
        do clause.Items.Add(ParseExpr()); while (AcceptOp(","));
        return Fin(clause, start);
    }

    /// <summary>`PARTITION BY (e, e)` of a partitioned outer join: the parentheses are required, and the clause spans them.</summary>
    private PartitionByClause ParseJoinPartitionBy()
    {
        var start = Cur;
        ExpectKw("PARTITION");
        ExpectKw("BY");
        ExpectOp("(");
        var clause = new PartitionByClause { Items = [] };
        do clause.Items.Add(ParseExpr()); while (AcceptOp(","));
        ExpectOp(")");
        return Fin(clause, start);
    }

    /// <summary>
    /// Whether the tokens ahead are a dotted name followed by '(' (a function call, as in <c>hr.pkg.f(1)</c>).
    /// </summary>
    private bool IsTableFunctionCallAhead()
    {
        // The schema may be a substitution variable (&&owner..pkg.f(1): the lexer ends the variable at its dot).
        int k = 0;
        if (!(IsNameAt(k) || PeekTok(k).Type == TokenType.Substitution)) return false;
        for (k = 1; IsOpAt(k, ".") && IsNameAt(k + 1); k += 2) { }
        return IsOpAt(k, "(");
    }

    /// <param name="queryFrom">True for a table of a query's FROM clause (including joins and parenthesised tables), where a table function may omit TABLE.</param>
    private TableReference ParseTablePrimary(bool queryFrom = false)
    {
        var start = Cur;
        TableReference t;
        if (IsOp("("))
        {
            Next();
            if (IsKw("VALUES"))
            {
                RequireVersion(OracleVersion.Oracle23, "VALUES table constructor", Cur);
                var vt = new ValuesTable();
                Next();
                ParseValueRows(vt.Rows);
                ExpectOp(")");
                t = vt;
                var alias = ParseOptionalAlias();
                if (alias != null && IsOp("(")) { Next(); vt.ColumnAliases = ParseIdentifierList(); ExpectOp(")"); }
                vt.Alias = alias;
            }
            else if (LooksLikeQuery())
            {
                var q = ParseSelectStatement();
                ExpectOp(")");
                t = new SubqueryTable { Query = q };
            }
            else
            {
                var inner = ParseJoinedTable();
                ExpectOp(")");
                t = new ParenthesizedTable { Inner = inner };
            }
        }
        else if (IsKw("LATERAL") && IsOpAt(1, "("))
        {
            Next(); Next();
            var q = ParseSelectStatement();
            ExpectOp(")");
            t = new SubqueryTable { Lateral = true, Query = q };
        }
        else if (IsKw("XMLTABLE") && IsOpAt(1, "(")) t = ParseXmlTable();
        else if (IsKw("JSON_TABLE") && IsOpAt(1, "(")) t = ParseJsonTable();
        else if (IsKw("GRAPH_TABLE") && IsOpAt(1, "(")) t = ParseGraphTable();
        else if (IsKw("TABLE") && IsOpAt(1, "("))
        {
            Next(); Next();
            var e = ParseExpr();
            ExpectOp(")");
            t = new TableFunction { Expression = e };
        }
        else if (queryFrom && IsTableFunctionCallAhead())
        {
            // Oracle 18c+: a table function may be named in FROM without TABLE(...), as in FROM hr.pkg.f(1, 2) t.
            // Only a call is taken here (no operators or clauses after it), and only in a query's FROM clause.
            var fname = ParseDottedName();
            t = new TableFunction { Expression = ParseFunctionCall(fname, start), WithoutTableKeyword = true };
        }
        else
        {
            var nt = new NamedTable { Name = ParseDottedName() };
            if (AcceptOp("@"))
            {
                nt.DbLink = ParseDottedName();
            }
            if (IsKw("PARTITION") && IsOpAt(1, "("))
            {
                Next(); Next(); nt.Partition = ParseIdentifier(); ExpectOp(")");
            }
            t = nt;
        }
        return ParseTableModifiers(t, start);
    }

    // ---- DML ----

    private Statement ParseInsert()
    {
        var start = Cur;
        ExpectKw("INSERT");
        HintClause? hint = null;
        if (Cur.Type == TokenType.Hint) hint = ParseHint(Next());
        if (IsKw("ALL") || IsKw("FIRST") || IsKw("WHEN")) return ParseMultiTableInsert(hint, start);
        ExpectKw("INTO");
        var target = ParseTablePrimary();
        var st = new InsertStatement { Hint = hint, Target = target };
        if (IsOp("(") && !LooksLikeQueryAfterParen())
        {
            Next(); do st.Columns.Add(ParseColumnReferenceOnly()); while (AcceptOp(",")); ExpectOp(")");
        }
        if (IsKw("VALUES"))
        {
            var valuesTok = Cur;
            st.Values = ParseValuesClause();
            if (st.Values.Rows.Count > 1) RequireVersion(OracleVersion.Oracle23, "multi-row INSERT VALUES", valuesTok);
        }
        else if (IsKw("SELECT") || IsKw("WITH") || IsOp("(")) st.Query = ParseSelectStatement();
        else throw FailExpected($"Expected VALUES or SELECT but found {Describe(Cur)}", "VALUES", "SELECT");
        ParseDmlTail(st);
        return Fin(st, start);
    }

    private bool LooksLikeQueryAfterParen()
    {
        int n = 1;
        while (IsOpAt(n, "(")) n++;
        return IsKwAt(n, "SELECT") || IsKwAt(n, "WITH");
    }

    private UpdateStatement ParseUpdate()
    {
        var start = Cur;
        ExpectKw("UPDATE");
        HintClause? hint = null;
        if (Cur.Type == TokenType.Hint) hint = ParseHint(Next());
        var target = ParseTablePrimary();
        var set = ParseSetClause();
        var st = new UpdateStatement { Hint = hint, Target = target, Set = set };
        var fromKeyword = Cur;
        if (AcceptVersioned("FROM", OracleVersion.Oracle23, "UPDATE ... FROM"))
        {
            var from = new FromClause();
            do from.Tables.Add(ParseJoinedTable()); while (AcceptOp(","));
            st.From = Fin(from, fromKeyword);
        }
        var whereKeyword = Cur;
        if (AcceptKw("WHERE")) st.Where = Fin(new WhereClause { Condition = ParseWhereCondition() }, whereKeyword);
        ParseDmlTail(st);
        return Fin(st, start);
    }

    /// <summary>`SET a = 1, (b, c) = (SELECT ...)`: the SET keyword and its assignments.</summary>
    private SetClause ParseSetClause()
    {
        var start = Cur;
        ExpectKw("SET");
        var items = new List<SetItem>();
        do
        {
            var s = Cur;
            if (IsKw("ROW") && IsOpAt(1, "="))
            {
                Next(); Next();
                var rowValue = ParseExpr();
                items.Add(Fin(new SetItem { Row = true, Value = rowValue }, s));
                continue;
            }
            var columns = new List<ColumnReference>();
            if (AcceptOp("("))
            {
                do columns.Add(ParseColumnReferenceOnly()); while (AcceptOp(","));
                ExpectOp(")");
            }
            else columns.Add(ParseColumnReferenceOnly());
            ExpectOp("=");
            var value = ParseExpr();
            items.Add(Fin(new SetItem { Columns = columns, Value = value }, s));
        } while (AcceptOp(","));
        return Fin(new SetClause { Items = items }, start);
    }

    private DeleteStatement ParseDelete()
    {
        var start = Cur;
        ExpectKw("DELETE");
        HintClause? hint = null;
        if (Cur.Type == TokenType.Hint) hint = ParseHint(Next());
        AcceptKw("FROM");
        var target = ParseTablePrimary();
        var st = new DeleteStatement { Hint = hint, Target = target };
        var fromKeyword = Cur;
        if (AcceptVersioned("FROM", OracleVersion.Oracle23, "DELETE ... FROM"))
        {
            var from = new FromClause();
            do from.Tables.Add(ParseJoinedTable()); while (AcceptOp(","));
            st.From = Fin(from, fromKeyword);
        }
        var whereKeyword = Cur;
        if (AcceptKw("WHERE")) st.Where = Fin(new WhereClause { Condition = ParseWhereCondition() }, whereKeyword);
        ParseDmlTail(st);
        return Fin(st, start);
    }

    private Expression ParseWhereCondition()
    {
        if (IsKw("CURRENT") && IsKwAt(1, "OF"))
        {
            var s = Cur; Next(); Next();
            return Fin(new CurrentOfExpression { Cursor = ParseIdentifier() }, s);
        }
        return ParseExpr();
    }

    /// <summary>RETURNING ... INTO ... and LOG ERRORS.</summary>
    private void ParseDmlTail(DmlStatement st)
    {
        if (IsKw("RETURNING") || IsKw("RETURN"))
        {
            var start = Next();
            var items = new List<ReturningItem>();
            do items.Add(ParseReturningItem()); while (AcceptOp(","));
            var into = ParseInto();
            st.Returning = Fin(new ReturningClause { Items = items, Into = into }, start);
        }
        ParseErrorLogging(st);
    }

    /// <summary>
    /// OLD and NEW are not reserved words, so they only qualify the item when an expression follows them:
    /// `RETURNING OLD a` qualifies, while `RETURNING old, new INTO` and `RETURNING old INTO` name columns.
    /// </summary>
    private ReturningItem ParseReturningItem()
    {
        var s = Cur;
        ReturningImage? image = null;
        var next = PeekTok();
        bool nextStartsItem = next.Type == TokenType.QuotedIdentifier || (next.Type == TokenType.Identifier && !IsReservedHere(next.Value));
        if ((IsKw("OLD") || IsKw("NEW")) && nextStartsItem)
        {
            RequireVersion(OracleVersion.Oracle23, "RETURNING OLD/NEW", Cur);
            image = IsKw("OLD") ? ReturningImage.Old : ReturningImage.New;
            Next();
        }
        var expression = ParseExpr();
        return Fin(new ReturningItem { Image = image, Expression = expression }, s);
    }

    /// <summary>LOG ERRORS [INTO t] [('tag')] [REJECT LIMIT n | UNLIMITED]; also the last clause of MERGE.</summary>
    private void ParseErrorLogging(DmlStatement st)
    {
        if (IsKw("LOG") && IsKwAt(1, "ERRORS"))
        {
            var s = Next(); Next();
            var el = new ErrorLoggingClause();
            if (AcceptKw("INTO")) el.Table = ParseDottedName();
            if (IsOp("(")) { Next(); el.Tag = ParseExpr(); ExpectOp(")"); }
            if (AcceptKw("REJECT")) { ExpectKw("LIMIT"); if (AcceptKw("UNLIMITED")) el.RejectUnlimited = true; else el.RejectLimit = ParseAdditive(); }
            st.ErrorLogging = Fin(el, s);
        }
    }

    /// <summary>A <c>WHERE</c> clause of a MERGE action, or null when the next token is not <c>WHERE</c>.</summary>
    private WhereClause? ParseOptionalWhere() => IsKw("WHERE") ? ParseWhere() : null;

    /// <summary>A <c>WHERE</c> clause of a MERGE action: the span starts at the keyword, not at a preceding DELETE.</summary>
    private WhereClause ParseWhere()
    {
        var kw = Cur;
        ExpectKw("WHERE");
        return Fin(new WhereClause { Condition = ParseExpr() }, kw);
    }

    private MergeStatement ParseMerge()
    {
        var start = Cur;
        ExpectKw("MERGE");
        HintClause? hint = null;
        if (Cur.Type == TokenType.Hint) hint = ParseHint(Next());
        ExpectKw("INTO");
        var target = ParseTablePrimary();
        ExpectKw("USING");
        var source = ParseTablePrimary();
        ExpectKw("ON");
        var on = ParseExpr();
        var st = new MergeStatement { Hint = hint, Target = target, Source = source, On = on };
        int prog105 = -1;
        while (IsKw("WHEN") && Progress(ref prog105))
        {
            var cs = Next();
            bool matched = !AcceptKw("NOT");
            ExpectKw("MATCHED");
            // Oracle has no condition after MATCHED (ORA-02000): the condition belongs in the action's WHERE.
            if (IsKw("AND")) throw Fail("WHEN MATCHED AND and WHEN NOT MATCHED AND are not Oracle syntax; write the condition as the action's WHERE", ParseErrorCodes.InvalidCombination);
            ExpectKw("THEN");
            MergeClause mc;
            if (matched)
            {
                if (!IsKw("UPDATE")) throw FailExpected($"Expected UPDATE but found {Describe(Cur)}", "UPDATE");
                Next();
                var matchedClause = new MergeMatchedClause { Set = ParseSetClause() };
                matchedClause.UpdateWhere = ParseOptionalWhere();
                if (AcceptKw("DELETE")) matchedClause.DeleteWhere = ParseWhere();
                mc = matchedClause;
            }
            else
            {
                if (!IsKw("INSERT")) throw FailExpected($"Expected INSERT but found {Describe(Cur)}", "INSERT");
                Next();
                List<ColumnReference> columns = IsOp("(") ? ParseColumnRefList(true) : [];
                var valuesStart = Cur;
                ExpectKw("VALUES");
                var values = new ValuesClause();
                values.Rows.Add(ParseRowValue());
                mc = new MergeNotMatchedClause { Columns = columns, Values = Fin(values, valuesStart), Where = ParseOptionalWhere() };
            }
            st.Clauses.Add(Fin(mc, cs));
        }
        if (st.Clauses.Count == 0) throw FailExpected("Expected WHEN clause in MERGE", "WHEN");
        ParseErrorLogging(st);
        return Fin(st, start);
    }

    // ---- identifiers ----

    private Identifier ParseIdentifier()
    {
        var t = Cur;
        // A SQL*Plus substitution variable can stand for a name (CREATE USER &owner ...), kept as typed. The lexer ends the
        // variable at its dot, so an identifier written right after it continues the name (&&owner._suffix).
        if (t.Type == TokenType.Substitution)
        {
            Next();
            string text = t.Text;
            if (Cur.Type is TokenType.Identifier or TokenType.QuotedIdentifier && Cur.Start == t.End)
                text += Next().Text;
            return Fin(new Identifier { Value = text.ToUpperInvariant(), Text = text }, t);
        }
        if (t.Type is not (TokenType.Identifier or TokenType.QuotedIdentifier))
            throw FailExpected($"Expected identifier but found {Describe(t)}", "identifier");
        Next();
        return Fin(new Identifier { Value = t.Value, Quoted = t.Type == TokenType.QuotedIdentifier, Text = t.Type == TokenType.QuotedIdentifier ? t.Value : t.Text }, t);
    }

    private List<Identifier> ParseIdentifierList()
    {
        var list = new List<Identifier>();
        do list.Add(ParseIdentifier()); while (AcceptOp(","));
        return list;
    }

    private List<Identifier> ParseDottedName()
    {
        var parts = new List<Identifier> { ParseIdentifier() };
        int prog106 = -1;
        while (IsOp(".") && PeekTok().Type is TokenType.Identifier or TokenType.QuotedIdentifier && Progress(ref prog106))
        {
            Next();
            parts.Add(ParseIdentifier());
        }
        return parts;
    }

    private ColumnReference ParseColumnReferenceOnly()
    {
        var s = Cur;
        var cr = new ColumnReference { Parts = ParseDottedName() };
        return Fin(cr, s);
    }
}
