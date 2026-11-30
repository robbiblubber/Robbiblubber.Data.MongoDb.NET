namespace Robbiblubber.Data.MongoDb.UnitTests;

using System.Data;
using System.Data.Common;

using MongoDB.Bson;



/// <summary>This class tests the data reader: result shapes, columns, types, nested readers and streaming.</summary>
[TestFixture]
[NonParallelizable]
public class ReaderTests: _ServerTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// setup methods                                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates the test data.</summary>
	/// <returns>Returns a task.</returns>
	[OneTimeSetUp]
	public async Task CreateDataAsync()
	{
		if(ConnectionString == null) { return; }
		await _ExecuteAsync("db.t.drop(); db.t.insertMany([" +
							"{ _id: 1, i: 1, s: 'a', d: ISODate('2020-01-01'), sub: { x: 1 }, arr: [1, 2, { y: 3 }], g: UUID('9b9f3f1e-7a0e-4f37-9d3c-0b2cbe5a8f11') }," +
							"{ _id: 2, i: NumberLong(5), s: null, m: NumberDecimal('2.5'), o: ObjectId('5f1d7a3e2b4c1a0012345678') }," +
							"{ _id: 3, i: 2.5, late: true }])");
		await _ExecuteAsync("db.big.drop()");

		List<BsonDocument> docs = Enumerable.Range(0, 1000).Select(m => new BsonDocument { { "_id", m }, { "v", m * 2 } }).ToList();
		docs[999]["extra"] = "x";
		await Connection.MongoDatabase.GetCollection<BsonDocument>("big").InsertManyAsync(docs);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests the columns and types of the column shape.</summary>
	[Test]
	public async Task ColumnsAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand("db.t.find().sort({ _id: 1 })");
		await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();

		Assert.That(Enumerable.Range(0, r.FieldCount).Select(r.GetName), Is.EqualTo(new[] { "_id", "i", "s", "d", "sub", "arr", "g", "m", "o", "late" }));
		Assert.That(r.GetFieldType(0), Is.EqualTo(typeof(int)));
		Assert.That(r.GetFieldType(1), Is.EqualTo(typeof(double)));
		Assert.That(r.GetDataTypeName(1), Is.EqualTo("mixed"));
		Assert.That(r.GetFieldType(r.GetOrdinal("d")), Is.EqualTo(typeof(DateTime)));
		Assert.That(r.GetFieldType(r.GetOrdinal("sub")), Is.EqualTo(typeof(BsonDocument)));
		Assert.That(r.GetFieldType(r.GetOrdinal("g")), Is.EqualTo(typeof(Guid)));
		Assert.That(r.GetDataTypeName(r.GetOrdinal("o")), Is.EqualTo("objectId"));
		Assert.That(r.HasRows, Is.True);

		Assert.That(await r.ReadAsync(), Is.True);
		Assert.That(r.GetInt32(0), Is.EqualTo(1));
		Assert.That(r.GetValue(1), Is.EqualTo(1.0));
		Assert.That(r.GetString(2), Is.EqualTo("a"));
		Assert.That(r.GetDateTime(3), Is.EqualTo(new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
		Assert.That(r.GetDateTime(3).Kind, Is.EqualTo(DateTimeKind.Utc));
		Assert.That(r.GetGuid(6), Is.EqualTo(Guid.Parse("9b9f3f1e-7a0e-4f37-9d3c-0b2cbe5a8f11")));
		Assert.That(r.IsDBNull(r.GetOrdinal("m")), Is.True);

		Assert.That(await r.ReadAsync(), Is.True);
		Assert.That(r.GetInt64(1), Is.EqualTo(5));
		Assert.That(r.IsDBNull(2), Is.True, "null values are DBNull");
		Assert.That(r.GetDecimal(r.GetOrdinal("m")), Is.EqualTo(2.5m));
		Assert.That(r.GetString(r.GetOrdinal("o")), Is.EqualTo("5f1d7a3e2b4c1a0012345678"));
		Assert.That(r.GetFieldValue<BsonValue>(r.GetOrdinal("o")).IsObjectId, Is.True);
		Assert.That(() => r.GetDateTime(1), Throws.TypeOf<InvalidCastException>());

		Assert.That(await r.ReadAsync(), Is.True);
		Assert.That(r.GetDouble(1), Is.EqualTo(2.5));
		Assert.That(r.GetBoolean(r.GetOrdinal("late")), Is.True);
		Assert.That(await r.ReadAsync(), Is.False);
	}


	/// <summary>Tests nested readers and nested values.</summary>
	[Test]
	public async Task NestedAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand("db.t.find({ _id: 1 })");
		await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
		Assert.That(await r.ReadAsync(), Is.True);

		using(MongoDbDataReader sub = r.GetData(r.GetOrdinal("sub")))
		{
			Assert.That(sub.Depth, Is.EqualTo(1));
			Assert.That(sub.Read(), Is.True);
			Assert.That(sub["x"], Is.EqualTo(1));
		}

		using(MongoDbDataReader arr = r.GetData(r.GetOrdinal("arr")))
		{
			Assert.That(Enumerable.Range(0, arr.FieldCount).Select(arr.GetName), Is.EqualTo(new[] { "value", "y" }));
			int n = 0;
			while(arr.Read()) { n++; }
			Assert.That(n, Is.EqualTo(3));
		}

		Assert.That(r.GetFieldValue<BsonDocument>(r.GetOrdinal("sub"))["x"].AsInt32, Is.EqualTo(1));
		Assert.That(r.GetDocument()["s"].AsString, Is.EqualTo("a"));
		Assert.That(() => r.GetData(0), Throws.TypeOf<InvalidCastException>());
	}


	/// <summary>Tests the document shape.</summary>
	[Test]
	public async Task DocumentShapeAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand("db.t.find().sort({ _id: 1 })");
		cmd.ResultShape = MongoDbResultShape.DOCUMENT;
		await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
		Assert.That(r.FieldCount, Is.EqualTo(1));
		Assert.That(r.GetName(0), Is.EqualTo("document"));
		Assert.That(await r.ReadAsync(), Is.True);
		Assert.That(((BsonDocument) r.GetValue(0))["_id"].AsInt32, Is.EqualTo(1));
	}


	/// <summary>Tests that results larger than the sample stream and get the $more column.</summary>
	[Test]
	public async Task StreamingAndMoreAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand("db.big.find().sort({ _id: 1 }).batchSize(50)");
		await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
		Assert.That(Enumerable.Range(0, r.FieldCount).Select(r.GetName), Is.EqualTo(new[] { "_id", "v", "$more" }));

		int n = 0;
		object? more = null;
		while(await r.ReadAsync())
		{
			n++;
			if(!r.IsDBNull(2)) { more = r.GetValue(2); }
		}
		Assert.That(n, Is.EqualTo(1000));
		Assert.That(more, Is.EqualTo(new BsonDocument("extra", "x")));

		await using MongoDbCommand cmd2 = Connection.CreateCommand("db.big.find().limit(10)");
		await using MongoDbDataReader r2 = await cmd2.ExecuteReaderAsync();
		Assert.That(r2.FieldCount, Is.EqualTo(2), "No $more column when the result fits into the sample.");
	}


	/// <summary>Tests the schema table and DataTable.Load.</summary>
	[Test]
	public async Task SchemaAndDataTableAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand("db.t.find().sort({ _id: 1 })");
		await using(MongoDbDataReader r = await cmd.ExecuteReaderAsync())
		{
			DataTable s = r.GetSchemaTable();
			Assert.That(s.Rows[0]["ColumnName"], Is.EqualTo("_id"));
			Assert.That(s.Rows[0]["IsKey"], Is.EqualTo(true));
			Assert.That(r.GetColumnSchema()[1].DataTypeName, Is.EqualTo("mixed"));
		}

		await using DbDataReader r2 = await cmd.ExecuteReaderAsync();
		DataTable t = new();
		t.Load(r2);
		Assert.That(t.Rows, Has.Count.EqualTo(3));
		Assert.That(t.Rows[1]["i"], Is.EqualTo(5.0));
	}


	/// <summary>Tests deserialization of documents into classes.</summary>
	[Test]
	public async Task DeserializeAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand("db.t.find({ _id: 1 }, { sub: 1 })");
		await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
		Assert.That(await r.ReadAsync(), Is.True);
		Sub s = r.GetFieldValue<Sub>(r.GetOrdinal("sub"));
		Assert.That(s.x, Is.EqualTo(1));
	}


	/// <summary>Tests the command timeout and cancellation.</summary>
	[Test]
	public async Task TimeoutAndCancelAsync()
	{
		await using MongoDbCommand cmd = Connection.CreateCommand("db.big.find({ $where: 'sleep(100) || true' })");
		cmd.CommandTimeout = 1;
		MongoDbException ex = (await Assert.ThrowsAsync<MongoDbException>(async () => await cmd.ExecuteReaderAsync()))!;
		Assert.That(ex.IsTimeout, Is.True);

		cmd.CommandTimeout = 0;
		using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(500));
		Assert.That(async () => await cmd.ExecuteReaderAsync(cts.Token), Throws.InstanceOf<OperationCanceledException>());

		Assert.That(await _QueryAsync("db.t.find()"), Has.Count.EqualTo(3), "The connection still works.");
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [class] Sub                                                                                                      //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>This class is a target for deserialization.</summary>
	public class Sub
	{
		/// <summary>Gets or sets x.</summary>
		public int x
		{
			get; set;
		}
	}
}
