namespace Robbiblubber.Data.MongoDb.UnitTests;

using MongoDB.Bson;



/// <summary>This class tests <c>explain()</c> and <c>bulkWrite()</c>.</summary>
[TestFixture]
[NonParallelizable]
public class ExplainBulkTests: _ServerTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// setup methods                                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates the test data.</summary>
	/// <returns>Returns a task.</returns>
	[SetUp]
	public async Task CreateDataAsync()
	{
		await _ExecuteAsync("db.people.drop()");
		await _ExecuteAsync("db.people.insertMany([{ _id: 1, name: 'Anna', age: 31 }, { _id: 2, name: 'Bert', age: 25 }, { _id: 3, name: 'Clara', age: 42 }])");
		await _ExecuteAsync("db.people.createIndex({ age: 1 })");
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: explain                                                                                            //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests explain on find cursors.</summary>
	[Test]
	public async Task ExplainFindAsync()
	{
		BsonDocument e = (await _QueryAsync("db.people.find({ age: { $gt: 30 } }).sort({ age: 1 }).limit(5).explain()"))[0];
		Assert.That(e.Contains("queryPlanner"), Is.True);
		Assert.That(e.Contains("executionStats"), Is.False);
		Assert.That(e["queryPlanner"]["namespace"].AsString, Is.EqualTo(DatabaseName + ".people"));
		Assert.That(e["queryPlanner"].ToJson(), Does.Contain("age_1"));

		e = (await _QueryAsync("db.people.find({ age: { $gt: 30 } }).explain('executionStats')"))[0];
		Assert.That(e["executionStats"]["nReturned"].ToInt32(), Is.EqualTo(2));

		e = (await _QueryAsync("db.people.explain('executionStats').find({ age: { $gt: 30 } }).hint({ _id: 1 })"))[0];
		Assert.That(e["executionStats"]["totalDocsExamined"].ToInt32(), Is.EqualTo(3));

		e = (await _QueryAsync("db.people.explain(true).find()"))[0];
		Assert.That(e["executionStats"].AsBsonDocument.Contains("allPlansExecution"), Is.True);

		Assert.That(async () => await _ExecuteAsync("db.people.find().explain('much')"), Throws.TypeOf<MongoDbException>().With.Message.Contains("verbosity"));
	}


	/// <summary>Tests explain on aggregations, counts and distinct.</summary>
	[Test]
	public async Task ExplainReadAsync()
	{
		BsonDocument e = (await _QueryAsync("db.people.aggregate([{ $match: { age: { $gt: 30 } } }, { $group: { _id: null, n: { $sum: 1 } } }]).explain()"))[0];
		Assert.That(e.ToJson(), Does.Contain("$group"));

		e = (await _QueryAsync("db.people.aggregate([{ $match: { age: 25 } }], { explain: true })"))[0];
		Assert.That(e.Contains("queryPlanner") || e.Contains("stages"), Is.True);

		e = (await _QueryAsync("db.people.explain().count({ age: 25 })"))[0];
		Assert.That(e["queryPlanner"].ToJson(), Does.Contain("COUNT"));

		e = (await _QueryAsync("db.people.explain().distinct('name', { age: { $gt: 0 } })"))[0];
		Assert.That(e.Contains("queryPlanner"), Is.True);
	}


	/// <summary>Tests explain on writes: the plan is returned and nothing is changed.</summary>
	[Test]
	public async Task ExplainWriteAsync()
	{
		BsonDocument e = (await _QueryAsync("db.people.explain('executionStats').deleteMany({ age: { $gt: 0 } })"))[0];
		Assert.That(e["executionStats"]["totalDocsExamined"].ToInt32(), Is.EqualTo(3));

		e = (await _QueryAsync("db.people.explain().updateOne({ _id: 1 }, { $set: { x: 1 } }, { upsert: true })"))[0];
		Assert.That(e["queryPlanner"].ToJson(), Does.Contain("UPDATE"));

		e = (await _QueryAsync("db.people.explain().findOneAndUpdate({ _id: 1 }, { $inc: { age: 1 } }, { returnNewDocument: true, sort: { age: 1 } })"))[0];
		Assert.That(e.Contains("queryPlanner"), Is.True);

		e = (await _QueryAsync("db.people.explain().remove({ _id: 2 }, true)"))[0];
		Assert.That(e.Contains("queryPlanner"), Is.True);

		Assert.That((await _QueryAsync("db.people.countDocuments()"))[0]["value"].ToInt64(), Is.EqualTo(3));
		Assert.That((await _QueryAsync("db.people.findOne({ _id: 1 })"))[0].Contains("x"), Is.False);

		Assert.That((await _QueryAsync("db.people.explain('executionStats').getVerbosity()"))[0]["value"].AsString, Is.EqualTo("executionStats"));
		Assert.That(async () => await _ExecuteAsync("db.people.explain().updateOne({ _id: 1 }, { x: 1 })"),
					Throws.TypeOf<MongoDbException>().With.Message.Contains("update operators"));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: bulkWrite                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests a bulk write with all operations.</summary>
	[Test]
	public async Task BulkWriteAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand(
			"db.people.bulkWrite([" +
			"  { insertOne: { document: { _id: 4, name: 'Dora', age: 25 } } }," +
			"  { insertOne: { document: { name: 'Emil' } } }," +
			"  { updateOne: { filter: { _id: 1 }, update: { $inc: { age: 1 } } } }," +
			"  { updateMany: { filter: { age: 25 }, update: { $set: { young: true } } } }," +
			"  { replaceOne: { filter: { _id: 9 }, replacement: { name: 'Ida' }, upsert: true } }," +
			"  { deleteOne: { filter: { _id: 3 } } }," +
			"  { deleteMany: { filter: { name: 'nobody' } } }" +
			"], { ordered: true })");
		await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
		Assert.That(await r.ReadAsync(), Is.True);
		BsonDocument d = r.GetDocument();
		await r.CloseAsync();

		Assert.That(d["insertedCount"].ToInt64(), Is.EqualTo(2));
		Assert.That(d["insertedIds"]["0"].AsInt32, Is.EqualTo(4));
		Assert.That(d["insertedIds"]["1"].IsObjectId, Is.True);
		Assert.That(d["matchedCount"].ToInt64(), Is.EqualTo(3));
		Assert.That(d["modifiedCount"].ToInt64(), Is.EqualTo(3));
		Assert.That(d["deletedCount"].ToInt64(), Is.EqualTo(1));
		Assert.That(d["upsertedCount"].ToInt32(), Is.EqualTo(1));
		Assert.That(d["upsertedIds"]["4"].AsInt32, Is.EqualTo(9));
		Assert.That(r.RecordsAffected, Is.EqualTo(7));

		Assert.That((await _QueryAsync("db.people.countDocuments({ young: true })"))[0]["value"].ToInt64(), Is.EqualTo(2));
		Assert.That((await _QueryAsync("db.people.countDocuments()"))[0]["value"].ToInt64(), Is.EqualTo(5));
	}


	/// <summary>Tests the errors of an unordered bulk write: the other operations are executed, the details list the failed
	/// operations.</summary>
	[Test]
	public async Task BulkWriteErrorsAsync()
	{
		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync(
			"db.people.bulkWrite([{ insertOne: { document: { _id: 1 } } }, { insertOne: { document: { _id: 5 } } }, { insertOne: { document: { _id: 2 } } }], " +
			"{ ordered: false })"));
		Assert.That(ex!.ServerCode, Is.EqualTo(11000));
		Assert.That(ex.Message, Does.Contain("2 write errors"));
		Assert.That(ex.Details!["writeErrors"].AsBsonArray.Select(m => m["index"].AsInt32), Is.EqualTo(new[] { 0, 2 }));
		Assert.That(ex.Details["insertedCount"].ToInt64(), Is.EqualTo(1));
		Assert.That((await _QueryAsync("db.people.countDocuments({ _id: 5 })"))[0]["value"].ToInt64(), Is.EqualTo(1));

		Assert.That(async () => await _ExecuteAsync("db.people.bulkWrite([{ upsertOne: {} }])"),
					Throws.TypeOf<MongoDbException>().With.Message.Contains("Operation 0: Unknown operation 'upsertOne'"));
		Assert.That(async () => await _ExecuteAsync("db.people.bulkWrite([{ updateOne: { filter: {}, update: { a: 1 } } }])"),
					Throws.TypeOf<MongoDbException>().With.Message.Contains("update operators"));
		Assert.That(async () => await _ExecuteAsync("db.people.bulkWrite([{ deleteOne: { filter: {}, upsert: true } }])"),
					Throws.TypeOf<MongoDbException>().With.Message.Contains("Unknown field 'upsert'"));
		Assert.That(async () => await _ExecuteAsync("db.people.bulkWrite([])"), Throws.TypeOf<MongoDbException>().With.Message.Contains("No operations"));
	}


	/// <summary>Tests that a bulk write runs in a transaction.</summary>
	[Test]
	public async Task BulkWriteTransactionAsync()
	{
		await using(MongoDbTransaction tx = Connection.BeginTransaction())
		{
			await _ExecuteAsync("db.people.bulkWrite([{ deleteMany: { filter: {} } }, { insertOne: { document: { _id: 7 } } }])");
			Assert.That((await _QueryAsync("db.people.countDocuments()"))[0]["value"].ToInt64(), Is.EqualTo(1));
			await tx.RollbackAsync();
		}
		Assert.That((await _QueryAsync("db.people.countDocuments()"))[0]["value"].ToInt64(), Is.EqualTo(3));
	}
}
