namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class converts option documents of shell methods into driver options.</summary>
internal static class _Options
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Converts a value into a collation.</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Value.</param>
	/// <returns>Returns the collation.</returns>
	internal static Collation _Collation(MongoDbMethodCall call, BsonValue v)
	{
		if(v is not BsonDocument d) { throw call.Error("collation must be a document."); }
		try
		{
			return Collation.FromBsonDocument(d);
		}
		catch(Exception ex) { throw call.Error("Invalid collation: " + ex.Message); }
	}


	/// <summary>Converts a value into a hint.</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Value.</param>
	/// <returns>Returns the hint (index name or key document).</returns>
	internal static BsonValue _Hint(MongoDbMethodCall call, BsonValue v)
	{
		if(v.IsString || v.IsBsonDocument) { return v; }
		throw call.Error("hint must be an index name or a key document.");
	}


	/// <summary>Converts a value in milliseconds into a time span.</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Value.</param>
	/// <param name="name">Option name.</param>
	/// <returns>Returns the time span.</returns>
	internal static TimeSpan _Milliseconds(MongoDbMethodCall call, BsonValue v, string name)
	{
		long ms = call.ToInteger(v, name);
		if(ms < 0) { throw call.Error(name + " must not be negative."); }
		return TimeSpan.FromMilliseconds(ms);
	}


	/// <summary>Converts a value into an integer.</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Value.</param>
	/// <param name="name">Option name.</param>
	/// <returns>Returns the integer.</returns>
	internal static int _Int(MongoDbMethodCall call, BsonValue v, string name)
	{
		long rval = call.ToInteger(v, name);
		if((rval < int.MinValue) || (rval > int.MaxValue)) { throw call.Error(name + " is out of range."); }
		return (int) rval;
	}


	/// <summary>Converts a value into a document.</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Value.</param>
	/// <param name="name">Option name.</param>
	/// <returns>Returns the document.</returns>
	internal static BsonDocument _Document(MongoDbMethodCall call, BsonValue v, string name)
	{
		return ((v as BsonDocument) ?? throw call.Error(name + " must be a document."));
	}


	/// <summary>Converts a value into a write concern.</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Value.</param>
	/// <returns>Returns the write concern.</returns>
	internal static WriteConcern _WriteConcern(MongoDbMethodCall call, BsonValue v)
	{
		if(v is not BsonDocument d) { throw call.Error("writeConcern must be a document."); }

		Optional<WriteConcern.WValue?> w = default;
		Optional<TimeSpan?> wt = default;
		Optional<bool?> j = default;
		foreach(BsonElement i in d)
		{
			switch(i.Name)
			{
				case "w":
					w = (i.Value.IsString ? WriteConcern.WValue.Parse(i.Value.AsString) : new WriteConcern.WCount(_Int(call, i.Value, "w")));
					break;
				case "wtimeout":
				case "wtimeoutMS":
					wt = _Milliseconds(call, i.Value, i.Name); break;
				case "j":
					j = call.ToBoolean(i.Value); break;
				default:
					throw call.Error("Unknown write concern option '" + i.Name + "'.");
			}
		}
		return new WriteConcern(w, wt, default, j);
	}


	/// <summary>Converts a value into a pipeline (array of stage documents).</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Value.</param>
	/// <param name="name">Name for error messages.</param>
	/// <returns>Returns the stages.</returns>
	internal static List<BsonDocument> _Pipeline(MongoDbMethodCall call, BsonValue v, string name = "pipeline")
	{
		if(v is not BsonArray a) { throw call.Error(name + " must be an array of stages."); }
		List<BsonDocument> rval = new();
		foreach(BsonValue i in a)
		{
			if(i is not BsonDocument d) { throw call.Error(name + " must only contain documents."); }
			rval.Add(d);
		}
		return rval;
	}


	/// <summary>Converts a value into array filters.</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Value.</param>
	/// <returns>Returns the array filters.</returns>
	internal static List<ArrayFilterDefinition> _ArrayFilters(MongoDbMethodCall call, BsonValue v)
	{
		return _Pipeline(call, v, "arrayFilters").Select(m => (ArrayFilterDefinition) new BsonDocumentArrayFilterDefinition<BsonDocument>(m)).ToList();
	}


	/// <summary>Throws an exception for an unknown option.</summary>
	/// <param name="call">Call.</param>
	/// <param name="name">Option name.</param>
	/// <returns>Returns the exception.</returns>
	internal static MongoDbException _Unknown(MongoDbMethodCall call, string name)
	{
		return call.Error("Unknown option '" + name + "'.");
	}


	/// <summary>Removes the session fields (<c>$clusterTime</c>, <c>operationTime</c>) from the result of a command, as helper
	/// methods in mongosh do.</summary>
	/// <param name="result">Command result.</param>
	/// <returns>Returns the result.</returns>
	internal static BsonDocument _Clean(BsonDocument result)
	{
		result.Remove("$clusterTime");
		result.Remove("operationTime");
		return result;
	}


	/// <summary>Makes sure that file access is allowed by the connection string.</summary>
	/// <param name="call">Call.</param>
	/// <exception cref="MongoDbException">File access is not allowed.</exception>
	internal static void _CheckFileAccess(MongoDbMethodCall call)
	{
		if(!call.Context.Connection._Settings.AllowFileAccess)
		{
			throw call.Error("Access to local files is not allowed; set 'Allow File Access=true' in the connection string.");
		}
	}


	/// <summary>Gets a local file path argument; file access must be allowed by the connection string.</summary>
	/// <param name="call">Call.</param>
	/// <param name="index">Argument index.</param>
	/// <param name="name">Argument name.</param>
	/// <returns>Returns the full path.</returns>
	/// <exception cref="MongoDbException">File access is not allowed or the path is missing.</exception>
	internal static string _Path(MongoDbMethodCall call, int index, string name = "path")
	{
		_CheckFileAccess(call);
		string p = call.GetRequiredString(index, name);
		if(p.Trim().Length == 0) { throw call.Error("The " + name + " must not be empty."); }
		return Path.GetFullPath(p);
	}


	/// <summary>Gets a string array option.</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Value (a string or an array of strings).</param>
	/// <param name="name">Option name.</param>
	/// <returns>Returns the strings.</returns>
	internal static List<string> _Strings(MongoDbMethodCall call, BsonValue v, string name)
	{
		if(v.IsString) { return v.AsString.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList(); }
		if((v is BsonArray a) && a.All(m => m.IsString)) { return a.Select(m => m.AsString).ToList(); }
		throw call.Error(name + " must be a string or an array of strings.");
	}


	/// <summary>Runs an administrative command without the session and removes the session fields from the result.</summary>
	/// <param name="db">Database.</param>
	/// <param name="command">Command.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the cleaned result.</returns>
	internal static async Task<BsonDocument> _CommandAsync(IMongoDatabase db, BsonDocument command, CancellationToken ct)
	{
		return _Clean(await db.RunCommandAsync<BsonDocument>(new BsonDocumentCommand<BsonDocument>(command), cancellationToken: ct).ConfigureAwait(false));
	}


	/// <summary>Applies an option document to find options.</summary>
	/// <param name="call">Call.</param>
	/// <param name="cursor">Cursor.</param>
	/// <param name="d">Option document.</param>
	internal static void _ApplyFind(MongoDbMethodCall call, MongoDbFindCursor cursor, BsonDocument? d)
	{
		if(d == null) { return; }
		FindOptions<BsonDocument, BsonDocument> o = cursor.Options;
		foreach(BsonElement i in d)
		{
			BsonValue v = i.Value;
			switch(i.Name)
			{
				case "projection": cursor.Projection = _Document(call, v, i.Name); break;
				case "sort": cursor.Sort = _Document(call, v, i.Name); break;
				case "limit": o.Limit = _Int(call, v, i.Name); break;
				case "skip": o.Skip = _Int(call, v, i.Name); break;
				case "batchSize": o.BatchSize = _Int(call, v, i.Name); break;
				case "hint": o.Hint = _Hint(call, v); break;
				case "collation": o.Collation = _Collation(call, v); break;
				case "comment": o.Comment = v; break;
				case "maxTimeMS": o.MaxTime = _Milliseconds(call, v, i.Name); break;
				case "maxAwaitTimeMS": o.MaxAwaitTime = _Milliseconds(call, v, i.Name); break;
				case "allowDiskUse": o.AllowDiskUse = call.ToBoolean(v); break;
				case "allowPartialResults": o.AllowPartialResults = call.ToBoolean(v); break;
				case "noCursorTimeout": o.NoCursorTimeout = call.ToBoolean(v); break;
				case "returnKey": o.ReturnKey = call.ToBoolean(v); break;
				case "showRecordId": o.ShowRecordId = call.ToBoolean(v); break;
				case "min": o.Min = _Document(call, v, i.Name); break;
				case "max": o.Max = _Document(call, v, i.Name); break;
				case "let": o.Let = _Document(call, v, i.Name); break;
				default: throw _Unknown(call, i.Name);
			}
		}
	}


	/// <summary>Applies an option document to an aggregation cursor.</summary>
	/// <param name="call">Call.</param>
	/// <param name="cursor">Cursor.</param>
	/// <param name="d">Option document.</param>
	internal static void _ApplyAggregate(MongoDbMethodCall call, MongoDbAggregateCursor cursor, BsonDocument? d)
	{
		if(d == null) { return; }
		AggregateOptions o = cursor.Options;
		foreach(BsonElement i in d)
		{
			BsonValue v = i.Value;
			switch(i.Name)
			{
				case "explain":
					cursor.ExplainVerbosity = (call.ToBoolean(v) ? _Explain._VERBOSITIES[0] : null);
					break;
				case "allowDiskUse": o.AllowDiskUse = call.ToBoolean(v); break;
				case "batchSize": o.BatchSize = _Int(call, v, i.Name); break;
				case "cursor":
					BsonDocument c = _Document(call, v, i.Name);
					if(c.TryGetValue("batchSize", out BsonValue b)) { o.BatchSize = _Int(call, b, "batchSize"); }
					break;
				case "bypassDocumentValidation": o.BypassDocumentValidation = call.ToBoolean(v); break;
				case "collation": o.Collation = _Collation(call, v); break;
				case "comment": o.Comment = v; break;
				case "hint": o.Hint = _Hint(call, v); break;
				case "let": o.Let = _Document(call, v, i.Name); break;
				case "maxTimeMS": o.MaxTime = _Milliseconds(call, v, i.Name); break;
				case "maxAwaitTimeMS": o.MaxAwaitTime = _Milliseconds(call, v, i.Name); break;
				default: throw _Unknown(call, i.Name);
			}
		}
	}


	/// <summary>Gets the collection with the write concern of an option document, and removes the option.</summary>
	/// <param name="call">Call.</param>
	/// <param name="collection">Collection.</param>
	/// <param name="d">Option document (changed: <c>writeConcern</c> is removed).</param>
	/// <returns>Returns the collection to use.</returns>
	internal static IMongoCollection<BsonDocument> _WithWriteConcern(MongoDbMethodCall call, IMongoCollection<BsonDocument> collection, ref BsonDocument? d)
	{
		if((d == null) || (!d.TryGetValue("writeConcern", out BsonValue v))) { return collection; }
		d = (BsonDocument) d.DeepClone();
		d.Remove("writeConcern");
		return collection.WithWriteConcern(_WriteConcern(call, v));
	}
}
