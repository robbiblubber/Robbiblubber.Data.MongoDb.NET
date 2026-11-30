namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class implements the methods of find cursors. All modifiers are applied to the query on the server.</summary>
[MongoDbMethod(typeof(MongoDbFindCursor), "sort", "limit", "skip", "projection", "project", "hint", "collation", "comment", "maxTimeMS",
			   "maxAwaitTimeMS", "batchSize", "allowDiskUse", "allowPartialResults", "noCursorTimeout", "returnKey", "showRecordId", "min", "max",
			   "count", "size")]
internal sealed class _FindCursorMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbFindCursor c = call.GetTarget<MongoDbFindCursor>();
		FindOptions<BsonDocument, BsonDocument> o = c.Options;
		string n = call.Name.ToLowerInvariant();

		if((n == "count") || (n == "size"))
		{
			call.CheckArguments(0, 1);
			bool applySkipLimit = ((n == "size") || ((call.GetValue(0) != null) && call.ToBoolean(call.Arguments[0])));
			CountOptions co = new() { Hint = o.Hint, Collation = o.Collation, MaxTime = o.MaxTime, Comment = o.Comment };
			if(applySkipLimit)
			{
				co.Skip = o.Skip;
				if((o.Limit ?? 0) != 0) { co.Limit = Math.Abs(o.Limit!.Value); }
			}
			return new BsonInt64(await c.Collection.Collection.CountDocumentsAsync(c.Context.Session, c.Filter, co, cancellationToken).ConfigureAwait(false));
		}

		c.CheckModifiable();
		bool flag = ((call.GetValue(0) == null) || call.ToBoolean(call.Arguments[0]));
		switch(n)
		{
			case "sort":
				call.CheckArguments(1, 1);
				c.Sort = call.GetRequiredDocument(0, "sort");
				break;
			case "limit":
				call.CheckArguments(1, 1);
				o.Limit = _Options._Int(call, call.Arguments[0], "limit");
				break;
			case "skip":
				call.CheckArguments(1, 1);
				int skip = _Options._Int(call, call.Arguments[0], "skip");
				if(skip < 0) { throw call.Error("skip must not be negative."); }
				o.Skip = skip;
				break;
			case "projection":
			case "project":
				call.CheckArguments(1, 1);
				c.Projection = call.GetRequiredDocument(0, "projection");
				break;
			case "hint":
				call.CheckArguments(1, 1);
				o.Hint = _Options._Hint(call, call.Arguments[0]);
				break;
			case "collation":
				call.CheckArguments(1, 1);
				o.Collation = _Options._Collation(call, call.Arguments[0]);
				break;
			case "comment":
				call.CheckArguments(1, 1);
				o.Comment = call.Arguments[0];
				break;
			case "maxtimems":
				call.CheckArguments(1, 1);
				o.MaxTime = _Options._Milliseconds(call, call.Arguments[0], "maxTimeMS");
				break;
			case "maxawaittimems":
				call.CheckArguments(1, 1);
				o.MaxAwaitTime = _Options._Milliseconds(call, call.Arguments[0], "maxAwaitTimeMS");
				break;
			case "batchsize":
				call.CheckArguments(1, 1);
				o.BatchSize = _Options._Int(call, call.Arguments[0], "batchSize");
				break;
			case "allowdiskuse":
				call.CheckArguments(0, 1);
				o.AllowDiskUse = flag;
				break;
			case "allowpartialresults":
				call.CheckArguments(0, 1);
				o.AllowPartialResults = flag;
				break;
			case "nocursortimeout":
				call.CheckArguments(0, 1);
				o.NoCursorTimeout = flag;
				break;
			case "returnkey":
				call.CheckArguments(0, 1);
				o.ReturnKey = flag;
				break;
			case "showrecordid":
				call.CheckArguments(0, 1);
				o.ShowRecordId = flag;
				break;
			case "min":
				call.CheckArguments(1, 1);
				o.Min = call.GetRequiredDocument(0, "min");
				break;
			case "max":
				call.CheckArguments(1, 1);
				o.Max = call.GetRequiredDocument(0, "max");
				break;
			default:
				throw call.Error("Unknown method.");
		}
		return c;
	}
}



/// <summary>This class implements the methods of aggregation cursors.</summary>
[MongoDbMethod(typeof(MongoDbAggregateCursor), "batchSize", "maxTimeMS", "comment")]
internal sealed class _AggregateCursorMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbAggregateCursor c = call.GetTarget<MongoDbAggregateCursor>();
		c.CheckModifiable();
		call.CheckArguments(1, 1);
		switch(call.Name.ToLowerInvariant())
		{
			case "batchsize": c.Options.BatchSize = _Options._Int(call, call.Arguments[0], "batchSize"); break;
			case "maxtimems": c.Options.MaxTime = _Options._Milliseconds(call, call.Arguments[0], "maxTimeMS"); break;
			case "comment": c.Options.Comment = call.Arguments[0]; break;
			default: throw call.Error("Unknown method.");
		}
		return ValueTask.FromResult<object?>(c);
	}
}



/// <summary>This class implements the methods common to all cursors.</summary>
[MongoDbMethod(typeof(MongoDbCursor), "toArray", "pretty", "itcount", "hasNext", "next", "explain")]
internal sealed class _CommonCursorMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbCursor c = call.GetTarget<MongoDbCursor>();
		if(call.Name.Equals("explain", StringComparison.OrdinalIgnoreCase))
		{
			call.CheckArguments(0, 1);
			return await c.ExplainAsync(_Explain._Verbosity(call, call.GetValue(0)), cancellationToken).ConfigureAwait(false);
		}

		call.CheckArguments(0, 0);
		switch(call.Name.ToLowerInvariant())
		{
			case "toarray":
			case "pretty":
				c.CheckModifiable();
				return c;
			case "itcount":
				long n = 0;
				using(IAsyncCursor<BsonDocument> k = await c.OpenAsync(cancellationToken).ConfigureAwait(false))
				{
					while(await k.MoveNextAsync(cancellationToken).ConfigureAwait(false)) { n += k.Current.Count(); }
				}
				return new BsonInt64(n);
			case "hasnext":
			case "next":
				using(IAsyncCursor<BsonDocument> k = await c.OpenAsync(cancellationToken).ConfigureAwait(false))
				{
					while(await k.MoveNextAsync(cancellationToken).ConfigureAwait(false))
					{
						BsonDocument? first = k.Current.FirstOrDefault();
						if(first != null) { return ((call.Name.ToLowerInvariant() == "next") ? first : BsonBoolean.True); }
					}
				}
				return ((call.Name.ToLowerInvariant() == "next") ? BsonNull.Value : BsonBoolean.False);
		}
		throw call.Error("Unknown method.");
	}
}
