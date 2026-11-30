namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class implements the collection methods of the shell.</summary>
[MongoDbMethod(typeof(MongoDbShellCollection), "find", "findOne", "insertOne", "insertMany", "insert", "updateOne", "updateMany", "update",
			   "replaceOne", "deleteOne", "deleteMany", "remove", "countDocuments", "estimatedDocumentCount", "count", "distinct", "aggregate",
			   "drop", "getName", "getFullName", "renameCollection", "findOneAndUpdate", "findOneAndReplace", "findOneAndDelete")]
internal sealed class _CollectionMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the filter argument.</summary>
	/// <param name="call">Call.</param>
	/// <param name="index">Index.</param>
	/// <returns>Returns the filter.</returns>
	internal static BsonDocument _Filter(MongoDbMethodCall call, int index = 0)
	{
		BsonValue? v = call.GetValue(index);
		if((v != null) && (!v.IsBsonDocument) && (!v.IsBsonNull))
		{
			if(v.IsObjectId) { return new BsonDocument("_id", v); }
		}
		return (call.GetDocument(index, "filter") ?? new BsonDocument());
	}


	/// <summary>Checks an update argument.</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Value.</param>
	/// <returns>Returns the update: a document with update operators or a pipeline.</returns>
	/// <exception cref="MongoDbException">The value is not a valid update.</exception>
	internal static BsonValue _CheckUpdate(MongoDbMethodCall call, BsonValue v)
	{
		if(v is BsonDocument d)
		{
			if((d.ElementCount == 0) || (!d.Names.All(m => m.StartsWith('$'))))
			{
				throw call.Error("The update document must only contain update operators ($set, $inc, …). Use replaceOne() to replace documents.");
			}
			return d;
		}
		if(v is BsonArray) { return new BsonArray(_Options._Pipeline(call, v)); }
		throw call.Error("The update must be a document or a pipeline.");
	}


	/// <summary>Converts an update argument into an update definition.</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Value.</param>
	/// <returns>Returns the update definition.</returns>
	internal static UpdateDefinition<BsonDocument> _Update(MongoDbMethodCall call, BsonValue v)
	{
		BsonValue u = _CheckUpdate(call, v);
		if(u is BsonDocument d) { return new BsonDocumentUpdateDefinition<BsonDocument>(d); }
		return new PipelineUpdateDefinition<BsonDocument>(PipelineDefinition<BsonDocument, BsonDocument>.Create(u.AsBsonArray.Select(m => m.AsBsonDocument)));
	}


	/// <summary>Gets a replacement document.</summary>
	/// <param name="call">Call.</param>
	/// <param name="index">Index.</param>
	/// <returns>Returns the replacement.</returns>
	internal static BsonDocument _Replacement(MongoDbMethodCall call, int index)
	{
		BsonDocument rval = call.GetRequiredDocument(index, "replacement");
		if(rval.Names.Any(m => m.StartsWith('$'))) { throw call.Error("The replacement document must not contain update operators."); }
		return rval;
	}


	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates the result document of an update or replacement.</summary>
	/// <param name="r">Update result.</param>
	/// <returns>Returns the result.</returns>
	private static MongoDbResult _UpdateResult(UpdateResult r)
	{
		if(!r.IsAcknowledged) { return MongoDbResult.FromDocuments([new BsonDocument("acknowledged", false)], 0); }
		BsonDocument d = new()
		{
			{ "acknowledged", true },
			{ "insertedId", (r.UpsertedId ?? BsonNull.Value) },
			{ "matchedCount", r.MatchedCount },
			{ "modifiedCount", (r.IsModifiedCountAvailable ? r.ModifiedCount : BsonNull.Value) },
			{ "upsertedCount", ((r.UpsertedId == null) ? 0 : 1) }
		};
		return MongoDbResult.FromDocuments([d], (r.MatchedCount + ((r.UpsertedId == null) ? 0 : 1)));
	}


	/// <summary>Creates the result document of a replacement.</summary>
	/// <param name="r">Replace result.</param>
	/// <returns>Returns the result.</returns>
	private static MongoDbResult _ReplaceResult(ReplaceOneResult r)
	{
		if(!r.IsAcknowledged) { return MongoDbResult.FromDocuments([new BsonDocument("acknowledged", false)], 0); }
		BsonDocument d = new()
		{
			{ "acknowledged", true },
			{ "insertedId", (r.UpsertedId ?? BsonNull.Value) },
			{ "matchedCount", r.MatchedCount },
			{ "modifiedCount", (r.IsModifiedCountAvailable ? r.ModifiedCount : BsonNull.Value) },
			{ "upsertedCount", ((r.UpsertedId == null) ? 0 : 1) }
		};
		return MongoDbResult.FromDocuments([d], (r.MatchedCount + ((r.UpsertedId == null) ? 0 : 1)));
	}


	/// <summary>Applies update options.</summary>
	/// <param name="call">Call.</param>
	/// <param name="d">Option document.</param>
	/// <param name="multi">Receives the legacy multi flag.</param>
	/// <returns>Returns the options.</returns>
	private static UpdateOptions _UpdateOptions(MongoDbMethodCall call, BsonDocument? d, out bool multi)
	{
		UpdateOptions rval = new();
		multi = false;
		if(d == null) { return rval; }
		foreach(BsonElement i in d)
		{
			switch(i.Name)
			{
				case "upsert": rval.IsUpsert = call.ToBoolean(i.Value); break;
				case "arrayFilters": rval.ArrayFilters = _Options._ArrayFilters(call, i.Value); break;
				case "collation": rval.Collation = _Options._Collation(call, i.Value); break;
				case "hint": rval.Hint = _Options._Hint(call, i.Value); break;
				case "bypassDocumentValidation": rval.BypassDocumentValidation = call.ToBoolean(i.Value); break;
				case "let": rval.Let = _Options._Document(call, i.Value, i.Name); break;
				case "comment": rval.Comment = i.Value; break;
				case "multi" when (call.Name.Equals("update", StringComparison.OrdinalIgnoreCase)): multi = call.ToBoolean(i.Value); break;
				default: throw _Options._Unknown(call, i.Name);
			}
		}
		return rval;
	}


	/// <summary>Applies delete options.</summary>
	/// <param name="call">Call.</param>
	/// <param name="d">Option document.</param>
	/// <param name="justOne">Receives the legacy justOne flag.</param>
	/// <returns>Returns the options.</returns>
	private static DeleteOptions _DeleteOptions(MongoDbMethodCall call, BsonDocument? d, out bool justOne)
	{
		DeleteOptions rval = new();
		justOne = false;
		if(d == null) { return rval; }
		foreach(BsonElement i in d)
		{
			switch(i.Name)
			{
				case "collation": rval.Collation = _Options._Collation(call, i.Value); break;
				case "hint": rval.Hint = _Options._Hint(call, i.Value); break;
				case "let": rval.Let = _Options._Document(call, i.Value, i.Name); break;
				case "comment": rval.Comment = i.Value; break;
				case "justOne" when (call.Name.Equals("remove", StringComparison.OrdinalIgnoreCase)): justOne = call.ToBoolean(i.Value); break;
				default: throw _Options._Unknown(call, i.Name);
			}
		}
		return rval;
	}


	/// <summary>Applies insert options.</summary>
	/// <param name="call">Call.</param>
	/// <param name="d">Option document.</param>
	/// <returns>Returns the options.</returns>
	private static InsertManyOptions _InsertOptions(MongoDbMethodCall call, BsonDocument? d)
	{
		InsertManyOptions rval = new();
		if(d == null) { return rval; }
		foreach(BsonElement i in d)
		{
			switch(i.Name)
			{
				case "ordered": rval.IsOrdered = call.ToBoolean(i.Value); break;
				case "bypassDocumentValidation": rval.BypassDocumentValidation = call.ToBoolean(i.Value); break;
				case "comment": rval.Comment = i.Value; break;
				default: throw _Options._Unknown(call, i.Name);
			}
		}
		return rval;
	}


	/// <summary>Applies count options.</summary>
	/// <param name="call">Call.</param>
	/// <param name="d">Option document.</param>
	/// <returns>Returns the options.</returns>
	private static CountOptions _CountOptions(MongoDbMethodCall call, BsonDocument? d)
	{
		CountOptions rval = new();
		if(d == null) { return rval; }
		foreach(BsonElement i in d)
		{
			switch(i.Name)
			{
				case "limit": rval.Limit = call.ToInteger(i.Value, i.Name); break;
				case "skip": rval.Skip = call.ToInteger(i.Value, i.Name); break;
				case "hint": rval.Hint = _Options._Hint(call, i.Value); break;
				case "maxTimeMS": rval.MaxTime = _Options._Milliseconds(call, i.Value, i.Name); break;
				case "collation": rval.Collation = _Options._Collation(call, i.Value); break;
				case "comment": rval.Comment = i.Value; break;
				default: throw _Options._Unknown(call, i.Name);
			}
		}
		return rval;
	}


	/// <summary>Executes a findOneAnd… method.</summary>
	/// <param name="call">Call.</param>
	/// <param name="c">Collection.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the document or null.</returns>
	private static async Task<BsonValue> _FindOneAndAsync(MongoDbMethodCall call, IMongoCollection<BsonDocument> c, CancellationToken ct)
	{
		string n = call.Name.ToLowerInvariant();
		bool delete = (n == "findoneanddelete");
		call.CheckArguments((delete ? 1 : 2), (delete ? 2 : 3));
		BsonDocument filter = _Filter(call);
		BsonDocument? d = call.GetDocument((delete ? 1 : 2), "options");
		c = _Options._WithWriteConcern(call, c, ref d);

		BsonDocument? projection = null, sort = null, let = null;
		BsonValue? hint = null, comment = null;
		Collation? collation = null;
		TimeSpan? maxTime = null;
		bool upsert = false, after = false, bypass = false;
		List<ArrayFilterDefinition>? arrayFilters = null;
		if(d != null)
		{
			foreach(BsonElement i in d)
			{
				switch(i.Name)
				{
					case "projection": projection = _Options._Document(call, i.Value, i.Name); break;
					case "sort": sort = _Options._Document(call, i.Value, i.Name); break;
					case "let": let = _Options._Document(call, i.Value, i.Name); break;
					case "hint": hint = _Options._Hint(call, i.Value); break;
					case "comment": comment = i.Value; break;
					case "collation": collation = _Options._Collation(call, i.Value); break;
					case "maxTimeMS": maxTime = _Options._Milliseconds(call, i.Value, i.Name); break;
					case "upsert" when (!delete): upsert = call.ToBoolean(i.Value); break;
					case "returnNewDocument" when (!delete): after = call.ToBoolean(i.Value); break;
					case "returnDocument" when (!delete):
						string rd = (i.Value.IsString ? i.Value.AsString : "");
						if((rd != "before") && (rd != "after")) { throw call.Error("returnDocument must be 'before' or 'after'."); }
						after = (rd == "after");
						break;
					case "bypassDocumentValidation" when (!delete): bypass = call.ToBoolean(i.Value); break;
					case "arrayFilters" when (n == "findoneandupdate"): arrayFilters = _Options._ArrayFilters(call, i.Value); break;
					default: throw _Options._Unknown(call, i.Name);
				}
			}
		}

		ProjectionDefinition<BsonDocument, BsonDocument>? p = ((projection == null) ? null : new BsonDocumentProjectionDefinition<BsonDocument, BsonDocument>(projection));
		SortDefinition<BsonDocument>? s = ((sort == null) ? null : new BsonDocumentSortDefinition<BsonDocument>(sort));
		ReturnDocument ret = (after ? ReturnDocument.After : ReturnDocument.Before);
		BsonDocument? rval;

		switch(n)
		{
			case "findoneandupdate":
				rval = await c.FindOneAndUpdateAsync(call.Context.Session, filter, _Update(call, call.Arguments[1]), new FindOneAndUpdateOptions<BsonDocument, BsonDocument>()
				{
					Projection = p, Sort = s, Let = let, Hint = hint, Comment = comment, Collation = collation, MaxTime = maxTime, IsUpsert = upsert,
					ReturnDocument = ret, BypassDocumentValidation = bypass, ArrayFilters = arrayFilters
				}, ct).ConfigureAwait(false);
				break;
			case "findoneandreplace":
				rval = await c.FindOneAndReplaceAsync(call.Context.Session, filter, _Replacement(call, 1), new FindOneAndReplaceOptions<BsonDocument, BsonDocument>()
				{
					Projection = p, Sort = s, Let = let, Hint = hint, Comment = comment, Collation = collation, MaxTime = maxTime, IsUpsert = upsert,
					ReturnDocument = ret, BypassDocumentValidation = bypass
				}, ct).ConfigureAwait(false);
				break;
			default:
				rval = await c.FindOneAndDeleteAsync(call.Context.Session, filter, new FindOneAndDeleteOptions<BsonDocument, BsonDocument>()
				{
					Projection = p, Sort = s, Let = let, Hint = hint, Comment = comment, Collation = collation, MaxTime = maxTime
				}, ct).ConfigureAwait(false);
				break;
		}
		return ((BsonValue?) rval ?? BsonNull.Value);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellCollection coll = call.GetTarget<MongoDbShellCollection>();
		IMongoCollection<BsonDocument> c = coll.Collection;
		IClientSessionHandle session = call.Context.Session;
		BsonDocument? opts;

		switch(call.Name.ToLowerInvariant())
		{
			case "find":
			case "findone":
			{
				call.CheckArguments(0, 3);
				MongoDbFindCursor rval = new(coll, _Filter(call));
				BsonDocument? projection = call.GetDocument(1, "projection");
				if(projection != null) { rval.Projection = projection; }
				_Options._ApplyFind(call, rval, call.GetDocument(2, "options"));
				if(call.Name.Equals("findOne", StringComparison.OrdinalIgnoreCase))
				{
					rval.Options.Limit = 1;
					rval.Options.BatchSize = 1;
					List<BsonDocument> l = await rval.ToListAsync(cancellationToken).ConfigureAwait(false);
					return ((l.Count > 0) ? l[0] : BsonNull.Value);
				}
				return rval;
			}

			case "insertone":
			{
				call.CheckArguments(1, 2);
				BsonDocument doc = call.GetRequiredDocument(0, "document");
				opts = call.GetDocument(1, "options");
				c = _Options._WithWriteConcern(call, c, ref opts);
				InsertManyOptions o = _InsertOptions(call, opts);
				await c.InsertOneAsync(session, doc, new InsertOneOptions() { BypassDocumentValidation = o.BypassDocumentValidation, Comment = o.Comment },
									   cancellationToken).ConfigureAwait(false);
				if(!c.Settings.WriteConcern.IsAcknowledged) { return MongoDbResult.FromDocuments([new BsonDocument("acknowledged", false)], 0); }
				return MongoDbResult.FromDocuments([new BsonDocument { { "acknowledged", true }, { "insertedId", doc["_id"] } }], 1);
			}

			case "insertmany":
			case "insert":
			{
				call.CheckArguments(1, 2);
				List<BsonDocument> docs;
				if(call.Arguments[0] is BsonArray) { docs = _Options._Pipeline(call, call.Arguments[0], "documents"); }
				else if(call.Name.Equals("insert", StringComparison.OrdinalIgnoreCase)) { docs = [call.GetRequiredDocument(0, "document")]; }
				else { throw call.Error("The documents must be an array."); }
				if(docs.Count == 0) { throw call.Error("No documents to insert."); }

				opts = call.GetDocument(1, "options");
				c = _Options._WithWriteConcern(call, c, ref opts);
				await c.InsertManyAsync(session, docs, _InsertOptions(call, opts), cancellationToken).ConfigureAwait(false);
				if(!c.Settings.WriteConcern.IsAcknowledged) { return MongoDbResult.FromDocuments([new BsonDocument("acknowledged", false)], 0); }
				return MongoDbResult.FromDocuments([new BsonDocument { { "acknowledged", true }, { "insertedIds", new BsonArray(docs.Select(m => m["_id"])) } }],
												   docs.Count);
			}

			case "updateone":
			case "updatemany":
			case "update":
			{
				call.CheckArguments(2, 3);
				BsonDocument filter = _Filter(call);
				UpdateDefinition<BsonDocument> u = _Update(call, call.Arguments[1]);
				opts = call.GetDocument(2, "options");
				c = _Options._WithWriteConcern(call, c, ref opts);
				UpdateOptions o = _UpdateOptions(call, opts, out bool multi);
				bool many = (call.Name.Equals("updateMany", StringComparison.OrdinalIgnoreCase) || multi);
				UpdateResult r = (many ? await c.UpdateManyAsync(session, filter, u, o, cancellationToken).ConfigureAwait(false)
									   : await c.UpdateOneAsync(session, filter, u, o, cancellationToken).ConfigureAwait(false));
				return _UpdateResult(r);
			}

			case "replaceone":
			{
				call.CheckArguments(2, 3);
				BsonDocument filter = _Filter(call);
				BsonDocument replacement = _Replacement(call, 1);
				opts = call.GetDocument(2, "options");
				c = _Options._WithWriteConcern(call, c, ref opts);
				UpdateOptions uo = _UpdateOptions(call, opts, out _);
				if(uo.ArrayFilters != null) { throw call.Error("arrayFilters is not allowed for replaceOne()."); }
				ReplaceOptions o = new() { IsUpsert = uo.IsUpsert, Collation = uo.Collation, Hint = uo.Hint, BypassDocumentValidation = uo.BypassDocumentValidation,
										   Let = uo.Let, Comment = uo.Comment };
				return _ReplaceResult(await c.ReplaceOneAsync(session, filter, replacement, o, cancellationToken).ConfigureAwait(false));
			}

			case "deleteone":
			case "deletemany":
			case "remove":
			{
				call.CheckArguments(((call.Name.ToLowerInvariant() == "remove") ? 0 : 1), 2);
				BsonDocument filter = _Filter(call);
				BsonValue? a1 = call.GetValue(1);
				bool justOne = false;
				if((a1 != null) && a1.IsBoolean && call.Name.Equals("remove", StringComparison.OrdinalIgnoreCase)) { justOne = a1.AsBoolean; opts = null; }
				else { opts = call.GetDocument(1, "options"); }
				c = _Options._WithWriteConcern(call, c, ref opts);
				DeleteOptions o = _DeleteOptions(call, opts, out bool j);
				bool one = (call.Name.Equals("deleteOne", StringComparison.OrdinalIgnoreCase) || justOne || j);
				DeleteResult r = (one ? await c.DeleteOneAsync(session, filter, o, cancellationToken).ConfigureAwait(false)
									  : await c.DeleteManyAsync(session, filter, o, cancellationToken).ConfigureAwait(false));
				if(!r.IsAcknowledged) { return MongoDbResult.FromDocuments([new BsonDocument("acknowledged", false)], 0); }
				return MongoDbResult.FromDocuments([new BsonDocument { { "acknowledged", true }, { "deletedCount", r.DeletedCount } }], r.DeletedCount);
			}

			case "countdocuments":
			case "count":
			{
				call.CheckArguments(0, 2);
				long n = await c.CountDocumentsAsync(session, _Filter(call), _CountOptions(call, call.GetDocument(1, "options")), cancellationToken).ConfigureAwait(false);
				return new BsonInt64(n);
			}

			case "estimateddocumentcount":
			{
				call.CheckArguments(0, 1);
				EstimatedDocumentCountOptions o = new();
				BsonDocument? d = call.GetDocument(0, "options");
				if(d != null)
				{
					foreach(BsonElement i in d)
					{
						if(i.Name == "maxTimeMS") { o.MaxTime = _Options._Milliseconds(call, i.Value, i.Name); }
						else if(i.Name == "comment") { o.Comment = i.Value; }
						else { throw _Options._Unknown(call, i.Name); }
					}
				}
				return new BsonInt64(await c.EstimatedDocumentCountAsync(o, cancellationToken).ConfigureAwait(false));
			}

			case "distinct":
			{
				call.CheckArguments(1, 3);
				string field = call.GetRequiredString(0, "field");
				DistinctOptions o = new();
				BsonDocument? d = call.GetDocument(2, "options");
				if(d != null)
				{
					foreach(BsonElement i in d)
					{
						switch(i.Name)
						{
							case "collation": o.Collation = _Options._Collation(call, i.Value); break;
							case "maxTimeMS": o.MaxTime = _Options._Milliseconds(call, i.Value, i.Name); break;
							case "comment": o.Comment = i.Value; break;
							default: throw _Options._Unknown(call, i.Name);
						}
					}
				}
				IAsyncCursor<BsonValue> r = await c.DistinctAsync<BsonValue>(session, field, _Filter(call, 1), o, cancellationToken).ConfigureAwait(false);
				return new BsonArray(await r.ToListAsync(cancellationToken).ConfigureAwait(false));
			}

			case "aggregate":
			{
				List<BsonDocument> pipeline;
				BsonDocument? options = null;
				if((call.Arguments.Count > 0) && (call.Arguments[0] is BsonArray))
				{
					call.CheckArguments(1, 2);
					pipeline = _Options._Pipeline(call, call.Arguments[0]);
					options = call.GetDocument(1, "options");
				}
				else { pipeline = _Options._Pipeline(call, new BsonArray(call.Arguments)); }

				MongoDbAggregateCursor rval = new(coll, pipeline);
				_Options._ApplyAggregate(call, rval, options);
				return rval;
			}

			case "drop":
				call.CheckArguments(0, 1);
				IAsyncCursor<string> names = await coll.Database.Database.ListCollectionNamesAsync(session, new ListCollectionNamesOptions()
				{
					Filter = new BsonDocument("name", coll.Name)
				}, cancellationToken).ConfigureAwait(false);
				bool exists = (await names.ToListAsync(cancellationToken).ConfigureAwait(false)).Count > 0;
				await coll.Database.Database.DropCollectionAsync(session, coll.Name, cancellationToken).ConfigureAwait(false);
				return BsonBoolean.Create(exists);

			case "getname":
				call.CheckArguments(0, 0);
				return new BsonString(coll.Name);

			case "getfullname":
				call.CheckArguments(0, 0);
				return new BsonString(coll.FullName);

			case "renamecollection":
			{
				call.CheckArguments(1, 2);
				string target = call.GetRequiredString(0, "new name");
				BsonValue? drop = call.GetValue(1);
				BsonDocument cmd = new()
				{
					{ "renameCollection", coll.FullName },
					{ "to", (target.Contains('.') ? target : (coll.Database.Name + "." + target)) },
					{ "dropTarget", ((drop != null) && call.ToBoolean(drop)) }
				};
				await call.Context.GetDatabase("admin").RunCommandAsync<BsonDocument>(session, new BsonDocumentCommand<BsonDocument>(cmd), cancellationToken: cancellationToken)
													   .ConfigureAwait(false);
				return new BsonDocument("ok", 1);
			}

			case "findoneandupdate":
			case "findoneandreplace":
			case "findoneanddelete":
				return await _FindOneAndAsync(call, c, cancellationToken).ConfigureAwait(false);
		}
		throw call.Error("Unknown method.");
	}
}
