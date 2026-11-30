namespace Robbiblubber.Data.MongoDb.UnitTests;

using MongoDB.Bson;



/// <summary>This class tests the sharding helpers. The tests run only if the environment variable
/// <c>RQOON_TEST_MONGODB_SHARDED</c> holds the connection string of a <c>mongos</c>.</summary>
[TestFixture]
[NonParallelizable]
public class ShardingTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private constants                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Name of the environment variable with the connection string of the mongos.</summary>
	private const string _ENVIRONMENT_VARIABLE = "RQOON_TEST_MONGODB_SHARDED";



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Connection.</summary>
	private MongoDbConnection _Connection = null!;

	/// <summary>Name of the test database.</summary>
	private string _DatabaseName = "";



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Executes a command and returns all documents of the first result.</summary>
	/// <param name="text">Command text.</param>
	/// <returns>Returns the documents.</returns>
	private async Task<List<BsonDocument>> _QueryAsync(string text)
	{
		await using MongoDbCommand cmd = _Connection.CreateCommand(text);
		List<BsonDocument> rval = new();
		await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
		while(await r.ReadAsync()) { rval.Add(r.GetDocument()); }
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// setup methods                                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Opens the connection and creates a sharded collection.</summary>
	/// <returns>Returns a task.</returns>
	[OneTimeSetUp]
	public async Task OpenAsync()
	{
		string? cs = Environment.GetEnvironmentVariable(_ENVIRONMENT_VARIABLE);
		if(string.IsNullOrWhiteSpace(cs)) { Assert.Ignore(_ENVIRONMENT_VARIABLE + " is not set."); }

		_DatabaseName = "rbtest_sharding_" + Guid.NewGuid().ToString("N")[..8];
		_Connection = new MongoDbConnection(cs);
		await _Connection.OpenAsync();
		_Connection.ChangeDatabase(_DatabaseName);

		await _QueryAsync("db.adminCommand({ enableSharding: '" + _DatabaseName + "' })");
		await _QueryAsync("db.adminCommand({ shardCollection: '" + _DatabaseName + ".c', key: { k: 1 } })");
		await _QueryAsync("db.c.insertMany([{ k: 1 }, { k: 2 }, { k: 3 }])");
	}


	/// <summary>Drops the test database and closes the connection.</summary>
	/// <returns>Returns a task.</returns>
	[OneTimeTearDown]
	public async Task CloseAsync()
	{
		if(_Connection == null) { return; }
		try
		{
			await _Connection.Client.DropDatabaseAsync(_DatabaseName);
		}
		catch(Exception) {}
		await _Connection.DisposeAsync();
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests <c>sh.status()</c>.</summary>
	[Test]
	public async Task StatusAsync()
	{
		BsonDocument st = (await _QueryAsync("sh.status()"))[0];
		Assert.That(st["shardingVersion"]["clusterId"].IsObjectId, Is.True);
		Assert.That(st["shards"].AsBsonArray.Count, Is.GreaterThan(0));
		Assert.That(st["activeMongoses"].AsBsonArray.Count, Is.GreaterThan(0));
		Assert.That(st["balancer"]["currentlyEnabled"].IsBoolean, Is.True);

		BsonDocument db = st["databases"].AsBsonArray.Select(m => m.AsBsonDocument).Single(m => m["database"]["_id"] == _DatabaseName);
		BsonDocument c = db["collections"].AsBsonArray.Single().AsBsonDocument;
		Assert.That(c["collection"].AsString, Is.EqualTo(_DatabaseName + ".c"));
		Assert.That(c["shardKey"].AsBsonDocument, Is.EqualTo(new BsonDocument("k", 1)));
		Assert.That(c["chunks"].AsBsonArray.Sum(m => m["nChunks"].ToInt32()), Is.GreaterThan(0));
	}


	/// <summary>Tests the balancer helpers.</summary>
	[Test]
	public async Task BalancerAsync()
	{
		BsonDocument running = (await _QueryAsync("sh.isBalancerRunning()"))[0];
		Assert.That(running.Contains("mode"), Is.True);
		Assert.That(running.Contains("$clusterTime"), Is.False);

		bool state = (await _QueryAsync("sh.getBalancerState()"))[0]["value"].AsBoolean;
		Assert.That(state, Is.EqualTo(running["mode"] != "off"));
	}


	/// <summary>Tests <c>sh.getShardedDataDistribution()</c>.</summary>
	[Test]
	public async Task DataDistributionAsync()
	{
		List<BsonDocument> r = await _QueryAsync("sh.getShardedDataDistribution()");
		BsonDocument d = r.Single(m => m["ns"] == _DatabaseName + ".c");
		Assert.That(d["shards"].AsBsonArray.Sum(m => m["numOwnedDocuments"].ToInt64()), Is.EqualTo(3));
	}


	/// <summary>Tests that changing helpers are rejected.</summary>
	[Test]
	public async Task ChangingHelpersAsync()
	{
		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _QueryAsync("sh.stopBalancer()"));
		Assert.That(ex!.Message, Does.Contain("only read"));
	}
}
