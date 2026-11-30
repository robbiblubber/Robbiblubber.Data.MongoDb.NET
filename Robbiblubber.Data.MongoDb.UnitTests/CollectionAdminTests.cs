namespace Robbiblubber.Data.MongoDb.UnitTests;

using MongoDB.Bson;



/// <summary>This class tests indexes, collection options, validation, statistics and collection commands.</summary>
[TestFixture]
[NonParallelizable]
public class CollectionAdminTests: _ServerTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// setup methods                                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates the test data.</summary>
	/// <returns>Returns a task.</returns>
	[SetUp]
	public async Task CreateDataAsync()
	{
		await _ExecuteAsync("db.items.drop()");
		await _ExecuteAsync("db.items.insertMany([{ _id: 1, sku: 'a', qty: 5, tags: ['x'] }, { _id: 2, sku: 'b', qty: 0 }, { _id: 3, sku: 'c', qty: 12 }])");
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: indexes                                                                                            //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests creating, listing and dropping indexes.</summary>
	[Test]
	public async Task IndexesAsync()
	{
		List<BsonDocument> r = await _QueryAsync("db.items.createIndex({ sku: 1, qty: -1 })");
		Assert.That(r[0]["value"].AsString, Is.EqualTo("sku_1_qty_-1"));

		r = await _QueryAsync("db.items.createIndex({ sku: 1 }, { name: 'sku_unique', unique: true, partialFilterExpression: { qty: { $gt: 0 } } })");
		Assert.That(r[0]["value"].AsString, Is.EqualTo("sku_unique"));

		r = await _QueryAsync("db.items.createIndexes([{ tags: 1 }, { '$**': 1 }])");
		Assert.That(r.Select(m => m["value"].AsString), Is.EqualTo(new[] { "tags_1", "$**_1" }));

		List<BsonDocument> list = await _QueryAsync("db.items.getIndexes()");
		Assert.That(list.Select(m => m["name"].AsString), Is.EquivalentTo(new[] { "_id_", "sku_1_qty_-1", "sku_unique", "tags_1", "$**_1" }));
		BsonDocument unique = list.Single(m => m["name"] == "sku_unique");
		Assert.That(unique["unique"].AsBoolean, Is.True);
		Assert.That(unique["partialFilterExpression"].AsBsonDocument, Is.EqualTo(BsonDocument.Parse("{ qty: { $gt: 0 } }")));

		Assert.That((await _QueryAsync("db.items.getIndexKeys()")).Count, Is.EqualTo(5));

		r = await _QueryAsync("db.items.dropIndex({ sku: 1, qty: -1 })");
		Assert.That(r[0]["nIndexesWas"].ToInt32(), Is.EqualTo(5));
		await _ExecuteAsync("db.items.dropIndex('tags_1')");
		Assert.That((await _QueryAsync("db.items.getIndexes()")).Count, Is.EqualTo(3));

		await _ExecuteAsync("db.items.dropIndexes()");
		Assert.That((await _QueryAsync("db.items.getIndexes()")).Select(m => m["name"].AsString), Is.EqualTo(new[] { "_id_" }));
	}


	/// <summary>Tests that a unique index is enforced and its error is reported.</summary>
	[Test]
	public async Task UniqueIndexAsync()
	{
		await _ExecuteAsync("db.items.createIndex({ sku: 1 }, { unique: true })");
		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.items.insertOne({ sku: 'a' })"));
		Assert.That(ex!.ServerCode, Is.EqualTo(11000));
	}


	/// <summary>Tests hiding and unhiding indexes.</summary>
	[Test]
	public async Task HideIndexAsync()
	{
		await _ExecuteAsync("db.items.createIndex({ qty: 1 })");
		List<BsonDocument> r = await _QueryAsync("db.items.hideIndex('qty_1')");
		Assert.That(r[0]["hidden_new"].AsBoolean, Is.True);
		Assert.That(r[0].Contains("$clusterTime"), Is.False);
		Assert.That((await _QueryAsync("db.items.getIndexes()")).Single(m => m["name"] == "qty_1")["hidden"].AsBoolean, Is.True);

		await _ExecuteAsync("db.items.unhideIndex({ qty: 1 })");
		Assert.That((await _QueryAsync("db.items.getIndexes()")).Single(m => m["name"] == "qty_1").Contains("hidden"), Is.False);
	}


	/// <summary>Tests argument errors of index methods.</summary>
	[Test]
	public void IndexErrors()
	{
		Assert.That(async () => await _ExecuteAsync("db.items.createIndex({})"), Throws.TypeOf<MongoDbException>().With.Message.Contains("non-empty document"));
		Assert.That(async () => await _ExecuteAsync("db.items.dropIndex('*')"), Throws.TypeOf<MongoDbException>().With.Message.Contains("dropIndexes()"));
		Assert.That(async () => await _ExecuteAsync("db.items.dropIndex('nope')"), Throws.TypeOf<MongoDbException>().With.Property("ServerCode").EqualTo(27));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: collections                                                                                        //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests a collection with a validator: invalid documents are rejected with details, collMod changes the
	/// validator.</summary>
	[Test]
	public async Task ValidatorAsync()
	{
		await _ExecuteAsync("db.valid.drop()");
		await _ExecuteAsync("db.createCollection('valid', { validator: { $jsonSchema: { bsonType: 'object', required: ['name'], " +
							"properties: { name: { bsonType: 'string' }, age: { bsonType: 'int', minimum: 0 } } } } })");

		Assert.That(await _ExecuteAsync("db.valid.insertOne({ name: 'ok', age: 3 })"), Is.EqualTo(1));
		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.valid.insertOne({ age: -1 })"));
		Assert.That(ex!.ServerCode, Is.EqualTo(121));
		Assert.That(ex.Details, Is.Not.Null);
		Assert.That(ex.Details!.Contains("details"), Is.True);

		List<BsonDocument> info = await _QueryAsync("db.getCollectionInfos({ name: 'valid' })");
		Assert.That(info[0]["options"]["validator"].AsBsonDocument.Contains("$jsonSchema"), Is.True);

		await _ExecuteAsync("db.valid.runCommand('collMod', { validator: {}, validationLevel: 'off' })");
		Assert.That(await _ExecuteAsync("db.valid.insertOne({ age: -1 })"), Is.EqualTo(1));
		await _ExecuteAsync("db.valid.drop()");
	}


	/// <summary>Tests capped and time series collections and views.</summary>
	[Test]
	public async Task CollectionTypesAsync()
	{
		await _ExecuteAsync("db.capped.drop(); db.series.drop(); db.cheap.drop()");
		await _ExecuteAsync("db.createCollection('capped', { capped: true, size: 4096, max: 2 })");
		await _ExecuteAsync("db.capped.insertMany([{ n: 1 }, { n: 2 }, { n: 3 }])");
		Assert.That((await _QueryAsync("db.capped.isCapped()"))[0]["value"].AsBoolean, Is.True);
		Assert.That((await _QueryAsync("db.items.isCapped()"))[0]["value"].AsBoolean, Is.False);
		Assert.That((await _QueryAsync("db.capped.find({}, { _id: 0 })")).Select(m => m["n"].AsInt32), Is.EqualTo(new[] { 2, 3 }));

		await _ExecuteAsync("db.createCollection('series', { timeseries: { timeField: 'ts', metaField: 'sensor', granularity: 'minutes' } })");
		await _ExecuteAsync("db.series.insertOne({ ts: ISODate('2026-01-01T10:00:00Z'), sensor: 's1', v: 1.5 })");
		List<BsonDocument> info = await _QueryAsync("db.getCollectionInfos({ name: 'series' })");
		Assert.That(info[0]["type"].AsString, Is.EqualTo("timeseries"));

		await _ExecuteAsync("db.createView('cheap', 'items', [{ $match: { qty: { $lt: 10 } } }, { $project: { sku: 1 } }])");
		Assert.That((await _QueryAsync("db.cheap.find().sort({ _id: 1 })")).Select(m => m["sku"].AsString), Is.EqualTo(new[] { "a", "b" }));

		await _ExecuteAsync("db.capped.drop(); db.series.drop(); db.cheap.drop()");
	}


	/// <summary>Tests statistics, validate and exists.</summary>
	[Test]
	public async Task StatsAsync()
	{
		BsonDocument s = (await _QueryAsync("db.items.stats()"))[0];
		Assert.That(s["ns"].AsString, Is.EqualTo(DatabaseName + ".items"));
		Assert.That(s["count"].ToInt64(), Is.EqualTo(3));
		Assert.That(s.Contains("wiredTiger"), Is.False);
		Assert.That((await _QueryAsync("db.items.stats({ indexDetails: true })"))[0].Contains("wiredTiger"), Is.True);
		Assert.That((await _QueryAsync("db.items.stats(1024)"))[0]["scaleFactor"].ToInt32(), Is.EqualTo(1024));

		Assert.That((await _QueryAsync("db.items.dataSize()"))[0]["value"].ToInt64(), Is.GreaterThan(0));
		Assert.That((await _QueryAsync("db.items.totalIndexSize()"))[0]["value"].ToInt64(), Is.GreaterThan(0));

		BsonDocument v = (await _QueryAsync("db.items.validate({ full: true })"))[0];
		Assert.That(v["valid"].AsBoolean, Is.True);
		Assert.That(v["nrecords"].ToInt64(), Is.EqualTo(3));

		Assert.That((await _QueryAsync("db.items.exists()"))[0]["name"].AsString, Is.EqualTo("items"));
		Assert.That((await _QueryAsync("db.nothing.exists()"))[0]["value"].IsBsonNull, Is.True);
		Assert.That((await _QueryAsync("db.items.getDB()"))[0]["value"].AsString, Is.EqualTo(DatabaseName));
		Assert.That(async () => await _ExecuteAsync("db.items.stats({ scaling: 1 })"), Throws.TypeOf<MongoDbException>().With.Message.Contains("scaling"));
	}
}
