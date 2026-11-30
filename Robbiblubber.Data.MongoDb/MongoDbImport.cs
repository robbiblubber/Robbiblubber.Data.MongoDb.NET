namespace Robbiblubber.Data.MongoDb;

using System.Buffers.Binary;
using System.Text;

using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;



/// <summary>This class imports documents from a stream (JSON lines or array, CSV, TSV or BSON) into a collection, with the
/// modes of <c>mongoimport</c>. The documents are written in batches in the session (and transaction) of the connection.</summary>
public sealed class MongoDbImport
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private constants                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Maximum number of error messages kept in the result.</summary>
	private const int _MAX_ERRORS = 20;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Determines if the import uses the session of the connection.</summary>
	private bool _UseSession = true;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="connection">Open connection.</param>
	/// <param name="collection">Collection name.</param>
	/// <param name="database">Database name, NULL for the current database of the connection.</param>
	public MongoDbImport(MongoDbConnection connection, string collection, string? database = null)
	{
		ArgumentNullException.ThrowIfNull(connection);
		ArgumentException.ThrowIfNullOrWhiteSpace(collection);

		Connection = connection;
		CollectionName = collection;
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


	/// <summary>Gets the collection name.</summary>
	public string CollectionName
	{
		get;
	}


	/// <summary>Gets or sets the file format. <see cref="MongoDbFileFormat.JSON"/> also reads JSON arrays (detected by the
	/// first character).</summary>
	public MongoDbFileFormat Format
	{
		get; set;
	} = MongoDbFileFormat.JSON;


	/// <summary>Gets or sets the import mode.</summary>
	public MongoDbImportMode Mode
	{
		get; set;
	} = MongoDbImportMode.INSERT;


	/// <summary>Gets or sets the fields that identify existing documents for upsert, merge and delete (<c>_id</c> if not
	/// set).</summary>
	public IList<string>? UpsertFields
	{
		get; set;
	}


	/// <summary>Gets or sets if the collection is dropped before the import.</summary>
	public bool Drop
	{
		get; set;
	}


	/// <summary>Gets or sets if the import stops at the first failing document; otherwise failures are counted and the import
	/// goes on.</summary>
	public bool StopOnError
	{
		get; set;
	}


	/// <summary>Gets or sets the number of documents per write.</summary>
	public int BatchSize
	{
		get; set;
	} = 1000;


	/// <summary>Gets or sets the field names for CSV and TSV. If set, the first line is data, not a header.</summary>
	public IList<string>? Fields
	{
		get; set;
	}


	/// <summary>Gets or sets if CSV and TSV headers carry types (<c>name.string()</c>, <c>age.int32()</c>,
	/// <c>born.date_ms(yyyy-MM-dd)</c>), like <c>mongoimport --columnsHaveTypes</c>.</summary>
	public bool ColumnsHaveTypes
	{
		get; set;
	}


	/// <summary>Gets or sets if empty CSV and TSV cells are left out instead of imported as empty strings.</summary>
	public bool IgnoreBlanks
	{
		get; set;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Reads the documents of the stream.</summary>
	/// <param name="source">Source stream.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the documents.</returns>
	private IAsyncEnumerable<BsonDocument> _ReadAsync(Stream source, CancellationToken ct)
	{
		return Format switch
		{
			MongoDbFileFormat.BSON => _ReadBsonAsync(source, ct),
			MongoDbFileFormat.CSV => _ReadDelimitedAsync(source, ',', ct),
			MongoDbFileFormat.TSV => _ReadDelimitedAsync(source, '\t', ct),
			_ => _ReadJsonAsync(source, ct)
		};
	}


	/// <summary>Reads BSON documents.</summary>
	/// <param name="source">Source stream.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the documents.</returns>
	private static async IAsyncEnumerable<BsonDocument> _ReadBsonAsync(Stream source, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
	{
		byte[] len = new byte[4];
		while(true)
		{
			int n = await source.ReadAtLeastAsync(len, 4, false, ct).ConfigureAwait(false);
			if(n == 0) { yield break; }
			if(n < 4) { throw new MongoDbException("Unexpected end of BSON input."); }

			int size = BinaryPrimitives.ReadInt32LittleEndian(len);
			if((size < 5) || (size > 48 * 1024 * 1024)) { throw new MongoDbException("Invalid BSON document size " + size + "."); }
			byte[] doc = new byte[size];
			len.CopyTo(doc, 0);
			if(await source.ReadAtLeastAsync(doc.AsMemory(4), size - 4, false, ct).ConfigureAwait(false) < size - 4) { throw new MongoDbException("Unexpected end of BSON input."); }
			yield return BsonSerializer.Deserialize<BsonDocument>(doc);
		}
	}


	/// <summary>Reads JSON documents, one per line or as an array.</summary>
	/// <param name="source">Source stream.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the documents.</returns>
	private static async IAsyncEnumerable<BsonDocument> _ReadJsonAsync(Stream source, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
	{
		using StreamReader sr = new(source, Encoding.UTF8, true, 65536, leaveOpen: true);
		string? line;
		while(((line = await sr.ReadLineAsync(ct).ConfigureAwait(false)) != null) && (line.Trim().Length == 0)) {}
		if(line == null) { yield break; }

		if(line.TrimStart().StartsWith('['))
		{
			// arrays are parsed as a whole; the driver's JSON reader is synchronous
			string text = line + "\n" + await sr.ReadToEndAsync(ct).ConfigureAwait(false);
			using JsonReader jr = new(text);
			jr.ReadStartArray();
			while(jr.ReadBsonType() != BsonType.EndOfDocument)
			{
				ct.ThrowIfCancellationRequested();
				yield return BsonSerializer.Deserialize<BsonDocument>(jr);
			}
			jr.ReadEndArray();
			yield break;
		}

		// documents one after another (usually one per line, a document may span several lines)
		StringBuilder buf = new();
		int depth = 0;
		bool str = false, esc = false;
		char quote = '"';
		for(; line != null; line = await sr.ReadLineAsync(ct).ConfigureAwait(false))
		{
			foreach(char c in line)
			{
				if(str)
				{
					if(esc) { esc = false; }
					else if(c == '\\') { esc = true; }
					else if(c == quote) { str = false; }
				}
				else if(c is '"' or '\'') { str = true; quote = c; }
				else if(c == '{') { depth++; }
				else if(c == '}') { depth--; }
			}
			buf.Append(line).Append('\n');
			if((depth == 0) && (!str))
			{
				string t = buf.ToString().Trim();
				buf.Clear();
				if(t.Length > 0) { yield return BsonDocument.Parse(t); }
			}
		}
		if(buf.ToString().Trim().Length > 0) { throw new MongoDbException("Unexpected end of JSON input."); }
	}


	/// <summary>Reads CSV or TSV records as documents.</summary>
	/// <param name="source">Source stream.</param>
	/// <param name="separator">Separator.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the documents.</returns>
	private async IAsyncEnumerable<BsonDocument> _ReadDelimitedAsync(Stream source, char separator, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
	{
		using StreamReader sr = new(source, Encoding.UTF8, true, 65536, leaveOpen: true);
		List<(string Name, string Type, string Argument)> columns;
		long line = 1;
		if((Fields != null) && (Fields.Count > 0))
		{
			columns = Fields.Select(m => _Csv._ParseHeader(m, ColumnsHaveTypes)).ToList();
		}
		else
		{
			List<string>? header = await _Csv._ReadRecordAsync(sr, separator, ct).ConfigureAwait(false);
			if(header == null) { yield break; }
			columns = header.Select(m => _Csv._ParseHeader(m.Trim(), ColumnsHaveTypes)).ToList();
			line++;
		}

		List<string>? rec;
		while((rec = await _Csv._ReadRecordAsync(sr, separator, ct).ConfigureAwait(false)) != null)
		{
			if((rec.Count == 1) && (rec[0].Length == 0)) { line++; continue; }

			BsonDocument d = new();
			for(int i = 0; i < rec.Count; i++)
			{
				string name = ((i < columns.Count) ? columns[i].Name : ("field" + i));
				if(name.Length == 0) { continue; }
				if(IgnoreBlanks && (rec[i].Length == 0)) { continue; }
				BsonValue v;
				try
				{
					v = ((i < columns.Count) ? _Csv._Convert(rec[i], columns[i].Type, columns[i].Argument) : new BsonString(rec[i]));
				}
				catch(Exception ex) when (ex is FormatException or OverflowException)
				{
					throw new MongoDbException("Line " + line + ", column '" + name + "': " + ex.Message, ex);
				}
				_Csv._Set(d, name, v);
			}
			line++;
			yield return d;
		}
	}


	/// <summary>Creates the filter for a document from the upsert fields.</summary>
	/// <param name="d">Document.</param>
	/// <returns>Returns the filter, NULL if the document lacks an upsert field.</returns>
	private BsonDocument? _Filter(BsonDocument d)
	{
		BsonDocument rval = new();
		foreach(string i in ((UpsertFields is { Count: > 0 }) ? UpsertFields : ["_id"]))
		{
			BsonValue? v = _Csv._Get(d, i);
			if(v == null) { return null; }
			rval[i] = v;
		}
		return rval;
	}


	/// <summary>Creates the write model for a document.</summary>
	/// <param name="d">Document.</param>
	/// <returns>Returns the write model.</returns>
	/// <exception cref="MongoDbException">A document to delete lacks an upsert field.</exception>
	private WriteModel<BsonDocument> _Model(BsonDocument d)
	{
		if(Mode == MongoDbImportMode.INSERT) { return new InsertOneModel<BsonDocument>(d); }

		BsonDocument? f = _Filter(d);
		switch(Mode)
		{
			case MongoDbImportMode.UPSERT:
				if(f == null) { return new InsertOneModel<BsonDocument>(d); }
				return new ReplaceOneModel<BsonDocument>(f, d) { IsUpsert = true };
			case MongoDbImportMode.MERGE:
				if(f == null) { return new InsertOneModel<BsonDocument>(d); }
				BsonDocument set = new(d.Where(m => m.Name != "_id"));
				if(set.ElementCount == 0) { set = new BsonDocument(f.Where(m => m.Name != "_id")); }
				return (set.ElementCount == 0) ? new UpdateOneModel<BsonDocument>(f, new BsonDocument("$setOnInsert", new BsonDocument())) { IsUpsert = true }
											   : new UpdateOneModel<BsonDocument>(f, new BsonDocument("$set", set)) { IsUpsert = true };
			default:
				if(f == null) { throw new MongoDbException("A document to delete has no " + string.Join(", ", UpsertFields ?? ["_id"]) + "."); }
				return new DeleteOneModel<BsonDocument>(f);
		}
	}


	/// <summary>Writes a batch.</summary>
	/// <param name="coll">Collection.</param>
	/// <param name="batch">Batch.</param>
	/// <param name="result">Result to update.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns a task.</returns>
	private async Task _WriteAsync(IMongoCollection<BsonDocument> coll, List<WriteModel<BsonDocument>> batch, MongoDbImportResult result, CancellationToken ct)
	{
		if(batch.Count == 0) { return; }

		BulkWriteResult<BsonDocument> r;
		try
		{
			BulkWriteOptions o = new() { IsOrdered = StopOnError };
			r = await (_UseSession ? coll.BulkWriteAsync(Connection.Session, batch, o, ct) : coll.BulkWriteAsync(batch, o, ct)).ConfigureAwait(false);
		}
		catch(MongoBulkWriteException<BsonDocument> ex) when (ex.WriteConcernError == null)
		{
			r = ex.Result;
			result.Failed += ex.WriteErrors.Count;
			foreach(BulkWriteError i in ex.WriteErrors)
			{
				if(result._Errors.Count < _MAX_ERRORS) { result._Errors.Add(i.Message); }
			}
			if(StopOnError)
			{
				result._Add(r);
				throw new MongoDbException(ex.WriteErrors[0].Message + " (" + result.Inserted + " inserted before the error)", ex, ex.WriteErrors[0].Code, null, null);
			}
		}
		result._Add(r);
		batch.Clear();
	}



	/// <summary>Imports the documents of a stream.</summary>
	/// <param name="source">Source stream.</param>
	/// <param name="progress">Receives the number of documents read so far, NULL for none.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the result.</returns>
	private async Task<MongoDbImportResult> _ImportAsync(Stream source, IProgress<long>? progress, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(source);
		ArgumentOutOfRangeException.ThrowIfLessThan(BatchSize, 1);

		MongoDbImportResult rval = new();
		IMongoDatabase db = Connection.Client.GetDatabase(DatabaseName);
		IMongoCollection<BsonDocument> coll = db.GetCollection<BsonDocument>(CollectionName);
		try
		{
			if(Drop)
			{
				await (_UseSession ? db.DropCollectionAsync(Connection.Session, CollectionName, cancellationToken) : db.DropCollectionAsync(CollectionName, cancellationToken))
					  .ConfigureAwait(false);
			}

			List<WriteModel<BsonDocument>> batch = new();
			await foreach(BsonDocument i in _ReadAsync(source, cancellationToken).ConfigureAwait(false))
			{
				rval.Read++;
				batch.Add(_Model(i));
				if(batch.Count >= BatchSize)
				{
					await _WriteAsync(coll, batch, rval, cancellationToken).ConfigureAwait(false);
					progress?.Report(rval.Read);
				}
			}
			await _WriteAsync(coll, batch, rval, cancellationToken).ConfigureAwait(false);
			progress?.Report(rval.Read);
		}
		catch(Exception ex)
		{
			Exception x = MongoDbException._Wrap(ex);
			if(ReferenceEquals(x, ex)) { throw; }
			throw x;
		}
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Imports the documents of a stream. The stream stays open.</summary>
	/// <param name="source">Source stream.</param>
	/// <param name="progress">Receives the number of documents read so far, NULL for none.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the result.</returns>
	public Task<MongoDbImportResult> ImportAsync(Stream source, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
	{
		_UseSession = true;
		return _ImportAsync(source, progress, cancellationToken);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal methods                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Imports the documents of a stream without the session of the connection (for restore).</summary>
	/// <param name="source">Source stream.</param>
	/// <param name="useSession">Determines if the session of the connection is used.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the result.</returns>
	internal Task<MongoDbImportResult> _ImportAsync(Stream source, bool useSession, CancellationToken cancellationToken)
	{
		_UseSession = useSession;
		return _ImportAsync(source, null, cancellationToken);
	}

}



/// <summary>This class holds the result of an import.</summary>
public sealed class MongoDbImportResult
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal members                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Error messages.</summary>
	internal readonly List<string> _Errors = new();



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the number of documents read.</summary>
	public long Read
	{
		get; internal set;
	}


	/// <summary>Gets the number of inserted documents.</summary>
	public long Inserted
	{
		get; internal set;
	}


	/// <summary>Gets the number of matched documents (upsert, merge).</summary>
	public long Matched
	{
		get; internal set;
	}


	/// <summary>Gets the number of modified documents (upsert, merge).</summary>
	public long Modified
	{
		get; internal set;
	}


	/// <summary>Gets the number of documents inserted by upsert or merge.</summary>
	public long Upserted
	{
		get; internal set;
	}


	/// <summary>Gets the number of deleted documents.</summary>
	public long Deleted
	{
		get; internal set;
	}


	/// <summary>Gets the number of failed documents.</summary>
	public long Failed
	{
		get; internal set;
	}


	/// <summary>Gets the first error messages (at most 20).</summary>
	public IReadOnlyList<string> Errors
	{
		get { return _Errors; }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal methods                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Adds the counts of a bulk write.</summary>
	/// <param name="r">Bulk write result.</param>
	internal void _Add(BulkWriteResult<BsonDocument> r)
	{
		if(!r.IsAcknowledged) { return; }
		Inserted += r.InsertedCount;
		Matched += r.MatchedCount;
		Modified += r.ModifiedCount;
		Upserted += r.Upserts.Count;
		Deleted += r.DeletedCount;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Returns the result as a document.</summary>
	/// <returns>Returns the document.</returns>
	public BsonDocument ToDocument()
	{
		BsonDocument rval = new()
		{
			{ "read", Read }, { "inserted", Inserted }, { "matched", Matched }, { "modified", Modified }, { "upserted", Upserted },
			{ "deleted", Deleted }, { "failed", Failed }
		};
		if(_Errors.Count > 0) { rval.Add("errors", new BsonArray(_Errors)); }
		return rval;
	}
}
