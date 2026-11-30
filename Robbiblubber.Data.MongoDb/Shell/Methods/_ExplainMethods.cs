namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using MongoDB.Bson;



/// <summary>This class implements the methods of <see cref="MongoDbShellExplainable"/> (<c>db.c.explain(verbosity)</c>). Reading
/// methods return a cursor that yields the explain document, so that cursor methods can still be chained
/// (<c>db.c.explain().find({…}).sort({…})</c>); writing methods return the explain document and change nothing.</summary>
[MongoDbMethod(typeof(MongoDbShellExplainable), "find", "aggregate", "count", "countDocuments", "distinct", "remove", "deleteOne", "deleteMany", "update",
			   "updateOne", "updateMany", "replaceOne", "findOneAndDelete", "findOneAndUpdate", "findOneAndReplace", "getVerbosity", "setVerbosity",
			   "getCollection")]
internal sealed class _ExplainMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static members                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Collection methods.</summary>
	private static readonly _CollectionMethods _Collection = new();



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Copies options into a command document.</summary>
	/// <param name="call">Call.</param>
	/// <param name="d">Option document.</param>
	/// <param name="target">Target document.</param>
	/// <param name="names">Allowed option names, mapped to the field names of the command.</param>
	private static void _Copy(MongoDbMethodCall call, BsonDocument? d, BsonDocument target, params (string Option, string Field)[] names)
	{
		if(d == null) { return; }
		foreach(BsonElement i in d)
		{
			(string Option, string Field) m = names.FirstOrDefault(k => k.Option == i.Name);
			if(m.Option == null) { throw _Options._Unknown(call, i.Name); }

			BsonValue v = i.Value;
			switch(m.Option)
			{
				case "collation": v = _Options._Collation(call, v).ToBsonDocument(); break;
				case "hint": v = _Options._Hint(call, v); break;
				case "maxTimeMS": v = (long) _Options._Milliseconds(call, v, i.Name).TotalMilliseconds; break;
				case "upsert":
				case "multi":
				case "bypassDocumentValidation":
					v = call.ToBoolean(v); break;
				case "let":
				case "sort":
				case "projection":
					v = _Options._Document(call, v, i.Name); break;
				case "arrayFilters":
					if(v is not BsonArray) { throw call.Error("arrayFilters must be an array."); }
					break;
			}
			target[m.Field] = v;
		}
	}


	/// <summary>Creates the command of a delete method.</summary>
	/// <param name="call">Call.</param>
	/// <param name="coll">Collection.</param>
	/// <returns>Returns the command.</returns>
	private static BsonDocument _Delete(MongoDbMethodCall call, MongoDbShellCollection coll)
	{
		string n = call.Name.ToLowerInvariant();
		call.CheckArguments(((n == "remove") ? 0 : 1), 2);
		BsonDocument statement = new() { { "q", _CollectionMethods._Filter(call) }, { "limit", ((n == "deleteone") ? 1 : 0) } };
		BsonDocument cmd = new("delete", coll.Name);

		BsonValue? a1 = call.GetValue(1);
		if((n == "remove") && (a1 != null) && a1.IsBoolean) { statement["limit"] = (a1.AsBoolean ? 1 : 0); }
		else
		{
			BsonDocument? o = call.GetDocument(1, "options");
			if((o != null) && (n == "remove") && o.TryGetValue("justOne", out BsonValue j))
			{
				statement["limit"] = (call.ToBoolean(j) ? 1 : 0);
				o = (BsonDocument) o.DeepClone();
				o.Remove("justOne");
			}
			BsonDocument top = new();
			_Copy(call, o, top, ("collation", "collation"), ("hint", "hint"), ("let", "let"), ("comment", "comment"));
			foreach(string i in new[] { "collation", "hint" }) { if(top.TryGetValue(i, out BsonValue v)) { statement[i] = v; top.Remove(i); } }
			cmd.AddRange(top);
		}
		cmd.InsertAt(1, new BsonElement("deletes", new BsonArray { statement }));
		return cmd;
	}


	/// <summary>Creates the command of an update or replace method.</summary>
	/// <param name="call">Call.</param>
	/// <param name="coll">Collection.</param>
	/// <returns>Returns the command.</returns>
	private static BsonDocument _Update(MongoDbMethodCall call, MongoDbShellCollection coll)
	{
		string n = call.Name.ToLowerInvariant();
		call.CheckArguments(2, 3);
		BsonValue u = ((n == "replaceone") ? _CollectionMethods._Replacement(call, 1) : _CollectionMethods._CheckUpdate(call, call.Arguments[1]));
		BsonDocument statement = new() { { "q", _CollectionMethods._Filter(call) }, { "u", u }, { "multi", (n == "updatemany") } };

		BsonDocument top = new();
		List<(string, string)> names = [("upsert", "upsert"), ("collation", "collation"), ("hint", "hint"), ("let", "let"), ("comment", "comment"),
										 ("bypassDocumentValidation", "bypassDocumentValidation")];
		if(n != "replaceone") { names.Add(("arrayFilters", "arrayFilters")); }
		if(n == "update") { names.Add(("multi", "multi")); }
		_Copy(call, call.GetDocument(2, "options"), top, names.ToArray());
		foreach(string i in new[] { "upsert", "collation", "hint", "arrayFilters", "multi" }) { if(top.TryGetValue(i, out BsonValue v)) { statement[i] = v; top.Remove(i); } }

		BsonDocument cmd = new() { { "update", coll.Name }, { "updates", new BsonArray { statement } } };
		cmd.AddRange(top);
		return cmd;
	}


	/// <summary>Creates the command of a findOneAnd… method.</summary>
	/// <param name="call">Call.</param>
	/// <param name="coll">Collection.</param>
	/// <returns>Returns the command.</returns>
	private static BsonDocument _FindAndModify(MongoDbMethodCall call, MongoDbShellCollection coll)
	{
		string n = call.Name.ToLowerInvariant();
		bool delete = (n == "findoneanddelete");
		call.CheckArguments((delete ? 1 : 2), (delete ? 2 : 3));
		BsonDocument cmd = new() { { "findAndModify", coll.Name }, { "query", _CollectionMethods._Filter(call) } };
		if(delete) { cmd.Add("remove", true); }
		else
		{
			cmd.Add("update", ((n == "findoneandreplace") ? _CollectionMethods._Replacement(call, 1) : _CollectionMethods._CheckUpdate(call, call.Arguments[1])));
		}

		List<(string, string)> names = [("projection", "fields"), ("sort", "sort"), ("collation", "collation"), ("hint", "hint"), ("let", "let"),
										 ("comment", "comment"), ("maxTimeMS", "maxTimeMS")];
		BsonDocument? o = call.GetDocument((delete ? 1 : 2), "options");
		if(!delete)
		{
			names.AddRange([("upsert", "upsert"), ("bypassDocumentValidation", "bypassDocumentValidation")]);
			if(n == "findoneandupdate") { names.Add(("arrayFilters", "arrayFilters")); }
			if(o != null)
			{
				o = (BsonDocument) o.DeepClone();
				if(o.TryGetValue("returnNewDocument", out BsonValue rn)) { cmd["new"] = call.ToBoolean(rn); o.Remove("returnNewDocument"); }
				if(o.TryGetValue("returnDocument", out BsonValue rd))
				{
					if((!rd.IsString) || ((rd.AsString != "before") && (rd.AsString != "after"))) { throw call.Error("returnDocument must be 'before' or 'after'."); }
					cmd["new"] = (rd.AsString == "after");
					o.Remove("returnDocument");
				}
			}
		}
		_Copy(call, o, cmd, names.ToArray());
		return cmd;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellExplainable x = call.GetTarget<MongoDbShellExplainable>();
		MongoDbShellCollection coll = x.Collection;
		BsonDocument cmd;

		switch(call.Name.ToLowerInvariant())
		{
			case "getverbosity":
				call.CheckArguments(0, 0);
				return new BsonString(x.Verbosity);

			case "setverbosity":
				call.CheckArguments(1, 1);
				x.Verbosity = _Explain._Verbosity(call, call.Arguments[0]);
				return x;

			case "getcollection":
				call.CheckArguments(0, 0);
				return coll;

			case "find":
			case "aggregate":
				MongoDbCursor c = (MongoDbCursor) (await _Collection.InvokeAsync(new MongoDbMethodCall(call.Context, coll, call.Name, call.Arguments, false, call.Line, call.Column),
																				 cancellationToken).ConfigureAwait(false))!;
				c.ExplainVerbosity = x.Verbosity;
				return c;

			case "count":
			case "countdocuments":
			{
				call.CheckArguments(0, 2);
				cmd = new() { { "count", coll.Name }, { "query", _CollectionMethods._Filter(call) } };
				_Copy(call, call.GetDocument(1, "options"), cmd, ("limit", "limit"), ("skip", "skip"), ("hint", "hint"), ("collation", "collation"),
					  ("maxTimeMS", "maxTimeMS"), ("comment", "comment"));
				break;
			}

			case "distinct":
				call.CheckArguments(1, 3);
				cmd = new() { { "distinct", coll.Name }, { "key", call.GetRequiredString(0, "field") }, { "query", _CollectionMethods._Filter(call, 1) } };
				_Copy(call, call.GetDocument(2, "options"), cmd, ("collation", "collation"), ("maxTimeMS", "maxTimeMS"), ("comment", "comment"));
				break;

			case "remove":
			case "deleteone":
			case "deletemany":
				cmd = _Delete(call, coll);
				break;

			case "update":
			case "updateone":
			case "updatemany":
			case "replaceone":
				cmd = _Update(call, coll);
				break;

			default:
				cmd = _FindAndModify(call, coll);
				break;
		}
		return await _Explain._RunAsync(call.Context, coll.Database.Database, cmd, x.Verbosity, cancellationToken).ConfigureAwait(false);
	}
}
