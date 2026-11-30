namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using System.Text;
using System.Text.RegularExpressions;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class implements <c>db.getGridFS()</c>.</summary>
[MongoDbMethod(typeof(MongoDbShellDatabase), "getGridFS")]
internal sealed class _GetGridFSMethod: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		call.CheckArguments(0, 2);
		MongoDbShellDatabase db = call.GetTarget<MongoDbShellDatabase>();
		BsonValue? b = call.GetValue(0);
		string bucket = (((b == null) || b.IsBsonNull) ? MongoDbGridFS.DEFAULT_BUCKET : call.GetRequiredString(0, "bucket name"));
		int chunk = MongoDbGridFS.DEFAULT_CHUNK_SIZE;
		BsonDocument? o = call.GetDocument(1, "options");
		if(o != null)
		{
			foreach(BsonElement i in o)
			{
				if(i.Name == "chunkSizeBytes") { chunk = _Options._Int(call, i.Value, i.Name); }
				else { throw _Options._Unknown(call, i.Name); }
			}
			if(chunk < 1) { throw call.Error("chunkSizeBytes must be positive."); }
		}
		return ValueTask.FromResult<object?>(new MongoDbShellGridFS(db, bucket, chunk));
	}
}



/// <summary>This class implements the GridFS methods of the shell. A file is given by its id or, as a string, by its name; a
/// name refers to the newest revision unless the option <c>revision</c> says otherwise.</summary>
[MongoDbMethod(typeof(MongoDbShellGridFS), "find", "list", "get", "put", "getFile", "putFile", "rename", "delete", "drop")]
internal sealed class _GridFSMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the revision option.</summary>
	/// <param name="call">Call.</param>
	/// <param name="o">Options.</param>
	/// <returns>Returns the revision.</returns>
	private static int _Revision(MongoDbMethodCall call, BsonDocument? o)
	{
		int rval = -1;
		if(o == null) { return rval; }
		foreach(BsonElement i in o)
		{
			if(i.Name == "revision") { rval = _Options._Int(call, i.Value, i.Name); }
			else { throw _Options._Unknown(call, i.Name); }
		}
		return rval;
	}


	/// <summary>Finds the file document for an id or name argument.</summary>
	/// <param name="call">Call.</param>
	/// <param name="fs">GridFS bucket.</param>
	/// <param name="v">Id or name.</param>
	/// <param name="revision">Revision for names.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the file document.</returns>
	/// <exception cref="MongoDbException">The file does not exist.</exception>
	private static async Task<BsonDocument> _FileAsync(MongoDbMethodCall call, MongoDbGridFS fs, BsonValue v, int revision, CancellationToken ct)
	{
		BsonDocument? rval = (v.IsString ? await fs.GetFileAsync(v.AsString, revision, ct).ConfigureAwait(false)
										 : await fs.GetFileAsync(v, ct).ConfigureAwait(false));
		return (rval ?? throw call.Error("File " + (v.IsString ? ("'" + v.AsString + "'") : v.ToString()) + " not found."));
	}


	/// <summary>Gets the upload options (<c>metadata</c>, <c>id</c>, <c>filename</c>).</summary>
	/// <param name="call">Call.</param>
	/// <param name="o">Options.</param>
	/// <param name="allowFilename">Determines if <c>filename</c> is allowed.</param>
	/// <returns>Returns the metadata, the id and the file name.</returns>
	private static (BsonDocument? Metadata, BsonValue? Id, string? Filename) _Upload(MongoDbMethodCall call, BsonDocument? o, bool allowFilename)
	{
		BsonDocument? meta = null;
		BsonValue? id = null;
		string? name = null;
		if(o != null)
		{
			foreach(BsonElement i in o)
			{
				switch(i.Name)
				{
					case "metadata":
						meta = _Options._Document(call, i.Value, i.Name); break;
					case "id":
					case "_id":
						id = i.Value; break;
					case "filename" when allowFilename:
						if(!i.Value.IsString) { throw call.Error("filename must be a string."); }
						name = i.Value.AsString;
						break;
					default:
						throw _Options._Unknown(call, i.Name);
				}
			}
		}
		return (meta, id, name);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbGridFS fs = call.GetTarget<MongoDbShellGridFS>().GridFS;
		switch(call.Name.ToLowerInvariant())
		{
			case "find":
			{
				call.CheckArguments(0, 2);
				BsonDocument? sort = null;
				int limit = 0;
				BsonDocument? o = call.GetDocument(1, "options");
				if(o != null)
				{
					foreach(BsonElement i in o)
					{
						if(i.Name == "sort") { sort = _Options._Document(call, i.Value, i.Name); }
						else if(i.Name == "limit") { limit = _Options._Int(call, i.Value, i.Name); }
						else { throw _Options._Unknown(call, i.Name); }
					}
				}
				BsonDocument? filter = call.GetDocument(0, "filter");
				return MongoDbResult.FromCursor(m => fs.FindAsync(filter, sort, limit, m));
			}

			case "list":
			{
				call.CheckArguments(0, 1);
				BsonValue? p = call.GetValue(0);
				BsonDocument filter = new();
				if((p != null) && (!p.IsBsonNull))
				{
					if(!p.IsString) { throw call.Error("The prefix must be a string."); }
					filter["filename"] = new BsonRegularExpression("^" + Regex.Escape(p.AsString));
				}
				BsonDocument proj = new() { { "_id", 1 }, { "filename", 1 }, { "length", 1 }, { "uploadDate", 1 } };
				IMongoCollection<BsonDocument> files = fs.FilesCollection;
				FindOptions<BsonDocument> fo = new() { Projection = proj, Sort = new BsonDocument { { "filename", 1 }, { "uploadDate", 1 } } };
				return MongoDbResult.FromCursor(m => files.FindAsync(filter, fo, m));
			}

			case "get":
			{
				call.CheckArguments(1, 2);
				BsonDocument f = await _FileAsync(call, fs, call.Arguments[0], _Revision(call, call.GetDocument(1, "options")), cancellationToken).ConfigureAwait(false);
				f["data"] = new BsonBinaryData(await fs.DownloadBytesAsync(f["_id"], cancellationToken).ConfigureAwait(false));
				return f;
			}

			case "put":
			{
				call.CheckArguments(2, 3);
				string name = call.GetRequiredString(0, "file name");
				BsonValue d = call.Arguments[1];
				byte[] data = (d.IsString ? Encoding.UTF8.GetBytes(d.AsString) : (d is BsonBinaryData bin) ? bin.Bytes : throw call.Error("The data must be BinData or a string."));
				(BsonDocument? meta, BsonValue? id, _) = _Upload(call, call.GetDocument(2, "options"), false);
				BsonValue fid = await fs.UploadAsync(name, data, meta, id, cancellationToken).ConfigureAwait(false);
				return await fs.GetFileAsync(fid, cancellationToken).ConfigureAwait(false);
			}

			case "putfile":
			{
				call.CheckArguments(1, 2);
				string path = _Options._Path(call, 0);
				(BsonDocument? meta, BsonValue? id, string? name) = _Upload(call, call.GetDocument(1, "options"), true);
				if(!File.Exists(path)) { throw call.Error("File '" + path + "' does not exist."); }
				BsonValue fid;
				FileStream s = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
				await using(s.ConfigureAwait(false))
				{
					fid = await fs.UploadAsync(name ?? Path.GetFileName(path), s, meta, id, cancellationToken).ConfigureAwait(false);
				}
				return await fs.GetFileAsync(fid, cancellationToken).ConfigureAwait(false);
			}

			case "getfile":
			{
				call.CheckArguments(1, 3);
				BsonValue? pv = call.GetValue(1);
				int revision = _Revision(call, call.GetDocument(2, "options"));
				_Options._CheckFileAccess(call);
				BsonDocument f = await _FileAsync(call, fs, call.Arguments[0], revision, cancellationToken).ConfigureAwait(false);
				string path = (((pv == null) || pv.IsBsonNull) ? Path.GetFullPath(Path.GetFileName(f["filename"].AsString)) : _Options._Path(call, 1));
				if(Directory.Exists(path)) { path = Path.Combine(path, Path.GetFileName(f["filename"].AsString)); }
				FileStream s = new(path, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true);
				await using(s.ConfigureAwait(false))
				{
					await fs.DownloadAsync(f["_id"], s, cancellationToken).ConfigureAwait(false);
				}
				return new BsonDocument { { "_id", f["_id"] }, { "filename", f["filename"] }, { "length", f["length"] }, { "path", path } };
			}

			case "rename":
			{
				call.CheckArguments(2, 2);
				string newName = call.GetRequiredString(1, "new file name");
				BsonValue v = call.Arguments[0];
				if(v.IsString) { return new BsonDocument("renamed", await fs.RenameAsync(v.AsString, newName, cancellationToken).ConfigureAwait(false)); }
				await _FileAsync(call, fs, v, -1, cancellationToken).ConfigureAwait(false);
				await fs.RenameAsync(v, newName, cancellationToken).ConfigureAwait(false);
				return new BsonDocument("renamed", 1);
			}

			case "delete":
			{
				call.CheckArguments(1, 1);
				BsonValue v = call.Arguments[0];
				if(v.IsString) { return new BsonDocument("deleted", await fs.DeleteAsync(v.AsString, cancellationToken).ConfigureAwait(false)); }
				await _FileAsync(call, fs, v, -1, cancellationToken).ConfigureAwait(false);
				await fs.DeleteAsync(v, cancellationToken).ConfigureAwait(false);
				return new BsonDocument("deleted", 1);
			}

			case "drop":
				call.CheckArguments(0, 0);
				await fs.DropAsync(cancellationToken).ConfigureAwait(false);
				return new BsonDocument("ok", 1);
		}
		throw call.Error("Unknown method.");
	}
}
