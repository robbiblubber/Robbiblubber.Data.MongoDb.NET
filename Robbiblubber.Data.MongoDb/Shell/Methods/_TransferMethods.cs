namespace Robbiblubber.Data.MongoDb.Shell.Methods;

using System.IO.Compression;
using System.Runtime.CompilerServices;

using MongoDB.Bson;



/// <summary>This class implements <c>export()</c> and <c>import()</c> on collections. Both need file access
/// (<see cref="MongoDbConnectionStringBuilder.AllowFileAccess"/>).</summary>
[MongoDbMethod(typeof(MongoDbShellCollection), "export", "import")]
internal sealed class _TransferMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the file format from an option value or the file extension.</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Option value, NULL if not given.</param>
	/// <param name="path">File path.</param>
	/// <returns>Returns the format.</returns>
	private static MongoDbFileFormat _Format(MongoDbMethodCall call, BsonValue? v, string path)
	{
		string f;
		if(v != null)
		{
			if(!v.IsString) { throw call.Error("format must be a string."); }
			f = v.AsString.ToLowerInvariant();
		}
		else
		{
			string p = (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? path[..^3] : path);
			f = Path.GetExtension(p).TrimStart('.').ToLowerInvariant();
		}
		return f switch
		{
			"csv" => MongoDbFileFormat.CSV,
			"tsv" => MongoDbFileFormat.TSV,
			"bson" => MongoDbFileFormat.BSON,
			"jsonarray" => MongoDbFileFormat.JSON_ARRAY,
			"json" or "jsonl" or "ndjson" or "" => MongoDbFileFormat.JSON,
			_ when (v == null) => MongoDbFileFormat.JSON,
			_ => throw call.Error("format must be one of 'json', 'jsonArray', 'csv', 'tsv', 'bson'.")
		};
	}


	/// <summary>Exports a collection.</summary>
	/// <param name="call">Call.</param>
	/// <param name="coll">Collection.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the result document.</returns>
	private static async Task<BsonDocument> _ExportAsync(MongoDbMethodCall call, MongoDbShellCollection coll, CancellationToken ct)
	{
		call.CheckArguments(1, 2);
		string path = _Options._Path(call, 0);
		BsonDocument o = (call.GetDocument(1, "options") ?? new BsonDocument());
		MongoDbExport x = new(call.Context.Connection, coll.Name, coll.Database.Name) { Format = _Format(call, o.GetValue("format", null), path) };
		bool gzip = path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
		foreach(BsonElement i in o)
		{
			BsonValue v = i.Value;
			switch(i.Name)
			{
				case "format":
					break;
				case "jsonArray":
					if(call.ToBoolean(v)) { x.Format = MongoDbFileFormat.JSON_ARRAY; }
					break;
				case "jsonFormat":
					x.JsonMode = (v.IsString ? v.AsString.ToLowerInvariant() : "") switch
					{
						"relaxed" => MongoDbJsonMode.RELAXED,
						"canonical" => MongoDbJsonMode.CANONICAL,
						"shell" => MongoDbJsonMode.SHELL,
						_ => throw call.Error("jsonFormat must be one of 'relaxed', 'canonical', 'shell'.")
					};
					break;
				case "pretty":
					x.Pretty = call.ToBoolean(v); break;
				case "fields":
					x.Fields = _Options._Strings(call, v, i.Name); break;
				case "query":
				case "filter":
					x.Filter = _Options._Document(call, v, i.Name); break;
				case "projection":
					x.Projection = _Options._Document(call, v, i.Name); break;
				case "sort":
					x.Sort = _Options._Document(call, v, i.Name); break;
				case "skip":
					x.Skip = _Options._Int(call, v, i.Name); break;
				case "limit":
					x.Limit = _Options._Int(call, v, i.Name); break;
				case "noHeaderLine":
					x.NoHeaderLine = call.ToBoolean(v); break;
				case "gzip":
					gzip = call.ToBoolean(v); break;
				default:
					throw _Options._Unknown(call, i.Name);
			}
		}

		long n;
		Stream f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true);
		await using(f.ConfigureAwait(false))
		{
			if(gzip)
			{
				GZipStream z = new(f, CompressionLevel.Optimal);
				await using ConfiguredAsyncDisposable zDispose = z.ConfigureAwait(false);
				n = await x.ExportAsync(z, null, ct).ConfigureAwait(false);
			}
			else { n = await x.ExportAsync(f, null, ct).ConfigureAwait(false); }
		}
		return new BsonDocument { { "collection", coll.Name }, { "format", x.Format.ToString().ToLowerInvariant() }, { "exported", n }, { "path", path } };
	}


	/// <summary>Imports into a collection.</summary>
	/// <param name="call">Call.</param>
	/// <param name="coll">Collection.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the result document.</returns>
	private static async Task<BsonDocument> _ImportAsync(MongoDbMethodCall call, MongoDbShellCollection coll, CancellationToken ct)
	{
		call.CheckArguments(1, 2);
		string path = _Options._Path(call, 0);
		BsonDocument o = (call.GetDocument(1, "options") ?? new BsonDocument());
		MongoDbImport x = new(call.Context.Connection, coll.Name, coll.Database.Name) { Format = _Format(call, o.GetValue("format", null), path) };
		if(x.Format == MongoDbFileFormat.JSON_ARRAY) { x.Format = MongoDbFileFormat.JSON; }
		bool headerline = true;
		foreach(BsonElement i in o)
		{
			BsonValue v = i.Value;
			switch(i.Name)
			{
				case "format":
				case "jsonArray":
					break;
				case "mode":
					x.Mode = (v.IsString ? v.AsString.ToLowerInvariant() : "") switch
					{
						"insert" => MongoDbImportMode.INSERT,
						"upsert" => MongoDbImportMode.UPSERT,
						"merge" => MongoDbImportMode.MERGE,
						"delete" => MongoDbImportMode.DELETE,
						_ => throw call.Error("mode must be one of 'insert', 'upsert', 'merge', 'delete'.")
					};
					break;
				case "upsertFields":
					x.UpsertFields = _Options._Strings(call, v, i.Name); break;
				case "drop":
					x.Drop = call.ToBoolean(v); break;
				case "stopOnError":
					x.StopOnError = call.ToBoolean(v); break;
				case "batchSize":
					x.BatchSize = _Options._Int(call, v, i.Name);
					if(x.BatchSize < 1) { throw call.Error("batchSize must be positive."); }
					break;
				case "fields":
					x.Fields = _Options._Strings(call, v, i.Name); break;
				case "headerline":
					headerline = call.ToBoolean(v); break;
				case "columnsHaveTypes":
					x.ColumnsHaveTypes = call.ToBoolean(v); break;
				case "ignoreBlanks":
					x.IgnoreBlanks = call.ToBoolean(v); break;
				default:
					throw _Options._Unknown(call, i.Name);
			}
		}
		if((x.Format is MongoDbFileFormat.CSV or MongoDbFileFormat.TSV) && (!headerline) && ((x.Fields == null) || (x.Fields.Count == 0)))
		{
			throw call.Error("Without a header line, CSV and TSV need the option fields.");
		}
		if(!File.Exists(path)) { throw call.Error("File '" + path + "' does not exist."); }

		MongoDbImportResult r;
		Stream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
		await using(f.ConfigureAwait(false))
		{
			if(path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
			{
				GZipStream z = new(f, CompressionMode.Decompress);
				await using ConfiguredAsyncDisposable zDispose = z.ConfigureAwait(false);
				r = await x.ImportAsync(z, null, ct).ConfigureAwait(false);
			}
			else { r = await x.ImportAsync(f, null, ct).ConfigureAwait(false); }
		}
		BsonDocument rval = new("collection", coll.Name);
		rval.AddRange(r.ToDocument());
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellCollection coll = call.GetTarget<MongoDbShellCollection>();
		return ((call.Name.ToLowerInvariant() == "export") ? await _ExportAsync(call, coll, cancellationToken).ConfigureAwait(false)
														   : await _ImportAsync(call, coll, cancellationToken).ConfigureAwait(false));
	}
}



/// <summary>This class implements <c>db.dump()</c> and <c>db.restore()</c> in the format of <c>mongodump</c>. Both need file
/// access (<see cref="MongoDbConnectionStringBuilder.AllowFileAccess"/>).</summary>
[MongoDbMethod(typeof(MongoDbShellDatabase), "dump", "restore")]
internal sealed class _DumpMethods: IMongoDbMethod
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbMethod                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public async ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
	{
		MongoDbShellDatabase db = call.GetTarget<MongoDbShellDatabase>();
		bool dump = (call.Name.ToLowerInvariant() == "dump");
		call.CheckArguments(1, 2);
		string path = _Options._Path(call, 0, "directory");
		MongoDbDump d = new(call.Context.Connection, db.Name);

		BsonDocument? o = call.GetDocument(1, "options");
		if(o != null)
		{
			foreach(BsonElement i in o)
			{
				switch(i.Name)
				{
					case "collections":
						d.Collections = _Options._Strings(call, i.Value, i.Name); break;
					case "gzip" when dump:
						d.Gzip = call.ToBoolean(i.Value); break;
					case "drop" when !dump:
						d.Drop = call.ToBoolean(i.Value); break;
					default:
						throw _Options._Unknown(call, i.Name);
				}
			}
		}

		List<MongoDbDumpEntry> r = (dump ? await d.DumpAsync(path, cancellationToken).ConfigureAwait(false) : await d.RestoreAsync(path, cancellationToken).ConfigureAwait(false));
		if(dump) { call.Context.RaiseMessage("dumped to " + Path.Combine(path, db.Name), call.Line); }
		return MongoDbResult.FromDocuments(r.Select(m => m.ToDocument()));
	}
}
