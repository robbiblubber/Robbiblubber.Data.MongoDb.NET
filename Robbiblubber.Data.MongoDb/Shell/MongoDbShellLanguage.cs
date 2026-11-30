namespace Robbiblubber.Data.MongoDb.Shell;

using System.Runtime.CompilerServices;

using MongoDB.Bson;



/// <summary>This class implements the shell language: the declarative part of the mongosh syntax without JavaScript control
/// flow.</summary>
public sealed class MongoDbShellLanguage: IMongoDbLanguage
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	private MongoDbShellLanguage()
	{}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public static properties                                                                                         //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the language instance.</summary>
	public static MongoDbShellLanguage Instance
	{
		get;
	} = new();



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public static methods                                                                                            //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Returns if a text is complete, i.e. it does not end inside a string, a comment or an open bracket.</summary>
	/// <param name="text">Text.</param>
	/// <returns>Returns TRUE if the text is complete (it may still contain errors), otherwise returns FALSE.</returns>
	public static bool IsComplete(string text)
	{
		try
		{
			_Parser._Parse(text);
			return true;
		}
		catch(MongoDbSyntaxException ex) { return (!ex._Incomplete); }
	}


	/// <summary>Splits a text into statements.</summary>
	/// <param name="text">Text.</param>
	/// <returns>Returns the statements as (offset, length, line, column).</returns>
	/// <exception cref="MongoDbSyntaxException">The text is invalid.</exception>
	public static IReadOnlyList<(int Offset, int Length, int Line, int Column)> Split(string text)
	{
		return _Parser._Parse(text).Select(m => (m.Offset, m.Length, m.Line, m.Column)).ToList();
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbLanguage                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public string Name
	{
		get { return "shell"; }
	}


	/// <inheritdoc/>
	public IMongoDbScript Parse(string commandText)
	{
		return new _Script(_Parser._Parse(commandText ?? ""));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [class] _Script                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>This class implements a parsed shell script.</summary>
	private sealed class _Script: IMongoDbScript
	{
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// private members                                                                                              //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <summary>Statements.</summary>
		private readonly List<_Statement> _Statements;



		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// constructors                                                                                                 //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <summary>Creates a new instance of this class.</summary>
		/// <param name="statements">Statements.</param>
		public _Script(List<_Statement> statements)
		{
			_Statements = statements;
		}



		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// [interface] IMongoDbScript                                                                                   //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <inheritdoc/>
		public async IAsyncEnumerable<MongoDbResult> ExecuteAsync(MongoDbExecutionContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
		{
			_Evaluator e = new(context);
			foreach(_Statement i in _Statements)
			{
				cancellationToken.ThrowIfCancellationRequested();
				MongoDbResult r;
				try
				{
					r = await e._ExecuteAsync(i, cancellationToken).ConfigureAwait(false);
				}
				catch(Exception ex)
				{
					Exception x = MongoDbException._Wrap(ex);
					if(x is MongoDbException me) { me._At(i.Line, i.Column); }
					if(x == ex) { throw; }
					throw x;
				}
				r.Line = i.Line;
				r.Column = i.Column;
				r.StatementText = i.Text;
				yield return r;
			}
		}
	}
}



/// <summary>This class evaluates shell statements.</summary>
internal sealed class _Evaluator
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Execution context.</summary>
	private readonly MongoDbExecutionContext _Context;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="context">Execution context.</param>
	public _Evaluator(MongoDbExecutionContext context)
	{
		_Context = context;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates an exception at a node.</summary>
	/// <param name="node">Node.</param>
	/// <param name="message">Message.</param>
	/// <returns>Returns the exception.</returns>
	private static MongoDbException _Error(_Node node, string message)
	{
		return new MongoDbException(message)._At(node.Line, node.Column);
	}


	/// <summary>Describes a value for error messages.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns the description.</returns>
	private static string _Describe(object? value)
	{
		return value switch
		{
			null => "nothing",
			MongoDbShellDatabase d => "database " + d.Name,
			MongoDbShellCollection c => "collection " + c.FullName,
			MongoDbCursor => "a cursor",
			BsonValue v => "a value of type " + _Values._GetTypeName(v.BsonType),
			_ => value.GetType().Name
		};
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Evaluates a node.</summary>
	/// <param name="node">Node.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the value.</returns>
	private async ValueTask<object?> _EvaluateAsync(_Node node, CancellationToken ct)
	{
		switch(node)
		{
			case _LiteralNode l:
				return l.Value;
			case _ParameterNode p:
				return (_Context.GetParameter(p.Name) ?? throw _Error(p, "Parameter @" + p.Name + " is not defined."));
			case _IdentifierNode n:
				return _GetIdentifier(n);
			case _ObjectNode o:
				BsonDocument doc = new();
				foreach(KeyValuePair<string, _Node> i in o.Properties) { doc[i.Key] = await _EvaluateValueAsync(i.Value, ct).ConfigureAwait(false); }
				return doc;
			case _ArrayNode a:
				BsonArray arr = new();
				foreach(_Node i in a.Elements) { arr.Add(await _EvaluateValueAsync(i, ct).ConfigureAwait(false)); }
				return arr;
			case _NegateNode g:
				BsonValue v = await _EvaluateValueAsync(g.Operand, ct).ConfigureAwait(false);
				return v.BsonType switch
				{
					BsonType.Int32 => ((v.AsInt32 == int.MinValue) ? new BsonInt64(-(long) int.MinValue) : new BsonInt32(-v.AsInt32)),
					BsonType.Int64 => (((-v.AsInt64) >= int.MinValue) ? new BsonInt32((int) (-v.AsInt64)) : new BsonInt64(-v.AsInt64)),
					BsonType.Double => new BsonDouble(-v.AsDouble),
					BsonType.Decimal128 => new BsonDecimal128(Decimal128.Negate(v.AsDecimal128)),
					_ => throw _Error(g, "Cannot negate " + _Describe(v) + ".")
				};
			case _MemberNode m:
				object? target = await _EvaluateAsync(m.Target, ct).ConfigureAwait(false);
				return _GetMember(m, target, await _GetMemberNameAsync(m, ct).ConfigureAwait(false));
			case _CallNode c:
				return await _CallAsync(c, ct).ConfigureAwait(false);
		}
		throw _Error(node, "Unsupported expression.");
	}


	/// <summary>Evaluates a node that must produce a BSON value.</summary>
	/// <param name="node">Node.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the value.</returns>
	private async ValueTask<BsonValue> _EvaluateValueAsync(_Node node, CancellationToken ct)
	{
		object? v = await _EvaluateAsync(node, ct).ConfigureAwait(false);
		if(v is BsonValue rval) { return rval; }
		throw _Error(node, "Cannot use " + _Describe(v) + " as a value.");
	}


	/// <summary>Gets the member name of a member node.</summary>
	/// <param name="m">Member node.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the name.</returns>
	private async ValueTask<string> _GetMemberNameAsync(_MemberNode m, CancellationToken ct)
	{
		if(m.Name != null) { return m.Name; }
		BsonValue v = await _EvaluateValueAsync(m.Index!, ct).ConfigureAwait(false);
		if(v.IsString) { return v.AsString; }
		if(v.IsNumeric) { return v.ToString()!; }
		throw _Error(m, "Invalid member name.");
	}


	/// <summary>Gets the value of an identifier.</summary>
	/// <param name="n">Identifier node.</param>
	/// <returns>Returns the value.</returns>
	private object? _GetIdentifier(_IdentifierNode n)
	{
		switch(n.Name)
		{
			case "db": return new MongoDbShellDatabase(_Context, _Context.Connection.Database);
			case "MinKey": return BsonMinKey.Value;
			case "MaxKey": return BsonMaxKey.Value;
		}
		Func<MongoDbExecutionContext, object?>? obj = MongoDbMethods.FindObject(n.Name);
		if(obj != null) { return obj(_Context); }
		if(MongoDbMethods.Find(null, n.Name) != null) { throw _Error(n, n.Name + " is a function and must be called."); }
		throw _Error(n, n.Name + " is not defined.");
	}


	/// <summary>Gets a member of a value.</summary>
	/// <param name="m">Member node.</param>
	/// <param name="target">Target.</param>
	/// <param name="name">Member name.</param>
	/// <returns>Returns the member value.</returns>
	private static object? _GetMember(_MemberNode m, object? target, string name)
	{
		switch(target)
		{
			case IMongoDbShellObject o: return o.GetMember(name);
			case BsonDocument d: return (d.TryGetValue(name, out BsonValue v) ? v : BsonUndefined.Value);
			case BsonArray a:
				if(name == "length") { return new BsonInt32(a.Count); }
				if(int.TryParse(name, out int i) && (i >= 0)) { return ((i < a.Count) ? a[i] : BsonUndefined.Value); }
				break;
		}
		throw _Error(m, _Describe(target) + " has no property '" + name + "'.");
	}


	/// <summary>Evaluates a call.</summary>
	/// <param name="c">Call node.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the result.</returns>
	private async ValueTask<object?> _CallAsync(_CallNode c, CancellationToken ct)
	{
		object? target = null;
		string name;
		_Node at = c;
		if(c.Callee is _IdentifierNode id)
		{
			name = id.Name;
			at = id;
		}
		else if(c.Callee is _MemberNode m)
		{
			if(c.IsNew) { throw _Error(c, "Invalid constructor."); }
			target = await _EvaluateAsync(m.Target, ct).ConfigureAwait(false);
			name = await _GetMemberNameAsync(m, ct).ConfigureAwait(false);
			at = m;
			if(target == null) { throw _Error(m, "Cannot call " + name + "() on nothing."); }
		}
		else { throw _Error(c, "Expression is not callable."); }

		IMongoDbMethod method = (MongoDbMethods.Find(target?.GetType(), name) ??
								 throw _Error(at, ((target == null) ? (name + " is not a function.") : (_Describe(target) + " has no method " + name + "()."))));

		List<BsonValue> args = new();
		foreach(_Node i in c.Arguments) { args.Add(await _EvaluateValueAsync(i, ct).ConfigureAwait(false)); }

		MongoDbMethodCall call = new(_Context, target, name, args, c.IsNew, at.Line, at.Column);
		try
		{
			return await method.InvokeAsync(call, ct).ConfigureAwait(false);
		}
		catch(OperationCanceledException) { throw; }
		catch(Exception ex)
		{
			Exception x = MongoDbException._Wrap(ex);
			if(x is MongoDbException me) { me._At(at.Line, at.Column); }
			if(x == ex) { throw; }
			throw x;
		}
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal methods                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Executes a statement.</summary>
	/// <param name="s">Statement.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the result.</returns>
	internal async ValueTask<MongoDbResult> _ExecuteAsync(_Statement s, CancellationToken ct)
	{
		switch(s.Kind)
		{
			case _StatementKind.USE:
				_Context.ChangeDatabase(s.Words[0]);
				_Context.RaiseMessage("switched to db " + s.Words[0], s.Line);
				return MongoDbResult.None();
			case _StatementKind.SHOW:
				return await _Show._ExecuteAsync(_Context, s, ct).ConfigureAwait(false);
		}
		return MongoDbResult.FromValue(await _EvaluateAsync(s.Expression!, ct).ConfigureAwait(false));
	}
}
