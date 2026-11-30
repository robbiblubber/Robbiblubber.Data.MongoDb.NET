namespace Robbiblubber.Data.MongoDb.JavaScript;

using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Native.Symbol;
using Jint.Runtime;
using Jint.Runtime.Descriptors;
using Jint.Runtime.Interop;

using MongoDB.Bson;
using MongoDB.Driver;

using Robbiblubber.Data.MongoDb.Shell;



/// <summary>This class wraps a shell object (database, collection, cursor, session, …). Properties are the registered methods
/// of the object and, for objects with members, its members (<c>db.people</c>). Cursors can be iterated with
/// <c>hasNext()</c>, <c>next()</c>, <c>forEach()</c>, <c>map()</c>, <c>toArray()</c> and <c>for … of</c>; sessions have
/// <c>withTransaction(fn)</c>.</summary>
internal sealed class _ShellObject: ObjectInstance
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Runtime.</summary>
	private readonly _Runtime _Runtime;

	/// <summary>Method functions.</summary>
	private readonly Dictionary<string, JsValue> _Functions = new(StringComparer.Ordinal);

	/// <summary>Open cursor.</summary>
	private IAsyncCursor<BsonDocument>? _Cursor;

	/// <summary>Buffered documents.</summary>
	private readonly Queue<BsonDocument> _Buffer = new();

	/// <summary>Cursor is exhausted or closed.</summary>
	private bool _Exhausted;

	/// <summary>Map functions.</summary>
	private List<JsValue>? _Maps;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="runtime">Runtime.</param>
	/// <param name="target">Shell object.</param>
	public _ShellObject(_Runtime runtime, object target): base(runtime._Engine)
	{
		_Runtime = runtime;
		_Target = target;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private properties                                                                                               //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the target as cursor.</summary>
	private MongoDbCursor? _AsCursor
	{
		get { return (_Target as MongoDbCursor); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets a function.</summary>
	/// <param name="name">Name.</param>
	/// <param name="f">Implementation.</param>
	/// <returns>Returns the function.</returns>
	private JsValue _Function(string name, Func<JsValue, JsValue[], JsValue> f)
	{
		if(!_Functions.TryGetValue(name, out JsValue? rval)) { _Functions[name] = rval = new ClrFunction(_Runtime._Engine, name, f); }
		return rval;
	}


	/// <summary>Fills the buffer if it is empty.</summary>
	/// <returns>Returns TRUE if a document is available.</returns>
	private bool _HasNext()
	{
		MongoDbCursor c = _AsCursor!;
		while((_Buffer.Count == 0) && (!_Exhausted))
		{
			if(_Cursor == null)
			{
				_Cursor = _Runtime._Wait(c.OpenAsync);
				_Runtime._CursorOpened(this);
			}
			if(!_Runtime._Wait(async ct => await _Cursor.MoveNextAsync(ct).ConfigureAwait(false)))
			{
				_Close();
				break;
			}
			foreach(BsonDocument i in _Cursor.Current) { _Buffer.Enqueue(i); }
		}
		return (_Buffer.Count > 0);
	}


	/// <summary>Gets the next value, NULL if the cursor is exhausted.</summary>
	/// <returns>Returns the value.</returns>
	private JsValue _Next()
	{
		if(!_HasNext()) { return JsValue.Null; }
		JsValue rval = _Runtime._ToJs(_Buffer.Dequeue());
		if(_Maps != null)
		{
			foreach(JsValue i in _Maps) { rval = _Runtime._Engine.Call(i, JsValue.Undefined, [rval]); }
		}
		return rval;
	}


	/// <summary>Gets the remaining values.</summary>
	/// <returns>Returns the values.</returns>
	private List<JsValue> _Remaining()
	{
		List<JsValue> rval = new();
		while(_HasNext()) { rval.Add(_Next()); }
		return rval;
	}


	/// <summary>Gets a JavaScript function argument.</summary>
	/// <param name="args">Arguments.</param>
	/// <param name="name">Method name.</param>
	/// <returns>Returns the function.</returns>
	private JsValue _Callback(JsValue[] args, string name)
	{
		JsValue rval = _Runtime._Arg(args, 0);
		if(!rval.IsCallable()) { throw _Runtime._JsError(name + "() needs a function.", name); }
		return rval;
	}


	/// <summary>Creates an iterator over the remaining values.</summary>
	/// <returns>Returns the iterator.</returns>
	private JsValue _Iterator()
	{
		JsObject rval = new(_Runtime._Engine);
		rval.FastSetDataProperty("next", new ClrFunction(_Runtime._Engine, "next", (t, a) =>
		{
			JsObject r = new(_Runtime._Engine);
			bool more = _HasNext();
			r.FastSetDataProperty("value", (more ? _Next() : JsValue.Undefined));
			r.FastSetDataProperty("done", (!more));
			return r;
		}));
		rval.FastSetDataProperty("return", new ClrFunction(_Runtime._Engine, "return", (t, a) =>
		{
			_Close();
			JsObject r = new(_Runtime._Engine);
			r.FastSetDataProperty("done", true);
			return r;
		}));
		return rval;
	}


	/// <summary>Gets a cursor property.</summary>
	/// <param name="name">Name.</param>
	/// <returns>Returns the property, or NULL if the name is not a cursor property.</returns>
	private JsValue? _CursorProperty(string name)
	{
		switch(name)
		{
			case "hasNext": return _Function(name, (t, a) => _HasNext());
			case "next":
			case "tryNext":
				return _Function(name, (t, a) => _Next());
			case "forEach":
				return _Function(name, (t, a) =>
				{
					JsValue f = _Callback(a, "forEach");
					while(_HasNext())
					{
						JsValue r = _Runtime._Engine.Call(f, JsValue.Undefined, [_Next()]);
						if(r.IsBoolean() && (!r.AsBoolean())) { break; }
					}
					return JsValue.Undefined;
				});
			case "map":
				return _Function(name, (t, a) =>
				{
					(_Maps ??= new()).Add(_Callback(a, "map"));
					return this;
				});
			case "toArray": return _Function(name, (t, a) => new JsArray(_Runtime._Engine, _Remaining().ToArray()));
			case "itcount": return _Function(name, (t, a) => _Remaining().Count);
			case "close":
				return _Function(name, (t, a) =>
				{
					_Close();
					_Buffer.Clear();
					return JsValue.Undefined;
				});
			case "isExhausted": return _Function(name, (t, a) => (!_HasNext()));
			case "isClosed": return _Function(name, (t, a) => (_Exhausted && (_Buffer.Count == 0)));
			case "objsLeftInBatch": return _Function(name, (t, a) => _Buffer.Count);
		}
		return null;
	}


	/// <summary>Implements <c>session.withTransaction(fn, [options])</c>: starts a transaction, calls the function with the
	/// session and commits; if the function fails, the transaction is aborted and the error is rethrown.</summary>
	/// <param name="args">Arguments.</param>
	/// <returns>Returns the value of the function.</returns>
	private JsValue _WithTransaction(JsValue[] args)
	{
		JsValue f = _Callback(args, "withTransaction");
		JsValue options = _Runtime._Arg(args, 1);
		_Runtime._Invoke(_Target, "startTransaction", (options.IsUndefined() ? [] : [options]));
		JsValue rval;
		try
		{
			rval = _Runtime._Engine.Call(f, this, [this]);
		}
		catch(Exception ex) when (ex is not OperationCanceledException)
		{
			try
			{
				_Runtime._Invoke(_Target, "abortTransaction", []);
			}
			catch(JavaScriptException) {}
			throw;
		}
		_Runtime._Invoke(_Target, "commitTransaction", []);
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal properties                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the shell object.</summary>
	internal object _Target
	{
		get;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal methods                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Closes the cursor.</summary>
	internal void _Close()
	{
		_Exhausted = true;
		if(_Cursor != null)
		{
			_Cursor.Dispose();
			_Cursor = null;
			_Runtime._CursorClosed(this);
		}
	}


	/// <summary>Gets the result for the object.</summary>
	/// <returns>Returns the result.</returns>
	internal MongoDbResult _ToResult()
	{
		if((_AsCursor != null) && ((_Cursor != null) || _Exhausted || (_Maps != null)))
		{
			BsonArray rows = new(_Remaining().Select(_Runtime._ToBson));
			return MongoDbResult.FromValue(rows);
		}
		return MongoDbResult.FromValue(_Target);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] ObjectInstance                                                                                        //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override JsValue Get(JsValue property, JsValue receiver)
	{
		if(property.IsSymbol())
		{
			if((_AsCursor != null) && property.Equals(GlobalSymbolRegistry.Iterator)) { return _Function("@@iterator", (t, a) => _Iterator()); }
			return base.Get(property, receiver);
		}

		string name = property.ToString();
		if(GetOwnProperty(property) != PropertyDescriptor.Undefined) { return base.Get(property, receiver); }

		switch(name)
		{
			case "toString": return _Function(name, (t, a) => (_Target.ToString() ?? ""));
			case "toJSON": return _Function(name, (t, a) => (_Target.ToString() ?? ""));
		}
		if(_AsCursor != null)
		{
			JsValue? c = _CursorProperty(name);
			if(c != null) { return c; }
		}
		if((_Target is MongoDbShellSession) && (name == "withTransaction")) { return _Function(name, (t, a) => _WithTransaction(a)); }

		if(MongoDbMethods.Find(_Target.GetType(), name) != null) { return _Function(name, (t, a) => _Runtime._Call(_Target, name, a)); }
		if(_Target is IMongoDbShellObject o)
		{
			if((name == "constructor") || (name == "then") || name.StartsWith("__", StringComparison.Ordinal)) { return base.Get(property, receiver); }
			return _Runtime._Wrap(o.GetMember(name));
		}
		if((name == "length") || _Runtime._Engine.Intrinsics.Object.PrototypeObject.HasProperty(name)) { return base.Get(property, receiver); }

		// unknown methods fail with the message of the shell language when they are called
		return _Function(name, (t, a) => throw _Runtime._JsError(_Runtime._Describe(_Target) + " has no method " + name + "().", name));
	}
}
