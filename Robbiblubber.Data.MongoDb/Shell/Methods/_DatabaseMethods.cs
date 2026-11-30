namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class implements the database methods of the shell.</summary>
[MongoDbMethod(typeof(MongoDbShellDatabase), "getName", "getSiblingDB", "getCollection", "getCollectionNames", "getCollectionInfos",
			   "createCollection", "createView", "dropDatabase", "runCommand", "adminCommand", "aggregate", "version")]
internal sealed class _DatabaseMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Converts a command argument into a command document.</summary>
	/// <param name="call">Call.</param>
	/// <returns>Returns the command document.</returns>
	private static BsonDocument _GetCommand(MongoDbMethodCall call)
	{
		call.CheckArguments(1, 1);
		BsonValue v = call.Arguments[0];
		if(v.IsString) { return new BsonDocument(v.AsString, 1); }
		return call.GetRequiredDocument(0, "command");
	}


	/// <summary>Runs a command.</summary>
	/// <param name="call">Call.</param>
	/// <param name="db">Database.</param>
	/// <param name="command">Command.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the command result.</returns>
	private static Task<BsonDocument> _RunAsync(MongoDbMethodCall call, IMongoDatabase db, BsonDocument command, CancellationToken ct)
	{
		return db.RunCommandAsync<BsonDocument>(call.Context.Session, new BsonDocumentCommand<BsonDocument>(command), cancellationToken: ct);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellDatabase db = call.GetTarget<MongoDbShellDatabase>();
		switch(call.Name.ToLowerInvariant())
		{
			case "getname":
				call.CheckArguments(0, 0);
				return new BsonString(db.Name);

			case "getsiblingdb":
				call.CheckArguments(1, 1);
				return new MongoDbShellDatabase(call.Context, call.GetRequiredString(0, "database name"));

			case "getcollection":
				call.CheckArguments(1, 1);
				return db.GetCollection(call.GetRequiredString(0, "collection name"));

			case "getcollectionnames":
				call.CheckArguments(0, 1);
				ListCollectionNamesOptions no = new() { Filter = call.GetDocument(0, "filter") };
				IAsyncCursor<string> names = await db.Database.ListCollectionNamesAsync(call.Context.Session, no, cancellationToken).ConfigureAwait(false);
				return new BsonArray((await names.ToListAsync(cancellationToken).ConfigureAwait(false)).Order(StringComparer.Ordinal));

			case "getcollectioninfos":
				call.CheckArguments(0, 2);
				ListCollectionsOptions co = new() { Filter = call.GetDocument(0, "filter") };
				BsonDocument? opts = call.GetDocument(1, "options");
				if((opts != null) && opts.TryGetValue("nameOnly", out BsonValue nameOnly))
				{
					throw call.Error("nameOnly is not supported here; use getCollectionNames().");
				}
				return MongoDbResult.FromCursor(m => db.Database.ListCollectionsAsync(call.Context.Session, co, m));

			case "createcollection":
				call.CheckArguments(1, 2);
				BsonDocument create = new("create", call.GetRequiredString(0, "collection name"));
				BsonDocument? options = call.GetDocument(1, "options");
				if(options != null) { create.AddRange(options); }
				await _RunAsync(call, db.Database, create, cancellationToken).ConfigureAwait(false);
				return new BsonDocument("ok", 1);

			case "createview":
				call.CheckArguments(3, 4);
				BsonDocument view = new()
				{
					{ "create", call.GetRequiredString(0, "view name") },
					{ "viewOn", call.GetRequiredString(1, "source") },
					{ "pipeline", new BsonArray(_Options._Pipeline(call, call.Arguments[2])) }
				};
				BsonDocument? vo = call.GetDocument(3, "options");
				if(vo != null) { view.AddRange(vo); }
				await _RunAsync(call, db.Database, view, cancellationToken).ConfigureAwait(false);
				return new BsonDocument("ok", 1);

			case "dropdatabase":
				call.CheckArguments(0, 1);
				await call.Context.Client.DropDatabaseAsync(call.Context.Session, db.Name, cancellationToken).ConfigureAwait(false);
				return new BsonDocument { { "ok", 1 }, { "dropped", db.Name } };

			case "runcommand":
				return await _RunAsync(call, db.Database, _GetCommand(call), cancellationToken).ConfigureAwait(false);

			case "admincommand":
				return await _RunAsync(call, call.Context.GetDatabase("admin"), _GetCommand(call), cancellationToken).ConfigureAwait(false);

			case "aggregate":
				call.CheckArguments(1, 2);
				MongoDbAggregateCursor a = new(db, _Options._Pipeline(call, call.Arguments[0]));
				_Options._ApplyAggregate(call, a, call.GetDocument(1, "options"));
				return a;

			case "version":
				call.CheckArguments(0, 0);
				BsonDocument info = await _RunAsync(call, call.Context.GetDatabase("admin"), new BsonDocument("buildInfo", 1), cancellationToken).ConfigureAwait(false);
				return info.GetValue("version", BsonNull.Value);
		}
		throw call.Error("Unknown method.");
	}
}
