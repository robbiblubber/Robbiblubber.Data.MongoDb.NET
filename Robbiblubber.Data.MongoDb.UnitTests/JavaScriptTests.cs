namespace Robbiblubber.Data.MongoDb.UnitTests;

using MongoDB.Bson;
using MongoDB.Driver;

using Robbiblubber.Data.MongoDb.JavaScript;



/// <summary>This class tests the JavaScript language.</summary>
[TestFixture]
[NonParallelizable]
public class JavaScriptTests: _ServerTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// setup methods                                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Enables JavaScript.</summary>
	[OneTimeSetUp]
	public void EnableJavaScript()
	{
		Connection.UseJavaScript();
	}


	/// <summary>Drops the test collections.</summary>
	/// <returns>Returns a task.</returns>
	[SetUp]
	public async Task DropAsync()
	{
		IMongoDatabase db = Connection.Client.GetDatabase(DatabaseName);
		foreach(string i in new[] { "people", "t", "log" }) { await db.DropCollectionAsync(i); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Executes a command and returns the documents of all results.</summary>
	/// <param name="text">Command text.</param>
	/// <param name="language">Language, NULL for automatic selection.</param>
	/// <returns>Returns the documents of each result.</returns>
	private async Task<List<List<BsonDocument>>> _ResultsAsync(string text, string? language = MongoDbJavaScriptLanguage.NAME)
	{
		await using MongoDbCommand cmd = Connection.CreateCommand(text);
		cmd.Language = language;
		List<List<BsonDocument>> rval = new();
		await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
		do
		{
			List<BsonDocument> l = new();
			while(await r.ReadAsync()) { l.Add(r.GetDocument()); }
			rval.Add(l);
		}
		while(await r.NextResultAsync());
		return rval;
	}


	/// <summary>Inserts test people.</summary>
	/// <returns>Returns a task.</returns>
	private async Task _PeopleAsync()
	{
		await Connection.Client.GetDatabase(DatabaseName).GetCollection<BsonDocument>("people").InsertManyAsync(
		[
			new BsonDocument { { "_id", 1 }, { "name", "Ann" }, { "age", 31 } },
			new BsonDocument { { "_id", 2 }, { "name", "Bob" }, { "age", 25 } },
			new BsonDocument { { "_id", 3 }, { "name", "Cid" }, { "age", 40 } }
		]);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: language                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests that syntax errors report their position.</summary>
	[Test]
	public void SyntaxError()
	{
		MongoDbSyntaxException ex = Assert.Throws<MongoDbSyntaxException>(() => MongoDbJavaScriptLanguage.Instance.Parse("let a = 1;\nlet = = 2;"))!;
		Assert.That(ex.Line, Is.EqualTo(2));
		Assert.That(ex.Column, Is.GreaterThan(1));
	}


	/// <summary>Tests the completeness check for interactive input.</summary>
	[Test]
	public void IsComplete()
	{
		Assert.That(MongoDbJavaScriptLanguage.IsComplete("for(let i = 0; i < 3; i++) {"), Is.False);
		Assert.That(MongoDbJavaScriptLanguage.IsComplete("db.people.find({ a: 1"), Is.False);
		Assert.That(MongoDbJavaScriptLanguage.IsComplete("db.people.find({ a: 1 })"), Is.True);
		Assert.That(MongoDbJavaScriptLanguage.IsComplete("let = = 1"), Is.True);
	}


	/// <summary>Tests automatic language selection: shell commands stay shell commands, JavaScript runs as JavaScript, and the
	/// error of the language that got furthest is reported.</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task AutoModeAsync()
	{
		await _PeopleAsync();
		List<List<BsonDocument>> r = await _ResultsAsync("const min = 30;\ndb.people.find({ age: { $gt: min } }).sort({ _id: 1 })", null);
		Assert.That(r, Has.Count.EqualTo(1));
		Assert.That(r[0].Select(m => m["name"].AsString), Is.EqualTo(new[] { "Ann", "Cid" }));

		r = await _ResultsAsync("show collections", null);
		Assert.That(r[0].Select(m => m["name"].AsString), Does.Contain("people"));

		MongoDbSyntaxException ex = (await Assert.ThrowsAsync<MongoDbSyntaxException>(() => _ResultsAsync("let x = 1;\nfor(let i = 0; i < 3; i++ {}", null)))!;
		Assert.That(ex.Line, Is.EqualTo(2));

		await using MongoDbConnection plain = new(ConnectionString);
		await plain.OpenAsync();
		await using MongoDbCommand cmd = plain.CreateCommand("const a = 1;");
		await Assert.ThrowsAsync<MongoDbSyntaxException>(() => cmd.ExecuteNonQueryAsync());
	}


	/// <summary>Tests that top-level expressions produce results and assignments and declarations do not.</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task TopLevelResultsAsync()
	{
		await _PeopleAsync();
		List<List<BsonDocument>> r = await _ResultsAsync("let n = 0;\nn = 2;\nn++;\ndb.people.countDocuments();\nvoid 0;\n" +
														 "db.people.find({ _id: n });\nprint('x');\n[1, 2].map(m => m * n)");
		Assert.That(r, Has.Count.EqualTo(3));
		Assert.That(r[0][0]["value"].ToInt64(), Is.EqualTo(3));
		Assert.That(r[1].Single()["name"].AsString, Is.EqualTo("Cid"));
		Assert.That(r[2].Select(m => m["value"].AsInt32), Is.EqualTo(new[] { 3, 6 }));

		await using MongoDbCommand cmd = Connection.CreateCommand("const q = { age: { $lt: 30 } };\ndb.people.findOne(q).name");
		Assert.That(await cmd.ExecuteScalarAsync(), Is.EqualTo("Bob"));
	}


	/// <summary>Tests that results carry the statement position and text.</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task ResultPositionAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand("let a = 1;   a + 1;\n  'x' + a");
		cmd.Language = MongoDbJavaScriptLanguage.NAME;
		List<MongoDbResult> results = new();
		await foreach(MongoDbResult i in cmd._GetScript().ExecuteAsync(new MongoDbExecutionContext(cmd), CancellationToken.None)) { results.Add(i); }
		Assert.That(results.Select(m => (m.Line, m.Column, m.StatementText)), Is.EqualTo(new[] { (1, 14, "a + 1;"), (2, 3, "'x' + a") }));
	}


	/// <summary>Tests loops, functions and output().</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task LoopsAndOutputAsync()
	{
		List<List<BsonDocument>> r = await _ResultsAsync("function add(i) { return db.t.insertOne({ _id: i, sq: i * i }); }\n" +
														 "for(let i = 1; i <= 4; i++) { add(i); if(i % 2 == 0) { output(db.t.findOne({ _id: i })); } }\n" +
														 "db.t.countDocuments()");
		Assert.That(r, Has.Count.EqualTo(3));
		Assert.That(r[0].Single()["sq"].AsInt32, Is.EqualTo(4));
		Assert.That(r[1].Single()["sq"].AsInt32, Is.EqualTo(16));
		Assert.That(r[2].Single()["value"].ToInt64(), Is.EqualTo(4));
	}


	/// <summary>Tests cursor iteration.</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task CursorsAsync()
	{
		await _PeopleAsync();
		List<List<BsonDocument>> r = await _ResultsAsync(
			"let sum = 0;\ndb.people.find().forEach(p => { sum += p.age; });\nsum;\n" +
			"db.people.find().sort({ age: 1 }).map(p => p.name.toUpperCase()).toArray();\n" +
			"const names = [];\nfor(const p of db.people.find().sort({ _id: -1 })) { names.push(p.name); }\nnames.join(',');\n" +
			"const c = db.people.find().sort({ _id: 1 }).batchSize(1);\nc.next().name + '/' + c.hasNext() + '/' + c.itcount();\n" +
			"const k = db.people.find().sort({ _id: 1 });\nk.next();\nk");
		Assert.That(r, Has.Count.EqualTo(6));
		Assert.That(r[0][0]["value"].AsInt32, Is.EqualTo(96));
		Assert.That(r[1].Select(m => m["value"].AsString), Is.EqualTo(new[] { "BOB", "ANN", "CID" }));
		Assert.That(r[2][0]["value"].AsString, Is.EqualTo("Cid,Bob,Ann"));
		Assert.That(r[3][0]["value"].AsString, Is.EqualTo("Ann/true/2"));
		Assert.That(r[4][0]["name"].AsString, Is.EqualTo("Ann"));
		Assert.That(r[5].Select(m => m["name"].AsString), Is.EqualTo(new[] { "Bob", "Cid" }));
	}


	/// <summary>Tests that BSON types survive the round trip through JavaScript.</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task TypesAsync()
	{
		List<List<BsonDocument>> r = await _ResultsAsync(
			"db.t.insertOne({ _id: 1, i: 5, f: 1.5, big: 3000000000, l: NumberLong('9007199254740993'), d: NumberDecimal('1.10'), " +
			"x: Double(3), n: NumberInt(7), l2: NumberLong(5), o: ObjectId('65a1b2c3d4e5f60718293a4b'), dt: new Date(Date.UTC(2024, 0, 2)), " +
			"iso: ISODate('2024-01-02T03:04:05Z'), r: /^a.c$/i, u: UUID('0e2b4f5a-1c3d-4e5f-8a9b-0c1d2e3f4a5b'), " +
			"nil: null, skip: undefined, arr: [1, 'a', [true]], sub: { a: { b: 1 } }, fn: function(x) { return x; }, mk: MinKey });\n" +
			"const d = db.t.findOne();\n" +
			"output({ i: typeof d.i, l: d.l.toString(), lt: typeof d.l, dec: d.d.toString(), oid: d.o.toString(), str: d.o.str, " +
			"ts: d.o.getTimestamp() instanceof Date, dt: d.dt instanceof Date, year: d.dt.getUTCFullYear(), re: d.r.test('ABC'), " +
			"u: d.u.toString(), sum: d.l2 + 1, skip: ('skip' in d), json: JSON.stringify({ o: d.o, l: d.l }) });\n" +
			"d.f2 = d.f * 2; d.x2 = d.x + 1; d.arr[0] = 1;\ndb.t.replaceOne({ _id: 1 }, d);");
		Assert.That(r, Has.Count.EqualTo(3));
		BsonDocument js = r[1].Single();
		Assert.That(js["i"].AsString, Is.EqualTo("number"));
		Assert.That(js["l"].AsString, Is.EqualTo("9007199254740993"));
		Assert.That(js["lt"].AsString, Is.EqualTo("object"));
		Assert.That(js["dec"].AsString, Is.EqualTo("1.10"));
		Assert.That(js["oid"].AsString, Is.EqualTo("65a1b2c3d4e5f60718293a4b"));
		Assert.That(js["str"].AsString, Is.EqualTo("65a1b2c3d4e5f60718293a4b"));
		Assert.That(js["ts"].AsBoolean && js["dt"].AsBoolean && js["re"].AsBoolean, Is.True);
		Assert.That(js["year"].AsInt32, Is.EqualTo(2024));
		Assert.That(js["u"].AsString, Is.EqualTo("0e2b4f5a-1c3d-4e5f-8a9b-0c1d2e3f4a5b"));
		Assert.That(js["sum"].AsInt32, Is.EqualTo(6));
		Assert.That(js["skip"].AsBoolean, Is.False);
		Assert.That(js["json"].AsString, Is.EqualTo("{\"o\":{\"$oid\":\"65a1b2c3d4e5f60718293a4b\"},\"l\":{\"$numberLong\":\"9007199254740993\"}}"));

		BsonDocument doc = (await Connection.Client.GetDatabase(DatabaseName).GetCollection<BsonDocument>("t").Find(new BsonDocument()).ToListAsync()).Single();
		Assert.That(doc["i"].BsonType, Is.EqualTo(BsonType.Int32));
		Assert.That(doc["f"].BsonType, Is.EqualTo(BsonType.Double));
		Assert.That(doc["big"].BsonType, Is.EqualTo(BsonType.Double));
		Assert.That(doc["l"], Is.EqualTo(new BsonInt64(9007199254740993)));
		Assert.That(doc["d"], Is.EqualTo(new BsonDecimal128(Decimal128.Parse("1.10"))));
		Assert.That(doc["x"].BsonType, Is.EqualTo(BsonType.Double));               // read as the number 3, written back unchanged
		Assert.That(doc["n"].BsonType, Is.EqualTo(BsonType.Int32));
		Assert.That(doc["f2"], Is.EqualTo(new BsonInt32(3)));                         // new numbers follow the JavaScript rules
		Assert.That(doc["x2"], Is.EqualTo(new BsonInt32(4)));
		Assert.That(doc["o"], Is.EqualTo(new BsonObjectId(ObjectId.Parse("65a1b2c3d4e5f60718293a4b"))));
		Assert.That(doc["dt"].ToUniversalTime(), Is.EqualTo(new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc)));
		Assert.That(doc["iso"].ToUniversalTime(), Is.EqualTo(new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc)));
		Assert.That(doc["r"], Is.EqualTo(new BsonRegularExpression("^a.c$", "i")));
		Assert.That(doc["u"].AsBsonBinaryData.SubType, Is.EqualTo(BsonBinarySubType.UuidStandard));
		Assert.That(doc["nil"].IsBsonNull, Is.True);
		Assert.That(doc.Contains("skip"), Is.False);
		Assert.That(doc["arr"], Is.EqualTo(new BsonArray { 1, "a", new BsonArray { true } }));
		Assert.That(doc["sub"]["a"]["b"].AsInt32, Is.EqualTo(1));
		Assert.That(doc["fn"].AsBsonJavaScript.Code, Is.EqualTo("function(x) { return x; }"));
		Assert.That(doc["mk"], Is.EqualTo(BsonMinKey.Value));
	}


	/// <summary>Tests the BSON number functions and a data source with JavaScript.</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task NumberFunctionsAndDataSourceAsync()
	{
		await using MongoDbDataSource ds = new MongoDbDataSource(ConnectionString!).UseJavaScript();
		await using MongoDbConnection cn = await ds.OpenConnectionAsync();
		cn.ChangeDatabase(DatabaseName);
		await using MongoDbCommand cmd = cn.CreateCommand("const x = new Double(3), y = NumberInt('4');\nvoid db.log.insertOne({ x, y, s: x + y });\n" +
														  "db.log.findOne().s");
		Assert.That(await cmd.ExecuteScalarAsync(), Is.EqualTo(7));

		BsonDocument doc = (await Connection.Client.GetDatabase(DatabaseName).GetCollection<BsonDocument>("log").Find(new BsonDocument()).ToListAsync()).Single();
		Assert.That(doc["x"], Is.EqualTo(new BsonDouble(3)));
		Assert.That(doc["x"].BsonType, Is.EqualTo(BsonType.Double));
		Assert.That(doc["y"].BsonType, Is.EqualTo(BsonType.Int32));
		Assert.That(doc["s"], Is.EqualTo(new BsonInt32(7)));
	}


	/// <summary>Tests that errors point to the failing method and that unknown cursor methods fail like in the shell.</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task ErrorPositionsAsync()
	{
		MongoDbException ex = (await Assert.ThrowsAsync<MongoDbException>(() => _ResultsAsync("let a = 1;  db.people.find({}, {}, { sorting: 1 })")))!;
		Assert.That((ex.Line, ex.Column), Is.EqualTo((1, 23)));
		Assert.That(ex.Message, Is.EqualTo("find(): Unknown option 'sorting'."));

		ex = (await Assert.ThrowsAsync<MongoDbException>(() => _ResultsAsync("db.people.find()\n  .sortt({ a: 1 })")))!;
		Assert.That((ex.Line, ex.Column), Is.EqualTo((2, 4)));
		Assert.That(ex.Message, Is.EqualTo("a cursor has no method sortt()."));
	}


	/// <summary>Tests print(), printjson() and console.log().</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task PrintAsync()
	{
		List<string> messages = new();
		void OnMessage(object? s, MongoDbInfoMessageEventArgs e) { messages.Add(e.Message); }
		Connection.InfoMessage += OnMessage;
		try
		{
			await _ResultsAsync("print('a', 1, true, null, { x: NumberLong(2) });\nconsole.log([1, 2]);\nprintjson({ a: 1 });\n" +
								"print(ObjectId('65a1b2c3d4e5f60718293a4b'));\nprint(db.people);");
		}
		finally { Connection.InfoMessage -= OnMessage; }
		Assert.That(messages[0], Is.EqualTo("a 1 true null { \"x\" : NumberLong(2) }"));
		Assert.That(messages[1], Is.EqualTo("[1, 2]"));
		Assert.That(messages[2], Does.Contain("\"a\" : 1").And.Contain("\n"));
		Assert.That(messages[3], Is.EqualTo("ObjectId(\"65a1b2c3d4e5f60718293a4b\")"));
		Assert.That(messages[4], Is.EqualTo(DatabaseName + ".people"));
	}


	/// <summary>Tests errors: server errors can be caught in JavaScript and end the script with their position otherwise.</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task ErrorsAsync()
	{
		List<List<BsonDocument>> r = await _ResultsAsync("db.t.insertOne({ _id: 1 });\n" +
														 "try { db.t.insertOne({ _id: 1 }); } catch(e) { output({ code: e.code, name: e.codeName, msg: e.message }); }");
		Assert.That(r[1].Single()["code"].AsInt32, Is.EqualTo(11000));
		Assert.That(r[1].Single()["msg"].AsString, Does.Contain("duplicate key"));

		MongoDbException ex = (await Assert.ThrowsAsync<MongoDbException>(() => _ResultsAsync("let a = 1;\n  db.t.insertOne({ _id: 1 });")))!;
		Assert.That(ex.ServerCode, Is.EqualTo(11000));
		Assert.That(ex.Line, Is.EqualTo(2));
		Assert.That(ex.Column, Is.EqualTo(8));

		ex = (await Assert.ThrowsAsync<MongoDbException>(() => _ResultsAsync("db.t.find();  null.x;")))!;
		Assert.That((ex.Line, ex.Column), Is.EqualTo((1, 20)));
		Assert.That(ex.Message, Does.Contain("TypeError"));

		ex = (await Assert.ThrowsAsync<MongoDbException>(() => _ResultsAsync("throw new Error('my error');")))!;
		Assert.That(ex.Message, Is.EqualTo("my error"));

		ex = (await Assert.ThrowsAsync<MongoDbException>(() => _ResultsAsync("load('x.js')")))!;
		Assert.That(ex.Message, Does.Contain("Allow File Access"));
	}


	/// <summary>Tests params, use() and the global objects.</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task GlobalsAsync()
	{
		await _PeopleAsync();
		await using MongoDbCommand cmd = Connection.CreateCommand("db.people.findOne({ age: { $gte: params.min } }, { _id: 0, name: 1 }).name + params.suffix");
		cmd.Parameters.AddWithValue("@min", 35);
		cmd.Parameters.AddWithValue("suffix", "!");
		Assert.That(await cmd.ExecuteScalarAsync(), Is.EqualTo("Cid!"));

		string other = (DatabaseName + "_other");
		try
		{
			List<List<BsonDocument>> r = await _ResultsAsync("use('" + other + "');\ndb.log.insertOne({ a: 1 });\ndb.getName();\n" +
															 "typeof rs.status + typeof sh.status;\nEJSON.stringify({ n: NumberLong(1) });\n" +
															 "EJSON.stringify({ n: 1 }, { relaxed: false });\nEJSON.parse('{\"a\":{\"$numberLong\":\"5\"}}').a.toString()");
			Assert.That(r[1][0]["value"].AsString, Is.EqualTo(other));
			Assert.That(r[2][0]["value"].AsString, Is.EqualTo("functionfunction"));
			Assert.That(r[3][0]["value"].AsString, Is.EqualTo("{ \"n\" : 1 }"));
			Assert.That(r[4][0]["value"].AsString, Is.EqualTo("{ \"n\" : { \"$numberInt\" : \"1\" } }"));
			Assert.That(r[5][0]["value"].AsString, Is.EqualTo("5"));
			Assert.That(Connection.Database, Is.EqualTo(other));
		}
		finally { await Connection.Client.DropDatabaseAsync(other); }
	}


	/// <summary>Tests session.withTransaction().</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task WithTransactionAsync()
	{
		await _ExecuteAsync("db.createCollection('t')");
		List<List<BsonDocument>> r = await _ResultsAsync(
			"const s = db.getMongo().startSession();\n" +
			"s.withTransaction(() => { db.t.insertOne({ _id: 1 }); db.t.insertOne({ _id: 2 }); });\n" +
			"try { s.withTransaction(() => { db.t.insertOne({ _id: 3 }); throw new Error('stop'); }); } catch(e) { output({ msg: e.message }); }\n" +
			"db.t.find().sort({ _id: 1 }).toArray().map(m => m._id)");
		Assert.That(r[0].Single()["msg"].AsString, Is.EqualTo("stop"));
		Assert.That(r[1].Select(m => m["value"].AsInt32), Is.EqualTo(new[] { 1, 2 }));
		Assert.That(Connection.Session.IsInTransaction, Is.False);
	}


	/// <summary>Tests that the script waits until the reader has moved past a result.</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task StreamingAsync()
	{
		await _PeopleAsync();
		await using MongoDbCommand cmd = Connection.CreateCommand("db.people.find().sort({ _id: 1 }).batchSize(1);\ndb.people.deleteMany({});\ndb.people.countDocuments()");
		cmd.Language = MongoDbJavaScriptLanguage.NAME;
		await using(MongoDbDataReader r = await cmd.ExecuteReaderAsync())
		{
			int n = 0;
			while(await r.ReadAsync()) { n++; }
			Assert.That(n, Is.EqualTo(3));
			Assert.That(await r.NextResultAsync(), Is.True);
			Assert.That(await r.NextResultAsync(), Is.True);
			Assert.That(await r.ReadAsync(), Is.True);
			Assert.That(r.GetDocument()["value"].ToInt64(), Is.EqualTo(0));
		}

		await using MongoDbCommand stop = Connection.CreateCommand("db.people.insertOne({ _id: 10 });\nfor(let i = 0; i < 1000; i++) { output(i); }");
		await using(MongoDbDataReader r = await stop.ExecuteReaderAsync())
		{
			Assert.That(await r.ReadAsync(), Is.True);
		}
		Assert.That((await _QueryAsync("db.people.countDocuments()")).Single()["value"].ToInt64(), Is.EqualTo(1));
	}


	/// <summary>Tests cancellation of a running script.</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task CancelAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand("let i = 0;\nwhile(true) { i++; }");
		using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(300));
		await Assert.CatchAsync<OperationCanceledException>(() => cmd.ExecuteNonQueryAsync(cts.Token));

		await using MongoDbCommand ok = Connection.CreateCommand("1 + 1");
		Assert.That(await ok.ExecuteScalarAsync(), Is.EqualTo(2));
	}


	/// <summary>Tests that globals are kept between commands only if the connection asks for it.</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task KeepGlobalsAsync()
	{
		await using(MongoDbCommand cmd = Connection.CreateCommand("var kept = 1;")) { await cmd.ExecuteNonQueryAsync(); }
		await using(MongoDbCommand cmd = Connection.CreateCommand("typeof kept")) { Assert.That(await cmd.ExecuteScalarAsync(), Is.EqualTo("undefined")); }

		await using MongoDbConnection cn = new(ConnectionString);
		await cn.OpenAsync();
		cn.UseJavaScript(keepGlobals: true, preferJavaScript: true);
		Assert.That(cn.Languages[0], Is.SameAs(MongoDbJavaScriptLanguage.KeepingGlobals));
		Assert.That(cn.Languages, Has.Count.EqualTo(2));
		cn.ChangeDatabase(DatabaseName);

		async Task<object?> Scalar(string text)
		{
			await using MongoDbCommand cmd = cn.CreateCommand(text);
			return await cmd.ExecuteScalarAsync();
		}
		await Scalar("let a = 20;\nfunction inc(x) { return x + 1; }");
		Assert.That(await Scalar("inc(a) + 1"), Is.EqualTo(22));
		await Assert.ThrowsAsync<MongoDbException>(() => Scalar("a = 30;\nnull.x"));
		Assert.That(await Scalar("a"), Is.EqualTo(30));
		cn.ChangeDatabase("admin");
		Assert.That(await Scalar("db.getName()"), Is.EqualTo("admin"));
		await Scalar("use " + DatabaseName);
		Assert.That(await Scalar("db.getName() + '/' + a"), Is.EqualTo(DatabaseName + "/30"));
	}


	/// <summary>Tests load().</summary>
	/// <returns>Returns a task.</returns>
	[Test]
	public async Task LoadAsync()
	{
		string file = Path.Combine(Path.GetTempPath(), "rbjs_" + Guid.NewGuid().ToString("N")[..8] + ".js");
		await File.WriteAllTextAsync(file, "function twice(x) { return 2 * x; }\nvar loaded = true;\n");
		try
		{
			MongoDbConnectionStringBuilder b = new(ConnectionString) { AllowFileAccess = true };
			await using MongoDbConnection cn = new(b.ConnectionString);
			await cn.OpenAsync();
			cn.UseJavaScript();
			await using MongoDbCommand cmd = cn.CreateCommand("load(" + BsonValue.Create(file).ToJson() + ");\nloaded ? twice(21) : 0");
			Assert.That(await cmd.ExecuteScalarAsync(), Is.EqualTo(42));
		}
		finally { File.Delete(file); }
	}
}
