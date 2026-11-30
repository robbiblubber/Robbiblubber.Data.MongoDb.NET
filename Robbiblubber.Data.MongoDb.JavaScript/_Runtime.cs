namespace Robbiblubber.Data.MongoDb.JavaScript;

using System.Globalization;
using System.Runtime.CompilerServices;

using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;

using MongoDB.Bson;

using Robbiblubber.Data.MongoDb.Shell;



/// <summary>This class runs a script. Jint runs synchronously on its own thread; every result waits until the reader has moved
/// past it, so that results stream in order and the session is never used by the script and the reader at the same time.
/// </summary>
internal sealed partial class _Runtime
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private constants                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Stack size of the script thread.</summary>
	private const int _STACK_SIZE = (16 * 1024 * 1024);

	/// <summary>Maximum call depth of scripts.</summary>
	private const int _MAX_RECURSION = 2000;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static members                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Runtimes that keep their globals, by connection.</summary>
	private static readonly ConditionalWeakTable<MongoDbConnection, _Runtime> _Kept = new();



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Errors raised by methods, by JavaScript error object.</summary>
	private readonly ConditionalWeakTable<ObjectInstance, _ErrorInfo> _Errors = new();

	/// <summary>Wrappers of shell objects.</summary>
	private readonly ConditionalWeakTable<object, _ShellObject> _Wrappers = new();

	/// <summary>Open cursors.</summary>
	private readonly List<_ShellObject> _OpenCursors = new();

	/// <summary>Script that runs.</summary>
	private _Script _Script = null!;

	/// <summary>Cancellation token.</summary>
	private CancellationToken _Token;

	/// <summary>Signals that a result is pending or that the script has ended.</summary>
	private SemaphoreSlim _Ready = new(0);

	/// <summary>Signals that the reader has moved past the pending result.</summary>
	private SemaphoreSlim _Resume = new(0);

	/// <summary>Completes when the script thread has ended.</summary>
	private TaskCompletionSource _Finished = new(TaskCreationOptions.RunContinuationsAsynchronously);

	/// <summary>Pending result.</summary>
	private MongoDbResult? _Pending;

	/// <summary>Error of the script.</summary>
	private Exception? _Error;

	/// <summary>Script has ended.</summary>
	private volatile bool _Done;

	/// <summary>Reader has stopped reading.</summary>
	private volatile bool _Abandoned;

	/// <summary>The reader has received a result and must resume the script before it waits again.</summary>
	private bool _ResumePending;

	/// <summary>A script runs.</summary>
	private int _Busy;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	public _Runtime()
	{
		_Engine = new Engine(o =>
		{
			o.Strict = false;
			o.RetainFunctionSourceText = true;
			o.Culture = CultureInfo.InvariantCulture;
			o.LimitRecursion(_MAX_RECURSION);
			o.Constraints.Constraints.Add(new _CancellationConstraint(this));
		});
		_Setup();
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Runs the script (script thread).</summary>
	private void _Run()
	{
		try
		{
			_Engine.Execute(in _Script._PreparedScript);
		}
		catch(Exception ex) { _Error = _Translate(ex); }
		finally
		{
			foreach(_ShellObject i in _OpenCursors.ToArray()) { i._Close(); }
			_Done = true;
			Interlocked.Exchange(ref _Busy, 0);
			_Ready.Release();
			_Finished.TrySetResult();
		}
	}


	/// <summary>Translates an exception that ended the script.</summary>
	/// <param name="ex">Exception.</param>
	/// <returns>Returns the exception for the reader, or NULL if the reader stopped reading.</returns>
	private Exception? _Translate(Exception ex)
	{
		switch(ex)
		{
			case _AbortException:
				return null;
			case OperationCanceledException:
			case ExecutionCanceledException:
				return new OperationCanceledException(_Token);
			case JavaScriptException js:
				(int line, int col) = _Script._Map(js.Location.Start.Line, js.Location.Start.Column);
				if((js.Error is ObjectInstance o) && _Errors.TryGetValue(o, out _ErrorInfo? info))
				{
					if(info.Method != null) { (line, col) = _Script._MethodPosition(js.Location, info.Method); }
					return info.Exception._At(line, col);
				}
				return new MongoDbException(_ErrorText(js.Error, js.Message), ex)._At(line, col);
			case MongoDbException:
				return ex;
		}
		Exception x = MongoDbException._Wrap(ex);
		return ((x is MongoDbException) ? x : new MongoDbException(ex.Message, ex));
	}


	/// <summary>Gets the message for a JavaScript error.</summary>
	/// <param name="error">Error value.</param>
	/// <param name="message">Exception message.</param>
	/// <returns>Returns the message.</returns>
	private static string _ErrorText(JsValue error, string message)
	{
		if((error is ObjectInstance o) && (o is JsError))
		{
			string name = TypeConverter.ToString(o.Get("name"));
			string msg = TypeConverter.ToString(o.Get("message"));
			return (((name == "Error") || (name.Length == 0)) ? msg : (name + ": " + msg));
		}
		return message;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal properties                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the engine.</summary>
	internal Engine _Engine
	{
		get;
	}


	/// <summary>Gets the execution context of the running script.</summary>
	internal MongoDbExecutionContext _Context
	{
		get; private set;
	} = null!;


	/// <summary>Gets the cancellation token.</summary>
	internal CancellationToken _CancellationToken
	{
		get { return _Token; }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal methods                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the runtime for a script.</summary>
	/// <param name="connection">Connection.</param>
	/// <param name="keepGlobals">Keep the globals of the connection between commands.</param>
	/// <returns>Returns the runtime.</returns>
	internal static _Runtime _Get(MongoDbConnection connection, bool keepGlobals)
	{
		return (keepGlobals ? _Kept.GetValue(connection, m => new _Runtime()) : new _Runtime());
	}


	/// <summary>Starts a script on the script thread.</summary>
	/// <param name="script">Script.</param>
	/// <param name="context">Execution context.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <exception cref="InvalidOperationException">Another script runs.</exception>
	internal void _Start(_Script script, MongoDbExecutionContext context, CancellationToken cancellationToken)
	{
		if(Interlocked.CompareExchange(ref _Busy, 1, 0) != 0) { throw new InvalidOperationException("Another JavaScript command runs on this connection."); }

		_Script = script;
		_Context = context;
		_Token = cancellationToken;
		_Ready = new(0);
		_Resume = new(0);
		_Finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
		_Pending = null;
		_Error = null;
		_Done = _Abandoned = _ResumePending = false;
		try
		{
			_Begin();
		}
		catch
		{
			Interlocked.Exchange(ref _Busy, 0);
			throw;
		}

		Thread t = new(_Run, _STACK_SIZE) { IsBackground = true, Name = "MongoDb JavaScript" };
		t.Start();
	}


	/// <summary>Gets the next result (reader).</summary>
	/// <returns>Returns the result, or NULL when the script has ended.</returns>
	internal async Task<MongoDbResult?> _NextAsync()
	{
		if(_ResumePending)
		{
			_ResumePending = false;
			_Resume.Release();
		}
		await _Ready.WaitAsync(_Token).ConfigureAwait(false);

		MongoDbResult? rval = _Pending;
		if(rval != null)
		{
			_Pending = null;
			_ResumePending = true;
			return rval;
		}
		if(_Error != null) { throw _Error; }
		return null;
	}


	/// <summary>Stops the script if it is still running and waits until it has ended (reader).</summary>
	internal async Task _StopAsync()
	{
		if(!_Done)
		{
			_Abandoned = true;
			_Resume.Release();
		}
		await _Finished.Task.ConfigureAwait(false);
	}


	/// <summary>Hands a result to the reader and waits until the reader has moved past it (script thread).</summary>
	/// <param name="result">Result.</param>
	internal void _Emit(MongoDbResult result)
	{
		if(_Abandoned) { throw new _AbortException(); }
		_Pending = result;
		_Ready.Release();
		_Resume.Wait(_Token);
		if(_Abandoned) { throw new _AbortException(); }
	}


	/// <summary>Registers an open cursor.</summary>
	/// <param name="cursor">Cursor.</param>
	internal void _CursorOpened(_ShellObject cursor)
	{
		_OpenCursors.Add(cursor);
	}


	/// <summary>Unregisters a cursor.</summary>
	/// <param name="cursor">Cursor.</param>
	internal void _CursorClosed(_ShellObject cursor)
	{
		_OpenCursors.Remove(cursor);
	}


	/// <summary>Waits for a task on the script thread; exceptions become JavaScript errors.</summary>
	/// <typeparam name="T">Result type.</typeparam>
	/// <param name="task">Task.</param>
	/// <param name="method">Name of the method that runs, NULL if unknown.</param>
	/// <returns>Returns the result.</returns>
	internal T _Wait<T>(Func<CancellationToken, Task<T>> task, string? method = null)
	{
		try
		{
			return task(_Token).GetAwaiter().GetResult();
		}
		catch(Exception ex) when ((ex is not OperationCanceledException) && (ex is not JavaScriptException) && (ex is not _AbortException))
		{
			throw _JsError(ex, method);
		}
	}


	/// <summary>Creates a JavaScript error for an exception. The error has the properties <c>code</c>, <c>codeName</c>,
	/// <c>errorLabels</c> and <c>errInfo</c> if the server reported them; if it ends the script, the original exception is
	/// rethrown.</summary>
	/// <param name="ex">Exception.</param>
	/// <param name="method">Name of the method that failed, NULL if unknown; the error position points to it.</param>
	/// <returns>Returns the exception to throw.</returns>
	internal JavaScriptException _JsError(Exception ex, string? method = null)
	{
		Exception x = MongoDbException._Wrap(ex);
		MongoDbException me = ((x as MongoDbException) ?? new MongoDbException(x.Message, x));

		ObjectInstance err = _Engine.Intrinsics.Error.Construct(me.Message);
		if(me.ServerCode >= 0) { err.Set("code", me.ServerCode); }
		if(!string.IsNullOrEmpty(me.CodeName)) { err.Set("codeName", me.CodeName); }
		if(me.ErrorLabels.Count > 0) { err.Set("errorLabels", new JsArray(_Engine, me.ErrorLabels.Select(m => (JsValue) m).ToArray())); }
		if(me.Details != null) { err.Set("errInfo", _ToJs(me.Details)); }
		_Errors.AddOrUpdate(err, new _ErrorInfo(me, method));
		return new JavaScriptException(err);
	}


	/// <summary>Creates a JavaScript error with a message.</summary>
	/// <param name="message">Message.</param>
	/// <param name="method">Name of the method that failed, NULL if unknown.</param>
	/// <returns>Returns the exception to throw.</returns>
	internal JavaScriptException _JsError(string message, string? method = null)
	{
		return _JsError(new MongoDbException(message), method);
	}


	/// <summary>Calls a registered method.</summary>
	/// <param name="target">Target object, NULL for global functions.</param>
	/// <param name="name">Method name.</param>
	/// <param name="args">Arguments.</param>
	/// <param name="isNew">Called as constructor.</param>
	/// <returns>Returns the result.</returns>
	internal object? _Invoke(object? target, string name, JsValue[] args, bool isNew = false)
	{
		IMongoDbMethod method = (MongoDbMethods.Find(target?.GetType(), name) ??
								 throw _JsError(((target == null) ? (name + " is not a function.") : (_Describe(target) + " has no method " + name + "().")), name));

		int n = args.Length;
		while((n > 0) && args[n - 1].IsUndefined()) { n--; }
		List<BsonValue> a = new(n);
		for(int i = 0; i < n; i++) { a.Add(_ToBson(args[i])); }

		MongoDbMethodCall call = new(_Context, target, name, a, isNew);
		return _Wait(async ct => await method.InvokeAsync(call, ct).ConfigureAwait(false), name);
	}


	/// <summary>Calls a registered method and converts the result.</summary>
	/// <param name="target">Target object, NULL for global functions.</param>
	/// <param name="name">Method name.</param>
	/// <param name="args">Arguments.</param>
	/// <param name="isNew">Called as constructor.</param>
	/// <returns>Returns the result.</returns>
	internal JsValue _Call(object? target, string name, JsValue[] args, bool isNew = false)
	{
		return _Wrap(_Invoke(target, name, args, isNew));
	}


	/// <summary>Converts a method result to a JavaScript value.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns the JavaScript value.</returns>
	internal JsValue _Wrap(object? value)
	{
		switch(value)
		{
			case null: return JsValue.Undefined;
			case BsonValue b: return _ToJs(b);
			case string s: return s;
			case bool f: return f;
			case int i: return i;
			case long l: return l;
			case double d: return d;
		}
		return _Wrappers.GetValue(value, m => new _ShellObject(this, m));
	}


	/// <summary>Converts a value to a result.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns the result, or NULL if the value is undefined.</returns>
	internal MongoDbResult? _ToResult(JsValue value)
	{
		return value switch
		{
			_ when value.IsUndefined() => null,
			_ShellObject s => s._ToResult(),
			_BsonObject b => MongoDbResult.FromValue(b._Value),
			_ => MongoDbResult.FromValue(_ToBson(value))
		};
	}


	/// <summary>Describes a shell object for error messages.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns the description.</returns>
	internal static string _Describe(object value)
	{
		return value switch
		{
			MongoDbShellDatabase d => "database " + d.Name,
			MongoDbShellCollection c => "collection " + c.FullName,
			MongoDbCursor => "a cursor",
			_ => value.GetType().Name
		};
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [record] _ErrorInfo                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>This record describes an error raised by a method.</summary>
	/// <param name="Exception">Exception.</param>
	/// <param name="Method">Method name, NULL if unknown.</param>
	private sealed record _ErrorInfo(MongoDbException Exception, string? Method);



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [class] _CancellationConstraint                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>This constraint ends a script when its command is canceled.</summary>
	private sealed class _CancellationConstraint: Constraint
	{
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// private members                                                                                              //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <summary>Runtime.</summary>
		private readonly _Runtime _Runtime;



		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// constructors                                                                                                 //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <summary>Creates a new instance of this class.</summary>
		/// <param name="runtime">Runtime.</param>
		public _CancellationConstraint(_Runtime runtime)
		{
			_Runtime = runtime;
		}



		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// [override] Constraint                                                                                        //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <inheritdoc/>
		public override void Check()
		{
			_Runtime._Token.ThrowIfCancellationRequested();
		}


		/// <inheritdoc/>
		public override void Reset()
		{}
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [class] _AbortException                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>This exception ends a script whose reader has stopped reading.</summary>
	private sealed class _AbortException: Exception
	{}
}
