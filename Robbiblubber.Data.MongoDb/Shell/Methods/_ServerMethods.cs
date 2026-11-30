namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using System.Globalization;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class implements the server and diagnostic methods of the database (<c>db.serverStatus()</c>,
/// <c>db.hello()</c>, <c>db.stats()</c> and so on) and the profiler. The commands run without the session of the connection.</summary>
[MongoDbMethod(typeof(MongoDbShellDatabase), "serverStatus", "hello", "isMaster", "stats", "hostInfo", "serverBuildInfo", "serverCmdLineOpts",
			   "listCommands", "getLogComponents", "setLogLevel", "fsyncLock", "fsyncUnlock", "getProfilingStatus", "getProfilingLevel",
			   "setProfilingLevel", "getReplicationInfo", "printReplicationInfo", "printSecondaryReplicationInfo")]
internal sealed class _ServerMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Builds the nested <c>logComponentVerbosity</c> document for a component.</summary>
	/// <param name="call">Call.</param>
	/// <param name="level">Verbosity level.</param>
	/// <param name="component">Component (for example <c>storage.journal</c>), NULL for the default verbosity.</param>
	/// <returns>Returns the document.</returns>
	private static BsonDocument _Verbosity(MongoDbMethodCall call, int level, string? component)
	{
		BsonDocument rval = new("verbosity", level);
		if(string.IsNullOrEmpty(component)) { return rval; }

		string[] parts = component.Split('.');
		for(int i = parts.Length - 1; i >= 0; i--)
		{
			if(parts[i].Length == 0) { throw call.Error("Invalid log component '" + component + "'."); }
			rval = new BsonDocument(parts[i], rval);
		}
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellDatabase db = call.GetTarget<MongoDbShellDatabase>();
		IMongoDatabase admin = call.Context.GetDatabase("admin");
		BsonDocument cmd;
		switch(call.Name.ToLowerInvariant())
		{
			case "serverstatus":
				call.CheckArguments(0, 1);
				cmd = new BsonDocument("serverStatus", 1);
				BsonDocument? so = call.GetDocument(0, "options");
				if(so != null) { cmd.AddRange(so); }
				return await _Options._CommandAsync(admin, cmd, cancellationToken).ConfigureAwait(false);

			case "hello":
			case "ismaster":
				call.CheckArguments(0, 0);
				return await _Options._CommandAsync(admin, new BsonDocument(((call.Name.ToLowerInvariant() == "hello") ? "hello" : "isMaster"), 1),
													cancellationToken).ConfigureAwait(false);

			case "stats":
			{
				call.CheckArguments(0, 1);
				cmd = new BsonDocument("dbStats", 1);
				BsonValue? a = call.GetValue(0);
				if(a != null)
				{
					if(a.IsNumeric) { cmd["scale"] = _Options._Int(call, a, "scale"); }
					else { _UserMethods._AddOptions(call, cmd, 0, "scale", "freeStorage"); }
				}
				return await _Options._CommandAsync(db.Database, cmd, cancellationToken).ConfigureAwait(false);
			}

			case "hostinfo":
				call.CheckArguments(0, 0);
				return await _Options._CommandAsync(admin, new BsonDocument("hostInfo", 1), cancellationToken).ConfigureAwait(false);

			case "serverbuildinfo":
				call.CheckArguments(0, 0);
				return await _Options._CommandAsync(admin, new BsonDocument("buildInfo", 1), cancellationToken).ConfigureAwait(false);

			case "servercmdlineopts":
				call.CheckArguments(0, 0);
				return await _Options._CommandAsync(admin, new BsonDocument("getCmdLineOpts", 1), cancellationToken).ConfigureAwait(false);

			case "listcommands":
			{
				call.CheckArguments(0, 0);
				BsonDocument r = await _Options._CommandAsync(admin, new BsonDocument("listCommands", 1), cancellationToken).ConfigureAwait(false);
				List<BsonDocument> rows = new();
				foreach(BsonElement i in r["commands"].AsBsonDocument.OrderBy(m => m.Name, StringComparer.Ordinal))
				{
					BsonDocument d = new("name", i.Name);
					if(i.Value is BsonDocument c) { d.AddRange(c); }
					rows.Add(d);
				}
				return MongoDbResult.FromDocuments(rows);
			}

			case "getlogcomponents":
				call.CheckArguments(0, 0);
				BsonDocument lc = await _Options._CommandAsync(admin, new BsonDocument { { "getParameter", 1 }, { "logComponentVerbosity", 1 } },
															   cancellationToken).ConfigureAwait(false);
				return lc["logComponentVerbosity"];

			case "setloglevel":
			{
				call.CheckArguments(1, 2);
				int level = _Options._Int(call, call.Arguments[0], "level");
				BsonValue? comp = call.GetValue(1);
				if((comp != null) && (!comp.IsString) && (!comp.IsBsonNull)) { throw call.Error("The log component must be a string."); }
				cmd = new BsonDocument { { "setParameter", 1 }, { "logComponentVerbosity", _Verbosity(call, level, (comp?.IsString == true) ? comp.AsString : null) } };
				return await _Options._CommandAsync(admin, cmd, cancellationToken).ConfigureAwait(false);
			}

			case "fsynclock":
				call.CheckArguments(0, 0);
				return await _Options._CommandAsync(admin, new BsonDocument { { "fsync", 1 }, { "lock", true } }, cancellationToken).ConfigureAwait(false);

			case "fsyncunlock":
				call.CheckArguments(0, 0);
				return await _Options._CommandAsync(admin, new BsonDocument("fsyncUnlock", 1), cancellationToken).ConfigureAwait(false);

			case "getprofilingstatus":
			{
				call.CheckArguments(0, 0);
				BsonDocument r = await _Options._CommandAsync(db.Database, new BsonDocument("profile", -1), cancellationToken).ConfigureAwait(false);
				r.Remove("ok");
				return r;
			}

			case "getprofilinglevel":
				call.CheckArguments(0, 0);
				return (await _Options._CommandAsync(db.Database, new BsonDocument("profile", -1), cancellationToken).ConfigureAwait(false))["was"];

			case "setprofilinglevel":
			{
				call.CheckArguments(1, 2);
				int level = _Options._Int(call, call.Arguments[0], "level");
				if((level < 0) || (level > 2)) { throw call.Error("The profiling level must be 0, 1 or 2."); }
				cmd = new BsonDocument("profile", level);
				BsonValue? o = call.GetValue(1);
				if(o != null)
				{
					if(o.IsNumeric) { cmd["slowms"] = _Options._Int(call, o, "slowms"); }
					else { _UserMethods._AddOptions(call, cmd, 1, "slowms", "sampleRate", "filter"); }
				}
				return await _Options._CommandAsync(db.Database, cmd, cancellationToken).ConfigureAwait(false);
			}

			case "getreplicationinfo":
				call.CheckArguments(0, 0);
				return await _Replication._InfoAsync(call.Context, cancellationToken).ConfigureAwait(false);

			case "printreplicationinfo":
				call.CheckArguments(0, 0);
				return _Replication._PrintInfo(await _Replication._InfoAsync(call.Context, cancellationToken).ConfigureAwait(false));

			case "printsecondaryreplicationinfo":
				call.CheckArguments(0, 0);
				return await _Replication._SecondaryInfoAsync(call.Context, cancellationToken).ConfigureAwait(false);
		}
		throw call.Error("Unknown method.");
	}
}



/// <summary>This class provides the replication information helpers used by <c>db</c> and <c>rs</c>.</summary>
internal static class _Replication
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Converts a timestamp into a date.</summary>
	/// <param name="ts">Timestamp.</param>
	/// <returns>Returns the date.</returns>
	private static BsonDateTime _Date(BsonTimestamp ts)
	{
		return new BsonDateTime(DateTimeOffset.FromUnixTimeSeconds(ts.Timestamp).UtcDateTime);
	}


	/// <summary>Rounds a value to two decimals.</summary>
	/// <param name="v">Value.</param>
	/// <returns>Returns the rounded value.</returns>
	private static double _Round(double v)
	{
		return Math.Round(v, 2, MidpointRounding.AwayFromZero);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the oplog information of the server (<c>db.getReplicationInfo()</c>).</summary>
	/// <param name="context">Execution context.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the information document.</returns>
	/// <exception cref="MongoDbException">The server has no oplog.</exception>
	internal static async Task<BsonDocument> _InfoAsync(MongoDbExecutionContext context, CancellationToken ct)
	{
		IMongoDatabase local = context.GetDatabase("local");
		IAsyncCursor<string> names = await local.ListCollectionNamesAsync(new ListCollectionNamesOptions { Filter = new BsonDocument("name", "oplog.rs") },
																		  ct).ConfigureAwait(false);
		if(!await names.AnyAsync(ct).ConfigureAwait(false)) { throw new MongoDbException("There is no oplog (local.oplog.rs); the server is not part of a replica set."); }

		IMongoCollection<BsonDocument> oplog = local.GetCollection<BsonDocument>("oplog.rs");
		BsonDocument stats = (await (await oplog.AggregateAsync<BsonDocument>(new[] { new BsonDocument("$collStats", new BsonDocument("storageStats", new BsonDocument())) },
																			  cancellationToken: ct).ConfigureAwait(false)).FirstAsync(ct).ConfigureAwait(false))["storageStats"].AsBsonDocument;
		double size = stats.GetValue("size", 0).ToDouble();
		double maxSize = stats.GetValue("maxSize", 0).ToDouble();

		FindOptions<BsonDocument> first = new() { Sort = new BsonDocument("$natural", 1), Limit = 1, Projection = new BsonDocument("ts", 1) };
		FindOptions<BsonDocument> last = new() { Sort = new BsonDocument("$natural", -1), Limit = 1, Projection = new BsonDocument("ts", 1) };
		BsonDocument? f = await (await oplog.FindAsync(FilterDefinition<BsonDocument>.Empty, first, ct).ConfigureAwait(false)).FirstOrDefaultAsync(ct).ConfigureAwait(false);
		BsonDocument? l = await (await oplog.FindAsync(FilterDefinition<BsonDocument>.Empty, last, ct).ConfigureAwait(false)).FirstOrDefaultAsync(ct).ConfigureAwait(false);

		BsonDocument rval = new()
		{
			{ "configuredLogSizeMB", maxSize / (1024 * 1024) },
			{ "logSizeMB", Math.Max(maxSize, size) / (1024 * 1024) },
			{ "usedMB", _Round(size / (1024 * 1024)) }
		};
		if((f != null) && (l != null))
		{
			BsonTimestamp tf = f["ts"].AsBsonTimestamp, tl = l["ts"].AsBsonTimestamp;
			long diff = (long) tl.Timestamp - tf.Timestamp;
			rval.Add("timeDiff", diff);
			rval.Add("timeDiffHours", _Round(diff / 3600.0));
			rval.Add("tFirst", _Date(tf));
			rval.Add("tLast", _Date(tl));
		}
		rval.Add("now", new BsonDateTime(DateTime.UtcNow));
		return rval;
	}


	/// <summary>Formats the oplog information like <c>db.printReplicationInfo()</c>.</summary>
	/// <param name="info">Information from <see cref="_InfoAsync"/>.</param>
	/// <returns>Returns the formatted document.</returns>
	internal static BsonDocument _PrintInfo(BsonDocument info)
	{
		CultureInfo c = CultureInfo.InvariantCulture;
		BsonDocument rval = new()
		{
			{ "configured oplog size", info["configuredLogSizeMB"].ToDouble().ToString("0.00", c) + " MB" },
			{ "used", info["usedMB"].ToDouble().ToString("0.00", c) + " MB" }
		};
		if(info.Contains("timeDiff"))
		{
			rval.Add("log length start to end", info["timeDiff"].ToInt64().ToString(c) + " secs (" + info["timeDiffHours"].ToDouble().ToString("0.##", c) + " hrs)");
			rval.Add("oplog first event time", info["tFirst"]);
			rval.Add("oplog last event time", info["tLast"]);
		}
		rval.Add("now", info["now"]);
		return rval;
	}


	/// <summary>Gets the replication lag of the secondaries (<c>printSecondaryReplicationInfo()</c>).</summary>
	/// <param name="context">Execution context.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns one row per secondary.</returns>
	internal static async Task<MongoDbResult> _SecondaryInfoAsync(MongoDbExecutionContext context, CancellationToken ct)
	{
		BsonDocument status = await _Options._CommandAsync(context.GetDatabase("admin"), new BsonDocument("replSetGetStatus", 1), ct).ConfigureAwait(false);
		BsonArray members = status["members"].AsBsonArray;

		DateTime? primary = null;
		foreach(BsonValue i in members)
		{
			if(i["stateStr"] == "PRIMARY") { primary = i["optimeDate"].ToUniversalTime(); }
		}

		List<BsonDocument> rows = new();
		foreach(BsonValue i in members)
		{
			string state = i["stateStr"].AsString;
			if((state == "PRIMARY") || (state == "ARBITER")) { continue; }

			BsonDocument row = new() { { "source", i["name"] }, { "state", state } };
			if(i.AsBsonDocument.TryGetValue("optimeDate", out BsonValue od))
			{
				row.Add("syncedTo", od);
				row.Add("lagSeconds", (primary == null) ? BsonNull.Value : (BsonValue) (long) (primary.Value - od.ToUniversalTime()).TotalSeconds);
			}
			rows.Add(row);
		}
		return MongoDbResult.FromDocuments(rows);
	}
}
