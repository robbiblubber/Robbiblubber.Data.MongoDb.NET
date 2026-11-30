namespace Robbiblubber.Data.MongoDb.UnitTests;

using System.Text;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class tests GridFS in the library and in the shell.</summary>
[TestFixture]
[NonParallelizable]
public class GridFSTests: _ServerTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Temporary directory.</summary>
	private string _Dir = "";



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// setup methods                                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Drops the bucket and creates a temporary directory.</summary>
	/// <returns>Returns a task.</returns>
	[SetUp]
	public async Task ResetAsync()
	{
		await new MongoDbGridFS(Connection).DropAsync();
		_Dir = Path.Combine(Path.GetTempPath(), "rbgridfs_" + Guid.NewGuid().ToString("N")[..8]);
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

	/// <summary>Opens a second connection with file access.</summary>
	/// <returns>Returns the connection.</returns>
	private async Task<MongoDbConnection> _OpenWithFilesAsync()
	{
		MongoDbConnectionStringBuilder b = new(ConnectionString) { AllowFileAccess = true };
		MongoDbConnection rval = new(b.ConnectionString);
		await rval.OpenAsync();
		rval.ChangeDatabase(DatabaseName);
		return rval;
	}


	/// <summary>Executes a command on a connection and returns the documents of the first result.</summary>
	/// <param name="cn">Connection.</param>
	/// <param name="text">Command text.</param>
	/// <returns>Returns the documents.</returns>
	private static async Task<List<BsonDocument>> _QueryAsync(MongoDbConnection cn, string text)
	{
		await using MongoDbCommand cmd = cn.CreateCommand(text);
		List<BsonDocument> rval = new();
		await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
		while(await r.ReadAsync()) { rval.Add(r.GetDocument()); }
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: library                                                                                            //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests upload, download and revisions.</summary>
	[Test]
	public async Task UploadDownloadAsync()
	{
		MongoDbGridFS fs = new(Connection, chunkSize: 1000);
		byte[] big = new byte[2500];
		new Random(5).NextBytes(big);

		BsonValue id = await fs.UploadAsync("big.bin", big, new BsonDocument("kind", "test"));
		Assert.That(id.IsObjectId, Is.True);
		Assert.That(await fs.DownloadBytesAsync(id), Is.EqualTo(big));
		Assert.That(await fs.ChunksCollection.CountDocumentsAsync(new BsonDocument("files_id", id)), Is.EqualTo(3));

		using(MemoryStream m = new())
		{
			await fs.DownloadAsync("big.bin", m);
			Assert.That(m.ToArray(), Is.EqualTo(big));
		}
		await using(Stream s = await fs.OpenDownloadStreamAsync(id, true))
		{
			s.Seek(2000, SeekOrigin.Begin);
			byte[] tail = new byte[500];
			Assert.That(await s.ReadAtLeastAsync(tail, 500), Is.EqualTo(500));
			Assert.That(tail, Is.EqualTo(big[2000..]));
		}

		await fs.UploadAsync("note.txt", Encoding.UTF8.GetBytes("one"), id: "note-1");
		await Task.Delay(5);
		await using(Stream up = await fs.OpenUploadStreamAsync("note.txt", id: "note-2"))
		{
			await up.WriteAsync(Encoding.UTF8.GetBytes("two"));
		}
		Assert.That((await fs.GetFileAsync("note.txt"))!["_id"].AsString, Is.EqualTo("note-2"));
		Assert.That((await fs.GetFileAsync("note.txt", 0))!["_id"].AsString, Is.EqualTo("note-1"));
		Assert.That((await fs.GetFileAsync("note.txt", -2))!["_id"].AsString, Is.EqualTo("note-1"));
		Assert.That(await fs.GetFileAsync("note.txt", 2), Is.Null);
		using(MemoryStream m = new())
		{
			await fs.DownloadAsync("note.txt", m, 0);
			Assert.That(Encoding.UTF8.GetString(m.ToArray()), Is.EqualTo("one"));
		}

		List<BsonDocument> files = await (await fs.FindAsync()).ToListAsync();
		Assert.That(files.Select(m => m["filename"].AsString), Is.EqualTo(new[] { "big.bin", "note.txt", "note.txt" }));
		Assert.That(files[0]["metadata"]["kind"].AsString, Is.EqualTo("test"));
		Assert.That(files[0]["length"].ToInt64(), Is.EqualTo(2500));
	}


	/// <summary>Tests rename, delete, drop and missing files.</summary>
	[Test]
	public async Task ManageAsync()
	{
		MongoDbGridFS fs = new(Connection, "docs");
		BsonValue a = await fs.UploadAsync("a.txt", [1]);
		await fs.UploadAsync("a.txt", [2]);
		await fs.UploadAsync("b.txt", [3]);

		Assert.That(await fs.RenameAsync("a.txt", "c.txt"), Is.EqualTo(2));
		await fs.RenameAsync(a, "first.txt");
		Assert.That((await fs.GetFileAsync(a))!["filename"].AsString, Is.EqualTo("first.txt"));

		Assert.That(await fs.DeleteAsync("c.txt"), Is.EqualTo(1));
		await fs.DeleteAsync(a);
		Assert.That((await (await fs.FindAsync()).ToListAsync()).Select(m => m["filename"].AsString), Is.EqualTo(new[] { "b.txt" }));
		Assert.That(await fs.ChunksCollection.CountDocumentsAsync(new BsonDocument()), Is.EqualTo(1));

		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await fs.DownloadBytesAsync(ObjectId.GenerateNewId()));
		Assert.That(ex!.Message, Does.Contain("not found"));
		ex = await Assert.ThrowsAsync<MongoDbException>(async () => await fs.DeleteAsync(ObjectId.GenerateNewId()));
		Assert.That(ex!.Message, Does.Contain("not found"));

		await fs.DropAsync();
		List<string> names = await (await Connection.MongoDatabase.ListCollectionNamesAsync()).ToListAsync();
		Assert.That(names, Does.Not.Contain("docs.files"));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: shell                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests the GridFS methods of the shell.</summary>
	[Test]
	public async Task ShellAsync()
	{
		List<BsonDocument> r = await _QueryAsync("db.getGridFS().put('n.txt', 'hello', { metadata: { a: 1 }, id: 'n1' })");
		Assert.That(r[0]["_id"].AsString, Is.EqualTo("n1"));
		Assert.That(r[0]["length"].ToInt64(), Is.EqualTo(5));
		await _ExecuteAsync("db.getGridFS().put('n.txt', BinData(0, 'AQID'))");

		r = await _QueryAsync("db.getGridFS().get('n.txt')");
		Assert.That(r[0]["data"].AsByteArray, Is.EqualTo(new byte[] { 1, 2, 3 }));
		r = await _QueryAsync("db.getGridFS().get('n.txt', { revision: 0 })");
		Assert.That(Encoding.UTF8.GetString(r[0]["data"].AsByteArray), Is.EqualTo("hello"));

		Assert.That((await _QueryAsync("db.getGridFS().list()")).Count, Is.EqualTo(2));
		Assert.That((await _QueryAsync("db.getGridFS().list('x')")).Count, Is.EqualTo(0));
		Assert.That((await _QueryAsync("db.getGridFS().find({ 'metadata.a': 1 })")).Single()["_id"].AsString, Is.EqualTo("n1"));

		r = await _QueryAsync("db.getGridFS().rename('n.txt', 'm.txt')");
		Assert.That(r[0]["renamed"].ToInt64(), Is.EqualTo(2));
		r = await _QueryAsync("db.getGridFS().delete('m.txt')");
		Assert.That(r[0]["deleted"].ToInt32(), Is.EqualTo(2));

		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.getGridFS().get('m.txt')"));
		Assert.That(ex!.Message, Does.Contain("File 'm.txt' not found."));
		ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.getGridFS().put('x', 5)"));
		Assert.That(ex!.Message, Does.Contain("BinData or a string"));

		await _ExecuteAsync("db.getGridFS('other', { chunkSizeBytes: 2 }).put('o', 'abcde')");
		Assert.That(await Connection.MongoDatabase.GetCollection<BsonDocument>("other.chunks").CountDocumentsAsync(new BsonDocument()), Is.EqualTo(3));
		await _ExecuteAsync("db.getGridFS('other').drop()");
	}


	/// <summary>Tests <c>putFile</c> and <c>getFile</c> and that they need file access.</summary>
	[Test]
	public async Task ShellFilesAsync()
	{
		string src = Path.Combine(_Dir, "src.bin");
		byte[] data = new byte[300000];
		new Random(7).NextBytes(data);
		await File.WriteAllBytesAsync(src, data);
		string js = src.Replace("\\", "\\\\");

		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.getGridFS().putFile('" + js + "')"));
		Assert.That(ex!.Message, Does.Contain("Allow File Access=true"));
		ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.getGridFS().getFile('x')"));
		Assert.That(ex!.Message, Does.Contain("Allow File Access=true"));

		await using MongoDbConnection cn = await _OpenWithFilesAsync();
		List<BsonDocument> r = await _QueryAsync(cn, "db.getGridFS().putFile('" + js + "', { filename: 'data.bin', metadata: { x: 1 } })");
		Assert.That(r[0]["filename"].AsString, Is.EqualTo("data.bin"));
		Assert.That(r[0]["length"].ToInt64(), Is.EqualTo(300000));

		string dest = Path.Combine(_Dir, "out.bin").Replace("\\", "\\\\");
		r = await _QueryAsync(cn, "db.getGridFS().getFile('data.bin', '" + dest + "')");
		Assert.That(await File.ReadAllBytesAsync(Path.Combine(_Dir, "out.bin")), Is.EqualTo(data));
		Assert.That(r[0]["path"].AsString, Is.EqualTo(Path.Combine(_Dir, "out.bin")));

		r = await _QueryAsync(cn, "db.getGridFS().getFile('data.bin', '" + _Dir.Replace("\\", "\\\\") + "')");
		Assert.That(r[0]["path"].AsString, Is.EqualTo(Path.Combine(_Dir, "data.bin")));

		ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _QueryAsync(cn, "db.getGridFS().putFile('" + js + ".missing')"));
		Assert.That(ex!.Message, Does.Contain("does not exist"));
	}
}
