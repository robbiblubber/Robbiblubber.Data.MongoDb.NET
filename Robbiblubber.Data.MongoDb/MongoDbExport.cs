namespace Robbiblubber.Data.MongoDb;

using System.Text;
using System.Runtime.CompilerServices;

using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;



/// <summary>This class exports a collection into a stream as JSON, CSV, TSV or BSON. The formats match <c>mongoexport</c> and
/// <c>mongodump</c>, so the files can be read with <c>mongoimport</c> and <c>mongorestore</c> and vice versa. The export reads
/// in the session (and transaction) of the connection.</summary>
public sealed class MongoDbExport
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="connection">Open connection.</param>
	/// <param name="collection">Collection name.</param>
	/// <param name="database">Database name, NULL for the current database of the connection.</param>
	public MongoDbExport(MongoDbConnection connection, string collection, string? database = null)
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


	/// <summary>Gets or sets the file format.</summary>
	public MongoDbFileFormat Format
	{
		get; set;
	} = MongoDbFileFormat.JSON;


	/// <summary>Gets or sets the JSON notation.</summary>
	public MongoDbJsonMode JsonMode
	{
		get; set;
	} = MongoDbJsonMode.RELAXED;


	/// <summary>Gets or sets if JSON is indented.</summary>
	public bool Pretty
	{
		get; set;
	}


	/// <summary>Gets or sets the fields (dotted paths) to export. For CSV and TSV they are the columns; without fields the
	/// columns are the top-level fields of the first document. For JSON they become the projection, unless
	/// <see cref="Projection"/> is set.</summary>
	public IList<string>? Fields
	{
		get; set;
	}


	/// <summary>Gets or sets the filter.</summary>
	public BsonDocument? Filter
	{
		get; set;
	}


	/// <summary>Gets or sets the projection.</summary>
	public BsonDocument? Projection
	{
		get; set;
	}


	/// <summary>Gets or sets the sort order.</summary>
	public BsonDocument? Sort
	{
		get; set;
	}


	/// <summary>Gets or sets the number of documents to skip.</summary>
	public int Skip
	{
		get; set;
	}


	/// <summary>Gets or sets the maximum number of documents, 0 for all.</summary>
	public int Limit
	{
		get; set;
	}


	/// <summary>Gets or sets if CSV and TSV are written without a header line.</summary>
	public bool NoHeaderLine
	{
		get; set;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the JSON writer settings.</summary>
	/// <returns>Returns the settings.</returns>
	private JsonWriterSettings _JsonSettings()
	{
		return new JsonWriterSettings
		{
			OutputMode = JsonMode switch
			{
				MongoDbJsonMode.CANONICAL => JsonOutputMode.CanonicalExtendedJson,
				MongoDbJsonMode.SHELL => JsonOutputMode.Shell,
				_ => JsonOutputMode.RelaxedExtendedJson
			},
			Indent = Pretty
		};
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Exports the documents into a stream. The stream stays open.</summary>
	/// <param name="destination">Destination stream.</param>
	/// <param name="progress">Receives the number of documents written so far, NULL for none.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the number of exported documents.</returns>
	public async Task<long> ExportAsync(Stream destination, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(destination);

		IMongoCollection<BsonDocument> coll = Connection.Client.GetDatabase(DatabaseName).GetCollection<BsonDocument>(CollectionName);
		BsonDocument? projection = Projection;
		if((projection == null) && (Fields != null) && (Fields.Count > 0))
		{
			// CSV extracts the fields itself and projects the top-level fields; JSON projects the paths without overlaps
			bool csv = (Format is MongoDbFileFormat.CSV or MongoDbFileFormat.TSV);
			List<string> paths = (csv ? Fields.Select(m => m.Split('.')[0]).Distinct().ToList() : Fields.Distinct().ToList());
			projection = new BsonDocument();
			foreach(string i in paths)
			{
				if(!paths.Any(m => i.StartsWith(m + ".", StringComparison.Ordinal))) { projection[i] = 1; }
			}
			if(!Fields.Contains("_id")) { projection["_id"] = ((Format is MongoDbFileFormat.CSV or MongoDbFileFormat.TSV) ? 0 : 1); }
		}
		FindOptions<BsonDocument> o = new() { Projection = projection, Sort = Sort, Skip = ((Skip > 0) ? Skip : null), Limit = ((Limit > 0) ? Limit : null) };

		long rval = 0;
		try
		{
			using IAsyncCursor<BsonDocument> c = await coll.FindAsync(Connection.Session, Filter ?? new BsonDocument(), o, cancellationToken).ConfigureAwait(false);

			if(Format == MongoDbFileFormat.BSON)
			{
				while(await c.MoveNextAsync(cancellationToken).ConfigureAwait(false))
				{
					foreach(BsonDocument i in c.Current)
					{
						byte[] b = i.ToBson();
						await destination.WriteAsync(b, cancellationToken).ConfigureAwait(false);
						rval++;
					}
					progress?.Report(rval);
				}
				await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
				return rval;
			}

			StreamWriter w = new(destination, new UTF8Encoding(false), 65536, leaveOpen: true) { NewLine = "\n" };
			await using ConfiguredAsyncDisposable wDispose = w.ConfigureAwait(false);
			if(Format is MongoDbFileFormat.CSV or MongoDbFileFormat.TSV)
			{
				char sep = ((Format == MongoDbFileFormat.CSV) ? ',' : '\t');
				List<string>? fields = Fields?.ToList();
				while(await c.MoveNextAsync(cancellationToken).ConfigureAwait(false))
				{
					foreach(BsonDocument i in c.Current)
					{
						if(fields == null)
						{
							fields = i.Names.ToList();
						}
						if((rval == 0) && (!NoHeaderLine)) { await w.WriteLineAsync(string.Join(sep, fields.Select(m => _Csv._Quote(m, sep)))).ConfigureAwait(false); }
						await w.WriteLineAsync(string.Join(sep, fields.Select(m => _Csv._Quote(_Csv._Format(_Csv._Get(i, m)), sep)))).ConfigureAwait(false);
						rval++;
					}
					progress?.Report(rval);
				}
				if((rval == 0) && (!NoHeaderLine) && (fields != null)) { await w.WriteLineAsync(string.Join(sep, fields.Select(m => _Csv._Quote(m, sep)))).ConfigureAwait(false); }
			}
			else
			{
				JsonWriterSettings js = _JsonSettings();
				bool array = (Format == MongoDbFileFormat.JSON_ARRAY);
				if(array) { await w.WriteAsync('[').ConfigureAwait(false); }
				while(await c.MoveNextAsync(cancellationToken).ConfigureAwait(false))
				{
					foreach(BsonDocument i in c.Current)
					{
						if(array) { await w.WriteAsync((rval == 0) ? "\n" : ",\n").ConfigureAwait(false); }
						await w.WriteAsync(i.ToJson(js)).ConfigureAwait(false);
						if(!array) { await w.WriteAsync('\n').ConfigureAwait(false); }
						rval++;
					}
					progress?.Report(rval);
				}
				if(array) { await w.WriteAsync("\n]\n").ConfigureAwait(false); }
			}
			await w.FlushAsync(cancellationToken).ConfigureAwait(false);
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
