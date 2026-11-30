namespace Robbiblubber.Data.MongoDb.Sql;

using System.Text;



/// <summary>Token kinds.</summary>
internal enum _SqlTokenKind: int
{
    /// <summary>End of text.</summary>
    EOF = 0,

    /// <summary>Identifier or keyword.</summary>
    IDENTIFIER = 1,

    /// <summary>Quoted identifier (<c>"name"</c>, <c>`name`</c> or <c>[name]</c>).</summary>
    QUOTED = 2,

    /// <summary>String literal (<c>'text'</c>).</summary>
    STRING = 3,

    /// <summary>Number literal.</summary>
    NUMBER = 4,

    /// <summary>Parameter (<c>@name</c>).</summary>
    PARAMETER = 5,

    /// <summary>Operator or punctuation.</summary>
    SYMBOL = 6
}



/// <summary>This class represents a token.</summary>
internal sealed class _SqlToken
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="kind">Kind.</param>
    /// <param name="text">Text or value.</param>
    /// <param name="offset">Offset.</param>
    /// <param name="length">Length in the source.</param>
    /// <param name="line">Line (1-based).</param>
    /// <param name="column">Column (1-based).</param>
    public _SqlToken(_SqlTokenKind kind, string text, int offset, int length, int line, int column)
    {
        Kind = kind;
        Text = text;
        Offset = offset;
        Length = length;
        Line = line;
        Column = column;
    }



    //#H public properties

    /// <summary>Gets the token kind.</summary>
    public _SqlTokenKind Kind
    {
        get;
    }


    /// <summary>Gets the text (identifier name, string value, number text, parameter name, symbol).</summary>
    public string Text
    {
        get;
    }


    /// <summary>Gets the offset.</summary>
    public int Offset
    {
        get;
    }


    /// <summary>Gets the length in the source.</summary>
    public int Length
    {
        get;
    }


    /// <summary>Gets the line (1-based).</summary>
    public int Line
    {
        get;
    }


    /// <summary>Gets the column (1-based).</summary>
    public int Column
    {
        get;
    }



    //#H public methods

    /// <summary>Returns if the token is a keyword (an unquoted identifier, case-insensitive).</summary>
    /// <param name="keyword">Keyword in upper case.</param>
    /// <returns>Returns TRUE if the token is the keyword, otherwise returns FALSE.</returns>
    public bool Is(string keyword)
    {
        return ((Kind == _SqlTokenKind.IDENTIFIER) && string.Equals(Text, keyword, StringComparison.OrdinalIgnoreCase));
    }


    /// <summary>Returns if the token is a symbol.</summary>
    /// <param name="symbol">Symbol.</param>
    /// <returns>Returns TRUE if the token is the symbol, otherwise returns FALSE.</returns>
    public bool IsSymbol(string symbol)
    {
        return ((Kind == _SqlTokenKind.SYMBOL) && (Text == symbol));
    }



    //#H [override] object

    /// <summary>Returns a string representation of this instance.</summary>
    /// <returns>Returns a string representation of this instance.</returns>
    public override string ToString()
    {
        return Kind switch
        {
            _SqlTokenKind.EOF => "end of text",
            _SqlTokenKind.STRING => "'" + Text + "'",
            _SqlTokenKind.PARAMETER => "@" + Text,
            _SqlTokenKind.QUOTED => "\"" + Text + "\"",
            _ => "'" + Text + "'"
        };
    }
}



/// <summary>This class splits SQL text into tokens.</summary>
internal sealed class _SqlTokenizer
{
    //#H private constants

    /// <summary>Symbols (longest first).</summary>
    private static readonly string[] _SYMBOLS = ["<>", "!=", "<=", ">=", "||", "=", "<", ">", "+", "-", "*", "/", "%", "(", ")", ",", ".", ";"];



    //#H private members

    /// <summary>Source text.</summary>
    private readonly string _Source;

    /// <summary>Position.</summary>
    private int _Pos;

    /// <summary>Line.</summary>
    private int _Line = 1;

    /// <summary>Column.</summary>
    private int _Column = 1;



    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="source">Source text.</param>
    private _SqlTokenizer(string source)
    {
        _Source = source;
    }



    //#H internal static methods

    /// <summary>Splits a text into tokens.</summary>
    /// <param name="source">Source text.</param>
    /// <returns>Returns the tokens, ending with an <see cref="_SqlTokenKind.EOF"/> token.</returns>
    /// <exception cref="MongoDbSyntaxException">The text contains an invalid token.</exception>
    internal static List<_SqlToken> _Tokenize(string source)
    {
        _SqlTokenizer t = new(source ?? "");
        List<_SqlToken> rval = [];
        while(true)
        {
            _SqlToken i = t._Next();
            rval.Add(i);
            if(i.Kind == _SqlTokenKind.EOF) { break; }
        }
        return rval;
    }



    //#H private methods

    /// <summary>Returns a character ahead of the position.</summary>
    /// <param name="n">Distance.</param>
    /// <returns>Returns the character or '\0' at the end of the text.</returns>
    private char _Peek(int n = 0)
    {
        return (((_Pos + n) < _Source.Length) ? _Source[_Pos + n] : '\0');
    }


    /// <summary>Moves to the next character.</summary>
    private void _Advance()
    {
        if(_Source[_Pos] == '\n') { _Line++; _Column = 1; } else { _Column++; }
        _Pos++;
    }


    /// <summary>Skips white space and comments.</summary>
    /// <exception cref="MongoDbSyntaxException">A comment is not terminated.</exception>
    private void _SkipSpace()
    {
        while(_Pos < _Source.Length)
        {
            char c = _Source[_Pos];
            if(char.IsWhiteSpace(c)) { _Advance(); }
            else if((c == '-') && (_Peek(1) == '-'))
            {
                while((_Pos < _Source.Length) && (_Source[_Pos] != '\n')) { _Advance(); }
            }
            else if((c == '/') && (_Peek(1) == '*'))
            {
                int line = _Line, col = _Column;
                _Advance(); _Advance();
                while(!((_Peek() == '*') && (_Peek(1) == '/')))
                {
                    if(_Pos >= _Source.Length) { throw new MongoDbSyntaxException("Unterminated comment.", line, col); }
                    _Advance();
                }
                _Advance(); _Advance();
            }
            else { break; }
        }
    }


    /// <summary>Reads the next token.</summary>
    /// <returns>Returns the token.</returns>
    /// <exception cref="MongoDbSyntaxException">The text contains an invalid token.</exception>
    private _SqlToken _Next()
    {
        _SkipSpace();
        int start = _Pos, line = _Line, col = _Column;
        if(_Pos >= _Source.Length) { return new(_SqlTokenKind.EOF, "", start, 0, line, col); }

        char c = _Source[_Pos];
        if(char.IsLetter(c) || (c == '_') || (c == '$'))
        {
            while(char.IsLetterOrDigit(_Peek()) || (_Peek() == '_') || (_Peek() == '$')) { _Advance(); }
            return new(_SqlTokenKind.IDENTIFIER, _Source[start.._Pos], start, (_Pos - start), line, col);
        }
        if(char.IsDigit(c) || ((c == '.') && char.IsDigit(_Peek(1))))
        {
            while(char.IsDigit(_Peek())) { _Advance(); }
            if((_Peek() == '.') && char.IsDigit(_Peek(1))) { _Advance(); while(char.IsDigit(_Peek())) { _Advance(); } }
            if(((_Peek() == 'e') || (_Peek() == 'E')) && (char.IsDigit(_Peek(1)) || (((_Peek(1) == '+') || (_Peek(1) == '-')) && char.IsDigit(_Peek(2)))))
            {
                _Advance(); _Advance();
                while(char.IsDigit(_Peek())) { _Advance(); }
            }
            if(char.IsLetter(_Peek()) || (_Peek() == '_')) { throw new MongoDbSyntaxException("Invalid number.", line, col); }
            return new(_SqlTokenKind.NUMBER, _Source[start.._Pos], start, (_Pos - start), line, col);
        }
        if(c == '@')
        {
            _Advance();
            int s = _Pos;
            while(char.IsLetterOrDigit(_Peek()) || (_Peek() == '_')) { _Advance(); }
            if(_Pos == s) { throw new MongoDbSyntaxException("Parameter name expected after '@'.", line, col); }
            return new(_SqlTokenKind.PARAMETER, _Source[s.._Pos], start, (_Pos - start), line, col);
        }
        if(c == '\'') { return new(_SqlTokenKind.STRING, _ReadQuoted('\'', "string"), start, (_Pos - start), line, col); }
        if(c == '"') { return new(_SqlTokenKind.QUOTED, _ReadQuoted('"', "identifier"), start, (_Pos - start), line, col); }
        if(c == '`') { return new(_SqlTokenKind.QUOTED, _ReadQuoted('`', "identifier"), start, (_Pos - start), line, col); }
        if(c == '[') { return new(_SqlTokenKind.QUOTED, _ReadQuoted(']', "identifier"), start, (_Pos - start), line, col); }

        foreach(string i in _SYMBOLS)
        {
            if(string.CompareOrdinal(_Source, _Pos, i, 0, i.Length) == 0)
            {
                for(int k = 0; k < i.Length; k++) { _Advance(); }
                return new(_SqlTokenKind.SYMBOL, i, start, i.Length, line, col);
            }
        }
        throw new MongoDbSyntaxException("Unexpected character '" + c + "'.", line, col);
    }


    /// <summary>Reads a quoted string or identifier. A doubled closing quote stands for the quote itself.</summary>
    /// <param name="close">Closing quote.</param>
    /// <param name="what">What is read (for the error message).</param>
    /// <returns>Returns the text without quotes.</returns>
    /// <exception cref="MongoDbSyntaxException">The text is not terminated.</exception>
    private string _ReadQuoted(char close, string what)
    {
        int line = _Line, col = _Column;
        _Advance();
        StringBuilder rval = new();
        while(true)
        {
            if(_Pos >= _Source.Length) { throw new MongoDbSyntaxException("Unterminated " + what + ".", line, col); }
            char c = _Source[_Pos];
            _Advance();
            if(c == close)
            {
                if(_Peek() != close) { break; }
                _Advance();
            }
            rval.Append(c);
        }
        if((what == "identifier") && (rval.Length == 0)) { throw new MongoDbSyntaxException("Empty identifier.", line, col); }
        return rval.ToString();
    }
}
