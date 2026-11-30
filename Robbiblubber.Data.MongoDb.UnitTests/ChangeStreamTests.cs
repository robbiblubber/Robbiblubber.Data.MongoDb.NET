namespace Robbiblubber.Data.MongoDb.UnitTests;

using MongoDB.Bson;



/// <summary>This class tests change streams.</summary>
[TestFixture]
[NonParallelizable]
public class ChangeStreamTests: _ServerTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Opens a second connection on the test database.</summary>
	/// <returns>Returns the connection.</returns>
	private async Task<MongoDbConnection> _OpenSecondAsync()
	{
		MongoDbConnection rval = await MongoDbConnection.OpenAsync(ConnectionString!);
		rval.ChangeDatabase(DatabaseName);
		return rval;
	}


	/// <summary>Executes a command on a connection.</summary>
	/// <param name="cn">Connection.</param>
	/// <param name="text">Command text.</param>
	/// <returns>Returns a task.</returns>
	private static async Task _ExecuteOnAsync(MongoDbConnection cn, string text)
	{
		await using MongoDbCommand cmd = cn.CreateCommand(text);
		await cmd.ExecuteNonQueryAsync();
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// setup methods                                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates the test collection.</summary>
	/// <returns>Returns a task.</returns>
	[SetUp]
	public async Task CreateDataAsync()
	{
		await _ExecuteAsync("db.events.drop(); db.createCollection('events')");
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests a collection change stream: the reader returns immediately with fixed columns and then delivers the
	/// events.</summary>
	[Test]
	public async Task CollectionStreamAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand("db.events.watch([], { fullDocument: 'updateLookup' })");
		await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
		Assert.That(r.IsStream, Is.True);
		Assert.That(r.HasRows, Is.True);
		Assert.That(Enumerable.Range(0, r.FieldCount).Select(r.GetName),
					Is.EqualTo(new[] { "_id", "operationType", "clusterTime", "wallTime", "ns", "documentKey", "fullDocument", "updateDescription", "$more" }));

		await using(MongoDbConnection other = await _OpenSecondAsync())
		{
			await _ExecuteOnAsync(other, "db.events.insertOne({ _id: 1, v: 'a' }); db.events.updateOne({ _id: 1 }, { $set: { v: 'b' } }); db.events.deleteOne({ _id: 1 })");
		}

		using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
		Assert.That(await r.ReadAsync(cts.Token), Is.True);
		Assert.That(r["operationType"], Is.EqualTo("insert"));
		Assert.That(((BsonDocument) r["fullDocument"])["v"].AsString, Is.EqualTo("a"));
		Assert.That(((BsonDocument) r["ns"])["coll"].AsString, Is.EqualTo("events"));
		Assert.That(r["clusterTime"], Is.TypeOf<BsonTimestamp>());
		Assert.That(r["wallTime"], Is.TypeOf<DateTime>());

		Assert.That(await r.ReadAsync(cts.Token), Is.True);
		Assert.That(r["operationType"], Is.EqualTo("update"));
		Assert.That(((BsonDocument) r["updateDescription"])["updatedFields"]["v"].AsString, Is.EqualTo("b"));
		Assert.That(r.GetDocument().Contains("fullDocument"), Is.True);

		Assert.That(await r.ReadAsync(cts.Token), Is.True);
		Assert.That(r["operationType"], Is.EqualTo("delete"));
		Assert.That(r["fullDocument"], Is.EqualTo(DBNull.Value));
	}


	/// <summary>Tests a database stream with a pipeline, and canceling a waiting read.</summary>
	[Test]
	public async Task DatabaseStreamAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand("db.watch([{ $match: { operationType: 'insert', 'fullDocument.keep': true } }, " +
																  "{ $project: { operationType: 1, 'ns.coll': 1, fullDocument: 1 } }])");
		await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();

		await using(MongoDbConnection other = await _OpenSecondAsync())
		{
			await _ExecuteOnAsync(other, "db.events.insertOne({ keep: false }); db.other.insertOne({ keep: true, n: 7 })");
		}

		using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
		Assert.That(await r.ReadAsync(cts.Token), Is.True);
		Assert.That(((BsonDocument) r["ns"])["coll"].AsString, Is.EqualTo("other"));
		Assert.That(((BsonDocument) r["fullDocument"])["n"].AsInt32, Is.EqualTo(7));

		using CancellationTokenSource wait = new(TimeSpan.FromMilliseconds(1500));
		Assert.That(async () => await r.ReadAsync(wait.Token), Throws.InstanceOf<OperationCanceledException>());
	}


	/// <summary>Tests resuming a stream after an event and the document shape.</summary>
	[Test]
	public async Task ResumeAsync()
	{
		BsonDocument token;
		await using(MongoDbCommand cmd = Connection.CreateCommand("db.events.watch()"))
		{
			cmd.ResultShape = MongoDbResultShape.DOCUMENT;
			await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
			Assert.That(r.FieldCount, Is.EqualTo(1));
			await _ExecuteAsync("db.events.insertMany([{ _id: 1 }, { _id: 2 }])");

			using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
			Assert.That(await r.ReadAsync(cts.Token), Is.True);
			token = r.GetDocument()["_id"].AsBsonDocument;
		}

		await using(MongoDbCommand cmd = Connection.CreateCommand("db.events.watch([], { resumeAfter: @token })"))
		{
			cmd.Parameters.AddWithValue("token", token);
			await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
			using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
			Assert.That(await r.ReadAsync(cts.Token), Is.True);
			Assert.That(((BsonDocument) r["documentKey"])["_id"].AsInt32, Is.EqualTo(2));
		}

		Assert.That(async () => await _ExecuteAsync("db.events.watch([], { fullDocument: 'always' })"),
					Throws.TypeOf<MongoDbException>().With.Message.Contains("fullDocument must be one of"));
	}
}
