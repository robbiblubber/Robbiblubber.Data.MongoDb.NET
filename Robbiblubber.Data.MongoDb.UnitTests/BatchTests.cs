namespace Robbiblubber.Data.MongoDb.UnitTests;

using System.Data.Common;

using MongoDB.Bson;



/// <summary>This class tests batches.</summary>
[TestFixture]
[NonParallelizable]
public class BatchTests: _ServerTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Counts the documents of the test collection.</summary>
	/// <returns>Returns the number of documents.</returns>
	private async Task<long> _CountAsync()
	{
		return (await _QueryAsync("db.b.countDocuments()"))[0]["value"].ToInt64();
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// setup methods                                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates the test collection.</summary>
	/// <returns>Returns a task.</returns>
	[SetUp]
	public async Task CreateDataAsync()
	{
		await _ExecuteAsync("db.b.drop(); db.createCollection('b')");
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests a batch with parameters, results of several commands and affected documents per command.</summary>
	[Test]
	public async Task BatchAsync()
	{
		Assert.That(Connection.CanCreateBatch, Is.True);
		await using MongoDbBatch batch = Connection.CreateBatch();
		MongoDbBatchCommand insert = batch.BatchCommands.Add("db.b.insertMany(@docs)");
		insert.Parameters.AddWithValue("docs", new BsonArray { new BsonDocument("_id", 1), new BsonDocument("_id", 2), new BsonDocument("_id", 3) });
		MongoDbBatchCommand update = batch.BatchCommands.Add("db.b.updateMany({ _id: { $gt: @min } }, { $set: { big: true } })");
		update.Parameters.AddWithValue("min", 1);
		MongoDbBatchCommand query = batch.BatchCommands.Add("db.b.find({ big: true }).sort({ _id: 1 })");

		await using(MongoDbDataReader r = await batch.ExecuteReaderAsync())
		{
			List<string> sets = new();
			do
			{
				List<string> rows = new();
				while(await r.ReadAsync()) { rows.Add(r.GetDocument().ToJson()); }
				sets.Add(string.Join(";", rows));
			}
			while(await r.NextResultAsync());

			Assert.That(sets.Count, Is.EqualTo(3));
			Assert.That(sets[2], Is.EqualTo("{ \"_id\" : 2, \"big\" : true };{ \"_id\" : 3, \"big\" : true }"));
			await r.CloseAsync();
			Assert.That(r.RecordsAffected, Is.EqualTo(5));
		}
		Assert.That(insert.RecordsAffected, Is.EqualTo(3));
		Assert.That(update.RecordsAffected, Is.EqualTo(2));
		Assert.That(query.RecordsAffected, Is.EqualTo(-1));

		batch.BatchCommands.Clear();
		batch.BatchCommands.Add("db.b.countDocuments()");
		Assert.That(await batch.ExecuteScalarAsync(), Is.EqualTo(3L));
		Assert.That(batch.ExecuteNonQuery(), Is.EqualTo(-1));
	}


	/// <summary>Tests that a syntax error in any command executes nothing and names the command.</summary>
	[Test]
	public async Task SyntaxErrorAsync()
	{
		await using MongoDbBatch batch = Connection.CreateBatch();
		batch.BatchCommands.Add("db.b.insertOne({ _id: 1 })");
		MongoDbBatchCommand bad = batch.BatchCommands.Add("db.b.insertOne({ _id: 2 )");

		DbException? ex = await Assert.ThrowsAsync<MongoDbSyntaxException>(async () => await batch.ExecuteNonQueryAsync());
		Assert.That(ex!.BatchCommand, Is.SameAs(bad));
		Assert.That(await _CountAsync(), Is.EqualTo(0));
		Assert.That(() => batch.Prepare(), Throws.TypeOf<MongoDbSyntaxException>());
	}


	/// <summary>Tests that a server error names the command; earlier commands are executed, and a transaction undoes them.</summary>
	[Test]
	public async Task ServerErrorAsync()
	{
		await using MongoDbBatch batch = Connection.CreateBatch();
		batch.BatchCommands.Add("db.b.insertOne({ _id: 1 })");
		MongoDbBatchCommand dup = batch.BatchCommands.Add("db.b.insertOne({ _id: 1 })");
		batch.BatchCommands.Add("db.b.insertOne({ _id: 3 })");

		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await batch.ExecuteNonQueryAsync());
		Assert.That(ex!.ServerCode, Is.EqualTo(11000));
		Assert.That(ex.BatchCommand, Is.SameAs(dup));
		Assert.That(await _CountAsync(), Is.EqualTo(1));

		await _ExecuteAsync("db.b.deleteMany({})");
		batch.Transaction = Connection.BeginTransaction();
		Assert.That(async () => await batch.ExecuteNonQueryAsync(), Throws.TypeOf<MongoDbException>());
		await batch.Transaction.RollbackAsync();
		Assert.That(await _CountAsync(), Is.EqualTo(0));
	}


	/// <summary>Tests a failing query in the reader names its command.</summary>
	[Test]
	public async Task QueryErrorAsync()
	{
		await using MongoDbBatch batch = Connection.CreateBatch();
		batch.BatchCommands.Add("db.b.find()");
		MongoDbBatchCommand bad = batch.BatchCommands.Add("db.b.find({ $foo: 1 })");
		await using MongoDbDataReader r = await batch.ExecuteReaderAsync();
		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await r.NextResultAsync());
		Assert.That(ex!.BatchCommand, Is.SameAs(bad));
	}


	/// <summary>Tests batches of the factory and the data source.</summary>
	[Test]
	public async Task FactoryAndDataSourceAsync()
	{
		Assert.That(MongoDbFactory.Instance.CanCreateBatch, Is.True);
		Assert.That(MongoDbFactory.Instance.CreateBatch(), Is.TypeOf<MongoDbBatch>());
		Assert.That(MongoDbFactory.Instance.CreateBatchCommand(), Is.TypeOf<MongoDbBatchCommand>());

		await using MongoDbDataSource ds = new(ConnectionString!);
		await using MongoDbBatch batch = ds.CreateBatch();
		batch.BatchCommands.Add("db.getSiblingDB('" + DatabaseName + "').b.insertOne({ _id: 9 })");
		Assert.That(await batch.ExecuteNonQueryAsync(), Is.EqualTo(1));
		Assert.That(batch.Connection!.State, Is.EqualTo(System.Data.ConnectionState.Closed));
		Assert.That(await _CountAsync(), Is.EqualTo(1));

		DbBatch generic = Connection.CreateBatch();
		DbBatchCommand c = generic.CreateBatchCommand();
		c.CommandText = "db.b.countDocuments()";
		generic.BatchCommands.Add(c);
		Assert.That(await generic.ExecuteScalarAsync(), Is.EqualTo(1L));
		await generic.DisposeAsync();
	}
}
