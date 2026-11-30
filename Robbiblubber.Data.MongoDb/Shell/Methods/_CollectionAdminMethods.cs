namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class implements the administrative methods of collections: statistics, validation, commands and
/// <c>explain()</c>.</summary>
[MongoDbMethod(typeof(MongoDbShellCollection), "stats", "dataSize", "storageSize", "totalIndexSize", "totalSize", "isCapped", "exists", "validate",
			   "runCommand", "getDB", "explain")]
internal sealed class _CollectionAdminMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the storage statistics of a collection with <c>$collStats</c>.</summary>
	/// <param name="call">Call.</param>
	/// <param name="coll">Collection.</param>
	/// <param name="scale">Scale.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the <c>storageStats</c> document.</returns>
	private static async Task<BsonDocument> _StorageStatsAsync(MongoDbMethodCall call, MongoDbShellCollection coll, int scale, CancellationToken ct)
	{
		BsonDocument stage = new("$collStats", new BsonDocument("storageStats", new BsonDocument("scale", scale)));
		IAsyncCursor<BsonDocument> c = await coll.Collection.AggregateAsync(call.Context.Session, PipelineDefinition<BsonDocument, BsonDocument>.Create([stage]),
																			cancellationToken: ct).ConfigureAwait(false);
		BsonDocument? rval = (await c.ToListAsync(ct).ConfigureAwait(false)).FirstOrDefault();
		if((rval == null) || (!rval.TryGetValue("storageStats", out BsonValue s)) || (!s.IsBsonDocument))
		{
			throw call.Error("No statistics for " + coll.FullName + ".");
		}
		return s.AsBsonDocument;
	}


	/// <summary>Gets the collection information of <c>listCollections</c>.</summary>
	/// <param name="call">Call.</param>
	/// <param name="coll">Collection.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the information, or NULL if the collection does not exist.</returns>
	private static async Task<BsonDocument?> _InfoAsync(MongoDbMethodCall call, MongoDbShellCollection coll, CancellationToken ct)
	{
		IAsyncCursor<BsonDocument> c = await coll.Database.Database.ListCollectionsAsync(call.Context.Session, new ListCollectionsOptions()
		{
			Filter = new BsonDocument("name", coll.Name)
		}, ct).ConfigureAwait(false);
		return (await c.ToListAsync(ct).ConfigureAwait(false)).FirstOrDefault();
	}


	/// <summary>Runs a command on the database of a collection.</summary>
	/// <param name="call">Call.</param>
	/// <param name="coll">Collection.</param>
	/// <param name="command">Command.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the command result without session fields.</returns>
	private static async Task<BsonDocument> _RunAsync(MongoDbMethodCall call, MongoDbShellCollection coll, BsonDocument command, CancellationToken ct)
	{
		return _Options._Clean(await coll.Database.Database.RunCommandAsync<BsonDocument>(call.Context.Session, new BsonDocumentCommand<BsonDocument>(command),
																						   cancellationToken: ct).ConfigureAwait(false));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellCollection coll = call.GetTarget<MongoDbShellCollection>();
		string n = call.Name.ToLowerInvariant();
		switch(n)
		{
			case "stats":
			{
				call.CheckArguments(0, 1);
				int scale = 1;
				bool details = false;
				BsonValue? a = call.GetValue(0);
				if((a != null) && a.IsNumeric) { scale = _Options._Int(call, a, "scale"); }
				else
				{
					BsonDocument? o = call.GetDocument(0, "options");
					if(o != null)
					{
						foreach(BsonElement i in o)
						{
							switch(i.Name)
							{
								case "scale": scale = _Options._Int(call, i.Value, i.Name); break;
								case "indexDetails": details = call.ToBoolean(i.Value); break;
								default: throw _Options._Unknown(call, i.Name);
							}
						}
					}
				}
				if(scale < 1) { throw call.Error("The scale must be at least 1."); }

				BsonDocument s = await _StorageStatsAsync(call, coll, scale, cancellationToken).ConfigureAwait(false);
				BsonDocument rval = new("ns", coll.FullName);
				foreach(BsonElement i in s)
				{
					if((!details) && ((i.Name == "wiredTiger") || (i.Name == "indexDetails"))) { continue; }
					rval[i.Name] = i.Value;
				}
				rval["ok"] = 1;
				return rval;
			}

			case "datasize":
			case "storagesize":
			case "totalindexsize":
			case "totalsize":
			{
				call.CheckArguments(0, 0);
				BsonDocument s = await _StorageStatsAsync(call, coll, 1, cancellationToken).ConfigureAwait(false);
				string field = n switch { "datasize" => "size", "storagesize" => "storageSize", "totalindexsize" => "totalIndexSize", _ => "totalSize" };
				return s.GetValue(field, BsonNull.Value);
			}

			case "iscapped":
			{
				call.CheckArguments(0, 0);
				BsonDocument? info = await _InfoAsync(call, coll, cancellationToken).ConfigureAwait(false);
				BsonValue capped = (info?.GetValue("options", new BsonDocument()).AsBsonDocument.GetValue("capped", false) ?? false);
				return BsonBoolean.Create(call.ToBoolean(capped));
			}

			case "exists":
				call.CheckArguments(0, 0);
				return ((BsonValue?) await _InfoAsync(call, coll, cancellationToken).ConfigureAwait(false) ?? BsonNull.Value);

			case "validate":
			{
				call.CheckArguments(0, 1);
				BsonDocument cmd = new("validate", coll.Name);
				BsonValue? a = call.GetValue(0);
				if((a != null) && a.IsBoolean) { cmd.Add("full", a.AsBoolean); }
				else
				{
					BsonDocument? o = call.GetDocument(0, "options");
					if(o != null)
					{
						foreach(BsonElement i in o)
						{
							if(i.Name is "full" or "repair" or "metadata" or "checkBSONConformance" or "background") { cmd.Add(i.Name, call.ToBoolean(i.Value)); }
							else { throw _Options._Unknown(call, i.Name); }
						}
					}
				}
				return await _RunAsync(call, coll, cmd, cancellationToken).ConfigureAwait(false);
			}

			case "runcommand":
			{
				call.CheckArguments(1, 2);
				BsonDocument cmd = new(call.GetRequiredString(0, "command name"), coll.Name);
				BsonDocument? o = call.GetDocument(1, "options");
				if(o != null)
				{
					foreach(BsonElement i in o)
					{
						if(i.Name == cmd.GetElement(0).Name) { throw call.Error("The options must not contain the command name."); }
						cmd.Add(i);
					}
				}
				return await _RunAsync(call, coll, cmd, cancellationToken).ConfigureAwait(false);
			}

			case "getdb":
				call.CheckArguments(0, 0);
				return coll.Database;

			case "explain":
				call.CheckArguments(0, 1);
				return new MongoDbShellExplainable(coll, _Explain._Verbosity(call, call.GetValue(0)));
		}
		throw call.Error("Unknown method.");
	}
}
