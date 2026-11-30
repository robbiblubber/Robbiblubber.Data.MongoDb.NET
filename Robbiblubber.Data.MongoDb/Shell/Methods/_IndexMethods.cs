namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class implements the index methods of collections. Index options are passed to the server unchanged, so
/// that all index types and options are available (<c>unique</c>, <c>partialFilterExpression</c>, <c>expireAfterSeconds</c>,
/// <c>hidden</c>, <c>collation</c>, text, 2dsphere, hashed and wildcard indexes).</summary>
[MongoDbMethod(typeof(MongoDbShellCollection), "createIndex", "ensureIndex", "createIndexes", "getIndexes", "getIndexSpecs", "getIndexKeys",
			   "dropIndex", "dropIndexes", "hideIndex", "unhideIndex", "createSearchIndex", "createSearchIndexes", "dropSearchIndex",
			   "updateSearchIndex", "getSearchIndexes")]
internal sealed class _IndexMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates the default name of an index like the server and mongosh (<c>name_1_age_-1</c>).</summary>
	/// <param name="keys">Key document.</param>
	/// <returns>Returns the name.</returns>
	private static string _DefaultName(BsonDocument keys)
	{
		return string.Join("_", keys.Select(m => m.Name + "_" + (m.Value.IsString ? m.Value.AsString : m.Value.ToString())));
	}


	/// <summary>Creates an index specification.</summary>
	/// <param name="call">Call.</param>
	/// <param name="keys">Key value.</param>
	/// <param name="options">Options.</param>
	/// <returns>Returns the specification.</returns>
	private static BsonDocument _Spec(MongoDbMethodCall call, BsonValue keys, BsonDocument? options)
	{
		if((keys is not BsonDocument k) || (k.ElementCount == 0)) { throw call.Error("The index keys must be a non-empty document."); }
		BsonDocument rval = new("key", k);
		if(options != null)
		{
			foreach(BsonElement i in options)
			{
				if(i.Name == "key") { throw call.Error("The index keys must not be given as an option."); }
				rval[i.Name] = i.Value;
			}
		}
		if(!rval.Contains("name")) { rval["name"] = _DefaultName(k); }
		return rval;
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


	/// <summary>Creates indexes.</summary>
	/// <param name="call">Call.</param>
	/// <param name="coll">Collection.</param>
	/// <param name="specs">Index specifications.</param>
	/// <param name="commitQuorum">Commit quorum, NULL for the default.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the names of the indexes.</returns>
	private static async Task<List<string>> _CreateAsync(MongoDbMethodCall call, MongoDbShellCollection coll, List<BsonDocument> specs, BsonValue? commitQuorum,
														 CancellationToken ct)
	{
		BsonDocument cmd = new() { { "createIndexes", coll.Name }, { "indexes", new BsonArray(specs) } };
		if(commitQuorum != null) { cmd.Add("commitQuorum", commitQuorum); }
		await _RunAsync(call, coll, cmd, ct).ConfigureAwait(false);
		return specs.Select(m => m["name"].AsString).ToList();
	}


	/// <summary>Gets the index identification for a command: the name or the key document.</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Value.</param>
	/// <returns>Returns the value.</returns>
	private static BsonValue _Index(MongoDbMethodCall call, BsonValue? v)
	{
		if(v is BsonString) { return v; }
		if((v is BsonDocument d) && (d.ElementCount > 0)) { return d; }
		throw call.Error("The index must be given by its name or its key document.");
	}


	/// <summary>Lists the indexes of a collection.</summary>
	/// <param name="call">Call.</param>
	/// <param name="coll">Collection.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the index documents.</returns>
	private static async Task<List<BsonDocument>> _ListAsync(MongoDbMethodCall call, MongoDbShellCollection coll, CancellationToken ct)
	{
		IAsyncCursor<BsonDocument> c = await coll.Collection.Indexes.ListAsync(call.Context.Session, ct).ConfigureAwait(false);
		return await c.ToListAsync(ct).ConfigureAwait(false);
	}


	/// <summary>Creates a search index specification.</summary>
	/// <param name="call">Call.</param>
	/// <param name="args">Arguments: a specification document, or name and definition, or name, type and definition.</param>
	/// <returns>Returns the specification.</returns>
	private static BsonDocument _SearchSpec(MongoDbMethodCall call, IReadOnlyList<BsonValue> args)
	{
		switch(args.Count)
		{
			case 1 when (args[0] is BsonDocument d):
				if(d.Contains("definition")) { return d; }
				return new BsonDocument { { "name", "default" }, { "definition", d } };
			case 2 when args[0].IsString && (args[1] is BsonDocument):
				return new BsonDocument { { "name", args[0] }, { "definition", args[1] } };
			case 3 when args[0].IsString && args[1].IsString && (args[2] is BsonDocument):
				return new BsonDocument { { "name", args[0] }, { "type", args[1] }, { "definition", args[2] } };
		}
		throw call.Error("Expected a definition, or a name and a definition, or a name, a type and a definition.");
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellCollection coll = call.GetTarget<MongoDbShellCollection>();
		switch(call.Name.ToLowerInvariant())
		{
			case "createindex":
			case "ensureindex":
			{
				call.CheckArguments(1, 3);
				BsonDocument spec = _Spec(call, call.Arguments[0], call.GetDocument(1, "options"));
				List<string> names = await _CreateAsync(call, coll, [spec], call.GetValue(2), cancellationToken).ConfigureAwait(false);
				return new BsonString(names[0]);
			}

			case "createindexes":
			{
				call.CheckArguments(1, 3);
				BsonArray keys = (call.GetArray(0, "key documents") ?? throw call.Error("The key documents are missing."));
				if(keys.Count == 0) { throw call.Error("No indexes to create."); }
				BsonDocument? options = call.GetDocument(1, "options");
				if((options != null) && options.Contains("name") && (keys.Count > 1)) { throw call.Error("A name cannot be given for more than one index."); }
				List<BsonDocument> specs = keys.Select(m => _Spec(call, m, options)).ToList();
				return new BsonArray(await _CreateAsync(call, coll, specs, call.GetValue(2), cancellationToken).ConfigureAwait(false));
			}

			case "getindexes":
			case "getindexspecs":
				call.CheckArguments(0, 0);
				return new BsonArray(await _ListAsync(call, coll, cancellationToken).ConfigureAwait(false));

			case "getindexkeys":
				call.CheckArguments(0, 0);
				return new BsonArray((await _ListAsync(call, coll, cancellationToken).ConfigureAwait(false)).Select(m => m["key"]));

			case "dropindex":
			{
				call.CheckArguments(1, 1);
				BsonValue index = _Index(call, call.GetValue(0));
				if(index.IsString && (index.AsString == "*")) { throw call.Error("Use dropIndexes() to drop all indexes."); }
				return await _RunAsync(call, coll, new BsonDocument { { "dropIndexes", coll.Name }, { "index", index } }, cancellationToken).ConfigureAwait(false);
			}

			case "dropindexes":
			{
				call.CheckArguments(0, 1);
				BsonValue? v = call.GetValue(0);
				BsonValue index;
				if((v == null) || v.IsBsonNull) { index = "*"; }
				else if(v is BsonArray a)
				{
					if(!a.All(m => m.IsString)) { throw call.Error("The index names must be strings."); }
					index = a;
				}
				else { index = _Index(call, v); }
				return await _RunAsync(call, coll, new BsonDocument { { "dropIndexes", coll.Name }, { "index", index } }, cancellationToken).ConfigureAwait(false);
			}

			case "hideindex":
			case "unhideindex":
			{
				call.CheckArguments(1, 1);
				BsonValue index = _Index(call, call.GetValue(0));
				BsonDocument spec = new() { { (index.IsString ? "name" : "keyPattern"), index }, { "hidden", call.Name.Equals("hideIndex", StringComparison.OrdinalIgnoreCase) } };
				return await _RunAsync(call, coll, new BsonDocument { { "collMod", coll.Name }, { "index", spec } }, cancellationToken).ConfigureAwait(false);
			}

			case "createsearchindex":
			{
				call.CheckArguments(1, 3);
				BsonDocument spec = _SearchSpec(call, call.Arguments);
				BsonDocument r = await _RunAsync(call, coll, new BsonDocument { { "createSearchIndexes", coll.Name }, { "indexes", new BsonArray { spec } } },
												 cancellationToken).ConfigureAwait(false);
				BsonArray created = r.GetValue("indexesCreated", new BsonArray()).AsBsonArray;
				return ((created.Count > 0) ? created[0].AsBsonDocument.GetValue("name", spec.GetValue("name", BsonNull.Value)) : spec.GetValue("name", BsonNull.Value));
			}

			case "createsearchindexes":
			{
				call.CheckArguments(1, 1);
				BsonArray specs = (call.GetArray(0, "specifications") ?? throw call.Error("The specifications are missing."));
				if(specs.Count == 0) { throw call.Error("No indexes to create."); }
				List<BsonDocument> l = specs.Select(m => _SearchSpec(call, [m])).ToList();
				BsonDocument r = await _RunAsync(call, coll, new BsonDocument { { "createSearchIndexes", coll.Name }, { "indexes", new BsonArray(l) } },
												 cancellationToken).ConfigureAwait(false);
				return new BsonArray(r.GetValue("indexesCreated", new BsonArray()).AsBsonArray.Select(m => m.AsBsonDocument.GetValue("name", BsonNull.Value)));
			}

			case "dropsearchindex":
				call.CheckArguments(1, 1);
				await _RunAsync(call, coll, new BsonDocument { { "dropSearchIndex", coll.Name }, { "name", call.GetRequiredString(0, "index name") } },
								cancellationToken).ConfigureAwait(false);
				return new BsonDocument("ok", 1);

			case "updatesearchindex":
				call.CheckArguments(2, 2);
				await _RunAsync(call, coll, new BsonDocument
				{
					{ "updateSearchIndex", coll.Name }, { "name", call.GetRequiredString(0, "index name") }, { "definition", call.GetRequiredDocument(1, "definition") }
				}, cancellationToken).ConfigureAwait(false);
				return new BsonDocument("ok", 1);

			case "getsearchindexes":
			{
				call.CheckArguments(0, 1);
				BsonValue? name = call.GetValue(0);
				BsonDocument stage = new("$listSearchIndexes", ((name == null) ? new BsonDocument() : new BsonDocument("name", call.GetRequiredString(0, "index name"))));
				return new MongoDbAggregateCursor(coll, [stage]);
			}
		}
		throw call.Error("Unknown method.");
	}
}
