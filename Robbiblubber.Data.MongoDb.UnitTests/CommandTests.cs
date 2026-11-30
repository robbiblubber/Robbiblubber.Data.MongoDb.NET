namespace Robbiblubber.Data.MongoDb.UnitTests;

using System.Data;

using MongoDB.Bson;



/// <summary>This class tests commands against a server: CRUD, find chains, counting, aggregation, shell commands.</summary>
[TestFixture]
[NonParallelizable]
public class CommandTests: _ServerTests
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
		await _ExecuteAsync("db.people.insertMany([" +
							"{ _id: 1, name: 'Anna', age: 31, city: 'Wien', tags: ['a', 'b'] }," +
							"{ _id: 2, name: 'Bert', age: 25, city: 'Graz' }," +
							"{ _id: 3, name: 'Clara', age: 42, city: 'Wien', address: { street: 'Ring', no: 1 } }," +
							"{ _id: 4, name: 'Dora', age: 25, city: 'Linz' }])");
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: CRUD                                                                                               //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests inserts and their results.</summary>
	[Test]
	public async Task InsertAsync()
	{
		List<BsonDocument> r = await _QueryAsync("db.people.insertOne({ name: 'Emil', born: ISODate('1990-05-01') })");
		Assert.That(r[0]["acknowledged"].AsBoolean, Is.True);
		Assert.That(r[0]["insertedId"].IsObjectId, Is.True);

		await using MongoDbCommand cmd = Connection.CreateCommand("db.people.insertMany([{ _id: 10 }, { _id: 11 }])");
		Assert.That(await cmd.ExecuteNonQueryAsync(), Is.EqualTo(2));

		BsonDocument emil = (await _QueryAsync("db.people.findOne({ name: 'Emil' })"))[0];
		Assert.That(emil["born"].ToUniversalTime(), Is.EqualTo(new DateTime(1990, 5, 1, 0, 0, 0, DateTimeKind.Utc)));
	}


	/// <summary>Tests updates: affected rows count the matched documents.</summary>
	[Test]
	public async Task UpdateAsync()
	{
		Assert.That(await _ExecuteAsync("db.people.updateMany({ city: 'Wien' }, { $inc: { age: 1 } })"), Is.EqualTo(2));
		Assert.That(await _ExecuteAsync("db.people.updateOne({ _id: 2 }, { $set: { age: 25 } })"), Is.EqualTo(1));

		List<BsonDocument> r = await _QueryAsync("db.people.updateOne({ _id: 99 }, { $set: { name: 'X' } }, { upsert: true })");
		Assert.That(r[0]["insertedId"], Is.EqualTo(new BsonInt32(99)));
		Assert.That(r[0]["upsertedCount"].AsInt32, Is.EqualTo(1));

		r = await _QueryAsync("db.people.updateOne({ _id: 1 }, [{ $set: { full: { $concat: ['$name', ' (', '$city', ')'] } } }])");
		Assert.That(r[0]["modifiedCount"].AsInt64, Is.EqualTo(1));
		Assert.That((await _QueryAsync("db.people.findOne({ _id: 1 })"))[0]["full"].AsString, Is.EqualTo("Anna (Wien)"));

		Assert.That(async () => await _ExecuteAsync("db.people.updateOne({ _id: 1 }, { name: 'x' })"),
					Throws.TypeOf<MongoDbException>().With.Message.Contains("update operators"));
	}


	/// <summary>Tests array filters in update options (they were lost in the old provider).</summary>
	[Test]
	public async Task ArrayFiltersAsync()
	{
		await _ExecuteAsync("db.people.updateOne({ _id: 1 }, { $set: { 'tags.$[t]': 'z' } }, { arrayFilters: [{ t: 'b' }] })");
		BsonDocument d = (await _QueryAsync("db.people.findOne({ _id: 1 })"))[0];
		Assert.That(d["tags"].AsBsonArray.Select(m => m.AsString), Is.EqualTo(new[] { "a", "z" }));
	}


	/// <summary>Tests replacements and deletes.</summary>
	[Test]
	public async Task ReplaceAndDeleteAsync()
	{
		Assert.That(await _ExecuteAsync("db.people.replaceOne({ _id: 2 }, { name: 'Bertram' })"), Is.EqualTo(1));
		Assert.That((await _QueryAsync("db.people.findOne({ _id: 2 })"))[0].ElementCount, Is.EqualTo(2));

		Assert.That(await _ExecuteAsync("db.people.deleteOne({ city: 'Wien' })"), Is.EqualTo(1));
		Assert.That(await _ExecuteAsync("db.people.deleteMany({ age: 25 })"), Is.EqualTo(1));
		Assert.That(await _ExecuteAsync("db.people.deleteMany({})"), Is.EqualTo(2));
	}


	/// <summary>Tests findOneAndUpdate and friends.</summary>
	[Test]
	public async Task FindOneAndAsync()
	{
		BsonDocument d = (await _QueryAsync("db.people.findOneAndUpdate({ _id: 2 }, { $inc: { age: 5 } }, { returnDocument: 'after', projection: { age: 1 } })"))[0];
		Assert.That(d, Is.EqualTo(BsonDocument.Parse("{ _id: 2, age: 30 }")));

		d = (await _QueryAsync("db.people.findOneAndDelete({ city: 'Wien' }, { sort: { age: -1 } })"))[0];
		Assert.That(d["name"].AsString, Is.EqualTo("Clara"));

		List<BsonDocument> r = await _QueryAsync("db.people.findOneAndReplace({ _id: 77 }, { x: 1 })");
		Assert.That(r[0]["value"].IsBsonNull, Is.True);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: queries                                                                                            //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests that sort, skip, limit and projection are applied on the server.</summary>
	[Test]
	public async Task FindChainAsync()
	{
		List<BsonDocument> r = await _QueryAsync("db.people.find({ age: { $lt: 40 } }, { name: 1, _id: 0 })\n  .sort({ age: -1, name: 1 })\n  .skip(1)\n  .limit(2)");
		Assert.That(r.Select(m => m["name"].AsString), Is.EqualTo(new[] { "Bert", "Dora" }));
		Assert.That(r[0].ElementCount, Is.EqualTo(1));

		r = await _QueryAsync("db.people.find().sort({ _id: 1 }).projection({ name: 1 }).hint({ _id: 1 }).comment('test').maxTimeMS(5000).batchSize(1)");
		Assert.That(r, Has.Count.EqualTo(4));

		r = await _QueryAsync("db.people.find({}, {}, { sort: { name: -1 }, limit: 1 })");
		Assert.That(r[0]["name"].AsString, Is.EqualTo("Dora"));
	}


	/// <summary>Tests regular expressions, dates and ObjectIds in filters.</summary>
	[Test]
	public async Task FilterLiteralsAsync()
	{
		Assert.That(await _QueryAsync("db.people.find({ name: /^[ab]/i })"), Has.Count.EqualTo(2));
		Assert.That(await _QueryAsync("db.people.find({ name: { $regex: 'a$' } })"), Has.Count.EqualTo(3));
		Assert.That(await _QueryAsync("db.people.find({ 'address.street': 'Ring' })"), Has.Count.EqualTo(1));
		Assert.That(await _QueryAsync("db.people.find({ $or: [{ age: { $gt: 40 } }, { city: 'Linz' }] })"), Has.Count.EqualTo(2));
	}


	/// <summary>Tests findOne and the result of an empty findOne.</summary>
	[Test]
	public async Task FindOneAsync()
	{
		Assert.That((await _QueryAsync("db.people.findOne({ age: 25 })"))[0]["_id"].AsInt32, Is.EqualTo(2));
		Assert.That((await _QueryAsync("db.people.findOne({ age: 99 })"))[0]["value"].IsBsonNull, Is.True);
	}


	/// <summary>Tests counting and distinct values.</summary>
	[Test]
	public async Task CountAndDistinctAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand("db.people.countDocuments({ city: 'Wien' })");
		Assert.That(await cmd.ExecuteScalarAsync(), Is.EqualTo(2L));

		cmd.CommandText = "db.people.find({ age: 25 }).count()";
		Assert.That(await cmd.ExecuteScalarAsync(), Is.EqualTo(2L));

		cmd.CommandText = "db.people.find().skip(1).limit(2).size()";
		Assert.That(await cmd.ExecuteScalarAsync(), Is.EqualTo(2L));

		cmd.CommandText = "db.people.estimatedDocumentCount()";
		Assert.That(await cmd.ExecuteScalarAsync(), Is.EqualTo(4L));

		List<BsonDocument> r = await _QueryAsync("db.people.distinct('city', { age: { $gt: 20 } })");
		Assert.That(r.Select(m => m["value"].AsString).Order(), Is.EqualTo(new[] { "Graz", "Linz", "Wien" }));
	}


	/// <summary>Tests aggregation on collections and $out.</summary>
	[Test]
	public async Task AggregateAsync()
	{
		List<BsonDocument> r = await _QueryAsync("db.people.aggregate([{ $group: { _id: '$city', n: { $sum: 1 }, avg: { $avg: '$age' } } }, { $sort: { _id: 1 } }])");
		Assert.That(r.Select(m => m["_id"].AsString), Is.EqualTo(new[] { "Graz", "Linz", "Wien" }));
		Assert.That(r[2]["n"].AsInt32, Is.EqualTo(2));

		r = await _QueryAsync("db.people.aggregate({ $match: { age: 25 } }, { $count: 'n' })");
		Assert.That(r[0]["n"].AsInt32, Is.EqualTo(2));

		r = await _QueryAsync("db.people.aggregate([{ $match: { city: 'Wien' } }, { $out: 'wien' }])");
		Assert.That(r, Is.Empty);
		Assert.That(await _QueryAsync("db.wien.find()"), Has.Count.EqualTo(2));

		r = await _QueryAsync("db.getSiblingDB('admin').aggregate([{ $currentOp: {} }, { $limit: 1 }])");
		Assert.That(r, Has.Count.EqualTo(1));
	}


	/// <summary>Tests parameters as BSON values, including documents and lists.</summary>
	[Test]
	public async Task ParametersAsync()
	{
		List<BsonDocument> r = await _QueryAsync("db.people.find({ city: @city, age: { $in: @ages } }).sort({ _id: 1 })",
												 ("city", "Wien"), ("@ages", new[] { 31, 42 }));
		Assert.That(r.Select(m => m["_id"].AsInt32), Is.EqualTo(new[] { 1, 3 }));

		r = await _QueryAsync("db.people.find(@filter)", ("filter", new Dictionary<string, object> { { "name", "Bert" } }));
		Assert.That(r, Has.Count.EqualTo(1));

		r = await _QueryAsync("db.people.find({ name: @name })", ("name", "{ $ne: 1 }"));
		Assert.That(r, Is.Empty, "A string parameter must stay a string.");

		Assert.That(async () => await _QueryAsync("db.people.find({ name: @missing })"),
					Throws.TypeOf<MongoDbException>().With.Message.Contains("@missing"));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: shell commands and databases                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests use, db and show.</summary>
	[Test]
	public async Task ShellCommandsAsync()
	{
		List<string> messages = new();
		Connection.InfoMessage += (s, e) => messages.Add(e.Message);

		List<BsonDocument> r = await _QueryAsync("show collections");
		Assert.That(r.Select(m => m["name"].AsString), Does.Contain("people"));

		r = await _QueryAsync("use admin\ndb");
		Assert.That(r[0]["value"].AsString, Is.EqualTo("admin"));
		Assert.That(Connection.Database, Is.EqualTo("admin"));
		Assert.That(messages, Does.Contain("switched to db admin"));

		r = await _QueryAsync("show dbs");
		Assert.That(r.Select(m => m["name"].AsString), Does.Contain("admin"));
	}


	/// <summary>Tests database methods.</summary>
	[Test]
	public async Task DatabaseMethodsAsync()
	{
		Assert.That((await _QueryAsync("db.getName()"))[0]["value"].AsString, Is.EqualTo(DatabaseName));
		Assert.That((await _QueryAsync("db.runCommand({ ping: 1 })"))[0]["ok"].ToDouble(), Is.EqualTo(1));
		Assert.That((await _QueryAsync("db.adminCommand('buildInfo')"))[0]["version"].AsString, Does.StartWith(Connection.ServerVersion[..1]));

		await _ExecuteAsync("db.createCollection('capped', { capped: true, size: 4096 })");
		await _ExecuteAsync("db.createView('adults', 'people', [{ $match: { age: { $gte: 30 } } }])");
		Assert.That(await _QueryAsync("db.adults.find()"), Has.Count.EqualTo(2));

		List<BsonDocument> r = await _QueryAsync("db.getCollectionNames()");
		Assert.That(r.Select(m => m["value"].AsString), Is.SupersetOf(new[] { "adults", "capped", "people" }));

		r = await _QueryAsync("db.getCollectionInfos({ name: 'capped' })");
		Assert.That(r[0]["options"]["capped"].AsBoolean, Is.True);

		Assert.That((await _QueryAsync("db.getCollection('capped').drop()"))[0]["value"].AsBoolean, Is.True);
		Assert.That((await _QueryAsync("db['dotted.name'].getFullName()"))[0]["value"].AsString, Is.EqualTo(DatabaseName + ".dotted.name"));
		Assert.That((await _QueryAsync("db.dotted.name.getName()"))[0]["value"].AsString, Is.EqualTo("dotted.name"));
	}


	/// <summary>Tests renameCollection.</summary>
	[Test]
	public async Task RenameAsync()
	{
		await _ExecuteAsync("db.people.aggregate([{ $out: 'tmp' }])");
		await _ExecuteAsync("db.tmp.renameCollection('tmp2')");
		Assert.That(await _QueryAsync("db.tmp2.find()"), Has.Count.EqualTo(4));
		await _ExecuteAsync("db.tmp2.drop()");
	}


	/// <summary>Tests several statements with several results and affected rows.</summary>
	[Test]
	public async Task MultipleStatementsAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand("db.people.updateMany({}, { $set: { x: 1 } }); use " + DatabaseName +
																  "\ndb.people.find({ _id: 1 })\ndb.people.find({ _id: 2 })");
		await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
		Assert.That(r.RecordsAffected, Is.EqualTo(4));
		Assert.That(r.GetName(0), Is.EqualTo("acknowledged"));
		Assert.That(await r.NextResultAsync(), Is.True);
		Assert.That(await r.ReadAsync(), Is.True);
		Assert.That(r["_id"], Is.EqualTo(1));
		Assert.That(r.CurrentResult!.Line, Is.EqualTo(2));
		Assert.That(await r.NextResultAsync(), Is.True);
		Assert.That(await r.ReadAsync(), Is.True);
		Assert.That(r["_id"], Is.EqualTo(2));
		Assert.That(await r.NextResultAsync(), Is.False);
	}


	/// <summary>Tests that closing a reader executes the remaining statements.</summary>
	[Test]
	public async Task CloseExecutesRemainingAsync()
	{
		await using(MongoDbCommand cmd = Connection.CreateCommand("db.people.find()\ndb.people.deleteMany({})"))
		{
			MongoDbDataReader r = await cmd.ExecuteReaderAsync();
			await r.CloseAsync();
			Assert.That(r.RecordsAffected, Is.EqualTo(4));
		}
		Assert.That(await _QueryAsync("db.people.find()"), Is.Empty);
	}


	/// <summary>Tests the errors of the server and of methods, with positions.</summary>
	[Test]
	public async Task ErrorsAsync()
	{
		MongoDbException ex = (await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.people.insertOne({ _id: 1 })")))!;
		Assert.That(ex.ServerCode, Is.EqualTo(11000));

		ex = (await Assert.ThrowsAsync<MongoDbException>(async () => await _QueryAsync("db.people.find()\n  .sortt({ a: 1 })")))!;
		Assert.That(ex.Message, Does.Contain("sortt()"));
		Assert.That(ex.Line, Is.EqualTo(2));
		Assert.That(ex.Column, Is.EqualTo(4));

		ex = (await Assert.ThrowsAsync<MongoDbException>(async () => await _QueryAsync("db.people.find({ $foo: 1 })")))!;
		Assert.That(ex.CodeName, Is.EqualTo("BadValue"));
		Assert.That(ex.Line, Is.EqualTo(1));

		ex = (await Assert.ThrowsAsync<MongoDbException>(async () => await _QueryAsync("db.people.find().limit('x')")))!;
		Assert.That(ex.Message, Does.Contain("limit(): The limit must be an integer."));

		ex = (await Assert.ThrowsAsync<MongoDbException>(async () => await _QueryAsync("db.people.find({}, {}, { sorting: 1 })")))!;
		Assert.That(ex.Message, Does.Contain("Unknown option 'sorting'"));

		await Assert.ThrowsAsync<MongoDbSyntaxException>(async () => await _QueryAsync("db.people.find({ a: }"));
		await Task.CompletedTask;
	}


	/// <summary>Tests the global helper functions.</summary>
	[Test]
	public async Task HelpersAsync()
	{
		await _ExecuteAsync("db.h.drop(); db.h.insertOne({ _id: 1, o: ObjectId('5f1d7a3e2b4c1a0012345678'), d: ISODate('2024-02-29T12:00:00+01:00'), " +
							"n: NumberLong('9007199254740993'), m: NumberDecimal('1.10'), i: NumberInt(7), u: UUID('9b9f3f1e-7a0e-4f37-9d3c-0b2cbe5a8f11'), " +
							"b: BinData(0, 'AQI='), t: Timestamp(5, 1), k: MinKey, r: RegExp('x', 'i'), nd: new Date(0), neg: -5, dbl: 2.0 })");
		BsonDocument d = (await _QueryAsync("db.h.findOne()"))[0];
		Assert.That(d["o"].AsObjectId.ToString(), Is.EqualTo("5f1d7a3e2b4c1a0012345678"));
		Assert.That(d["d"].ToUniversalTime(), Is.EqualTo(new DateTime(2024, 2, 29, 11, 0, 0, DateTimeKind.Utc)));
		Assert.That(d["n"].AsInt64, Is.EqualTo(9007199254740993));
		Assert.That(d["m"].AsDecimal128.ToString(), Is.EqualTo("1.10"));
		Assert.That(d["i"].BsonType, Is.EqualTo(BsonType.Int32));
		Assert.That(d["u"].AsBsonBinaryData.SubType, Is.EqualTo(BsonBinarySubType.UuidStandard));
		Assert.That(d["b"].AsBsonBinaryData.Bytes, Is.EqualTo(new byte[] { 1, 2 }));
		Assert.That(d["t"].AsBsonTimestamp.Timestamp, Is.EqualTo(5));
		Assert.That(d["k"].BsonType, Is.EqualTo(BsonType.MinKey));
		Assert.That(d["r"].AsBsonRegularExpression.Options, Is.EqualTo("i"));
		Assert.That(d["nd"].AsBsonDateTime.MillisecondsSinceEpoch, Is.EqualTo(0));
		Assert.That(d["neg"], Is.EqualTo(new BsonInt32(-5)));
		Assert.That(d["dbl"].BsonType, Is.EqualTo(BsonType.Double));
	}


	/// <summary>Tests that a command with an open reader cannot be executed again.</summary>
	[Test]
	public async Task OpenReaderAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand("db.people.find()");
		await using MongoDbDataReader r = await cmd.ExecuteReaderAsync(CommandBehavior.SingleRow);
		Assert.That(() => cmd.ExecuteReader(), Throws.InvalidOperationException);
		Assert.That(await r.ReadAsync(), Is.True);
		Assert.That(await r.ReadAsync(), Is.False);
	}
}
