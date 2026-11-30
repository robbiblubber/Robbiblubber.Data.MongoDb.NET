namespace Robbiblubber.Data.MongoDb.Shell;

using System.Globalization;

using MongoDB.Bson;



/// <summary>This class parses shell statements.</summary>
internal sealed class _Parser
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Source.</summary>
	private readonly string _Source;

	/// <summary>Tokens.</summary>
	private readonly List<_Token> _Tokens;

	/// <summary>Position.</summary>
	private int _Pos;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="source">Source.</param>
	private _Parser(string source)
	{
		_Source = source;
		_Tokens = _Tokenizer._Tokenize(source);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Parses a source.</summary>
	/// <param name="source">Source.</param>
	/// <returns>Returns the statements.</returns>
	/// <exception cref="MongoDbSyntaxException">The source is invalid.</exception>
	internal static List<_Statement> _Parse(string source)
	{
		return new _Parser(source)._ParseScript();
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private properties                                                                                               //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the current token.</summary>
	private _Token _Current
	{
		get { return _Tokens[_Pos]; }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Returns the token at an offset from the current position.</summary>
	/// <param name="offset">Offset.</param>
	/// <returns>Returns the token.</returns>
	private _Token _Peek(int offset)
	{
		return _Tokens[Math.Min(_Pos + offset, _Tokens.Count - 1)];
	}


	/// <summary>Consumes the current token.</summary>
	/// <returns>Returns the token.</returns>
	private _Token _Take()
	{
		_Token rval = _Tokens[_Pos];
		if(rval.Kind != _TokenKind.EOF) { _Pos++; }
		return rval;
	}


	/// <summary>Creates a syntax error at a token.</summary>
	/// <param name="token">Token.</param>
	/// <param name="message">Message.</param>
	/// <returns>Returns the exception.</returns>
	private static MongoDbSyntaxException _Error(_Token token, string message)
	{
		return new MongoDbSyntaxException(message, token.Line, token.Column) { _Incomplete = (token.Kind == _TokenKind.EOF) };
	}


	/// <summary>Creates a syntax error for an unexpected token.</summary>
	/// <param name="token">Token.</param>
	/// <returns>Returns the exception.</returns>
	private static MongoDbSyntaxException _Unexpected(_Token token)
	{
		return _Error(token, "Unexpected " + token + ".");
	}


	/// <summary>Consumes a punctuation token.</summary>
	/// <param name="p">Punctuation.</param>
	/// <returns>Returns the token.</returns>
	/// <exception cref="MongoDbSyntaxException">The current token is not the punctuation.</exception>
	private _Token _Expect(string p)
	{
		if(!_Current.Is(p)) { throw _Error(_Current, "Expected '" + p + "' but found " + _Current + "."); }
		return _Take();
	}


	/// <summary>Parses the script.</summary>
	/// <returns>Returns the statements.</returns>
	private List<_Statement> _ParseScript()
	{
		List<_Statement> rval = new();
		while(_Current.Kind != _TokenKind.EOF)
		{
			if(_Current.Is(";")) { _Take(); continue; }

			_Statement s = _ParseStatement();
			int end = _Tokens[_Pos - 1].Offset + _Tokens[_Pos - 1].Length;
			s.Length = (end - s.Offset);
			s.Text = _Source.Substring(s.Offset, s.Length);
			rval.Add(s);

			if(_Current.Is(";")) { _Take(); }
			else if((_Current.Kind != _TokenKind.EOF) && (!_Current.NewLineBefore)) { throw _Unexpected(_Current); }
		}
		return rval;
	}


	/// <summary>Parses a statement.</summary>
	/// <returns>Returns the statement.</returns>
	private _Statement _ParseStatement()
	{
		_Token t = _Current;
		if((t.IsIdentifier("use") || t.IsIdentifier("show")) && (!_Peek(1).NewLineBefore) &&
		   (_Peek(1).Kind is _TokenKind.IDENTIFIER or _TokenKind.STRING))
		{
			_Statement rval = new((t.IsIdentifier("use") ? _StatementKind.USE : _StatementKind.SHOW), t);
			_Take();
			int start = _Current.Offset, end = start;
			while((_Current.Kind != _TokenKind.EOF) && (!_Current.Is(";")) && (!_Current.NewLineBefore))
			{
				if(_Current.Kind == _TokenKind.STRING)
				{
					rval.Words.Add(_Current.Text);
					_Take();
					start = end = _Current.Offset;
					continue;
				}
				_Token k = _Take();
				end = (k.Offset + k.Length);
				if((_Current.Kind == _TokenKind.EOF) || _Current.Is(";") || _Current.NewLineBefore || (_Current.Offset > end))
				{
					rval.Words.Add(_Source[start..end]);
					start = end = _Current.Offset;
				}
			}
			if(rval.Kind == _StatementKind.USE)
			{
				if(rval.Words.Count != 1) { throw _Error(t, "use expects one database name."); }
			}
			return rval;
		}

		return new _Statement(_StatementKind.EXPRESSION, t) { Expression = _ParseExpression() };
	}


	/// <summary>Parses an expression.</summary>
	/// <returns>Returns the expression.</returns>
	private _Node _ParseExpression()
	{
		_Token t = _Current;
		if(t.Is("-"))
		{
			_Take();
			return new _NegateNode(t, _ParseExpression());
		}
		if(t.Is("+"))
		{
			_Take();
			return _ParseExpression();
		}
		if(t.IsIdentifier("new"))
		{
			_Take();
			_Token n = _Current;
			if(n.Kind != _TokenKind.IDENTIFIER) { throw _Error(n, "Expected a constructor name after 'new'."); }
			_Take();
			List<_Node> args = (_Current.Is("(") ? _ParseArguments() : new());
			return _ParsePostfix(new _CallNode(t, new _IdentifierNode(n), args, true));
		}
		return _ParsePostfix(_ParsePrimary());
	}


	/// <summary>Parses member accesses and calls following an expression.</summary>
	/// <param name="node">Expression.</param>
	/// <returns>Returns the resulting expression.</returns>
	private _Node _ParsePostfix(_Node node)
	{
		while(true)
		{
			_Token t = _Current;
			if(t.Is("."))
			{
				_Take();
				_Token n = _Current;
				if((n.Kind != _TokenKind.IDENTIFIER) && (n.Kind != _TokenKind.NUMBER)) { throw _Error(n, "Expected a name after '.'."); }
				_Take();
				node = new _MemberNode(n, node, n.Text, null);
			}
			else if(t.Is("["))
			{
				_Take();
				_Node index = _ParseExpression();
				_Expect("]");
				node = new _MemberNode(t, node, null, index);
			}
			else if(t.Is("("))
			{
				node = new _CallNode(t, node, _ParseArguments(), false);
			}
			else { return node; }
		}
	}


	/// <summary>Parses an argument list.</summary>
	/// <returns>Returns the arguments.</returns>
	private List<_Node> _ParseArguments()
	{
		_Expect("(");
		List<_Node> rval = new();
		while(!_Current.Is(")"))
		{
			rval.Add(_ParseExpression());
			if(_Current.Is(",")) { _Take(); }
			else if(!_Current.Is(")")) { throw _Error(_Current, "Expected ',' or ')' but found " + _Current + "."); }
		}
		_Take();
		return rval;
	}


	/// <summary>Parses a primary expression.</summary>
	/// <returns>Returns the expression.</returns>
	private _Node _ParsePrimary()
	{
		_Token t = _Take();
		switch(t.Kind)
		{
			case _TokenKind.NUMBER:
				return new _LiteralNode(t, _ParseNumber(t));
			case _TokenKind.STRING:
				return new _LiteralNode(t, new BsonString(t.Text));
			case _TokenKind.REGEX:
				return new _LiteralNode(t, new BsonRegularExpression(t.Text, t.Flags));
			case _TokenKind.PARAMETER:
				return new _ParameterNode(t);
			case _TokenKind.IDENTIFIER:
				switch(t.Text)
				{
					case "true": return new _LiteralNode(t, BsonBoolean.True);
					case "false": return new _LiteralNode(t, BsonBoolean.False);
					case "null": return new _LiteralNode(t, BsonNull.Value);
					case "undefined": return new _LiteralNode(t, BsonUndefined.Value);
					case "NaN": return new _LiteralNode(t, new BsonDouble(double.NaN));
					case "Infinity": return new _LiteralNode(t, new BsonDouble(double.PositiveInfinity));
				}
				return new _IdentifierNode(t);
		}

		if(t.Is("{")) { return _ParseObject(t); }
		if(t.Is("["))
		{
			_ArrayNode rval = new(t);
			while(!_Current.Is("]"))
			{
				rval.Elements.Add(_ParseExpression());
				if(_Current.Is(",")) { _Take(); }
				else if(!_Current.Is("]")) { throw _Error(_Current, "Expected ',' or ']' but found " + _Current + "."); }
			}
			_Take();
			return rval;
		}
		if(t.Is("("))
		{
			_Node rval = _ParseExpression();
			_Expect(")");
			return rval;
		}
		throw _Unexpected(t);
	}


	/// <summary>Parses an object literal.</summary>
	/// <param name="t">Opening token.</param>
	/// <returns>Returns the object node.</returns>
	private _ObjectNode _ParseObject(_Token t)
	{
		_ObjectNode rval = new(t);
		while(!_Current.Is("}"))
		{
			_Token k = _Take();
			string key;
			if(k.Kind is _TokenKind.IDENTIFIER or _TokenKind.STRING) { key = k.Text; }
			else if(k.Kind == _TokenKind.NUMBER) { key = _ParseNumber(k).ToString()!; }
			else { throw _Error(k, "Expected a property name but found " + k + "."); }

			if(!_Current.Is(":")) { throw _Error(_Current, "Expected ':' after property name '" + key + "'."); }
			_Take();
			rval.Properties.Add(new(key, _ParseExpression()));

			if(_Current.Is(",")) { _Take(); }
			else if(!_Current.Is("}")) { throw _Error(_Current, "Expected ',' or '}' but found " + _Current + "."); }
		}
		_Take();
		return rval;
	}


	/// <summary>Converts a number token into a BSON value.</summary>
	/// <param name="t">Token.</param>
	/// <returns>Returns the value: Int32 or Int64 for integers, Double otherwise.</returns>
	private static BsonValue _ParseNumber(_Token t)
	{
		string s = t.Text.TrimEnd('.');
		if((s.IndexOfAny(['.', 'e', 'E']) < 0) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l))
		{
			return (((l >= int.MinValue) && (l <= int.MaxValue)) ? new BsonInt32((int) l) : new BsonInt64(l));
		}
		if(double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) { return new BsonDouble(d); }
		throw _Error(t, "Invalid number.");
	}
}
