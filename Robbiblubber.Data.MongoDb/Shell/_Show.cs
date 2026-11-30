namespace Robbiblubber.Data.MongoDb.Shell;

using MongoDB.Bson;
using MongoDB.Driver;

using Robbiblubber.Data.MongoDb.Shell.Methods;



/// <summary>This class implements the <c>show</c> commands.</summary>
internal static class _Show
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Executes a <c>show</c> command.</summary>
	/// <param name="context">Execution context.</param>
	/// <param name="s">Statement.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the result.</returns>
	internal static async ValueTask<MongoDbResult> _ExecuteAsync(MongoDbExecutionContext context, _Statement s, CancellationToken ct)
	{
		string what = s.Words[0];
		if((what == "log") && (s.Words.Count == 2)) { return await _LogAsync(context, s.Words[1], ct).ConfigureAwait(false); }
		if(s.Words.Count > 1) { throw new MongoDbException("show " + what + ": unexpected argument '" + s.Words[1] + "'.")._At(s.Line, s.Column); }

		switch(what)
		{
			case "dbs":
			case "databases":
				return MongoDbResult.FromCursor(m => context.Client.ListDatabasesAsync(context.Session, m));
			case "collections":
			case "tables":
				IAsyncCursor<string> names = await context.Database.ListCollectionNamesAsync(context.Session, cancellationToken: ct).ConfigureAwait(false);
				List<string> l = await names.ToListAsync(ct).ConfigureAwait(false);
				return MongoDbResult.FromDocuments(l.Order(StringComparer.Ordinal).Select(m => new BsonDocument("name", m)));
			case "users":
				BsonDocument u = await context.Database.RunCommandAsync<BsonDocument>(context.Session, new BsonDocument("usersInfo", 1), cancellationToken: ct).ConfigureAwait(false);
				return MongoDbResult.FromDocuments(u["users"].AsBsonArray.Select(m => m.AsBsonDocument));
			case "roles":
				BsonDocument r = await context.Database.RunCommandAsync<BsonDocument>(context.Session, new BsonDocument { { "rolesInfo", 1 }, { "showBuiltinRoles", true } },
																					   cancellationToken: ct).ConfigureAwait(false);
				return MongoDbResult.FromDocuments(r["roles"].AsBsonArray.Select(m => m.AsBsonDocument));
			case "profile":
				IMongoCollection<BsonDocument> p = context.Database.GetCollection<BsonDocument>("system.profile");
				FindOptions<BsonDocument, BsonDocument> o = new() { Sort = new BsonDocument("ts", -1), Limit = 5 };
				return MongoDbResult.FromCursor(m => p.FindAsync(context.Session, new BsonDocument("millis", new BsonDocument("$gt", 0)), o, m));
			case "logs":
				BsonDocument logs = await _Options._CommandAsync(context.GetDatabase("admin"), new BsonDocument("getLog", "*"), ct).ConfigureAwait(false);
				return MongoDbResult.FromDocuments(logs["names"].AsBsonArray.Select(m => new BsonDocument("name", m)));
			case "log":
				return await _LogAsync(context, "global", ct).ConfigureAwait(false);
		}
		throw new MongoDbException("show " + what + " is not supported (dbs, databases, collections, tables, users, roles, profile, logs, log [name]).")
				 ._At(s.Line, s.Column);
	}


	/// <summary>Reads a server log (<c>getLog</c>) and returns one row per log line.</summary>
	/// <param name="context">Execution context.</param>
	/// <param name="name">Log name.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the result.</returns>
	private static async ValueTask<MongoDbResult> _LogAsync(MongoDbExecutionContext context, string name, CancellationToken ct)
	{
		BsonDocument r = await _Options._CommandAsync(context.GetDatabase("admin"), new BsonDocument("getLog", name), ct).ConfigureAwait(false);
		List<BsonDocument> rows = new();
		foreach(BsonValue i in r["log"].AsBsonArray)
		{
			BsonDocument? d = null;
			if(i.IsString)
			{
				try { d = BsonDocument.Parse(i.AsString); } catch(FormatException) {}
			}
			rows.Add(d ?? new BsonDocument("msg", i));
		}
		return MongoDbResult.FromDocuments(rows);
	}
}
