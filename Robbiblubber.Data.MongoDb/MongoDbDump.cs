namespace Robbiblubber.Data.MongoDb;

using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;

using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;



/// <summary>This class dumps a database into a directory and restores it, in the directory layout of <c>mongodump</c> and
/// <c>mongorestore</c>: a <c>&lt;collection&gt;.bson</c> file with the documents and a <c>&lt;collection&gt;.metadata.json</c>
/// file with options and indexes per collection, optionally compressed with gzip. Views keep only their metadata, time series
/// are dumped as their bucket collection like <c>mongodump</c> does. Dump and restore run without the session of the
/// connection.</summary>
public sealed class MongoDbDump
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private constants                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Documents per insert when restoring.</summary>
	private const int _BATCH_SIZE = 1000;

	/// <summary>Prefix of time series bucket collections.</summary>
	private const string _BUCKETS = "system.buckets.";



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="connection">Open connection.</param>
	/// <param name="database">Database name, NULL for the current database of the connection.</param>
	public MongoDbDump(MongoDbConnection connection, string? database = null)
	{
		ArgumentNullException.ThrowIfNull(connection);
		Connection = connection;
		DatabaseName = (string.IsNullOrEmpty(database) ? connection.Database : database);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the connection.</summary>
	public MongoDbConnection Connection
	{
		get;
	}


	/// <summary>Gets the database name.</summary>
	public string DatabaseName
	{
		get;
	}


	/// <summary>Gets or sets the collections to dump or restore, NULL or empty for all.</summary>
	public IList<string>? Collections
	{
		get; set;
	}


	/// <summary>Gets or sets if the dump writes gzip compressed files (<c>.bson.gz</c>, <c>.metadata.json.gz</c>). Restore
	/// reads both forms.</summary>
	public bool Gzip
	{
		get; set;
	}


	/// <summary>Gets or sets if restore drops each collection before it is restored.</summary>
	public bool Drop
	{
		get; set;
	}


	/// <summary>Gets the database.</summary>
	private IMongoDatabase _Database
	{
		get { return Connection.Client.GetDatabase(DatabaseName); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Determines if a collection is selected.</summary>
	/// <param name="name">Collection name.</param>
	/// <returns>Returns TRUE if the collection is selected.</returns>
	private bool _Selected(string name)
	{
		return ((Collections == null) || (Collections.Count == 0) || Collections.Contains(name));
	}


	/// <summary>Opens a file for writing, compressed if requested.</summary>
	/// <param name="path">Path without the .gz extension.</param>
	/// <returns>Returns the stream.</returns>
	private Stream _Create(string path)
	{
		if(!Gzip) { return new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true); }
		return new GZipStream(new FileStream(path + ".gz", FileMode.Create, FileAccess.Write, FileShare.None, 65536, true), CompressionLevel.Optimal);
	}


	/// <summary>Opens a file for reading; a .gz file is decompressed.</summary>
	/// <param name="path">Path.</param>
	/// <returns>Returns the stream.</returns>
	private static Stream _Open(string path)
	{
		Stream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
		return (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? new GZipStream(f, CompressionMode.Decompress) : f);
	}


	/// <summary>Finds a file in plain or gzip form.</summary>
	/// <param name="path">Path without .gz.</param>
	/// <returns>Returns the existing path, NULL if neither exists.</returns>
	private static string? _Find(string path)
	{
		if(File.Exists(path)) { return path; }
		if(File.Exists(path + ".gz")) { return path + ".gz"; }
		return null;
	}


	/// <summary>Dumps the documents of a collection.</summary>
	/// <param name="name">Collection name.</param>
	/// <param name="path">File path without .gz.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the number of documents.</returns>
	private async Task<long> _DumpDocumentsAsync(string name, string path, CancellationToken ct)
	{
		long rval = 0;
		Stream s = _Create(path);
		await using ConfiguredAsyncDisposable sDispose = s.ConfigureAwait(false);
		using IAsyncCursor<BsonDocument> c = await _Database.GetCollection<BsonDocument>(name).FindAsync(new BsonDocument(), new FindOptions<BsonDocument>(), ct)
															.ConfigureAwait(false);
		while(await c.MoveNextAsync(ct).ConfigureAwait(false))
		{
			foreach(BsonDocument i in c.Current)
			{
				await s.WriteAsync(i.ToBson(), ct).ConfigureAwait(false);
				rval++;
			}
		}
		return rval;
	}


	/// <summary>Restores the documents of a file.</summary>
	/// <param name="name">Collection name.</param>
	/// <param name="path">File path.</param>
	/// <param name="entry">Entry to update.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns a task.</returns>
	private async Task _RestoreDocumentsAsync(string name, string path, MongoDbDumpEntry entry, CancellationToken ct)
	{
		Stream s = _Open(path);
		await using ConfiguredAsyncDisposable sDispose = s.ConfigureAwait(false);
		MongoDbImport imp = new(Connection, name, DatabaseName) { Format = MongoDbFileFormat.BSON, BatchSize = _BATCH_SIZE };
		MongoDbImportResult r = await imp._ImportAsync(s, false, ct).ConfigureAwait(false);
		entry.Documents += r.Inserted;
		entry.Failed += r.Failed;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Dumps the database into <c>&lt;directory&gt;/&lt;database&gt;</c>, like <c>mongodump --out</c>.</summary>
	/// <param name="directory">Directory; it is created if needed.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns one entry per collection.</returns>
	public async Task<List<MongoDbDumpEntry>> DumpAsync(string directory, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(directory);

		string dir = Path.Combine(directory, DatabaseName);
		Directory.CreateDirectory(dir);
		List<MongoDbDumpEntry> rval = new();
		JsonWriterSettings js = new() { OutputMode = JsonOutputMode.CanonicalExtendedJson };
		try
		{
			IAsyncCursor<BsonDocument> lc = await _Database.ListCollectionsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
			foreach(BsonDocument i in (await lc.ToListAsync(cancellationToken).ConfigureAwait(false)).OrderBy(m => m["name"].AsString, StringComparer.Ordinal))
			{
				string name = i["name"].AsString;
				string type = i.GetValue("type", "collection").AsString;
				if(name.StartsWith("system.", StringComparison.Ordinal) || (!_Selected(name))) { continue; }

				MongoDbDumpEntry e = new(name, type);
				BsonDocument meta = new() { { "options", i.GetValue("options", new BsonDocument()) } };

				BsonArray indexes = new();
				if(type != "view")
				{
					IAsyncCursor<BsonDocument> ic = await _Database.GetCollection<BsonDocument>(name).Indexes.ListAsync(cancellationToken).ConfigureAwait(false);
					indexes.AddRange(await ic.ToListAsync(cancellationToken).ConfigureAwait(false));
				}
				meta.Add("indexes", indexes);
				if((i.GetValue("info", null) is BsonDocument info) && (info.GetValue("uuid", null) is BsonBinaryData uuid))
				{
					meta.Add("uuid", Convert.ToHexString(uuid.Bytes).ToLowerInvariant());
				}
				meta.Add("collectionName", name);
				meta.Add("type", type);
				e.Indexes = indexes.Count(m => m["name"] != "_id_");

				if(type == "collection") { e.Documents = await _DumpDocumentsAsync(name, Path.Combine(dir, name + ".bson"), cancellationToken).ConfigureAwait(false); }
				else if(type == "timeseries")
				{
					e.Documents = await _DumpDocumentsAsync(_BUCKETS + name, Path.Combine(dir, _BUCKETS + name + ".bson"), cancellationToken).ConfigureAwait(false);
				}

				Stream s = _Create(Path.Combine(dir, name + ".metadata.json"));
				await using(s.ConfigureAwait(false))
				{
					byte[] b = Encoding.UTF8.GetBytes(meta.ToJson(js));
					await s.WriteAsync(b, cancellationToken).ConfigureAwait(false);
				}
				rval.Add(e);
			}
		}
		catch(Exception ex)
		{
			Exception x = MongoDbException._Wrap(ex);
			if(ReferenceEquals(x, ex)) { throw; }
			throw x;
		}
		return rval;
	}


	/// <summary>Restores a dump into the database. The directory is the database directory of a dump (with the
	/// <c>.metadata.json</c> files) or its parent; there the subdirectory with the name of the database is used, or the only
	/// subdirectory with a dump.</summary>
	/// <param name="directory">Directory.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns one entry per collection.</returns>
	/// <exception cref="MongoDbException">The directory has no dump.</exception>
	public async Task<List<MongoDbDumpEntry>> RestoreAsync(string directory, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(directory);

		string dir = directory;
		bool _HasDump(string d) => Directory.Exists(d) && Directory.EnumerateFiles(d).Any(m => m.EndsWith(".metadata.json") || m.EndsWith(".metadata.json.gz") || m.EndsWith(".bson") || m.EndsWith(".bson.gz"));
		if(!_HasDump(dir))
		{
			// the parent directory of a dump: the subdirectory of the database, or the only subdirectory with a dump
			List<string> subs = (Directory.Exists(dir) ? Directory.EnumerateDirectories(dir).Where(_HasDump).ToList() : new List<string>());
			string? sub = subs.FirstOrDefault(m => Path.GetFileName(m) == DatabaseName) ?? ((subs.Count == 1) ? subs[0] : null);
			if(sub != null) { dir = sub; }
		}
		if(!_HasDump(dir)) { throw new MongoDbException("There is no dump in '" + directory + "'."); }

		// collections with metadata and collections that only have a .bson file
		Dictionary<string, BsonDocument> metas = new(StringComparer.Ordinal);
		foreach(string i in Directory.EnumerateFiles(dir))
		{
			string f = Path.GetFileName(i);
			string? name = (f.EndsWith(".metadata.json.gz") ? f[..^".metadata.json.gz".Length] : (f.EndsWith(".metadata.json") ? f[..^".metadata.json".Length] : null));
			if(name == null) { continue; }
			Stream s = _Open(i);
			await using ConfiguredAsyncDisposable sDispose = s.ConfigureAwait(false);
			using StreamReader r = new(s, Encoding.UTF8);
			metas[name] = BsonDocument.Parse(await r.ReadToEndAsync(cancellationToken).ConfigureAwait(false));
		}
		foreach(string i in Directory.EnumerateFiles(dir))
		{
			string f = Path.GetFileName(i);
			string? name = (f.EndsWith(".bson.gz") ? f[..^".bson.gz".Length] : (f.EndsWith(".bson") ? f[..^".bson".Length] : null));
			if((name != null) && (!name.StartsWith("system.", StringComparison.Ordinal)) && (!metas.ContainsKey(name)))
			{
				metas[name] = new BsonDocument { { "options", new BsonDocument() }, { "indexes", new BsonArray() }, { "collectionName", name }, { "type", "collection" } };
			}
		}

		List<MongoDbDumpEntry> rval = new();
		try
		{
			// collections and time series first, views last
			foreach(KeyValuePair<string, BsonDocument> i in metas.OrderBy(m => (m.Value.GetValue("type", "collection") == "view") ? 1 : 0).ThenBy(m => m.Key, StringComparer.Ordinal))
			{
				if(!_Selected(i.Key)) { continue; }
				string type = i.Value.GetValue("type", "collection").AsString;
				BsonDocument options = i.Value.GetValue("options", new BsonDocument()).AsBsonDocument;
				MongoDbDumpEntry e = new(i.Key, type);

				if(Drop) { await _Database.DropCollectionAsync(i.Key, cancellationToken).ConfigureAwait(false); }

				BsonDocument create = new("create", i.Key);
				create.AddRange(options.Where(m => m.Name != "uuid"));
				try
				{
					await _Database.RunCommandAsync<BsonDocument>(new BsonDocumentCommand<BsonDocument>(create), cancellationToken: cancellationToken).ConfigureAwait(false);
				}
				catch(MongoCommandException ex) when (ex.Code == 48) {}

				if(type == "collection")
				{
					string? path = _Find(Path.Combine(dir, i.Key + ".bson"));
					if(path != null) { await _RestoreDocumentsAsync(i.Key, path, e, cancellationToken).ConfigureAwait(false); }
				}
				else if(type == "timeseries")
				{
					string? path = _Find(Path.Combine(dir, _BUCKETS + i.Key + ".bson"));
					if(path != null) { await _RestoreDocumentsAsync(_BUCKETS + i.Key, path, e, cancellationToken).ConfigureAwait(false); }
				}

				List<BsonDocument> indexes = i.Value.GetValue("indexes", new BsonArray()).AsBsonArray.Select(m => m.AsBsonDocument)
													.Where(m => m.GetValue("name", "") != "_id_").ToList();
				if(indexes.Count > 0)
				{
					foreach(BsonDocument x in indexes) { x.Remove("ns"); }
					BsonDocument ci = new() { { "createIndexes", i.Key }, { "indexes", new BsonArray(indexes) } };
					await _Database.RunCommandAsync<BsonDocument>(new BsonDocumentCommand<BsonDocument>(ci), cancellationToken: cancellationToken).ConfigureAwait(false);
					e.Indexes = indexes.Count;
				}
				rval.Add(e);
			}
		}
		catch(Exception ex)
		{
			Exception x = MongoDbException._Wrap(ex);
			if(ReferenceEquals(x, ex)) { throw; }
			throw x;
		}
		return rval;
	}
}



/// <summary>This class describes one collection of a dump or restore.</summary>
public sealed class MongoDbDumpEntry
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="collection">Collection name.</param>
	/// <param name="type">Collection type (<c>collection</c>, <c>view</c>, <c>timeseries</c>).</param>
	internal MongoDbDumpEntry(string collection, string type)
	{
		Collection = collection;
		Type = type;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the collection name.</summary>
	public string Collection
	{
		get;
	}


	/// <summary>Gets the collection type (<c>collection</c>, <c>view</c>, <c>timeseries</c>).</summary>
	public string Type
	{
		get;
	}


	/// <summary>Gets the number of documents written or restored (for time series: buckets).</summary>
	public long Documents
	{
		get; internal set;
	}


	/// <summary>Gets the number of indexes besides <c>_id</c>.</summary>
	public int Indexes
	{
		get; internal set;
	}


	/// <summary>Gets the number of documents that could not be restored (for example duplicate ids).</summary>
	public long Failed
	{
		get; internal set;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Returns the entry as a document.</summary>
	/// <returns>Returns the document.</returns>
	public BsonDocument ToDocument()
	{
		return new BsonDocument { { "collection", Collection }, { "type", Type }, { "documents", Documents }, { "indexes", Indexes }, { "failed", Failed } };
	}
}
