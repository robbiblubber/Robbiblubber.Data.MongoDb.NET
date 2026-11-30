namespace Robbiblubber.Data.MongoDb;

using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.GridFS;



/// <summary>This class provides access to a GridFS bucket of a connection. Files are identified by their id (usually an
/// <see cref="ObjectId"/>, any BSON value is allowed) or by their name; several files with the same name are revisions, the
/// newest is revision -1, the oldest revision 0. GridFS does not take part in the session or transaction of the connection.
/// </summary>
public sealed class MongoDbGridFS
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public constants                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Default bucket name.</summary>
	public const string DEFAULT_BUCKET = "fs";

	/// <summary>Default chunk size in bytes (255 KiB).</summary>
	public const int DEFAULT_CHUNK_SIZE = 255 * 1024;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Bucket.</summary>
	private readonly GridFSBucket<BsonValue> _Bucket;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="connection">Open connection.</param>
	/// <param name="bucketName">Bucket name.</param>
	/// <param name="database">Database name, NULL for the current database of the connection.</param>
	/// <param name="chunkSize">Chunk size in bytes for new files.</param>
	public MongoDbGridFS(MongoDbConnection connection, string bucketName = DEFAULT_BUCKET, string? database = null, int chunkSize = DEFAULT_CHUNK_SIZE)
	{
		ArgumentNullException.ThrowIfNull(connection);
		ArgumentException.ThrowIfNullOrWhiteSpace(bucketName);
		ArgumentOutOfRangeException.ThrowIfLessThan(chunkSize, 1);

		Connection = connection;
		BucketName = bucketName;
		DatabaseName = (string.IsNullOrEmpty(database) ? connection.Database : database);
		ChunkSize = chunkSize;
		_Bucket = new GridFSBucket<BsonValue>(connection.Client.GetDatabase(DatabaseName), new GridFSBucketOptions { BucketName = bucketName, ChunkSizeBytes = chunkSize });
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


	/// <summary>Gets the bucket name.</summary>
	public string BucketName
	{
		get;
	}


	/// <summary>Gets the chunk size for new files.</summary>
	public int ChunkSize
	{
		get;
	}


	/// <summary>Gets the collection of file documents (<c>&lt;bucket&gt;.files</c>).</summary>
	public IMongoCollection<BsonDocument> FilesCollection
	{
		get { return Connection.Client.GetDatabase(DatabaseName).GetCollection<BsonDocument>(BucketName + ".files"); }
	}


	/// <summary>Gets the collection of chunks (<c>&lt;bucket&gt;.chunks</c>).</summary>
	public IMongoCollection<BsonDocument> ChunksCollection
	{
		get { return Connection.Client.GetDatabase(DatabaseName).GetCollection<BsonDocument>(BucketName + ".chunks"); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Runs a driver operation and converts its exceptions.</summary>
	/// <typeparam name="T">Result type.</typeparam>
	/// <param name="op">Operation.</param>
	/// <returns>Returns the result.</returns>
	private static async Task<T> _RunAsync<T>(Func<Task<T>> op)
	{
		try
		{
			return await op().ConfigureAwait(false);
		}
		catch(Exception ex)
		{
			Exception w = MongoDbException._Wrap(ex);
			if(ReferenceEquals(w, ex)) { throw; }
			throw w;
		}
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Uploads a file.</summary>
	/// <param name="filename">File name.</param>
	/// <param name="source">Stream with the content.</param>
	/// <param name="metadata">Metadata, NULL for none.</param>
	/// <param name="id">File id, NULL for a new <see cref="ObjectId"/>.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the file id.</returns>
	public Task<BsonValue> UploadAsync(string filename, Stream source, BsonDocument? metadata = null, BsonValue? id = null, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(filename);
		ArgumentNullException.ThrowIfNull(source);

		BsonValue fid = ((id == null) || id.IsBsonNull) ? ObjectId.GenerateNewId() : id;
		return _RunAsync(async () =>
		{
			await _Bucket.UploadFromStreamAsync(fid, filename, source, new GridFSUploadOptions { Metadata = metadata }, cancellationToken).ConfigureAwait(false);
			return fid;
		});
	}


	/// <summary>Uploads a file.</summary>
	/// <param name="filename">File name.</param>
	/// <param name="data">Content.</param>
	/// <param name="metadata">Metadata, NULL for none.</param>
	/// <param name="id">File id, NULL for a new <see cref="ObjectId"/>.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the file id.</returns>
	public async Task<BsonValue> UploadAsync(string filename, byte[] data, BsonDocument? metadata = null, BsonValue? id = null, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(data);
		using MemoryStream m = new(data, false);
		return await UploadAsync(filename, m, metadata, id, cancellationToken).ConfigureAwait(false);
	}


	/// <summary>Opens a stream to write a new file; the file exists when the stream is closed.</summary>
	/// <param name="filename">File name.</param>
	/// <param name="metadata">Metadata, NULL for none.</param>
	/// <param name="id">File id, NULL for a new <see cref="ObjectId"/>.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the stream.</returns>
	public async Task<Stream> OpenUploadStreamAsync(string filename, BsonDocument? metadata = null, BsonValue? id = null, CancellationToken cancellationToken = default)
	{
		BsonValue fid = ((id == null) || id.IsBsonNull) ? ObjectId.GenerateNewId() : id;
		return await _RunAsync(async () => (Stream) await _Bucket.OpenUploadStreamAsync(fid, filename, new GridFSUploadOptions { Metadata = metadata }, cancellationToken)
																 .ConfigureAwait(false)).ConfigureAwait(false);
	}


	/// <summary>Downloads a file into a stream.</summary>
	/// <param name="id">File id.</param>
	/// <param name="destination">Destination stream.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns a task.</returns>
	/// <exception cref="MongoDbException">The file does not exist.</exception>
	public Task DownloadAsync(BsonValue id, Stream destination, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(id);
		ArgumentNullException.ThrowIfNull(destination);
		return _RunAsync(async () => { await _Bucket.DownloadToStreamAsync(id, destination, null, cancellationToken).ConfigureAwait(false); return true; });
	}


	/// <summary>Downloads a file by name into a stream.</summary>
	/// <param name="filename">File name.</param>
	/// <param name="destination">Destination stream.</param>
	/// <param name="revision">Revision: -1 is the newest, 0 the oldest, -2 the second newest and so on.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns a task.</returns>
	/// <exception cref="MongoDbException">The file does not exist.</exception>
	public Task DownloadAsync(string filename, Stream destination, int revision = -1, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(filename);
		ArgumentNullException.ThrowIfNull(destination);
		return _RunAsync(async () =>
		{
			await _Bucket.DownloadToStreamByNameAsync(filename, destination, new GridFSDownloadByNameOptions { Revision = revision }, cancellationToken).ConfigureAwait(false);
			return true;
		});
	}


	/// <summary>Downloads a file into a byte array.</summary>
	/// <param name="id">File id.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the content.</returns>
	/// <exception cref="MongoDbException">The file does not exist.</exception>
	public Task<byte[]> DownloadBytesAsync(BsonValue id, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(id);
		return _RunAsync(() => _Bucket.DownloadAsBytesAsync(id, null, cancellationToken));
	}


	/// <summary>Opens a stream to read a file.</summary>
	/// <param name="id">File id.</param>
	/// <param name="seekable">Determines if the stream supports seeking.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the stream.</returns>
	/// <exception cref="MongoDbException">The file does not exist.</exception>
	public async Task<Stream> OpenDownloadStreamAsync(BsonValue id, bool seekable = false, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(id);
		return await _RunAsync(async () => (Stream) await _Bucket.OpenDownloadStreamAsync(id, new GridFSDownloadOptions { Seekable = seekable }, cancellationToken)
																 .ConfigureAwait(false)).ConfigureAwait(false);
	}


	/// <summary>Finds file documents.</summary>
	/// <param name="filter">Filter on the file documents (<c>_id</c>, <c>filename</c>, <c>length</c>, <c>uploadDate</c>,
	/// <c>metadata</c>), NULL for all files.</param>
	/// <param name="sort">Sort order, NULL for name and upload date.</param>
	/// <param name="limit">Maximum number of files, 0 for no limit.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns a cursor over the file documents.</returns>
	public Task<IAsyncCursor<BsonDocument>> FindAsync(BsonDocument? filter = null, BsonDocument? sort = null, int limit = 0, CancellationToken cancellationToken = default)
	{
		FindOptions<BsonDocument> o = new() { Sort = (sort ?? new BsonDocument { { "filename", 1 }, { "uploadDate", 1 } }) };
		if(limit > 0) { o.Limit = limit; }
		return _RunAsync(() => FilesCollection.FindAsync(filter ?? new BsonDocument(), o, cancellationToken));
	}


	/// <summary>Gets a file document by id.</summary>
	/// <param name="id">File id.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the file document or NULL if there is none.</returns>
	public async Task<BsonDocument?> GetFileAsync(BsonValue id, CancellationToken cancellationToken = default)
	{
		IAsyncCursor<BsonDocument> c = await FindAsync(new BsonDocument("_id", id), null, 1, cancellationToken).ConfigureAwait(false);
		return await c.FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
	}


	/// <summary>Gets a file document by name.</summary>
	/// <param name="filename">File name.</param>
	/// <param name="revision">Revision: -1 is the newest, 0 the oldest, -2 the second newest and so on.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the file document or NULL if there is none.</returns>
	public async Task<BsonDocument?> GetFileAsync(string filename, int revision = -1, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(filename);
		BsonDocument sort = new("uploadDate", (revision >= 0) ? 1 : -1);
		FindOptions<BsonDocument> o = new() { Sort = sort, Skip = ((revision >= 0) ? revision : (-revision - 1)), Limit = 1 };
		IAsyncCursor<BsonDocument> c = await _RunAsync(() => FilesCollection.FindAsync(new BsonDocument("filename", filename), o, cancellationToken)).ConfigureAwait(false);
		return await c.FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
	}


	/// <summary>Deletes a file with its chunks.</summary>
	/// <param name="id">File id.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns a task.</returns>
	/// <exception cref="MongoDbException">The file does not exist.</exception>
	public Task DeleteAsync(BsonValue id, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(id);
		return _RunAsync(async () => { await _Bucket.DeleteAsync(id, cancellationToken).ConfigureAwait(false); return true; });
	}


	/// <summary>Deletes all revisions of a file.</summary>
	/// <param name="filename">File name.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the number of deleted files.</returns>
	public async Task<int> DeleteAsync(string filename, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(filename);
		int rval = 0;
		foreach(BsonDocument i in await (await FindAsync(new BsonDocument("filename", filename), null, 0, cancellationToken).ConfigureAwait(false))
										 .ToListAsync(cancellationToken).ConfigureAwait(false))
		{
			await DeleteAsync(i["_id"], cancellationToken).ConfigureAwait(false);
			rval++;
		}
		return rval;
	}


	/// <summary>Renames a file.</summary>
	/// <param name="id">File id.</param>
	/// <param name="newFilename">New file name.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns a task.</returns>
	/// <exception cref="MongoDbException">The file does not exist.</exception>
	public Task RenameAsync(BsonValue id, string newFilename, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(id);
		ArgumentNullException.ThrowIfNull(newFilename);
		return _RunAsync(async () => { await _Bucket.RenameAsync(id, newFilename, cancellationToken).ConfigureAwait(false); return true; });
	}


	/// <summary>Renames all revisions of a file.</summary>
	/// <param name="filename">File name.</param>
	/// <param name="newFilename">New file name.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the number of renamed files.</returns>
	public async Task<long> RenameAsync(string filename, string newFilename, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(filename);
		ArgumentNullException.ThrowIfNull(newFilename);
		UpdateResult r = await _RunAsync(() => FilesCollection.UpdateManyAsync(new BsonDocument("filename", filename),
																				new BsonDocument("$set", new BsonDocument("filename", newFilename)),
																				cancellationToken: cancellationToken)).ConfigureAwait(false);
		return r.ModifiedCount;
	}


	/// <summary>Drops the bucket with all files.</summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns a task.</returns>
	public Task DropAsync(CancellationToken cancellationToken = default)
	{
		return _RunAsync(async () => { await _Bucket.DropAsync(cancellationToken).ConfigureAwait(false); return true; });
	}
}
