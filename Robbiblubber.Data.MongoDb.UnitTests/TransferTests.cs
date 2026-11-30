namespace Robbiblubber.Data.MongoDb.UnitTests;

using System.Text;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class tests import, export, dump and restore.</summary>
[TestFixture]
[NonParallelizable]
public class TransferTests: _ServerTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Temporary directory.</summary>
	private string _Dir = "";



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// setup methods                                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates the test data and a temporary directory.</summary>
	/// <returns>Returns a task.</returns>
	[SetUp]
	public async Task CreateDataAsync()
	{
		foreach(string i in await (await Connection.MongoDatabase.ListCollectionNamesAsync()).ToListAsync())
		{
			if(!i.StartsWith("system.")) { await Connection.MongoDatabase.DropCollectionAsync(i); }
		}
		await _ExecuteAsync("db.people.insertMany([{ _id: 1, name: 'Anna', age: 31, address: { city: 'Wien' }, tags: ['a', 'b'], " +
							"born: ISODate('1993-04-01T00:00:00Z'), n: NumberLong('9007199254740993'), m: NumberDecimal('1.10') }, " +
							"{ _id: 2, name: 'Bert, \"Jr.\"', age: 25 }, { _id: 3, name: 'Clara', age: 42, address: { city: 'Graz' } }])");
		_Dir = Path.Combine(Path.GetTempPath(), "rbtransfer_" + Guid.NewGuid().ToString("N")[..8]);
		Directory.CreateDirectory(_Dir);
	}


	/// <summary>Removes the temporary directory.</summary>
	[TearDown]
	public void RemoveDirectory()
	{
		if(Directory.Exists(_Dir)) { Directory.Delete(_Dir, true); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Exports a collection into a string.</summary>
	/// <param name="x">Export.</param>
	/// <returns>Returns the text.</returns>
	private static async Task<string> _ExportAsync(MongoDbExport x)
	{
		using MemoryStream m = new();
		await x.ExportAsync(m);
		return Encoding.UTF8.GetString(m.ToArray());
	}


	/// <summary>Imports a string.</summary>
	/// <param name="x">Import.</param>
	/// <param name="text">Text.</param>
	/// <returns>Returns the result.</returns>
	private static async Task<MongoDbImportResult> _ImportAsync(MongoDbImport x, string text)
	{
		using MemoryStream m = new(Encoding.UTF8.GetBytes(text));
		return await x.ImportAsync(m);
	}


	/// <summary>Reads a collection sorted by id.</summary>
	/// <param name="name">Collection name.</param>
	/// <returns>Returns the documents.</returns>
	private async Task<List<BsonDocument>> _ReadAsync(string name)
	{
		return await Connection.MongoDatabase.GetCollection<BsonDocument>(name).Find(new BsonDocument()).Sort(new BsonDocument("_id", 1)).ToListAsync();
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: export and import                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests JSON export and import in all notations; canonical JSON and BSON keep all types.</summary>
	[Test]
	public async Task JsonRoundTripAsync()
	{
		List<BsonDocument> orig = await _ReadAsync("people");

		string relaxed = await _ExportAsync(new MongoDbExport(Connection, "people") { Sort = new BsonDocument("_id", 1) });
		string[] lines = relaxed.Split('\n', StringSplitOptions.RemoveEmptyEntries);
		Assert.That(lines.Length, Is.EqualTo(3));
		Assert.That(lines[0], Does.Contain("\"born\" : { \"$date\" : \"1993-04-01T00:00:00Z\" }"));

		string canonical = await _ExportAsync(new MongoDbExport(Connection, "people") { Format = MongoDbFileFormat.JSON_ARRAY, JsonMode = MongoDbJsonMode.CANONICAL, Pretty = true });
		Assert.That(canonical.TrimStart(), Does.StartWith("["));
		Assert.That(canonical, Does.Contain("\"$numberLong\" : \"9007199254740993\""));

		MongoDbImportResult r = await _ImportAsync(new MongoDbImport(Connection, "c1"), canonical);
		Assert.That(r.Read, Is.EqualTo(3));
		Assert.That(r.Inserted, Is.EqualTo(3));
		Assert.That(await _ReadAsync("c1"), Is.EqualTo(orig));

		r = await _ImportAsync(new MongoDbImport(Connection, "c2"), relaxed);
		Assert.That(r.Inserted, Is.EqualTo(3));
		BsonDocument anna = (await _ReadAsync("c2"))[0];
		Assert.That(anna["born"].ToUniversalTime(), Is.EqualTo(new DateTime(1993, 4, 1, 0, 0, 0, DateTimeKind.Utc)));
		Assert.That(anna["n"].ToInt64(), Is.EqualTo(9007199254740993));
		Assert.That(anna["m"].BsonType, Is.EqualTo(BsonType.Decimal128));

		using MemoryStream bson = new();
		Assert.That(await new MongoDbExport(Connection, "people") { Format = MongoDbFileFormat.BSON }.ExportAsync(bson), Is.EqualTo(3));
		bson.Position = 0;
		await new MongoDbImport(Connection, "c3") { Format = MongoDbFileFormat.BSON, BatchSize = 2 }.ImportAsync(bson);
		Assert.That(await _ReadAsync("c3"), Is.EqualTo(orig));

		string shell = await _ExportAsync(new MongoDbExport(Connection, "people") { JsonMode = MongoDbJsonMode.SHELL, Filter = new BsonDocument("_id", 1) });
		Assert.That(shell, Does.Contain("ISODate(\"1993-04-01T00:00:00Z\")"));
		r = await _ImportAsync(new MongoDbImport(Connection, "c4"), shell + "{\n  'x': '}{'\n}\n");
		Assert.That(r.Inserted, Is.EqualTo(2));
	}


	/// <summary>Tests export options.</summary>
	[Test]
	public async Task ExportOptionsAsync()
	{
		string s = await _ExportAsync(new MongoDbExport(Connection, "people")
		{
			Filter = BsonDocument.Parse("{ age: { $gt: 30 } }"), Sort = new BsonDocument("age", -1), Fields = ["name"], Skip = 0, Limit = 1
		});
		Assert.That(s.Trim(), Is.EqualTo("{ \"_id\" : 3, \"name\" : \"Clara\" }"));

		s = await _ExportAsync(new MongoDbExport(Connection, "people") { Projection = BsonDocument.Parse("{ _id: 0, age: 1 }"), Sort = new BsonDocument("_id", 1), Skip = 2 });
		Assert.That(s.Trim(), Is.EqualTo("{ \"age\" : 42 }"));

		s = await _ExportAsync(new MongoDbExport(Connection, "people") { Format = MongoDbFileFormat.JSON_ARRAY, Filter = new BsonDocument("_id", 99) });
		Assert.That(_ParseArray(s).Count, Is.EqualTo(0));
	}


	/// <summary>Parses a JSON array.</summary>
	/// <param name="s">Text.</param>
	/// <returns>Returns the array.</returns>
	private static BsonArray _ParseArray(string s)
	{
		return MongoDB.Bson.Serialization.BsonSerializer.Deserialize<BsonArray>(s);
	}


	/// <summary>Tests CSV and TSV export and import.</summary>
	[Test]
	public async Task CsvAsync()
	{
		string csv = await _ExportAsync(new MongoDbExport(Connection, "people")
		{
			Format = MongoDbFileFormat.CSV, Fields = ["_id", "name", "age", "address.city", "born", "tags", "tags.1"], Sort = new BsonDocument("_id", 1)
		});
		string[] lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
		Assert.That(lines[0], Is.EqualTo("_id,name,age,address.city,born,tags,tags.1"));
		Assert.That(lines[1], Is.EqualTo("1,Anna,31,Wien,1993-04-01T00:00:00.000Z,\"[\"\"a\"\", \"\"b\"\"]\",b"));
		Assert.That(lines[2], Is.EqualTo("2,\"Bert, \"\"Jr.\"\"\",25,,,,"));

		MongoDbImportResult r = await _ImportAsync(new MongoDbImport(Connection, "c") { Format = MongoDbFileFormat.CSV }, csv);
		Assert.That(r.Inserted, Is.EqualTo(3));
		List<BsonDocument> d = await _ReadAsync("c");
		Assert.That(d[0]["age"], Is.EqualTo(new BsonInt32(31)));
		Assert.That(d[0]["address"]["city"].AsString, Is.EqualTo("Wien"));
		Assert.That(d[1]["name"].AsString, Is.EqualTo("Bert, \"Jr.\""));
		Assert.That(d[1]["born"].AsString, Is.EqualTo(""));

		await new MongoDbImport(Connection, "c").ImportAsync(new MemoryStream());
		r = await _ImportAsync(new MongoDbImport(Connection, "cb") { Format = MongoDbFileFormat.CSV, IgnoreBlanks = true }, csv);
		Assert.That((await _ReadAsync("cb"))[1].Contains("born"), Is.False);

		string typed = "id.int64(),name.string(),zip.string(),born.date_ms(dd.MM.yyyy),when.date(2006-01-02 15:04),ok.boolean(),price.decimal(),raw.binary(hex)\n" +
					   "1,\"multi\nline\",0815,01.04.1993,2024-02-29 13:45,yes,1.10,0102ff\n";
		r = await _ImportAsync(new MongoDbImport(Connection, "ct") { Format = MongoDbFileFormat.CSV, ColumnsHaveTypes = true }, typed);
		BsonDocument t = (await Connection.MongoDatabase.GetCollection<BsonDocument>("ct").Find(new BsonDocument()).ToListAsync()).Single();
		Assert.That(t["id"], Is.EqualTo(new BsonInt64(1)));
		Assert.That(t["name"].AsString, Is.EqualTo("multi\nline"));
		Assert.That(t["zip"].AsString, Is.EqualTo("0815"));
		Assert.That(t["born"].ToUniversalTime(), Is.EqualTo(new DateTime(1993, 4, 1, 0, 0, 0, DateTimeKind.Utc)));
		Assert.That(t["when"].ToUniversalTime(), Is.EqualTo(new DateTime(2024, 2, 29, 13, 45, 0, DateTimeKind.Utc)));
		Assert.That(t["ok"].AsBoolean, Is.True);
		Assert.That(t["price"], Is.EqualTo(new BsonDecimal128(Decimal128.Parse("1.10"))));
		Assert.That(t["raw"].AsByteArray, Is.EqualTo(new byte[] { 1, 2, 255 }));

		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () =>
			await _ImportAsync(new MongoDbImport(Connection, "cx") { Format = MongoDbFileFormat.CSV, ColumnsHaveTypes = true }, "a.int32()\n1\nx\n"));
		Assert.That(ex!.Message, Does.StartWith("Line 3, column 'a':"));
		ex = await Assert.ThrowsAsync<MongoDbException>(async () =>
			await _ImportAsync(new MongoDbImport(Connection, "cx") { Format = MongoDbFileFormat.CSV, ColumnsHaveTypes = true }, "a\n1\n"));
		Assert.That(ex!.Message, Does.Contain("has no type"));

		r = await _ImportAsync(new MongoDbImport(Connection, "cn") { Format = MongoDbFileFormat.CSV, Fields = ["a", "b"] }, "1,2.5\n-3,1e3\n");
		List<BsonDocument> cn = await Connection.MongoDatabase.GetCollection<BsonDocument>("cn").Find(new BsonDocument()).ToListAsync();
		Assert.That(cn.Select(m => m["a"].BsonType), Is.EqualTo(new[] { BsonType.Int32, BsonType.Int32 }));
		Assert.That(cn.Select(m => m["b"].ToDouble()), Is.EqualTo(new[] { 2.5, 1000.0 }));

		string tsv = await _ExportAsync(new MongoDbExport(Connection, "people") { Format = MongoDbFileFormat.TSV, Fields = ["_id", "name"], Sort = new BsonDocument("_id", 1) });
		Assert.That(tsv.Split('\n')[2], Is.EqualTo("2\tBert, \"Jr.\""));
		r = await _ImportAsync(new MongoDbImport(Connection, "tsv") { Format = MongoDbFileFormat.TSV }, tsv);
		Assert.That((await _ReadAsync("tsv"))[1]["name"].AsString, Is.EqualTo("Bert, \"Jr.\""));
	}


	/// <summary>Tests the import modes.</summary>
	[Test]
	public async Task ModesAsync()
	{
		MongoDbImportResult r = await _ImportAsync(new MongoDbImport(Connection, "people"), "{ _id: 1, name: 'dup' }\n{ _id: 4, name: 'Dora' }\n");
		Assert.That(r.Inserted, Is.EqualTo(1));
		Assert.That(r.Failed, Is.EqualTo(1));
		Assert.That(r.Errors[0], Does.Contain("E11000"));

		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () =>
			await _ImportAsync(new MongoDbImport(Connection, "people") { StopOnError = true }, "{ _id: 5 }\n{ _id: 1 }\n{ _id: 6 }\n"));
		Assert.That(ex!.ServerCode, Is.EqualTo(11000));
		Assert.That((await _ReadAsync("people")).Select(m => m["_id"].ToInt32()), Is.EqualTo(new[] { 1, 2, 3, 4, 5 }));

		r = await _ImportAsync(new MongoDbImport(Connection, "people") { Mode = MongoDbImportMode.UPSERT }, "{ _id: 1, name: 'Anna B.' }\n{ _id: 7, name: 'Emil' }\n");
		Assert.That((r.Matched, r.Modified, r.Upserted), Is.EqualTo((1L, 1L, 1L)));
		BsonDocument anna = (await _ReadAsync("people"))[0];
		Assert.That(anna.Contains("age"), Is.False);

		r = await _ImportAsync(new MongoDbImport(Connection, "people") { Mode = MongoDbImportMode.MERGE, UpsertFields = ["name"] },
							   "{ name: 'Clara', age: 43, city: 'Linz' }\n{ name: 'Fritz', age: 1 }\n");
		Assert.That((r.Matched, r.Modified, r.Upserted), Is.EqualTo((1L, 1L, 1L)));
		BsonDocument clara = (await _ReadAsync("people")).Single(m => m.GetValue("name", BsonNull.Value) == "Clara");
		Assert.That((clara["age"].ToInt32(), clara["city"].AsString, clara["address"]["city"].AsString), Is.EqualTo((43, "Linz", "Graz")));

		r = await _ImportAsync(new MongoDbImport(Connection, "people") { Mode = MongoDbImportMode.DELETE }, "{ _id: 7 }\n{ _id: 99 }\n");
		Assert.That(r.Deleted, Is.EqualTo(1));
		ex = await Assert.ThrowsAsync<MongoDbException>(async () =>
			await _ImportAsync(new MongoDbImport(Connection, "people") { Mode = MongoDbImportMode.DELETE }, "{ name: 'x' }\n"));
		Assert.That(ex!.Message, Does.Contain("has no _id"));

		r = await _ImportAsync(new MongoDbImport(Connection, "people") { Drop = true }, "[{ _id: 1 }, { _id: 2 }]");
		Assert.That(await Connection.MongoDatabase.GetCollection<BsonDocument>("people").CountDocumentsAsync(new BsonDocument()), Is.EqualTo(2));
	}


	/// <summary>Tests that import and export work in the transaction of the connection.</summary>
	[Test]
	public async Task TransactionAsync()
	{
		await using(System.Data.Common.DbTransaction tx = await Connection.BeginTransactionAsync())
		{
			await _ImportAsync(new MongoDbImport(Connection, "people"), "{ _id: 10 }\n");
			string s = await _ExportAsync(new MongoDbExport(Connection, "people") { Filter = new BsonDocument("_id", 10) });
			Assert.That(s.Trim(), Is.EqualTo("{ \"_id\" : 10 }"));
			await tx.RollbackAsync();
		}
		Assert.That(await Connection.MongoDatabase.GetCollection<BsonDocument>("people").CountDocumentsAsync(new BsonDocument("_id", 10)), Is.EqualTo(0));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: dump and restore                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests dump and restore with options, indexes, views and time series.</summary>
	[Test]
	public async Task DumpRestoreAsync([Values(false, true)] bool gzip)
	{
		await _ExecuteAsync("db.createCollection('v', { validator: { a: { $exists: true } } })");
		await _ExecuteAsync("db.v.insertMany([{ _id: 1, a: 1 }, { _id: 2, a: 2 }])");
		await _ExecuteAsync("db.v.createIndex({ a: 1 }, { unique: true, name: 'ua' })");
		await _ExecuteAsync("db.createView('vw', 'v', [{ $match: { a: 1 } }])");
		await _ExecuteAsync("db.createCollection('ts', { timeseries: { timeField: 't', metaField: 'm' } })");
		await _ExecuteAsync("db.ts.insertMany([{ t: ISODate('2024-01-01T00:00:00Z'), m: 1, x: 1 }, { t: ISODate('2024-01-01T00:01:00Z'), m: 1, x: 2 }])");

		MongoDbDump d = new(Connection) { Gzip = gzip };
		List<MongoDbDumpEntry> dumped = await d.DumpAsync(_Dir);
		Assert.That(dumped.Select(m => m.Collection + ":" + m.Type), Is.EqualTo(new[] { "people:collection", "ts:timeseries", "v:collection", "vw:view" }));
		Assert.That(dumped.Single(m => m.Collection == "v").Indexes, Is.EqualTo(1));
		string sub = Path.Combine(_Dir, DatabaseName);
		string ext = (gzip ? ".gz" : "");
		Assert.That(File.Exists(Path.Combine(sub, "v.bson" + ext)), Is.True);
		Assert.That(File.Exists(Path.Combine(sub, "vw.metadata.json" + ext)), Is.True);
		Assert.That(File.Exists(Path.Combine(sub, "system.buckets.ts.bson" + ext)), Is.True);
		Assert.That(File.Exists(Path.Combine(sub, "vw.bson" + ext)), Is.False);

		string target = DatabaseName + "_r";
		try
		{
			List<MongoDbDumpEntry> restored = await new MongoDbDump(Connection, target).RestoreAsync(_Dir);
			Assert.That(restored.Select(m => m.Collection), Is.EqualTo(new[] { "people", "ts", "v", "vw" }));
			IMongoDatabase t = Connection.Client.GetDatabase(target);
			Assert.That(await t.GetCollection<BsonDocument>("people").CountDocumentsAsync(new BsonDocument()), Is.EqualTo(3));
			Assert.That(await t.GetCollection<BsonDocument>("ts").CountDocumentsAsync(new BsonDocument()), Is.EqualTo(2));
			Assert.That(await t.GetCollection<BsonDocument>("vw").CountDocumentsAsync(new BsonDocument()), Is.EqualTo(1));
			List<BsonDocument> idx = await (await t.GetCollection<BsonDocument>("v").Indexes.ListAsync()).ToListAsync();
			Assert.That(idx.Single(m => m["name"] == "ua")["unique"].AsBoolean, Is.True);
			BsonDocument info = (await (await t.ListCollectionsAsync(new ListCollectionsOptions { Filter = new BsonDocument("name", "v") })).ToListAsync()).Single();
			Assert.That(info["options"]["validator"], Is.EqualTo(BsonDocument.Parse("{ a: { $exists: true } }")));

			// again: documents fail as duplicates, with drop they are replaced
			restored = await new MongoDbDump(Connection, target) { Collections = ["v"] }.RestoreAsync(sub);
			Assert.That((restored.Single().Documents, restored.Single().Failed), Is.EqualTo((0L, 2L)));
			restored = await new MongoDbDump(Connection, target) { Collections = ["v"], Drop = true }.RestoreAsync(sub);
			Assert.That((restored.Single().Documents, restored.Single().Failed), Is.EqualTo((2L, 0L)));
		}
		finally
		{
			await Connection.Client.DropDatabaseAsync(target);
		}

		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await new MongoDbDump(Connection).RestoreAsync(Path.Combine(_Dir, "none")));
		Assert.That(ex!.Message, Does.Contain("There is no dump"));
	}


	/// <summary>Tests the shell methods and that they need file access.</summary>
	[Test]
	public async Task ShellAsync()
	{
		string p = Path.Combine(_Dir, "p.csv").Replace("\\", "\\\\");
		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.people.export('" + p + "')"));
		Assert.That(ex!.Message, Does.Contain("Allow File Access=true"));
		ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.dump('" + p + "')"));
		Assert.That(ex!.Message, Does.Contain("Allow File Access=true"));

		MongoDbConnectionStringBuilder b = new(ConnectionString) { AllowFileAccess = true };
		await using MongoDbConnection cn = new(b.ConnectionString);
		await cn.OpenAsync();
		cn.ChangeDatabase(DatabaseName);

		async Task<BsonDocument> _Run(string text)
		{
			await using MongoDbCommand cmd = cn.CreateCommand(text);
			await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
			Assert.That(await r.ReadAsync(), Is.True);
			return r.GetDocument();
		}

		BsonDocument e = await _Run("db.people.export('" + p + "', { fields: 'name,age', sort: { _id: 1 } })");
		Assert.That((e["format"].AsString, e["exported"].ToInt64()), Is.EqualTo(("csv", 3L)));
		Assert.That((await File.ReadAllLinesAsync(Path.Combine(_Dir, "p.csv")))[0], Is.EqualTo("name,age"));

		BsonDocument i = await _Run("db.imp.import('" + p + "', { columnsHaveTypes: false, ignoreBlanks: true })");
		Assert.That((i["collection"].AsString, i["inserted"].ToInt64()), Is.EqualTo(("imp", 3L)));

		string gz = Path.Combine(_Dir, "p.json.gz").Replace("\\", "\\\\");
		e = await _Run("db.people.export('" + gz + "', { jsonFormat: 'canonical' })");
		Assert.That(e["format"].AsString, Is.EqualTo("json"));
		i = await _Run("db.imp2.import('" + gz + "')");
		Assert.That(i["inserted"].ToInt64(), Is.EqualTo(3));

		ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _Run("db.imp.import('" + p + "', { headerline: false })"));
		Assert.That(ex!.Message, Does.Contain("need the option fields"));
		ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _Run("db.imp.import('" + p + "', { mode: 'replace' })"));
		Assert.That(ex!.Message, Does.Contain("mode must be one of"));

		string dir = Path.Combine(_Dir, "dump").Replace("\\", "\\\\");
		await using(MongoDbCommand cmd = cn.CreateCommand("db.dump('" + dir + "', { collections: ['people'] })"))
		{
			await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
			List<BsonDocument> rows = new();
			while(await r.ReadAsync()) { rows.Add(r.GetDocument()); }
			Assert.That(rows.Select(m => m["collection"].AsString), Is.EqualTo(new[] { "people" }));
		}
		BsonDocument rs = await _Run("db.getSiblingDB('" + DatabaseName + "_s').restore('" + dir + "')");
		try
		{
			Assert.That((rs["collection"].AsString, rs["documents"].ToInt64()), Is.EqualTo(("people", 3L)));
		}
		finally
		{
			await cn.Client.DropDatabaseAsync(DatabaseName + "_s");
		}
	}
}
