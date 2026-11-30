namespace Robbiblubber.Data.MongoDb.Shell;

using System.Globalization;
using System.Text;



/// <summary>Token kinds.</summary>
internal enum _TokenKind: int
{
	/// <summary>End of text.</summary>
	EOF = 0,

	/// <summary>Identifier.</summary>
	IDENTIFIER = 1,

	/// <summary>String literal.</summary>
	STRING = 2,

	/// <summary>Number literal.</summary>
	NUMBER = 3,

	/// <summary>Regular expression literal.</summary>
	REGEX = 4,

	/// <summary>Parameter (<c>@name</c>).</summary>
	PARAMETER = 5,

	/// <summary>Punctuation.</summary>
	PUNCTUATION = 6
}



/// <summary>This class represents a token.</summary>
internal sealed class _Token
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="kind">Kind.</param>
	/// <param name="text">Text or value.</param>
	/// <param name="offset">Offset.</param>
	/// <param name="length">Length in the source.</param>
	/// <param name="line">Line (1-based).</param>
	/// <param name="column">Column (1-based).</param>
	public _Token(_TokenKind kind, string text, int offset, int length, int line, int column)
	{
		Kind = kind;
		Text = text;
		Offset = offset;
		Length = length;
		Line = line;
		Column = column;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the token kind.</summary>
	public _TokenKind Kind
	{
		get;
	}


	/// <summary>Gets the text (identifier name, string value, number text, regex pattern, parameter name, punctuation).</summary>
	public string Text
	{
		get;
	}


	/// <summary>Gets or sets the regular expression flags.</summary>
	public string Flags
	{
		get; set;
	} = "";


	/// <summary>Gets the offset in the source.</summary>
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


	/// <summary>Gets or sets if a line break precedes the token.</summary>
	public bool NewLineBefore
	{
		get; set;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Returns if the token is a given punctuation.</summary>
	/// <param name="p">Punctuation.</param>
	/// <returns>Returns TRUE if the token is the punctuation, otherwise returns FALSE.</returns>
	public bool Is(string p)
	{
		return ((Kind == _TokenKind.PUNCTUATION) && (Text == p));
	}


	/// <summary>Returns if the token is a given identifier.</summary>
	/// <param name="name">Identifier.</param>
	/// <returns>Returns TRUE if the token is the identifier, otherwise returns FALSE.</returns>
	public bool IsIdentifier(string name)
	{
		return ((Kind == _TokenKind.IDENTIFIER) && (Text == name));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] object                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override string ToString()
	{
		return Kind switch
		{
			_TokenKind.EOF => "end of input",
			_TokenKind.STRING => "string",
			_TokenKind.NUMBER => "number " + Text,
			_TokenKind.REGEX => "regular expression",
			_TokenKind.PARAMETER => "@" + Text,
			_ => "'" + Text + "'"
		};
	}
}



/// <summary>This class splits a command text into tokens.</summary>
internal sealed class _Tokenizer
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Source.</summary>
	private readonly string _Source;

	/// <summary>Position.</summary>
	private int _Pos;

	/// <summary>Line.</summary>
	private int _Line = 1;

	/// <summary>Start of the current line.</summary>
	private int _LineStart;

	/// <summary>Previous significant token.</summary>
	private _Token? _Previous;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="source">Source.</param>
	public _Tokenizer(string source)
	{
		_Source = source;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Splits a source into tokens.</summary>
	/// <param name="source">Source.</param>
	/// <returns>Returns the tokens; the last token is <see cref="_TokenKind.EOF"/>.</returns>
	/// <exception cref="MongoDbSyntaxException">The source contains an invalid token.</exception>
	internal static List<_Token> _Tokenize(string source)
	{
		_Tokenizer t = new(source);
		List<_Token> rval = new();
		while(true)
		{
			_Token i = t._Next();
			rval.Add(i);
			if(i.Kind == _TokenKind.EOF) { break; }
		}
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private properties                                                                                               //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the current column (1-based).</summary>
	private int _Column
	{
		get { return (_Pos - _LineStart + 1); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a syntax error at the current position.</summary>
	/// <param name="message">Message.</param>
	/// <param name="incomplete">Determines if the error is caused by the end of the text.</param>
	/// <returns>Returns the exception.</returns>
	private MongoDbSyntaxException _Error(string message, bool incomplete = false)
	{
		return new MongoDbSyntaxException(message, _Line, _Column) { _Incomplete = incomplete };
	}


	/// <summary>Returns the character at an offset from the current position.</summary>
	/// <param name="offset">Offset.</param>
	/// <returns>Returns the character, or '\0' at the end of the text.</returns>
	private char _Peek(int offset = 0)
	{
		int i = (_Pos + offset);
		return ((i < _Source.Length) ? _Source[i] : '\0');
	}


	/// <summary>Advances by one character and tracks line breaks.</summary>
	private void _Advance()
	{
		if(_Source[_Pos] == '\n')
		{
			_Line++;
			_LineStart = (_Pos + 1);
		}
		_Pos++;
	}


	/// <summary>Skips white space and comments.</summary>
	/// <returns>Returns TRUE if a line break has been skipped, otherwise returns FALSE.</returns>
	private bool _SkipWhiteSpace()
	{
		bool rval = false;
		while(_Pos < _Source.Length)
		{
			char c = _Source[_Pos];
			if(c == '\n') { rval = true; _Advance(); }
			else if(char.IsWhiteSpace(c) || (c == '﻿')) { _Advance(); }
			else if((c == '/') && (_Peek(1) == '/'))
			{
				while((_Pos < _Source.Length) && (_Source[_Pos] != '\n')) { _Advance(); }
			}
			else if((c == '/') && (_Peek(1) == '*'))
			{
				int line = _Line, col = _Column;
				_Advance(); _Advance();
				while(true)
				{
					if(_Pos >= _Source.Length) { throw new MongoDbSyntaxException("Unterminated comment.", line, col) { _Incomplete = true }; }
					if((_Source[_Pos] == '*') && (_Peek(1) == '/')) { _Advance(); _Advance(); break; }
					if(_Source[_Pos] == '\n') { rval = true; }
					_Advance();
				}
			}
			else { break; }
		}
		return rval;
	}


	/// <summary>Returns if the previous token allows a regular expression literal to follow.</summary>
	/// <returns>Returns TRUE if a regular expression may follow, otherwise returns FALSE.</returns>
	private bool _RegexAllowed()
	{
		if(_Previous == null) { return true; }
		if(_Previous.Kind != _TokenKind.PUNCTUATION) { return false; }
		return (_Previous.Text is "(" or "," or ":" or "[" or "{" or ";" or "=" or "!" or "?");
	}


	/// <summary>Reads the next token.</summary>
	/// <returns>Returns the token.</returns>
	private _Token _Next()
	{
		bool nl = _SkipWhiteSpace();
		int start = _Pos, line = _Line, col = _Column;

		if(_Pos >= _Source.Length) { return new _Token(_TokenKind.EOF, "", _Pos, 0, line, col) { NewLineBefore = nl }; }

		char c = _Source[_Pos];
		_Token rval;
		if(char.IsLetter(c) || (c == '_') || (c == '$'))
		{
			while((_Pos < _Source.Length) && (char.IsLetterOrDigit(_Source[_Pos]) || (_Source[_Pos] == '_') || (_Source[_Pos] == '$'))) { _Advance(); }
			rval = new(_TokenKind.IDENTIFIER, _Source[start.._Pos], start, (_Pos - start), line, col);
		}
		else if(char.IsDigit(c) || ((c == '.') && char.IsDigit(_Peek(1)) && _RegexAllowed()))
		{
			rval = _ReadNumber(start, line, col);
		}
		else if((c == '"') || (c == '\'') || (c == '`'))
		{
			rval = _ReadString(start, line, col);
		}
		else if(c == '@')
		{
			_Advance();
			int s = _Pos;
			while((_Pos < _Source.Length) && (char.IsLetterOrDigit(_Source[_Pos]) || (_Source[_Pos] == '_'))) { _Advance(); }
			if(_Pos == s) { throw new MongoDbSyntaxException("Parameter name expected after '@'.", line, col); }
			rval = new(_TokenKind.PARAMETER, _Source[s.._Pos], start, (_Pos - start), line, col);
		}
		else if((c == '/') && _RegexAllowed())
		{
			rval = _ReadRegex(start, line, col);
		}
		else if("{}[](),:;.=-+!?".Contains(c))
		{
			_Advance();
			rval = new(_TokenKind.PUNCTUATION, c.ToString(), start, 1, line, col);
		}
		else { throw new MongoDbSyntaxException("Unexpected character '" + c + "'.", line, col); }

		rval.NewLineBefore = nl;
		_Previous = rval;
		return rval;
	}


	/// <summary>Reads a number literal.</summary>
	/// <param name="start">Start offset.</param>
	/// <param name="line">Line.</param>
	/// <param name="col">Column.</param>
	/// <returns>Returns the token.</returns>
	private _Token _ReadNumber(int start, int line, int col)
	{
		if((_Peek() == '0') && ((_Peek(1) == 'x') || (_Peek(1) == 'X')))
		{
			_Advance(); _Advance();
			int s = _Pos;
			while(Uri.IsHexDigit(_Peek())) { _Advance(); }
			if(_Pos == s) { throw new MongoDbSyntaxException("Invalid hexadecimal number.", line, col); }
			long v = long.Parse(_Source[s.._Pos], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
			return new(_TokenKind.NUMBER, v.ToString(CultureInfo.InvariantCulture), start, (_Pos - start), line, col);
		}

		while(char.IsDigit(_Peek()) || (_Peek() == '_')) { _Advance(); }
		if((_Peek() == '.') && char.IsDigit(_Peek(1))) { _Advance(); while(char.IsDigit(_Peek())) { _Advance(); } }
		else if((_Peek() == '.') && (!char.IsLetter(_Peek(1))) && (_Peek(1) != '_') && (_Peek(1) != '$')) { _Advance(); }
		if((_Peek() == 'e') || (_Peek() == 'E'))
		{
			int save = _Pos;
			_Advance();
			if((_Peek() == '+') || (_Peek() == '-')) { _Advance(); }
			if(!char.IsDigit(_Peek())) { _Pos = save; }
			else { while(char.IsDigit(_Peek())) { _Advance(); } }
		}
		if(char.IsLetter(_Peek()) || (_Peek() == '_') || (_Peek() == '$'))
		{
			throw new MongoDbSyntaxException("Invalid number.", line, col);
		}
		return new(_TokenKind.NUMBER, _Source[start.._Pos].Replace("_", ""), start, (_Pos - start), line, col);
	}


	/// <summary>Reads a string literal.</summary>
	/// <param name="start">Start offset.</param>
	/// <param name="line">Line.</param>
	/// <param name="col">Column.</param>
	/// <returns>Returns the token.</returns>
	private _Token _ReadString(int start, int line, int col)
	{
		char q = _Source[_Pos];
		_Advance();
		StringBuilder rval = new();
		while(true)
		{
			if(_Pos >= _Source.Length) { throw new MongoDbSyntaxException("Unterminated string.", line, col) { _Incomplete = true }; }
			char c = _Source[_Pos];
			if(c == q) { _Advance(); break; }
			if((c == '\n') && (q != '`')) { throw new MongoDbSyntaxException("Unterminated string.", line, col); }
			if((q == '`') && (c == '$') && (_Peek(1) == '{')) { throw _Error("Template expressions are not supported."); }
			if(c == '\\')
			{
				_Advance();
				if(_Pos >= _Source.Length) { throw new MongoDbSyntaxException("Unterminated string.", line, col) { _Incomplete = true }; }
				char e = _Source[_Pos];
				switch(e)
				{
					case 'n': rval.Append('\n'); _Advance(); break;
					case 'r': rval.Append('\r'); _Advance(); break;
					case 't': rval.Append('\t'); _Advance(); break;
					case 'b': rval.Append('\b'); _Advance(); break;
					case 'f': rval.Append('\f'); _Advance(); break;
					case 'v': rval.Append('\v'); _Advance(); break;
					case '0' when (!char.IsDigit(_Peek(1))): rval.Append('\0'); _Advance(); break;
					case 'x':
						_Advance();
						rval.Append((char) _ReadHex(2));
						break;
					case 'u':
						_Advance();
						if(_Peek() == '{')
						{
							_Advance();
							int s = _Pos;
							while(Uri.IsHexDigit(_Peek())) { _Advance(); }
							if((_Peek() != '}') || (_Pos == s)) { throw _Error("Invalid unicode escape."); }
							int cp = int.Parse(_Source[s.._Pos], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
							_Advance();
							rval.Append(char.ConvertFromUtf32(cp));
						}
						else { rval.Append((char) _ReadHex(4)); }
						break;
					case '\r':
						_Advance();
						if(_Peek() == '\n') { _Advance(); }
						break;
					case '\n':
						_Advance();
						break;
					default:
						rval.Append(e);
						_Advance();
						break;
				}
				continue;
			}
			rval.Append(c);
			_Advance();
		}
		return new(_TokenKind.STRING, rval.ToString(), start, (_Pos - start), line, col);
	}


	/// <summary>Reads hexadecimal digits.</summary>
	/// <param name="n">Number of digits.</param>
	/// <returns>Returns the value.</returns>
	private int _ReadHex(int n)
	{
		int rval = 0;
		for(int i = 0; i < n; i++)
		{
			char c = _Peek();
			if(!Uri.IsHexDigit(c)) { throw _Error("Invalid escape sequence."); }
			rval = ((rval * 16) + Uri.FromHex(c));
			_Advance();
		}
		return rval;
	}


	/// <summary>Reads a regular expression literal.</summary>
	/// <param name="start">Start offset.</param>
	/// <param name="line">Line.</param>
	/// <param name="col">Column.</param>
	/// <returns>Returns the token.</returns>
	private _Token _ReadRegex(int start, int line, int col)
	{
		_Advance();
		StringBuilder p = new();
		bool cls = false;
		while(true)
		{
			if((_Pos >= _Source.Length) || (_Source[_Pos] == '\n')) { throw new MongoDbSyntaxException("Unterminated regular expression.", line, col); }
			char c = _Source[_Pos];
			if(c == '\\')
			{
				p.Append(c);
				_Advance();
				if(_Pos < _Source.Length) { p.Append(_Source[_Pos]); _Advance(); }
				continue;
			}
			if(c == '[') { cls = true; }
			else if(c == ']') { cls = false; }
			else if((c == '/') && (!cls)) { _Advance(); break; }
			p.Append(c);
			_Advance();
		}

		int s = _Pos;
		while(char.IsLetter(_Peek())) { _Advance(); }
		string flags = _Source[s.._Pos];
		foreach(char i in flags)
		{
			if(!"imsxug".Contains(i)) { throw _Error("Invalid regular expression flag '" + i + "'."); }
		}
		return new(_TokenKind.REGEX, p.ToString(), start, (_Pos - start), line, col) { Flags = flags.Replace("g", "") };
	}
}
