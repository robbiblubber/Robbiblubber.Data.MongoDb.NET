namespace Robbiblubber.Data.MongoDb.JavaScript;

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

using Acornima;
using Acornima.Ast;

using Jint;



/// <summary>This class represents a parsed JavaScript script. Expression statements at the top level are rewritten to
/// <c>__mdb_emit(index, (expression))</c>, so that their values become results; positions in the rewritten text are mapped
/// back to the original text for error messages.</summary>
internal sealed class _Script: IMongoDbScript
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal constants                                                                                               //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Name of the internal emit function.</summary>
	internal const string _EMIT = "__mdb_emit";



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static members                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Parser options.</summary>
	internal static readonly ParserOptions _ParserOptions = new();



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Keep the globals of the connection between commands.</summary>
	private readonly bool _KeepGlobals;

	/// <summary>Original text.</summary>
	private readonly string _Text;

	/// <summary>Prepared (rewritten) script.</summary>
	private readonly Prepared<Script> _Prepared;

	/// <summary>Insertions (original offset, inserted length), in order.</summary>
	private readonly List<(int Offset, int Length)> _Insertions;

	/// <summary>Line start offsets of the original text.</summary>
	private readonly List<int> _Lines;

	/// <summary>Line start offsets of the rewritten text.</summary>
	private readonly List<int> _RewrittenLines;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="text">Original text.</param>
	/// <param name="rewritten">Rewritten text.</param>
	/// <param name="insertions">Insertions.</param>
	/// <param name="statements">Emitting statements.</param>
	/// <param name="keepGlobals">Keep the globals of the connection between commands.</param>
	private _Script(string text, string rewritten, List<(int Offset, int Length)> insertions, List<_Statement> statements, bool keepGlobals)
	{
		_KeepGlobals = keepGlobals;
		_Text = text;
		_Insertions = insertions;
		_Statements = statements;
		_Lines = _LineStarts(text);
		_RewrittenLines = _LineStarts(rewritten);

		try
		{
			_Prepared = Engine.PrepareScript(rewritten, options: new ScriptPreparationOptions()
			{
				ParsingOptions = new ScriptParsingOptions() { RetainFunctionSourceText = true }
			});
		}
		catch(ScriptPreparationException ex) when (ex.InnerException is ParseErrorException pe)
		{
			(int line, int col) = _Map(pe.LineNumber, pe.Column);
			throw new MongoDbSyntaxException(pe.Description, line, col);
		}
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the line start offsets of a text.</summary>
	/// <param name="text">Text.</param>
	/// <returns>Returns the offsets.</returns>
	private static List<int> _LineStarts(string text)
	{
		List<int> rval = [0];
		for(int i = 0; i < text.Length; i++)
		{
			char c = text[i];
			if((c == '\r') && ((i + 1) < text.Length) && (text[i + 1] == '\n')) { continue; }
			if((c == '\n') || (c == '\r') || (c == '\u2028') || (c == '\u2029')) { rval.Add(i + 1); }
		}
		return rval;
	}


	/// <summary>Returns if the value of an expression statement is a result.</summary>
	/// <param name="e">Expression.</param>
	/// <returns>Returns TRUE if the statement produces a result.</returns>
	private static bool _Emits(Expression e)
	{
		switch(e)
		{
			case AssignmentExpression:
			case UpdateExpression:
				return false;
			case NonUpdateUnaryExpression u:
				return ((u.Operator != Operator.Delete) && (u.Operator != Operator.Void));
		}
		return true;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Parses a script.</summary>
	/// <param name="text">Text.</param>
	/// <param name="keepGlobals">Keep the globals of the connection between commands.</param>
	/// <returns>Returns the script.</returns>
	/// <exception cref="MongoDbSyntaxException">The text is not valid JavaScript.</exception>
	internal static _Script _Parse(string text, bool keepGlobals)
	{
		Script ast;
		try
		{
			ast = new Parser(_ParserOptions).ParseScript(text);
		}
		catch(ParseErrorException ex) { throw new MongoDbSyntaxException(ex.Description, ex.LineNumber, ex.Column + 1); }

		StringBuilder b = new();
		List<(int, int)> insertions = new();
		List<_Statement> statements = new();
		int pos = 0;
		foreach(Statement i in ast.Body)
		{
			if((i is not ExpressionStatement es) || (i is Directive) || (!_Emits(es.Expression))) { continue; }

			Expression e = es.Expression;
			string prefix = (_EMIT + "(" + statements.Count + ",(");
			const string SUFFIX = "))";

			b.Append(text, pos, e.Start - pos);
			b.Append(prefix);
			insertions.Add((e.Start, prefix.Length));
			b.Append(text, e.Start, e.End - e.Start);
			b.Append(SUFFIX);
			insertions.Add((e.End, SUFFIX.Length));
			pos = e.End;

			statements.Add(new _Statement(i.Location.Start.Line, i.Location.Start.Column + 1, text.Substring(i.Start, i.End - i.Start)));
		}
		b.Append(text, pos, text.Length - pos);

		return new _Script(text, b.ToString(), insertions, statements, keepGlobals);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal properties                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the emitting statements.</summary>
	internal List<_Statement> _Statements
	{
		get;
	}


	/// <summary>Gets the prepared script.</summary>
	internal ref readonly Prepared<Script> _PreparedScript
	{
		get { return ref _Prepared; }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal methods                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Maps a position in the rewritten text to the original text.</summary>
	/// <param name="line">Line (1-based).</param>
	/// <param name="column">Column (0-based).</param>
	/// <returns>Returns line and column (both 1-based) in the original text, or (0, 0) if the position is unknown.</returns>
	internal (int Line, int Column) _Map(int line, int column)
	{
		if((line < 1) || (line > _RewrittenLines.Count)) { return (0, 0); }

		int r = (_RewrittenLines[line - 1] + Math.Max(column, 0));
		int shift = 0;
		int? hit = null;
		foreach((int offset, int length) in _Insertions)
		{
			int at = (offset + shift);
			if(r < at) { break; }
			if(r < (at + length)) { hit = offset; break; }
			shift += length;
		}
		int o = (hit ?? (r - shift));
		o = Math.Clamp(o, 0, _Text.Length);

		int l = _Lines.BinarySearch(o);
		if(l < 0) { l = (~l - 1); }
		return ((l + 1), (o - _Lines[l] + 1));
	}



	/// <summary>Maps a position in the rewritten text to an offset in the original text.</summary>
	/// <param name="line">Line (1-based).</param>
	/// <param name="column">Column (0-based).</param>
	/// <returns>Returns the offset, or -1 if the position is unknown.</returns>
	internal int _Offset(int line, int column)
	{
		(int l, int c) = _Map(line, column);
		if(l == 0) { return -1; }
		return Math.Min((_Lines[l - 1] + c - 1), _Text.Length);
	}


	/// <summary>Gets the position of a method name in a call expression (<c>db.people.find(…)</c> points to <c>find</c>).</summary>
	/// <param name="location">Location of the call expression in the rewritten text.</param>
	/// <param name="method">Method name.</param>
	/// <returns>Returns line and column (both 1-based) in the original text.</returns>
	internal (int Line, int Column) _MethodPosition(in SourceLocation location, string method)
	{
		(int line, int col) = _Map(location.Start.Line, location.Start.Column);
		int start = _Offset(location.Start.Line, location.Start.Column);
		int end = _Offset(location.End.Line, location.End.Column);
		if((start < 0) || (end <= start)) { return (line, col); }

		MatchCollection m = Regex.Matches(_Text.Substring(start, end - start), @"\.\s*(" + Regex.Escape(method) + @")\s*\(");
		if(m.Count == 0) { return (line, col); }
		int o = (start + m[^1].Groups[1].Index);
		int l = _Lines.BinarySearch(o);
		if(l < 0) { l = (~l - 1); }
		return ((l + 1), (o - _Lines[l] + 1));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbScript                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async IAsyncEnumerable<MongoDbResult> ExecuteAsync(MongoDbExecutionContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
	{
		_Runtime run = _Runtime._Get(context.Connection, _KeepGlobals);
		run._Start(this, context, cancellationToken);
		try
		{
			while(true)
			{
				MongoDbResult? r = await run._NextAsync().ConfigureAwait(false);
				if(r == null) { break; }
				yield return r;
			}
		}
		finally { await run._StopAsync().ConfigureAwait(false); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [record] _Statement                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>This record describes an emitting top-level statement.</summary>
	/// <param name="Line">Line (1-based).</param>
	/// <param name="Column">Column (1-based).</param>
	/// <param name="Text">Statement text.</param>
	internal sealed record _Statement(int Line, int Column, string Text);
}
