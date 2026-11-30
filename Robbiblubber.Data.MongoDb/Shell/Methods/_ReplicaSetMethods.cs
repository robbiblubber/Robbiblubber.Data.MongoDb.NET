namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class implements the reading replica set helpers (<c>rs.status()</c> and so on).</summary>
[MongoDbMethod(typeof(MongoDbShellReplicaSet), "status", "conf", "config", "hello", "isMaster", "printReplicationInfo", "printSecondaryReplicationInfo",
			   "initiate", "reconfig", "add", "addArb", "remove", "stepDown", "freeze", "syncFrom")]
internal sealed class _ReplicaSetMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellReplicaSet rs = call.GetTarget<MongoDbShellReplicaSet>();
		IMongoDatabase admin = rs.Context.GetDatabase("admin");
		switch(call.Name.ToLowerInvariant())
		{
			case "status":
				call.CheckArguments(0, 0);
				return await _Options._CommandAsync(admin, new BsonDocument("replSetGetStatus", 1), cancellationToken).ConfigureAwait(false);

			case "conf":
			case "config":
				call.CheckArguments(0, 0);
				return (await _Options._CommandAsync(admin, new BsonDocument("replSetGetConfig", 1), cancellationToken).ConfigureAwait(false))["config"];

			case "hello":
			case "ismaster":
				call.CheckArguments(0, 0);
				return await _Options._CommandAsync(admin, new BsonDocument(((call.Name.ToLowerInvariant() == "hello") ? "hello" : "isMaster"), 1),
													cancellationToken).ConfigureAwait(false);

			case "printreplicationinfo":
				call.CheckArguments(0, 0);
				return _Replication._PrintInfo(await _Replication._InfoAsync(rs.Context, cancellationToken).ConfigureAwait(false));

			case "printsecondaryreplicationinfo":
				call.CheckArguments(0, 0);
				return await _Replication._SecondaryInfoAsync(rs.Context, cancellationToken).ConfigureAwait(false);
		}
		throw call.Error("rs." + call.Name + "() changes the replica set and is not available; the rs helpers only read. " +
						 "Use db.adminCommand({ replSet… }) instead.");
	}
}



/// <summary>This class implements the reading sharding helpers (<c>sh.status()</c> and so on). They require a connection to
/// a <c>mongos</c>.</summary>
[MongoDbMethod(typeof(MongoDbShellSharding), "status", "getBalancerState", "isBalancerRunning", "getShardedDataDistribution",
			   "enableSharding", "shardCollection", "addShard", "removeShard", "startBalancer", "stopBalancer", "setBalancerState", "splitAt",
			   "splitFind", "moveChunk", "addShardTag", "addTagRange", "addShardToZone", "updateZoneKeyRange")]
internal sealed class _ShardingMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Makes sure the connection goes to a <c>mongos</c>.</summary>
	/// <param name="call">Call.</param>
	/// <param name="admin">Admin database.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <exception cref="MongoDbException">The server is not a mongos.</exception>
	private static async Task _CheckMongosAsync(MongoDbMethodCall call, IMongoDatabase admin, CancellationToken ct)
	{
		BsonDocument hello = await admin.RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1), cancellationToken: ct).ConfigureAwait(false);
		if(hello.GetValue("msg", BsonNull.Value) != "isdbgrid")
		{
			throw call.Error("sh." + call.Name + "() needs a connection to a mongos; this server is not part of a sharded cluster.");
		}
	}


	/// <summary>Reads a collection of the config database.</summary>
	/// <param name="config">Config database.</param>
	/// <param name="name">Collection name.</param>
	/// <param name="filter">Filter.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the documents sorted by <c>_id</c>.</returns>
	private static async Task<BsonArray> _ReadAsync(IMongoDatabase config, string name, BsonDocument filter, CancellationToken ct)
	{
		FindOptions<BsonDocument> o = new() { Sort = new BsonDocument("_id", 1) };
		IAsyncCursor<BsonDocument> c = await config.GetCollection<BsonDocument>(name).FindAsync(filter, o, ct).ConfigureAwait(false);
		return new BsonArray(await c.ToListAsync(ct).ConfigureAwait(false));
	}


	/// <summary>Builds the <c>sh.status()</c> document.</summary>
	/// <param name="call">Call.</param>
	/// <param name="admin">Admin database.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the status document.</returns>
	private static async Task<BsonDocument> _StatusAsync(MongoDbMethodCall call, IMongoDatabase admin, CancellationToken ct)
	{
		IMongoDatabase config = call.Context.GetDatabase("config");
		BsonDocument balancer = await _Options._CommandAsync(admin, new BsonDocument("balancerStatus", 1), ct).ConfigureAwait(false);

		BsonArray version = await _ReadAsync(config, "version", new BsonDocument(), ct).ConfigureAwait(false);
		BsonArray mongoses = await _ReadAsync(config, "mongos", new BsonDocument("ping", new BsonDocument("$gt", DateTime.UtcNow.AddMinutes(-1))), ct)
									.ConfigureAwait(false);

		// chunks per collection and shard
		IAsyncCursor<BsonDocument> cc = await config.GetCollection<BsonDocument>("chunks").AggregateAsync<BsonDocument>(new[]
			{
				new BsonDocument("$group", new BsonDocument { { "_id", new BsonDocument { { "uuid", "$uuid" }, { "shard", "$shard" } } }, { "nChunks", new BsonDocument("$sum", 1) } }),
				new BsonDocument("$sort", new BsonDocument("_id.shard", 1))
			}, cancellationToken: ct).ConfigureAwait(false);
		List<BsonDocument> chunks = await cc.ToListAsync(ct).ConfigureAwait(false);

		BsonArray databases = new();
		foreach(BsonValue d in await _ReadAsync(config, "databases", new BsonDocument(), ct).ConfigureAwait(false))
		{
			string name = d["_id"].AsString;
			BsonArray collections = new();
			BsonDocument filter = new("_id", new BsonRegularExpression("^" + System.Text.RegularExpressions.Regex.Escape(name) + "\\."));
			foreach(BsonValue c in await _ReadAsync(config, "collections", filter, ct).ConfigureAwait(false))
			{
				BsonDocument cd = c.AsBsonDocument;
				BsonDocument entry = new()
				{
					{ "collection", cd["_id"] },
					{ "shardKey", cd.GetValue("key", BsonNull.Value) },
					{ "unique", cd.GetValue("unique", false) },
					{ "balancing", !cd.GetValue("noBalance", false).ToBoolean() }
				};
				BsonValue uuid = cd.GetValue("uuid", BsonNull.Value);
				entry.Add("chunks", new BsonArray(chunks.Where(m => m["_id"]["uuid"] == uuid)
														 .Select(m => new BsonDocument { { "shard", m["_id"]["shard"] }, { "nChunks", m["nChunks"] } })));
				collections.Add(entry);
			}
			BsonDocument db = new() { { "database", d } };
			if(collections.Count > 0) { db.Add("collections", collections); }
			databases.Add(db);
		}

		return new BsonDocument
		{
			{ "shardingVersion", (version.Count > 0) ? version[0] : BsonNull.Value },
			{ "shards", await _ReadAsync(config, "shards", new BsonDocument(), ct).ConfigureAwait(false) },
			{ "activeMongoses", mongoses },
			{ "balancer", new BsonDocument
				{
					{ "currentlyEnabled", balancer.GetValue("mode", "off") != "off" },
					{ "currentlyRunning", balancer.GetValue("inBalancerRound", false) },
					{ "mode", balancer.GetValue("mode", BsonNull.Value) }
				}
			},
			{ "databases", databases }
		};
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellSharding sh = call.GetTarget<MongoDbShellSharding>();
		IMongoDatabase admin = sh.Context.GetDatabase("admin");
		switch(call.Name.ToLowerInvariant())
		{
			case "status":
				call.CheckArguments(0, 1);
				await _CheckMongosAsync(call, admin, cancellationToken).ConfigureAwait(false);
				return await _StatusAsync(call, admin, cancellationToken).ConfigureAwait(false);

			case "getbalancerstate":
				call.CheckArguments(0, 0);
				await _CheckMongosAsync(call, admin, cancellationToken).ConfigureAwait(false);
				BsonDocument b = await _Options._CommandAsync(admin, new BsonDocument("balancerStatus", 1), cancellationToken).ConfigureAwait(false);
				return (BsonBoolean) (b.GetValue("mode", "off") != "off");

			case "isbalancerrunning":
				call.CheckArguments(0, 0);
				await _CheckMongosAsync(call, admin, cancellationToken).ConfigureAwait(false);
				return await _Options._CommandAsync(admin, new BsonDocument("balancerStatus", 1), cancellationToken).ConfigureAwait(false);

			case "getshardeddatadistribution":
				call.CheckArguments(0, 1);
				await _CheckMongosAsync(call, admin, cancellationToken).ConfigureAwait(false);
				List<BsonDocument> pipeline = [new BsonDocument("$shardedDataDistribution", new BsonDocument())];
				return MongoDbResult.FromCursor(m => admin.AggregateAsync(PipelineDefinition<NoPipelineInput, BsonDocument>.Create(pipeline), cancellationToken: m));
		}
		throw call.Error("sh." + call.Name + "() changes the cluster and is not available; the sh helpers only read. " +
						 "Use db.adminCommand(…) instead.");
	}
}
