namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class implements the methods of the client (<c>db.getMongo()</c>).</summary>
[MongoDbMethod(typeof(MongoDbShellClient), "startSession", "getDB", "getDBNames")]
internal sealed class _ClientMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellClient client = call.GetTarget<MongoDbShellClient>();
		switch(call.Name.ToLowerInvariant())
		{
			case "startsession":
				call.CheckArguments(0, 1);
				BsonDocument? o = call.GetDocument(0, "options");
				if(o != null)
				{
					foreach(BsonElement i in o)
					{
						if((i.Name == "causalConsistency") && call.ToBoolean(i.Value)) { continue; }
						throw call.Error("The connection has one causally consistent session; option '" + i.Name + "' is not supported. " +
										 "Pass transaction options to startTransaction().");
					}
				}
				return new MongoDbShellSession(call.Context);

			case "getdb":
				call.CheckArguments(1, 1);
				return new MongoDbShellDatabase(call.Context, call.GetRequiredString(0, "database name"));

			case "getdbnames":
				call.CheckArguments(0, 0);
				IAsyncCursor<string> names = await call.Context.Client.ListDatabaseNamesAsync(call.Context.Session, cancellationToken).ConfigureAwait(false);
				return new BsonArray((await names.ToListAsync(cancellationToken).ConfigureAwait(false)).Order(StringComparer.Ordinal));
		}
		throw call.Error("Unknown method.");
	}
}



/// <summary>This class implements the methods of the session (<c>db.getMongo().startSession()</c>).</summary>
[MongoDbMethod(typeof(MongoDbShellSession), "startTransaction", "commitTransaction", "abortTransaction", "getDatabase", "getSessionId", "endSession",
			   "withTransaction")]
internal sealed class _SessionMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates transaction options from an option document.</summary>
	/// <param name="call">Call.</param>
	/// <param name="d">Option document.</param>
	/// <returns>Returns the options.</returns>
	private static TransactionOptions _TransactionOptions(MongoDbMethodCall call, BsonDocument? d)
	{
		ReadConcern? rc = null;
		WriteConcern? wc = null;
		TimeSpan? maxCommit = null;
		if(d != null)
		{
			foreach(BsonElement i in d)
			{
				switch(i.Name)
				{
					case "readConcern":
						BsonValue level = (i.Value.IsBsonDocument ? i.Value.AsBsonDocument.GetValue("level", BsonNull.Value) : i.Value);
						if((!level.IsString) || (!Enum.TryParse(level.AsString, true, out ReadConcernLevel l)) || (!Enum.IsDefined(l)))
						{
							throw call.Error("readConcern must be { level: 'local' | 'majority' | 'snapshot' }.");
						}
						rc = new ReadConcern(l);
						break;
					case "writeConcern":
						wc = _Options._WriteConcern(call, i.Value);
						break;
					case "readPreference":
						BsonValue mode = (i.Value.IsBsonDocument ? i.Value.AsBsonDocument.GetValue("mode", BsonNull.Value) : i.Value);
						if((!mode.IsString) || (!mode.AsString.Equals("primary", StringComparison.OrdinalIgnoreCase)))
						{
							throw call.Error("Transactions must read from the primary (readPreference 'primary').");
						}
						break;
					case "maxCommitTimeMS":
						maxCommit = _Options._Milliseconds(call, i.Value, i.Name);
						break;
					default:
						throw _Options._Unknown(call, i.Name);
				}
			}
		}
		return new TransactionOptions(rc, ReadPreference.Primary, wc, maxCommit);
	}


	/// <summary>Gets the transaction of the connection.</summary>
	/// <param name="call">Call.</param>
	/// <returns>Returns the transaction.</returns>
	/// <exception cref="MongoDbException">There is no transaction.</exception>
	private static MongoDbTransaction _Transaction(MongoDbMethodCall call)
	{
		return (call.Context.Connection.Transaction ?? throw call.Error("There is no transaction in progress."));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellSession session = call.GetTarget<MongoDbShellSession>();
		switch(call.Name.ToLowerInvariant())
		{
			case "starttransaction":
				call.CheckArguments(0, 1);
				if(call.Context.Connection.Transaction != null) { throw call.Error("A transaction is already in progress."); }
				call.Context.Connection.BeginTransaction(_TransactionOptions(call, call.GetDocument(0, "options")));
				call.Context.RaiseMessage("transaction started", call.Line);
				return null;

			case "committransaction":
				call.CheckArguments(0, 0);
				await _Transaction(call).CommitAsync(cancellationToken).ConfigureAwait(false);
				return new BsonDocument("ok", 1);

			case "aborttransaction":
				call.CheckArguments(0, 0);
				await _Transaction(call).RollbackAsync(cancellationToken).ConfigureAwait(false);
				return new BsonDocument("ok", 1);

			case "getdatabase":
				call.CheckArguments(1, 1);
				return new MongoDbShellDatabase(call.Context, call.GetRequiredString(0, "database name"));

			case "getsessionid":
				call.CheckArguments(0, 0);
				return session.SessionId;

			case "endsession":
				call.CheckArguments(0, 0);
				if(call.Context.Connection.Transaction != null) { await call.Context.Connection.Transaction.RollbackAsync(cancellationToken).ConfigureAwait(false); }
				return null;

			case "withtransaction":
				throw call.Error("withTransaction() needs a function and is only available with the JavaScript extension. Use startTransaction(), " +
								 "the statements and commitTransaction().");
		}
		throw call.Error("Unknown method.");
	}
}



/// <summary>This class implements <c>watch()</c> on collections, databases and the client.</summary>
[MongoDbMethod(typeof(MongoDbShellCollection), "watch")]
[MongoDbMethod(typeof(MongoDbShellDatabase), "watch")]
[MongoDbMethod(typeof(MongoDbShellClient), "watch")]
internal sealed class _WatchMethod: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets an enumeration value by its mongosh name.</summary>
	/// <typeparam name="T">Enumeration type.</typeparam>
	/// <param name="call">Call.</param>
	/// <param name="v">Value.</param>
	/// <param name="name">Option name.</param>
	/// <param name="values">Allowed values with their enumeration values.</param>
	/// <returns>Returns the enumeration value.</returns>
	private static T _Enum<T>(MongoDbMethodCall call, BsonValue v, string name, params (string Name, T Value)[] values)
	{
		if(v.IsString)
		{
			foreach((string Name, T Value) i in values)
			{
				if(i.Name == v.AsString) { return i.Value; }
			}
		}
		throw call.Error(name + " must be one of " + string.Join(", ", values.Select(m => "'" + m.Name + "'")) + ".");
	}


	/// <summary>Creates change stream options from an option document.</summary>
	/// <param name="call">Call.</param>
	/// <param name="d">Option document.</param>
	/// <returns>Returns the options.</returns>
	private static ChangeStreamOptions _StreamOptions(MongoDbMethodCall call, BsonDocument? d)
	{
		ChangeStreamOptions rval = new();
		if(d == null) { return rval; }
		foreach(BsonElement i in d)
		{
			BsonValue v = i.Value;
			switch(i.Name)
			{
				case "fullDocument":
					rval.FullDocument = _Enum(call, v, i.Name, ("default", ChangeStreamFullDocumentOption.Default), ("updateLookup", ChangeStreamFullDocumentOption.UpdateLookup),
											  ("whenAvailable", ChangeStreamFullDocumentOption.WhenAvailable), ("required", ChangeStreamFullDocumentOption.Required));
					break;
				case "fullDocumentBeforeChange":
					rval.FullDocumentBeforeChange = _Enum(call, v, i.Name, ("off", ChangeStreamFullDocumentBeforeChangeOption.Off),
														  ("whenAvailable", ChangeStreamFullDocumentBeforeChangeOption.WhenAvailable),
														  ("required", ChangeStreamFullDocumentBeforeChangeOption.Required));
					break;
				case "resumeAfter": rval.ResumeAfter = _Options._Document(call, v, i.Name); break;
				case "startAfter": rval.StartAfter = _Options._Document(call, v, i.Name); break;
				case "startAtOperationTime":
					if(v is not BsonTimestamp ts) { throw call.Error("startAtOperationTime must be a Timestamp."); }
					rval.StartAtOperationTime = ts;
					break;
				case "batchSize": rval.BatchSize = _Options._Int(call, v, i.Name); break;
				case "maxAwaitTimeMS": rval.MaxAwaitTime = _Options._Milliseconds(call, v, i.Name); break;
				case "collation": rval.Collation = _Options._Collation(call, v); break;
				case "showExpandedEvents": rval.ShowExpandedEvents = call.ToBoolean(v); break;
				case "comment": rval.Comment = v; break;
				default: throw _Options._Unknown(call, i.Name);
			}
		}
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		call.CheckArguments(0, 2);
		BsonValue? p = call.GetValue(0);
		List<BsonDocument> pipeline = (((p == null) || p.IsBsonNull) ? [] : _Options._Pipeline(call, p));
		ChangeStreamOptions options = _StreamOptions(call, call.GetDocument(1, "options"));
		return ValueTask.FromResult<object?>(new MongoDbChangeStream(call.Context, call.Target!, pipeline, options));
	}
}



/// <summary>This class implements the server operation methods of databases: <c>getMongo()</c>, <c>currentOp()</c> and
/// <c>killOp()</c>.</summary>
[MongoDbMethod(typeof(MongoDbShellDatabase), "getMongo", "currentOp", "killOp")]
internal sealed class _OperationMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		IMongoDatabase admin = call.Context.GetDatabase("admin");
		switch(call.Name.ToLowerInvariant())
		{
			case "getmongo":
				call.CheckArguments(0, 0);
				return new MongoDbShellClient(call.Context);

			case "currentop":
			{
				call.CheckArguments(0, 1);
				BsonDocument stage = new() { { "allUsers", true }, { "idleConnections", false } };
				BsonDocument match = new();
				BsonValue? a = call.GetValue(0);
				if((a != null) && a.IsBoolean)
				{
					if(a.AsBoolean) { stage = new() { { "allUsers", true }, { "idleConnections", true }, { "idleCursors", true }, { "idleSessions", true } }; }
				}
				else
				{
					BsonDocument? f = call.GetDocument(0, "filter");
					if(f != null)
					{
						foreach(BsonElement i in f)
						{
							if(i.Name == "$all")
							{
								bool all = call.ToBoolean(i.Value);
								stage["idleConnections"] = all;
								stage["idleCursors"] = all;
								stage["idleSessions"] = all;
							}
							else if(i.Name == "$ownOps") { stage["allUsers"] = (!call.ToBoolean(i.Value)); }
							else { match.Add(i); }
						}
					}
				}

				List<BsonDocument> pipeline = [new BsonDocument("$currentOp", stage)];
				if(match.ElementCount > 0) { pipeline.Add(new BsonDocument("$match", match)); }
				IAsyncCursor<BsonDocument> c = await admin.AggregateAsync(PipelineDefinition<NoPipelineInput, BsonDocument>.Create(pipeline),
																		  cancellationToken: cancellationToken).ConfigureAwait(false);
				return new BsonDocument { { "inprog", new BsonArray(await c.ToListAsync(cancellationToken).ConfigureAwait(false)) }, { "ok", 1 } };
			}

			case "killop":
			{
				call.CheckArguments(1, 1);
				BsonValue op = call.Arguments[0];
				if(!(op.IsNumeric || op.IsString)) { throw call.Error("The operation id must be a number or a string."); }
				BsonDocument r = await admin.RunCommandAsync<BsonDocument>(new BsonDocument { { "killOp", 1 }, { "op", op } }, cancellationToken: cancellationToken)
											.ConfigureAwait(false);
				return _Options._Clean(r);
			}
		}
		throw call.Error("Unknown method.");
	}
}
