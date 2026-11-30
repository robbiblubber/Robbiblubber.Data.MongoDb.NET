namespace Robbiblubber.Data.MongoDb.UnitTests;

using System.Data;

using MongoDB.Bson;



/// <summary>This class tests sessions and transactions in the shell, server operations and cancellation on the server.</summary>
[TestFixture]
[NonParallelizable]
public class SessionTests: _ServerTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Counts the documents of a collection.</summary>
	/// <param name="collection">Collection.</param>
	/// <returns>Returns the number of documents.</returns>
	private async Task<long> _CountAsync(string collection)
	{
		return (await _QueryAsync("db." + collection + ".countDocuments()"))[0]["value"].ToInt64();
	}


	/// <summary>Waits until no operation with a comment runs on the server anymore.</summary>
	/// <param name="comment">Comment.</param>
	/// <returns>Returns TRUE if the operation has ended within three seconds, otherwise returns FALSE.</returns>
	private async Task<bool> _EndedAsync(string comment)
	{
		for(int i = 0; i < 30; i++)
		{
			if((await _QueryAsync("db.currentOp({ 'command.comment': @c }).inprog", ("c", comment))).Count == 0) { return true; }
			await Task.Delay(100);
		}
		return false;
	}


	/// <summary>Opens a second connection on the test database.</summary>
	/// <returns>Returns the connection.</returns>
	private async Task<MongoDbConnection> _OpenSecondAsync()
	{
		MongoDbConnection rval = await MongoDbConnection.OpenAsync(ConnectionString!);
		rval.ChangeDatabase(DatabaseName);
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// setup methods                                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates the test data.</summary>
	/// <returns>Returns a task.</returns>
	[SetUp]
	public async Task CreateDataAsync()
	{
		await _ExecuteAsync("db.t.drop()");
		await _ExecuteAsync("db.createCollection('t')");
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: sessions                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests a transaction started and aborted within one command.</summary>
	[Test]
	public async Task AbortInOneCommandAsync()
	{
		await _ExecuteAsync("db.getMongo().startSession().startTransaction(); db.t.insertOne({ _id: 1 }); db.getMongo().startSession().abortTransaction()");
		Assert.That(Connection.Transaction, Is.Null);
		Assert.That(await _CountAsync("t"), Is.EqualTo(0));
	}


	/// <summary>Tests a transaction across commands with options; the transaction is the one of the connection.</summary>
	[Test]
	public async Task CommitAcrossCommandsAsync()
	{
		string? message = null;
		void OnMessage(object? s, MongoDbInfoMessageEventArgs e) { message = e.Message; }
		Connection.InfoMessage += OnMessage;
		try
		{
			await _ExecuteAsync("db.getMongo().startSession().startTransaction({ readConcern: { level: 'snapshot' }, writeConcern: { w: 'majority' } })");
		}
		finally { Connection.InfoMessage -= OnMessage; }
		Assert.That(message, Is.EqualTo("transaction started"));
		Assert.That(Connection.Transaction, Is.Not.Null);
		Assert.That(Connection.Transaction!.IsolationLevel, Is.EqualTo(IsolationLevel.Snapshot));

		await _ExecuteAsync("db.t.insertMany([{ _id: 1 }, { _id: 2 }])");
		await using(MongoDbConnection other = await _OpenSecondAsync())
		{
			await using MongoDbCommand cmd = other.CreateCommand("db.t.countDocuments()");
			Assert.That(await cmd.ExecuteScalarAsync(), Is.EqualTo(0L));
		}

		List<BsonDocument> r = await _QueryAsync("db.getMongo().startSession().commitTransaction()");
		Assert.That(r[0]["ok"].ToInt32(), Is.EqualTo(1));
		Assert.That(Connection.Transaction, Is.Null);
		Assert.That(await _CountAsync("t"), Is.EqualTo(2));
	}


	/// <summary>Tests that a transaction started with ADO.NET can be committed in the shell.</summary>
	[Test]
	public async Task MixedTransactionAsync()
	{
		Connection.BeginTransaction();
		await _ExecuteAsync("db.t.insertOne({ _id: 1 }); db.getMongo().startSession().commitTransaction()");
		Assert.That(Connection.Transaction, Is.Null);
		Assert.That(await _CountAsync("t"), Is.EqualTo(1));
	}


	/// <summary>Tests that commands with <see cref="MongoDbCommand.NoTransaction"/> run outside the open transaction, which stays
	/// open.</summary>
	[Test]
	public async Task NoTransactionAsync()
	{
		await _ExecuteAsync("db.t.insertOne({ _id: 0 })");
		Connection.BeginTransaction();
		await _ExecuteAsync("db.t.insertOne({ _id: 1 })");

		await using(MongoDbCommand cmd = Connection.CreateCommand("db.getCollectionNames()"))
		{
			cmd.NoTransaction = true;
			await cmd.ExecuteNonQueryAsync();
		}
		Assert.That(Connection.Transaction, Is.Not.Null);
		Assert.That(await _CountAsync("t"), Is.EqualTo(2));

		await using(MongoDbCommand cmd = Connection.CreateCommand("db.t.countDocuments({})"))
		{
			cmd.NoTransaction = true;
			Assert.That(Convert.ToInt64(await cmd.ExecuteScalarAsync()), Is.EqualTo(1));
		}

		Connection.Transaction!.Rollback();
		Assert.That(await _CountAsync("t"), Is.EqualTo(1));
	}


	/// <summary>Tests the other session and client methods and their errors.</summary>
	[Test]
	public async Task SessionMethodsAsync()
	{
		BsonDocument id = (await _QueryAsync("db.getMongo().startSession().getSessionId()"))[0];
		Assert.That(id["id"].AsBsonBinaryData.SubType, Is.EqualTo(BsonBinarySubType.UuidStandard));
		Assert.That((await _QueryAsync("db.getMongo().startSession()"))[0], Is.EqualTo(id));

		Assert.That((await _QueryAsync("db.getMongo().getDBNames()")).Select(m => m["value"].AsString), Does.Contain("admin"));
		Assert.That((await _QueryAsync("db.getMongo().getDB('x').getName()"))[0]["value"].AsString, Is.EqualTo("x"));
		Assert.That((await _QueryAsync("db.getMongo().startSession().getDatabase('y').getName()"))[0]["value"].AsString, Is.EqualTo("y"));

		Assert.That(async () => await _ExecuteAsync("db.getMongo().startSession().commitTransaction()"),
					Throws.TypeOf<MongoDbException>().With.Message.Contains("no transaction"));
		Assert.That(async () => await _ExecuteAsync("db.getMongo().startSession({ causalConsistency: false })"),
					Throws.TypeOf<MongoDbException>().With.Message.Contains("causalConsistency"));
		Assert.That(async () => await _ExecuteAsync("db.getMongo().startSession().withTransaction()"),
					Throws.TypeOf<MongoDbException>().With.Message.Contains("JavaScript"));
		Assert.That(async () => await _ExecuteAsync("db.getMongo().startSession().startTransaction({ readPreference: 'secondary' })"),
					Throws.TypeOf<MongoDbException>().With.Message.Contains("primary"));
		Assert.That(Connection.Transaction, Is.Null);

		await _ExecuteAsync("db.getMongo().startSession().startTransaction()");
		Assert.That(async () => await _ExecuteAsync("db.getMongo().startSession().startTransaction()"),
					Throws.TypeOf<MongoDbException>().With.Message.Contains("already in progress"));
		await _ExecuteAsync("db.getMongo().startSession().endSession()");
		Assert.That(Connection.Transaction, Is.Null);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: operations                                                                                         //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests currentOp and killOp.</summary>
	[Test]
	public async Task CurrentOpKillOpAsync()
	{
		await _ExecuteAsync("db.t.insertOne({ _id: 1 })");

		await using MongoDbConnection other = await _OpenSecondAsync();
		await using MongoDbCommand victim = other.CreateCommand("db.t.find({ $where: 'sleep(10000) || true' }, {}, { comment: 'victim' })");
		Task<int> running = victim.ExecuteNonQueryAsync();

		BsonValue? opid = null;
		for(int i = 0; (i < 50) && (opid == null); i++)
		{
			await Task.Delay(100);
			List<BsonDocument> ops = await _QueryAsync("db.currentOp({ 'command.comment': 'victim' }).inprog");
			if(ops.Count > 0) { opid = ops[0]["opid"]; }
		}
		Assert.That(opid, Is.Not.Null);

		List<BsonDocument> r = await _QueryAsync("db.killOp(@op)", ("op", opid));
		Assert.That(r[0]["ok"].ToInt32(), Is.EqualTo(1));

		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await running);
		Assert.That(ex!.ServerCode, Is.EqualTo(11601));

		BsonDocument all = (await _QueryAsync("db.currentOp(true)"))[0];
		Assert.That(all["inprog"].AsBsonArray.Count, Is.GreaterThan(0));
		Assert.That((await _QueryAsync("db.currentOp({ $ownOps: true })"))[0]["ok"].ToInt32(), Is.EqualTo(1));
	}


	/// <summary>Tests that a timeout also ends the operation on the server (well before the five seconds it would take).</summary>
	[Test]
	public async Task TimeoutEndsServerOperationAsync()
	{
		await _ExecuteAsync("db.t.insertOne({ _id: 1 })");
		await using(MongoDbCommand cmd = Connection.CreateCommand("db.t.find({ $where: 'sleep(5000) || true' }, {}, { comment: 'timeout' })"))
		{
			cmd.CommandTimeout = 1;
			MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await cmd.ExecuteNonQueryAsync());
			Assert.That(ex!.IsTimeout, Is.True);
		}
		Assert.That(await _EndedAsync("timeout"), Is.True);
		Assert.That(await _CountAsync("t"), Is.EqualTo(1));
	}


	/// <summary>Tests that canceling also ends the operation on the server.</summary>
	[Test]
	public async Task CancelEndsServerOperationAsync()
	{
		await _ExecuteAsync("db.t.insertOne({ _id: 1 })");
		using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(700));
		await using(MongoDbCommand cmd = Connection.CreateCommand("db.t.find({ $where: 'sleep(5000) || true' }, {}, { comment: 'cancel' })"))
		{
			Assert.That(async () => await cmd.ExecuteNonQueryAsync(cts.Token), Throws.InstanceOf<OperationCanceledException>());
		}
		Assert.That(await _EndedAsync("cancel"), Is.True);
	}
}
