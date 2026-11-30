namespace Robbiblubber.Data.MongoDb.JavaScript;

using System.Text;

using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Interop;

using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;

using Robbiblubber.Data.MongoDb.Shell;



/// <summary>This part defines the global objects and functions.</summary>
internal sealed partial class _Runtime
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static members                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Global shell functions that JavaScript defines itself.</summary>
	private static readonly HashSet<string> _BUILTINS = new(StringComparer.Ordinal) { "Date", "RegExp" };

	/// <summary>Script that defines the BSON functions so that they can be called with and without <c>new</c>.</summary>
	private const string _BSON_FUNCTIONS = "(function(names, call) { for(const n of names) { const f = function(...a) { " +
										   "return call(n, a, new.target !== undefined); }; Object.defineProperty(f, 'name', { value: n }); " +
										   "globalThis[n] = f; } })";

	/// <summary>Shell JSON settings.</summary>
	private static readonly JsonWriterSettings _SHELL = new() { OutputMode = JsonOutputMode.Shell };

	/// <summary>Indented shell JSON settings.</summary>
	private static readonly JsonWriterSettings _SHELL_INDENTED = new() { OutputMode = JsonOutputMode.Shell, Indent = true };



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>MinKey function.</summary>
	private JsValue? _MinKey;

	/// <summary>MaxKey function.</summary>
	private JsValue? _MaxKey;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Defines a global function.</summary>
	/// <param name="target">Target object.</param>
	/// <param name="name">Name.</param>
	/// <param name="f">Implementation.</param>
	private void _Function(ObjectInstance target, string name, Func<JsValue, JsValue[], JsValue> f)
	{
		target.FastSetDataProperty(name, new ClrFunction(_Engine, name, f));
	}


	/// <summary>Gets an argument.</summary>
	/// <param name="args">Arguments.</param>
	/// <param name="i">Index.</param>
	/// <returns>Returns the argument or undefined.</returns>
	internal static JsValue _Arg(JsValue[] args, int i)
	{
		return ((i < args.Length) ? args[i] : JsValue.Undefined);
	}


	/// <summary>Defines the globals.</summary>
	private void _Setup()
	{
		ObjectInstance g = _Engine.Global;

		_Function(g, _Script._EMIT, (t, a) =>
		{
			_Script._Statement s = _Script._Statements[(int) TypeConverter.ToNumber(_Arg(a, 0))];
			MongoDbResult? r = _ToResult(_Arg(a, 1));
			if(r != null)
			{
				r.Line = s.Line;
				r.Column = s.Column;
				r.StatementText = s.Text;
				_Emit(r);
			}
			return JsValue.Undefined;
		});
		_Function(g, "output", (t, a) =>
		{
			foreach(JsValue i in a)
			{
				MongoDbResult? r = _ToResult(i);
				if(r != null) { _Emit(r); }
			}
			return JsValue.Undefined;
		});

		_Function(g, "print", (t, a) => { _Print(a, false); return JsValue.Undefined; });
		_Function(g, "printjson", (t, a) => { _Print(a, true); return JsValue.Undefined; });
		JsObject console = new(_Engine);
		foreach(string i in new[] { "log", "info", "warn", "error", "debug" }) { _Function(console, i, (t, a) => { _Print(a, false); return JsValue.Undefined; }); }
		g.FastSetDataProperty("console", console);

		_Function(g, "sleep", (t, a) =>
		{
			int ms = (int) Math.Clamp(TypeConverter.ToNumber(_Arg(a, 0)), 0, int.MaxValue);
			_Token.WaitHandle.WaitOne(ms);
			_Token.ThrowIfCancellationRequested();
			return JsValue.Undefined;
		});
		_Function(g, "use", (t, a) =>
		{
			string name = TypeConverter.ToString(_Arg(a, 0));
			try
			{
				_Context.ChangeDatabase(name);
			}
			catch(Exception ex) when (ex is not OperationCanceledException) { throw _JsError(ex, "use"); }
			g.Set("db", _Wrap(new MongoDbShellDatabase(_Context, _Context.Connection.Database)));
			_Context.RaiseMessage("switched to db " + name);
			return JsValue.Undefined;
		});
		_Function(g, "load", (t, a) => _Load(TypeConverter.ToString(_Arg(a, 0))));

		JsObject ejson = new(_Engine);
		_Function(ejson, "stringify", (t, a) => _EjsonStringify(a));
		_Function(ejson, "parse", (t, a) =>
		{
			try
			{
				return _ToJs(BsonSerializer.Deserialize<BsonValue>(TypeConverter.ToString(_Arg(a, 0))));
			}
			catch(Exception ex) when (ex is not JavaScriptException) { throw _JsError("Invalid Extended JSON: " + ex.Message); }
		});
		g.FastSetDataProperty("EJSON", ejson);

		JsValue[] names = MongoDbMethods.GetNames(null).Where(m => !_BUILTINS.Contains(m)).Select(m => (JsValue) m).ToArray();
		ClrFunction call = new(_Engine, "call", (t, a) =>
		{
			string n = TypeConverter.ToString(_Arg(a, 0));
			JsValue[] args = ((_Arg(a, 1) is JsArray arr) ? _Elements(arr) : []);
			return _ToJsTyped(_Invoke(null, n, args, TypeConverter.ToBoolean(_Arg(a, 2))));
		});
		_Engine.Call(_Engine.Evaluate(_BSON_FUNCTIONS), JsValue.Undefined, [new JsArray(_Engine, names), call]);
		_MinKey = g.Get("MinKey");
		_MaxKey = g.Get("MaxKey");
	}


	/// <summary>Defines the globals that depend on the command: <c>db</c> (the current database of the connection),
	/// <c>params</c> and the registered objects (<c>rs</c>, <c>sh</c>, …).</summary>
	private void _Begin()
	{
		ObjectInstance g = _Engine.Global;
		g.Set("db", _Wrap(new MongoDbShellDatabase(_Context, _Context.Connection.Database)));
		foreach(string i in MongoDbMethods.GetObjectNames())
		{
			object? o = MongoDbMethods.FindObject(i)?.Invoke(_Context);
			if(o != null) { g.Set(i, _Wrap(o)); }
		}

		JsObject p = new(_Engine);
		foreach(MongoDbParameter i in _Context.Command.Parameters)
		{
			string name = i.ParameterName.TrimStart('@', ':', '$');
			if(name.Length > 0) { p.Set(name, _ToJs(_Context.GetParameter(i.ParameterName))); }
		}
		g.Set("params", p);
	}


	/// <summary>Gets the elements of an array.</summary>
	/// <param name="a">Array.</param>
	/// <returns>Returns the elements.</returns>
	internal static JsValue[] _Elements(ObjectInstance a)
	{
		uint n = (uint) TypeConverter.ToLength(a.Get("length"));
		JsValue[] rval = new JsValue[n];
		for(uint i = 0; i < n; i++) { rval[i] = a.Get(i); }
		return rval;
	}


	/// <summary>Formats a value for output.</summary>
	/// <param name="value">Value.</param>
	/// <param name="indent">Indent documents.</param>
	/// <returns>Returns the text.</returns>
	internal string _Format(JsValue value, bool indent)
	{
		switch(value.Type)
		{
			case Types.String: return value.AsString();
			case Types.Undefined:
			case Types.Null:
			case Types.Boolean:
			case Types.Number:
			case Types.BigInt:
			case Types.Symbol:
				return TypeConverter.ToString(value);
		}
		switch(value)
		{
			case _ShellObject s: return (s._Target.ToString() ?? "");
			case ObjectInstance o when (o is JsError): return _ErrorText(o, "");
		}
		if(value.IsCallable()) { return TypeConverter.ToString(value); }

		BsonValue b = _ToBson(value);
		if(b.IsBsonDocument || b.IsBsonArray) { return b.ToJson(indent ? _SHELL_INDENTED : _SHELL); }
		return b.ToJson(_SHELL);
	}


	/// <summary>Prints values as an info message.</summary>
	/// <param name="args">Values.</param>
	/// <param name="indent">Indent documents.</param>
	private void _Print(JsValue[] args, bool indent)
	{
		_Context.RaiseMessage(string.Join(" ", args.Select(m => _Format(m, indent))));
	}


	/// <summary>Implements <c>EJSON.stringify(value, [replacer], [space], [options])</c> and
	/// <c>EJSON.stringify(value, options)</c>; <c>options.relaxed</c> (default TRUE) selects relaxed or canonical Extended JSON.
	/// </summary>
	/// <param name="a">Arguments.</param>
	/// <returns>Returns the text.</returns>
	private JsValue _EjsonStringify(JsValue[] a)
	{
		JsValue options = JsValue.Undefined;
		bool indent = false;
		if(a.Length >= 4) { options = a[3]; }
		else if((a.Length == 2) && a[1].IsObject() && (!a[1].IsCallable()) && (!a[1].IsArray())) { options = a[1]; }
		if(a.Length >= 3) { indent = TypeConverter.ToBoolean(a[2]); }

		bool relaxed = (!options.IsObject() || options.AsObject().Get("relaxed").IsUndefined() || TypeConverter.ToBoolean(options.AsObject().Get("relaxed")));
		JsonWriterSettings s = new() { OutputMode = (relaxed ? JsonOutputMode.RelaxedExtendedJson : JsonOutputMode.CanonicalExtendedJson), Indent = indent };
		return _ToBson(_Arg(a, 0)).ToJson(s);
	}


	/// <summary>Implements <c>load(path)</c>: runs a JavaScript file in the same scope. Needs <c>Allow File Access=true</c>.</summary>
	/// <param name="path">Path.</param>
	/// <returns>Returns undefined, so that the call does not produce a result.</returns>
	private JsValue _Load(string path)
	{
		if(!_Context.Connection._Settings.AllowFileAccess)
		{
			throw _JsError("Access to local files is not allowed; set 'Allow File Access=true' in the connection string.");
		}
		string full = Path.GetFullPath(path);
		if(!File.Exists(full)) { throw _JsError("File '" + full + "' does not exist."); }

		string text = File.ReadAllText(full, Encoding.UTF8);
		try
		{
			_Engine.Execute(text, full);
		}
		catch(JavaScriptException ex) when (ex.Location.SourceFile == full)
		{
			string at = (" (" + Path.GetFileName(full) + ":" + ex.Location.Start.Line + ":" + (ex.Location.Start.Column + 1) + ")");
			if((ex.Error is ObjectInstance o) && _Errors.TryGetValue(o, out _ErrorInfo? info))
			{
				MongoDbException me = info.Exception;
				throw _JsError(new MongoDbException(me.Message + at, me, me.ServerCode, me.CodeName, me.ErrorLabels));
			}
			throw _JsError(_ErrorText(ex.Error, ex.Message) + at);
		}
		catch(Acornima.ParseErrorException ex)
		{
			throw _JsError(ex.Description + " (" + Path.GetFileName(full) + ":" + ex.LineNumber + ":" + (ex.Column + 1) + ")");
		}
		return JsValue.Undefined;
	}
}
