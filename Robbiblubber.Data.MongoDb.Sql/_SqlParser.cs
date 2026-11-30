namespace Robbiblubber.Data.MongoDb.Sql;

using System.Globalization;



/// <summary>This class parses the supported SQL subset (SELECT) into statements.</summary>
internal sealed class _SqlParser
{
    //#H private constants

    /// <summary>Reserved keywords (not allowed as unquoted names or aliases).</summary>
    private static readonly HashSet<string> _RESERVED = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "DISTINCT", "ALL", "FROM", "WHERE", "GROUP", "BY", "HAVING", "ORDER", "ASC", "DESC", "LIMIT", "OFFSET", "FETCH",
        "AND", "OR", "NOT", "IN", "LIKE", "ILIKE", "BETWEEN", "IS", "NULL", "TRUE", "FALSE", "AS", "ESCAPE", "ON", "USING",
        "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "OUTER", "CROSS", "NATURAL", "UNION", "EXCEPT", "INTERSECT", "CASE", "WHEN",
        "THEN", "ELSE", "END", "EXISTS", "WINDOW", "OVER", "INTO", "SET", "VALUES", "DEFAULT", "RETURNING"
    };

    /// <summary>Keywords that start a JOIN.</summary>
    private static readonly string[] _JOINS = ["JOIN", "INNER", "LEFT", "RIGHT", "FULL", "CROSS", "NATURAL", "OUTER"];



    //#H private members

    /// <summary>Tokens.</summary>
    private readonly List<_SqlToken> _Tokens;

    /// <summary>Position.</summary>
    private int _Pos;



    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="tokens">Tokens.</param>
    private _SqlParser(List<_SqlToken> tokens)
    {
        _Tokens = tokens;
    }



    //#H internal static methods

    /// <summary>Returns if a text starts with an SQL statement keyword (comments are skipped).</summary>
    /// <param name="text">Text.</param>
    /// <returns>Returns TRUE if the text starts with SELECT, INSERT INTO, UPDATE name or DELETE FROM, otherwise returns FALSE.</returns>
    internal static bool _IsSql(string text)
    {
        try
        {
            List<_SqlToken> t = _SqlTokenizer._Tokenize(text);
            return _StartsStatement(t, 0);
        }
        catch(MongoDbSyntaxException) { return false; }
    }



    //#H private static methods

    /// <summary>Returns if tokens start a supported statement: SELECT, INSERT INTO, UPDATE followed by a name, or DELETE FROM.</summary>
    /// <param name="tokens">Tokens.</param>
    /// <param name="index">Index of the first token.</param>
    /// <returns>Returns TRUE if the tokens start a statement.</returns>
    private static bool _StartsStatement(List<_SqlToken> tokens, int index)
    {
        _SqlToken _At(int n) { return tokens[Math.Min(index + n, tokens.Count - 1)]; }

        if(_At(0).Is("SELECT")) { return true; }
        if(_At(0).Is("INSERT")) { return _At(1).Is("INTO"); }
        if(_At(0).Is("DELETE")) { return _At(1).Is("FROM"); }
        if(_At(0).Is("UPDATE")) { return (_At(1).Kind is _SqlTokenKind.IDENTIFIER or _SqlTokenKind.QUOTED) && (!_At(2).IsSymbol("(")) && (!_At(2).IsSymbol("=")); }
        return false;
    }


    /// <summary>Parses a text into statements.</summary>
    /// <param name="text">Text.</param>
    /// <returns>Returns the statements with their source position.</returns>
    /// <exception cref="MongoDbSyntaxException">The text is invalid or uses an unsupported construct.</exception>
    internal static List<(_SqlStatement Statement, int Offset, int Length)> _Parse(string text)
    {
        _SqlParser p = new(_SqlTokenizer._Tokenize(text));
        List<(_SqlStatement, int, int)> rval = [];

        while(true)
        {
            while(p._Current.IsSymbol(";")) { p._Pos++; }
            if(p._Current.Kind == _SqlTokenKind.EOF) { break; }

            _SqlToken first = p._Current;
            if(!_StartsStatement(p._Tokens, p._Pos))
            {
                if(first.Is("INSERT") || first.Is("UPDATE") || first.Is("DELETE"))
                {
                    if(rval.Count == 0) { throw new MongoDbSyntaxException("Not an SQL statement.", 1, 1); }
                    throw p._Error(first.Text.ToUpperInvariant() + (first.Is("INSERT") ? " INTO" : first.Is("DELETE") ? " FROM" : " collection") + " expected.", first);
                }
                if(first.Is("MERGE") || first.Is("REPLACE") || first.Is("UPSERT"))
                {
                    throw p._Error(first.Text.ToUpperInvariant() + " is not supported; use INSERT, UPDATE or DELETE.", first);
                }
                if(first.Is("CREATE") || first.Is("ALTER") || first.Is("DROP") || first.Is("TRUNCATE") || first.Is("RENAME"))
                {
                    throw p._Error("DDL statements (" + first.Text.ToUpperInvariant() + ") are not supported.", first);
                }
                if(first.Is("BEGIN") || first.Is("START") || first.Is("COMMIT") || first.Is("ROLLBACK") || first.Is("SAVEPOINT"))
                {
                    throw p._Error("Transaction statements (" + first.Text.ToUpperInvariant() + ") are not supported.", first);
                }
                if(first.Is("WITH")) { throw p._Error("WITH (common table expressions) is not supported.", first); }
                if(rval.Count == 0) { throw new MongoDbSyntaxException("Not an SQL statement.", 1, 1); }
                throw p._Error("SELECT, INSERT, UPDATE or DELETE expected.", first);
            }

            _SqlStatement s = (first.Is("SELECT") ? p._ParseSelect() : first.Is("INSERT") ? p._ParseInsert() : first.Is("UPDATE") ? p._ParseUpdate() : p._ParseDelete());
            _SqlToken end = p._Tokens[p._Pos - 1];
            rval.Add((s, first.Offset, (end.Offset + end.Length - first.Offset)));

            if(p._Current.IsSymbol(";")) { continue; }
            if(p._Current.Kind == _SqlTokenKind.EOF) { break; }
            throw p._Unexpected();
        }
        return rval;
    }



    //#H private properties

    /// <summary>Gets the current token.</summary>
    private _SqlToken _Current
    {
        get { return _Tokens[_Pos]; }
    }



    //#H private methods

    /// <summary>Returns a token ahead of the current token.</summary>
    /// <param name="n">Distance.</param>
    /// <returns>Returns the token (the EOF token at the end).</returns>
    private _SqlToken _Peek(int n)
    {
        return _Tokens[Math.Min(_Pos + n, _Tokens.Count - 1)];
    }


    /// <summary>Creates a syntax error.</summary>
    /// <param name="message">Message.</param>
    /// <param name="token">Token or NULL for the current token.</param>
    /// <returns>Returns the exception.</returns>
    private MongoDbSyntaxException _Error(string message, _SqlToken? token = null)
    {
        token ??= _Current;
        return new MongoDbSyntaxException(message, token.Line, token.Column);
    }


    /// <summary>Creates an error for an unexpected token, naming unsupported constructs.</summary>
    /// <returns>Returns the exception.</returns>
    private MongoDbSyntaxException _Unexpected()
    {
        _SqlToken t = _Current;
        if(t.Kind == _SqlTokenKind.EOF) { return _Error("Unexpected end of statement."); }
        if(t.Is("RIGHT") || t.Is("FULL")) { return _Error(t.Text.ToUpperInvariant() + " JOIN is not supported; use INNER JOIN or LEFT JOIN."); }
        if(t.Is("CROSS") || t.Is("NATURAL")) { return _Error(t.Text.ToUpperInvariant() + " JOIN is not supported; use JOIN … ON."); }
        if(_JOINS.Any(t.Is)) { return _Error("Unexpected " + t + "."); }
        if(t.Is("UNION") || t.Is("EXCEPT") || t.Is("INTERSECT")) { return _Error(t.Text.ToUpperInvariant() + " is not supported."); }
        if(t.Is("WINDOW") || t.Is("OVER")) { return _Error("Window functions are not supported."); }
        if(t.Is("INTO")) { return _Error("SELECT INTO is not supported."); }
        return _Error("Unexpected " + t + ".");
    }


    /// <summary>Consumes a keyword if it is the current token.</summary>
    /// <param name="keyword">Keyword.</param>
    /// <returns>Returns TRUE if the keyword was consumed.</returns>
    private bool _Accept(string keyword)
    {
        if(!_Current.Is(keyword)) { return false; }
        _Pos++;
        return true;
    }


    /// <summary>Consumes a symbol if it is the current token.</summary>
    /// <param name="symbol">Symbol.</param>
    /// <returns>Returns TRUE if the symbol was consumed.</returns>
    private bool _AcceptSymbol(string symbol)
    {
        if(!_Current.IsSymbol(symbol)) { return false; }
        _Pos++;
        return true;
    }


    /// <summary>Consumes a keyword.</summary>
    /// <param name="keyword">Keyword.</param>
    /// <exception cref="MongoDbSyntaxException">The current token is not the keyword.</exception>
    private void _Expect(string keyword)
    {
        if(!_Accept(keyword)) { throw _Error(keyword + " expected."); }
    }


    /// <summary>Consumes a symbol.</summary>
    /// <param name="symbol">Symbol.</param>
    /// <exception cref="MongoDbSyntaxException">The current token is not the symbol.</exception>
    private void _ExpectSymbol(string symbol)
    {
        if(!_AcceptSymbol(symbol)) { throw _Error("'" + symbol + "' expected."); }
    }


    /// <summary>Returns if the current token is a name (an unreserved identifier or a quoted identifier).</summary>
    /// <returns>Returns TRUE if the current token is a name.</returns>
    private bool _IsName()
    {
        return ((_Current.Kind == _SqlTokenKind.QUOTED) || ((_Current.Kind == _SqlTokenKind.IDENTIFIER) && (!_RESERVED.Contains(_Current.Text))));
    }


    /// <summary>Reads a name.</summary>
    /// <param name="what">What is expected (for the error message).</param>
    /// <returns>Returns the name.</returns>
    /// <exception cref="MongoDbSyntaxException">The current token is not a name.</exception>
    private string _Name(string what)
    {
        if(!_IsName())
        {
            if(_Current.Kind == _SqlTokenKind.IDENTIFIER) { throw _Error("'" + _Current.Text + "' is a reserved word; quote it (\"" + _Current.Text + "\") to use it as " + what + "."); }
            throw _Error(char.ToUpper(what[0]) + what[1..] + " expected.");
        }
        return _Tokens[_Pos++].Text;
    }


    /// <summary>Reads an optional alias (<c>AS name</c> or <c>name</c>).</summary>
    /// <returns>Returns the alias or NULL.</returns>
    private string? _Alias()
    {
        if(_Accept("AS")) { return _Name("an alias"); }
        if(_IsName()) { return _Tokens[_Pos++].Text; }
        return null;
    }


    /// <summary>Parses a SELECT statement (the current token is SELECT).</summary>
    /// <returns>Returns the statement.</returns>
    private _SqlStatement _ParseSelect()
    {
        _SqlStatement rval = new() { Token = _Current };
        _Pos++;

        if(_Accept("DISTINCT")) { rval.Distinct = true; } else { _Accept("ALL"); }
        if(_Current.Is("TOP")) { throw _Error("TOP is not supported; use LIMIT."); }

        do
        {
            rval.Items.Add(_ParseSelectItem());
        }
        while(_AcceptSymbol(","));

        if(!_Accept("FROM"))
        {
            if(_Current.Kind == _SqlTokenKind.EOF) { throw _Error("FROM expected."); }
            throw _Unexpected();
        }
        _ParseSource(rval);

        if(_Accept("WHERE")) { rval.Where = _ParseExpression(); }
        if(_Accept("GROUP"))
        {
            _Expect("BY");
            do
            {
                rval.GroupBy.Add(_ParseExpression());
            }
            while(_AcceptSymbol(","));
        }
        if(_Accept("HAVING")) { rval.Having = _ParseExpression(); }
        if(_Accept("ORDER"))
        {
            _Expect("BY");
            do
            {
                _SqlNode e = _ParseExpression();
                bool desc = false;
                if(_Accept("DESC")) { desc = true; } else { _Accept("ASC"); }
                if(_Current.Is("NULLS")) { throw _Error("NULLS FIRST/LAST is not supported (MongoDB sorts NULL and missing values first)."); }
                rval.OrderBy.Add(new(e, desc));
            }
            while(_AcceptSymbol(","));
        }

        if(_Accept("LIMIT"))
        {
            rval.Limit = _ParseCount("LIMIT");
            if(_AcceptSymbol(",")) { throw _Error("LIMIT offset, count is not supported; use LIMIT count OFFSET offset."); }
            if(_Accept("OFFSET")) { rval.Offset = _ParseCount("OFFSET"); }
        }
        else if(_Accept("OFFSET"))
        {
            rval.Offset = _ParseCount("OFFSET");
            if(!_Accept("ROWS")) { _Accept("ROW"); }
            if(_Accept("FETCH"))
            {
                if(!_Accept("FIRST")) { _Expect("NEXT"); }
                rval.Limit = _ParseCount("FETCH");
                if(!_Accept("ROWS")) { _Expect("ROW"); }
                _Expect("ONLY");
            }
            else if(_Accept("LIMIT")) { rval.Limit = _ParseCount("LIMIT"); }
        }
        else if(_Accept("FETCH"))
        {
            if(!_Accept("FIRST")) { _Expect("NEXT"); }
            rval.Limit = _ParseCount("FETCH");
            if(!_Accept("ROWS")) { _Expect("ROW"); }
            _Expect("ONLY");
        }

        return rval;
    }


    /// <summary>Parses an INSERT statement (the current token is INSERT).</summary>
    /// <returns>Returns the statement.</returns>
    private _SqlStatement _ParseInsert()
    {
        _SqlStatement rval = new() { Token = _Current, Kind = _SqlStatementKind.INSERT };
        _Pos += 2;
        _ParseTarget(rval);

        if(!_AcceptSymbol("("))
        {
            if(_Current.Is("SELECT") || _Current.Is("VALUES")) { throw _Error("INSERT needs a column list: INSERT INTO collection (a, b) VALUES (…)."); }
            throw _Error("'(' expected.");
        }
        do
        {
            rval.Columns.Add(_ParsePath());
        }
        while(_AcceptSymbol(","));
        _ExpectSymbol(")");

        if(_Current.Is("SELECT")) { throw _Error("INSERT … SELECT is not supported."); }
        if(_Current.Is("DEFAULT")) { throw _Error("DEFAULT VALUES is not supported."); }
        _Expect("VALUES");
        do
        {
            _SqlToken open = _Current;
            _ExpectSymbol("(");
            List<_SqlNode> row = [];
            do
            {
                if(_Current.Is("DEFAULT")) { throw _Error("DEFAULT is not supported; leave the column out."); }
                if(_Current.Is("SELECT")) { throw _Error("Subqueries are not supported."); }
                row.Add(_ParseExpression());
            }
            while(_AcceptSymbol(","));
            _ExpectSymbol(")");
            if(row.Count != rval.Columns.Count)
            {
                throw _Error("The row has " + row.Count + " values for " + rval.Columns.Count + " columns.", open);
            }
            rval.Rows.Add(row);
        }
        while(_AcceptSymbol(","));

        _CheckDmlEnd();
        return rval;
    }


    /// <summary>Parses an UPDATE statement (the current token is UPDATE).</summary>
    /// <returns>Returns the statement.</returns>
    private _SqlStatement _ParseUpdate()
    {
        _SqlStatement rval = new() { Token = _Current, Kind = _SqlStatementKind.UPDATE };
        _Pos++;
        _ParseTarget(rval);
        rval.Alias = _Alias();
        if(_Current.IsSymbol(",") || _JOINS.Any(_Current.Is)) { throw _Error("UPDATE with JOINs or several collections is not supported."); }

        _Expect("SET");
        do
        {
            if(_Current.IsSymbol("(")) { throw _Error("Row assignments (SET (a, b) = …) are not supported."); }
            _SqlPath path = _ParsePath();
            _ExpectSymbol("=");
            if(_Current.Is("DEFAULT")) { throw _Error("DEFAULT is not supported."); }
            if(_Current.Is("SELECT") || (_Current.IsSymbol("(") && _Peek(1).Is("SELECT"))) { throw _Error("Subqueries are not supported."); }
            rval.Assignments.Add((path, _ParseExpression()));
        }
        while(_AcceptSymbol(","));

        if(_Current.Is("FROM")) { throw _Error("UPDATE … FROM is not supported."); }
        if(_Accept("WHERE")) { rval.Where = _ParseExpression(); }
        _CheckDmlEnd();
        return rval;
    }


    /// <summary>Parses a DELETE statement (the current token is DELETE).</summary>
    /// <returns>Returns the statement.</returns>
    private _SqlStatement _ParseDelete()
    {
        _SqlStatement rval = new() { Token = _Current, Kind = _SqlStatementKind.DELETE };
        _Pos += 2;
        _ParseTarget(rval);
        rval.Alias = _Alias();
        if(_Current.IsSymbol(",") || _JOINS.Any(_Current.Is) || _Current.Is("USING")) { throw _Error("DELETE with JOINs or several collections is not supported."); }

        if(_Accept("WHERE")) { rval.Where = _ParseExpression(); }
        _CheckDmlEnd();
        return rval;
    }


    /// <summary>Throws errors for unsupported clauses at the end of INSERT, UPDATE and DELETE.</summary>
    /// <exception cref="MongoDbSyntaxException">The statement has an unsupported clause.</exception>
    private void _CheckDmlEnd()
    {
        if(_Current.Is("RETURNING") || _Current.Is("OUTPUT")) { throw _Error(_Current.Text.ToUpperInvariant() + " is not supported."); }
        if(_Current.Is("ON")) { throw _Error("ON CONFLICT / ON DUPLICATE KEY is not supported."); }
        if(_Current.Is("ORDER") || _Current.Is("LIMIT")) { throw _Error(_Current.Text.ToUpperInvariant() + " is not supported in INSERT, UPDATE and DELETE."); }
    }


    /// <summary>Parses a LIMIT or OFFSET value (a non-negative integer or a parameter).</summary>
    /// <param name="clause">Clause name.</param>
    /// <returns>Returns the value node.</returns>
    private _SqlNode _ParseCount(string clause)
    {
        _SqlToken t = _Current;
        if(t.Kind == _SqlTokenKind.PARAMETER) { _Pos++; return new _SqlParameter(t); }
        if((t.Kind == _SqlTokenKind.NUMBER) && int.TryParse(t.Text, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            _Pos++;
            return new _SqlLiteral(t, _SqlLiteralKind.NUMBER, t.Text);
        }
        throw _Error(clause + " needs a non-negative integer or a parameter.");
    }


    /// <summary>Parses a select list item.</summary>
    /// <returns>Returns the item.</returns>
    private _SqlSelectItem _ParseSelectItem()
    {
        _SqlToken t = _Current;
        if(t.IsSymbol("*")) { _Pos++; return new(new _SqlStar(t, null), null); }
        if(((t.Kind == _SqlTokenKind.IDENTIFIER) || (t.Kind == _SqlTokenKind.QUOTED)) && _Peek(1).IsSymbol(".") && _Peek(2).IsSymbol("*"))
        {
            _Pos += 3;
            return new(new _SqlStar(t, t.Text), null);
        }
        _SqlNode e = _ParseExpression();
        return new(e, _Alias());
    }


    /// <summary>Parses the FROM source.</summary>
    /// <param name="select">Statement.</param>
    private void _ParseSource(_SqlStatement select)
    {
        if(_Current.IsSymbol("(")) { throw _Error("Subqueries are not supported."); }
        _ParseTarget(select);
        select.Alias = _Alias();

        while(true)
        {
            if(_Current.IsSymbol(",")) { throw _Error("Several collections in FROM are not supported; use JOIN … ON."); }
            _SqlToken t = _Current;
            bool left = false;
            if(_Accept("LEFT")) { left = true; _Accept("OUTER"); _Expect("JOIN"); }
            else if(_Accept("INNER")) { _Expect("JOIN"); }
            else if(!_Accept("JOIN"))
            {
                if(_JOINS.Any(_Current.Is)) { throw _Unexpected(); }
                break;
            }

            if(_Current.IsSymbol("(")) { throw _Error("Subqueries are not supported."); }
            _SqlStatement target = new();
            _ParseTarget(target);
            _SqlJoin join = new() { Token = t, Left = left, Database = target.Database, Collection = target.Collection, Alias = _Alias() };
            if(_Current.Is("USING")) { throw _Error("USING is not supported; use ON."); }
            _Expect("ON");
            join.On = _ParseExpression();
            select.Joins.Add(join);
        }
    }


    /// <summary>Parses a collection name (<c>collection</c>, <c>database.collection</c> or <c>db.collection</c>).</summary>
    /// <param name="statement">Statement.</param>
    private void _ParseTarget(_SqlStatement statement)
    {
        _SqlStatement select = statement;
        bool current = ((_Current.Kind == _SqlTokenKind.IDENTIFIER) && (_Current.Text == "db"));
        string name = _Name("a collection name");
        if(_AcceptSymbol("."))
        {
            select.Database = (current ? null : name);    // db.people is the current database, as in the shell
            name = _Name("a collection name");
            if(_Current.IsSymbol(".")) { throw _Error("A collection is named collection or database.collection; quote names that contain dots (\"fs.files\")."); }
        }
        select.Collection = name;
    }


    /// <summary>Parses an expression.</summary>
    /// <returns>Returns the expression.</returns>
    private _SqlNode _ParseExpression()
    {
        _SqlNode rval = _ParseAnd();
        while(_Current.Is("OR"))
        {
            _SqlToken t = _Tokens[_Pos++];
            rval = new _SqlBinary(t, "OR", rval, _ParseAnd());
        }
        return rval;
    }


    /// <summary>Parses an AND expression.</summary>
    /// <returns>Returns the expression.</returns>
    private _SqlNode _ParseAnd()
    {
        _SqlNode rval = _ParseNot();
        while(_Current.Is("AND"))
        {
            _SqlToken t = _Tokens[_Pos++];
            rval = new _SqlBinary(t, "AND", rval, _ParseNot());
        }
        return rval;
    }


    /// <summary>Parses a NOT expression.</summary>
    /// <returns>Returns the expression.</returns>
    private _SqlNode _ParseNot()
    {
        if(_Current.Is("NOT"))
        {
            _SqlToken t = _Tokens[_Pos++];
            return new _SqlUnary(t, "NOT", _ParseNot());
        }
        return _ParsePredicate();
    }


    /// <summary>Parses a comparison or predicate.</summary>
    /// <returns>Returns the expression.</returns>
    private _SqlNode _ParsePredicate()
    {
        _SqlNode left = _ParseAdditive();
        _SqlToken t = _Current;

        if(t.Kind == _SqlTokenKind.SYMBOL)
        {
            string? op = t.Text switch
            {
                "=" => "=", "<>" => "<>", "!=" => "<>", "<" => "<", "<=" => "<=", ">" => ">", ">=" => ">=", _ => null
            };
            if(op != null)
            {
                _Pos++;
                if(_Current.Is("ANY") || _Current.Is("ALL") || _Current.Is("SOME")) { throw _Error("Subqueries are not supported."); }
                _SqlNode right = _ParseAdditive();
                if(_Current.Kind == _SqlTokenKind.SYMBOL && (_Current.Text is "=" or "<>" or "!=" or "<" or "<=" or ">" or ">="))
                {
                    throw _Error("Comparisons cannot be chained; use AND.");
                }
                return new _SqlBinary(t, op, left, right);
            }
            return left;
        }

        bool not = false;
        if(t.Is("NOT") && (_Peek(1).Is("IN") || _Peek(1).Is("LIKE") || _Peek(1).Is("ILIKE") || _Peek(1).Is("BETWEEN")))
        {
            not = true;
            _Pos++;
            t = _Current;
        }

        if(_Accept("IN"))
        {
            _ExpectSymbol("(");
            if(_Current.Is("SELECT")) { throw _Error("Subqueries are not supported."); }
            List<_SqlNode> items = [];
            do
            {
                items.Add(_ParseAdditive());
            }
            while(_AcceptSymbol(","));
            _ExpectSymbol(")");
            return new _SqlIn(t, left, items, not);
        }
        if(_Current.Is("LIKE") || _Current.Is("ILIKE"))
        {
            bool ic = _Current.Is("ILIKE");
            _Pos++;
            _SqlToken p = _Current;
            if(p.Kind != _SqlTokenKind.STRING) { throw _Error("LIKE needs a string literal as pattern."); }
            _Pos++;
            char esc = '\0';
            if(_Accept("ESCAPE"))
            {
                if((_Current.Kind != _SqlTokenKind.STRING) || (_Current.Text.Length != 1)) { throw _Error("ESCAPE needs a string of one character."); }
                esc = _Tokens[_Pos++].Text[0];
            }
            return new _SqlLike(t, left, p.Text, esc, ic, not);
        }
        if(_Accept("BETWEEN"))
        {
            if(_Current.Is("SYMMETRIC") || _Current.Is("ASYMMETRIC")) { throw _Error("BETWEEN SYMMETRIC is not supported."); }
            _SqlNode low = _ParseAdditive();
            _Expect("AND");
            _SqlNode high = _ParseAdditive();
            return new _SqlBetween(t, left, low, high, not);
        }
        if(_Accept("IS"))
        {
            bool n = _Accept("NOT");
            if(_Accept("NULL")) { return new _SqlIs(t, left, false, n); }
            if(_Accept("MISSING")) { return new _SqlIs(t, left, true, n); }
            if(_Current.Is("TRUE") || _Current.Is("FALSE")) { throw _Error("IS TRUE/FALSE is not supported; use = TRUE or = FALSE."); }
            throw _Error("NULL or MISSING expected.");
        }
        return left;
    }


    /// <summary>Parses an additive expression (+, -, ||).</summary>
    /// <returns>Returns the expression.</returns>
    private _SqlNode _ParseAdditive()
    {
        _SqlNode rval = _ParseMultiplicative();
        while(_Current.IsSymbol("+") || _Current.IsSymbol("-") || _Current.IsSymbol("||"))
        {
            _SqlToken t = _Tokens[_Pos++];
            rval = new _SqlBinary(t, t.Text, rval, _ParseMultiplicative());
        }
        return rval;
    }


    /// <summary>Parses a multiplicative expression (*, /, %).</summary>
    /// <returns>Returns the expression.</returns>
    private _SqlNode _ParseMultiplicative()
    {
        _SqlNode rval = _ParseUnary();
        while(_Current.IsSymbol("*") || _Current.IsSymbol("/") || _Current.IsSymbol("%"))
        {
            _SqlToken t = _Tokens[_Pos++];
            rval = new _SqlBinary(t, t.Text, rval, _ParseUnary());
        }
        return rval;
    }


    /// <summary>Parses a unary expression.</summary>
    /// <returns>Returns the expression.</returns>
    private _SqlNode _ParseUnary()
    {
        if(_Current.IsSymbol("-"))
        {
            _SqlToken t = _Tokens[_Pos++];
            _SqlNode e = _ParseUnary();
            if((e is _SqlLiteral l) && (l.Kind == _SqlLiteralKind.NUMBER))
            {
                return new _SqlLiteral(t, _SqlLiteralKind.NUMBER, (l.Value.StartsWith('-') ? l.Value[1..] : ("-" + l.Value)));
            }
            return new _SqlUnary(t, "-", e);
        }
        if(_AcceptSymbol("+")) { return _ParseUnary(); }
        return _ParsePrimary();
    }


    /// <summary>Parses a primary expression.</summary>
    /// <returns>Returns the expression.</returns>
    private _SqlNode _ParsePrimary()
    {
        _SqlToken t = _Current;
        switch(t.Kind)
        {
            case _SqlTokenKind.NUMBER:
                _Pos++;
                return new _SqlLiteral(t, _SqlLiteralKind.NUMBER, t.Text);
            case _SqlTokenKind.STRING:
                _Pos++;
                return new _SqlLiteral(t, _SqlLiteralKind.STRING, t.Text);
            case _SqlTokenKind.PARAMETER:
                _Pos++;
                return new _SqlParameter(t);
            case _SqlTokenKind.QUOTED:
                return _ParsePath();
            case _SqlTokenKind.SYMBOL:
                if(t.IsSymbol("("))
                {
                    _Pos++;
                    if(_Current.Is("SELECT")) { throw _Error("Subqueries are not supported."); }
                    _SqlNode e = _ParseExpression();
                    if(_Current.IsSymbol(",")) { throw _Error("Row values are not supported."); }
                    _ExpectSymbol(")");
                    return e;
                }
                break;
            case _SqlTokenKind.IDENTIFIER:
                if(t.Is("NULL")) { _Pos++; return new _SqlLiteral(t, _SqlLiteralKind.NULL, "null"); }
                if(t.Is("TRUE")) { _Pos++; return new _SqlLiteral(t, _SqlLiteralKind.BOOLEAN, "true"); }
                if(t.Is("FALSE")) { _Pos++; return new _SqlLiteral(t, _SqlLiteralKind.BOOLEAN, "false"); }
                if((t.Is("DATE") || t.Is("TIMESTAMP")) && (_Peek(1).Kind == _SqlTokenKind.STRING))
                {
                    _SqlToken v = _Peek(1);
                    if(!DateTimeOffset.TryParse(v.Text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _))
                    {
                        throw _Error("Invalid date '" + v.Text + "'.", v);
                    }
                    _Pos += 2;
                    return new _SqlLiteral(t, _SqlLiteralKind.DATE, v.Text);
                }
                if(t.Is("CASE")) { throw _Error("CASE is not supported."); }
                if(t.Is("EXISTS")) { throw _Error("Subqueries are not supported."); }
                if(t.Is("CAST") && _Peek(1).IsSymbol("(")) { throw _Error("CAST is not supported."); }
                if(_Peek(1).IsSymbol("(") && (!_RESERVED.Contains(t.Text))) { return _ParseCall(); }
                if(_RESERVED.Contains(t.Text)) { throw _Unexpected(); }
                return _ParsePath();
        }
        throw _Unexpected();
    }


    /// <summary>Parses a field path.</summary>
    /// <returns>Returns the path.</returns>
    private _SqlPath _ParsePath()
    {
        _SqlToken t = _Current;
        List<string> segs = [_Name("a field name")];
        while(_Current.IsSymbol(".") && (_Peek(1).Kind is _SqlTokenKind.IDENTIFIER or _SqlTokenKind.QUOTED or _SqlTokenKind.NUMBER))
        {
            _Pos++;
            if(_Current.Kind == _SqlTokenKind.NUMBER)
            {
                if(!_Current.Text.All(char.IsDigit)) { throw _Error("Field name expected."); }
                segs.Add(_Tokens[_Pos++].Text);
            }
            else { segs.Add(_Name("a field name")); }
        }
        return new _SqlPath(t, segs);
    }


    /// <summary>Parses a function call.</summary>
    /// <returns>Returns the call.</returns>
    private _SqlNode _ParseCall()
    {
        _SqlToken t = _Tokens[_Pos];
        _Pos += 2;

        if(t.Is("OBJECTID"))
        {
            _SqlToken v = _Current;
            if((v.Kind != _SqlTokenKind.STRING) || (v.Text.Length != 24) || (!v.Text.All(Uri.IsHexDigit)))
            {
                throw _Error("ObjectId needs a string of 24 hex digits.");
            }
            _Pos++;
            _ExpectSymbol(")");
            return new _SqlLiteral(t, _SqlLiteralKind.OBJECTID, v.Text.ToLowerInvariant());
        }

        List<_SqlNode> args = [];
        bool star = false;
        if(_Current.IsSymbol("*"))
        {
            if(!t.Is("COUNT")) { throw _Error("'*' is only allowed in COUNT(*)."); }
            _Pos++;
            star = true;
        }
        else if(!_Current.IsSymbol(")"))
        {
            if(_Current.Is("DISTINCT")) { throw _Error("DISTINCT in aggregate functions is not supported."); }
            _Accept("ALL");
            do
            {
                args.Add(_ParseExpression());
            }
            while(_AcceptSymbol(","));
        }
        _ExpectSymbol(")");
        if(_Current.Is("OVER")) { throw _Unexpected(); }
        if(_Current.Is("FILTER") || _Current.Is("WITHIN")) { throw _Error(_Current.Text.ToUpperInvariant() + " is not supported."); }
        return new _SqlCall(t, args, star);
    }
}
