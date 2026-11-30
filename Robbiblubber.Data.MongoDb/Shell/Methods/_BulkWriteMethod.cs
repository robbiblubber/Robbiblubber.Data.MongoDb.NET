namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class implements <c>bulkWrite()</c> of collections: several inserts, updates, replacements and deletes in
/// one server call.</summary>
[MongoDbMethod(typeof(MongoDbShellCollection), "bulkWrite")]
internal sealed class _BulkWriteMethod: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a write model from an operation document.</summary>
	/// <param name="call">Call.</param>
	/// <param name="index">Index of the operation.</param>
	/// <param name="v">Operation.</param>
	/// <returns>Returns the write model.</returns>
	private static WriteModel<BsonDocument> _Model(MongoDbMethodCall call, int index, BsonValue v)
	{
		string at = "Operation " + index + ": ";
		if((v is not BsonDocument op) || (op.ElementCount != 1))
		{
			throw call.Error(at + "Expected a document with one operation ({ insertOne: … }, { updateOne: … }, …).");
		}
		BsonElement e = op.GetElement(0);
		if(e.Value is not BsonDocument d) { throw call.Error(at + e.Name + " must be a document."); }

		BsonDocument? filter = null;
		BsonValue? update = null;
		BsonDocument? replacement = null, document = null;
		bool upsert = false;
		Collation? collation = null;
		BsonValue? hint = null;
		List<ArrayFilterDefinition>? arrayFilters = null;

		string kind = e.Name;
		bool isUpdate = (kind is "updateOne" or "updateMany"), isReplace = (kind == "replaceOne"), isDelete = (kind is "deleteOne" or "deleteMany");
		if((kind != "insertOne") && (!isUpdate) && (!isReplace) && (!isDelete))
		{
			throw call.Error(at + "Unknown operation '" + kind + "'.");
		}

		foreach(BsonElement i in d)
		{
			switch(i.Name)
			{
				case "document" when (kind == "insertOne"): document = _Options._Document(call, i.Value, i.Name); break;
				case "filter" when (kind != "insertOne"): filter = _Options._Document(call, i.Value, i.Name); break;
				case "update" when isUpdate: update = _CollectionMethods._CheckUpdate(call, i.Value); break;
				case "replacement" when isReplace:
					replacement = _Options._Document(call, i.Value, i.Name);
					if(replacement.Names.Any(m => m.StartsWith('$'))) { throw call.Error(at + "The replacement document must not contain update operators."); }
					break;
				case "upsert" when (isUpdate || isReplace): upsert = call.ToBoolean(i.Value); break;
				case "collation" when (kind != "insertOne"): collation = _Options._Collation(call, i.Value); break;
				case "hint" when (kind != "insertOne"): hint = _Options._Hint(call, i.Value); break;
				case "arrayFilters" when isUpdate: arrayFilters = _Options._ArrayFilters(call, i.Value); break;
				default: throw call.Error(at + "Unknown field '" + i.Name + "' for " + kind + ".");
			}
		}

		if(kind == "insertOne") { return new InsertOneModel<BsonDocument>(document ?? throw call.Error(at + "insertOne needs a document.")); }
		FilterDefinition<BsonDocument> f = new BsonDocumentFilterDefinition<BsonDocument>(filter ?? throw call.Error(at + kind + " needs a filter."));

		if(isUpdate)
		{
			if(update == null) { throw call.Error(at + kind + " needs an update."); }
			UpdateDefinition<BsonDocument> u = ((update is BsonDocument ud) ? new BsonDocumentUpdateDefinition<BsonDocument>(ud)
												: new PipelineUpdateDefinition<BsonDocument>(PipelineDefinition<BsonDocument, BsonDocument>.Create(update.AsBsonArray.Select(m => m.AsBsonDocument))));
			if(kind == "updateOne") { return new UpdateOneModel<BsonDocument>(f, u) { IsUpsert = upsert, Collation = collation, Hint = hint, ArrayFilters = arrayFilters }; }
			return new UpdateManyModel<BsonDocument>(f, u) { IsUpsert = upsert, Collation = collation, Hint = hint, ArrayFilters = arrayFilters };
		}
		if(isReplace)
		{
			return new ReplaceOneModel<BsonDocument>(f, (replacement ?? throw call.Error(at + "replaceOne needs a replacement.")))
			{
				IsUpsert = upsert, Collation = collation, Hint = hint
			};
		}
		if(kind == "deleteOne") { return new DeleteOneModel<BsonDocument>(f) { Collation = collation, Hint = hint }; }
		return new DeleteManyModel<BsonDocument>(f) { Collation = collation, Hint = hint };
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellCollection coll = call.GetTarget<MongoDbShellCollection>();
		call.CheckArguments(1, 2);
		BsonArray ops = (call.GetArray(0, "operations") ?? throw call.Error("The operations are missing."));
		if(ops.Count == 0) { throw call.Error("No operations."); }
		List<WriteModel<BsonDocument>> models = ops.Select((m, i) => _Model(call, i, m)).ToList();

		BsonDocument? opts = call.GetDocument(1, "options");
		IMongoCollection<BsonDocument> c = _Options._WithWriteConcern(call, coll.Collection, ref opts);
		BulkWriteOptions o = new();
		if(opts != null)
		{
			foreach(BsonElement i in opts)
			{
				switch(i.Name)
				{
					case "ordered": o.IsOrdered = call.ToBoolean(i.Value); break;
					case "bypassDocumentValidation": o.BypassDocumentValidation = call.ToBoolean(i.Value); break;
					case "comment": o.Comment = i.Value; break;
					case "let": o.Let = _Options._Document(call, i.Value, i.Name); break;
					default: throw _Options._Unknown(call, i.Name);
				}
			}
		}

		BulkWriteResult<BsonDocument> r = await c.BulkWriteAsync(call.Context.Session, models, o, cancellationToken).ConfigureAwait(false);
		if(!r.IsAcknowledged) { return MongoDbResult.FromDocuments([new BsonDocument("acknowledged", false)], 0); }

		BsonDocument inserted = new();
		for(int i = 0; i < models.Count; i++)
		{
			if(models[i] is InsertOneModel<BsonDocument> m) { inserted.Add(i.ToString(), m.Document.GetValue("_id", BsonNull.Value)); }
		}
		BsonDocument upserted = new();
		foreach(BulkWriteUpsert i in r.Upserts) { upserted.Add(i.Index.ToString(), i.Id); }

		BsonDocument d = new()
		{
			{ "acknowledged", true },
			{ "insertedCount", r.InsertedCount },
			{ "insertedIds", inserted },
			{ "matchedCount", r.MatchedCount },
			{ "modifiedCount", (r.IsModifiedCountAvailable ? r.ModifiedCount : BsonNull.Value) },
			{ "deletedCount", r.DeletedCount },
			{ "upsertedCount", r.Upserts.Count },
			{ "upsertedIds", upserted }
		};
		return MongoDbResult.FromDocuments([d], (r.InsertedCount + r.MatchedCount + r.DeletedCount + r.Upserts.Count));
	}
}
