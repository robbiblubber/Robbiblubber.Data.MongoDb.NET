namespace Robbiblubber.Data.MongoDb;

using System.Data;
using System.Data.Common;
using System.Globalization;

using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;



/// <summary>This class provides the names of the schema collections of <see cref="MongoDbConnection.GetSchema(string)"/> that
/// are specific to MongoDB.</summary>
public static class MongoDbMetaDataCollectionNames
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public constants                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Databases. Restrictions: Name.</summary>
	public const string Databases = "Databases";

	/// <summary>Collections, views and time series collections. Restrictions: Database, Name, Type.</summary>
	public const string Collections = "Collections";

	/// <summary>Views. Restrictions: Database, Name.</summary>
	public const string Views = "Views";

	/// <summary>Indexes. Restrictions: Database, Collection, Name.</summary>
	public const string Indexes = "Indexes";

	/// <summary>Fields of indexes. Restrictions: Database, Collection, Index, Column.</summary>
	public const string IndexColumns = "IndexColumns";

	/// <summary>Top-level fields of collections and views, determined from a sample of documents. Restrictions: Database,
	/// Collection, Column.</summary>
	public const string Columns = "Columns";

	/// <summary>Users. Restrictions: Database, Name.</summary>
	public const string Users = "Users";

	/// <summary>Roles, including built-in roles. Restrictions: Database, Name.</summary>
	public const string Roles = "Roles";
}



/// <summary>This class implements the schema collections of <see cref="MongoDbConnection"/>.</summary>
/// <remarks>A missing Database restriction means the current database of the connection. System collections
/// (<c>system.*</c>) are only listed in Collections if they are requested by name. Document values (validators, pipelines,
/// index keys) are returned as relaxed Extended JSON.</remarks>
internal static class _Schema
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static members                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Schema collections with their restrictions.</summary>
	private static readonly (string Name, string[] Restrictions)[] _Collections =
	[
		(DbMetaDataCollectionNames.MetaDataCollections, []),
		(DbMetaDataCollectionNames.DataSourceInformation, []),
		(DbMetaDataCollectionNames.DataTypes, []),
		(DbMetaDataCollectionNames.Restrictions, []),
		(MongoDbMetaDataCollectionNames.Databases, ["Name"]),
		(MongoDbMetaDataCollectionNames.Collections, ["Database", "Name", "Type"]),
		(MongoDbMetaDataCollectionNames.Views, ["Database", "Name"]),
		(MongoDbMetaDataCollectionNames.Indexes, ["Database", "Collection", "Name"]),
		(MongoDbMetaDataCollectionNames.IndexColumns, ["Database", "Collection", "Index", "Column"]),
		(MongoDbMetaDataCollectionNames.Columns, ["Database", "Collection", "Column"]),
		(MongoDbMetaDataCollectionNames.Users, ["Database", "Name"]),
		(MongoDbMetaDataCollectionNames.Roles, ["Database", "Name"])
	];

	/// <summary>BSON types: type name, BSON type, .NET type, literal format.</summary>
	private static readonly (string Name, BsonType Type, Type DataType, string Format)[] _Types =
	[
		("double", BsonType.Double, typeof(double), "{0}"),
		("string", BsonType.String, typeof(string), "'{0}'"),
		("object", BsonType.Document, typeof(BsonDocument), "{{ {0} }}"),
		("array", BsonType.Array, typeof(BsonArray), "[{0}]"),
		("binData", BsonType.Binary, typeof(byte[]), "BinData({0})"),
		("uuid", BsonType.Binary, typeof(Guid), "UUID('{0}')"),
		("objectId", BsonType.ObjectId, typeof(ObjectId), "ObjectId('{0}')"),
		("bool", BsonType.Boolean, typeof(bool), "{0}"),
		("date", BsonType.DateTime, typeof(DateTime), "ISODate('{0}')"),
		("null", BsonType.Null, typeof(DBNull), "null"),
		("regex", BsonType.RegularExpression, typeof(BsonRegularExpression), "/{0}/"),
		("javascript", BsonType.JavaScript, typeof(BsonJavaScript), "Code('{0}')"),
		("int", BsonType.Int32, typeof(int), "{0}"),
		("timestamp", BsonType.Timestamp, typeof(BsonTimestamp), "Timestamp({0})"),
		("long", BsonType.Int64, typeof(long), "NumberLong('{0}')"),
		("decimal", BsonType.Decimal128, typeof(decimal), "NumberDecimal('{0}')"),
		("minKey", BsonType.MinKey, typeof(BsonMinKey), "MinKey"),
		("maxKey", BsonType.MaxKey, typeof(BsonMaxKey), "MaxKey")
	];

	/// <summary>JSON settings for document values.</summary>
	private static readonly JsonWriterSettings _JsonSettings = new() { OutputMode = JsonOutputMode.RelaxedExtendedJson };



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a table.</summary>
	/// <param name="name">Table name.</param>
	/// <param name="columns">Columns.</param>
	/// <returns>Returns the table.</returns>
	private static DataTable _Table(string name, params (string Name, Type Type)[] columns)
	{
		DataTable rval = new(name) { Locale = CultureInfo.InvariantCulture };
		foreach((string Name, Type Type) i in columns) { rval.Columns.Add(i.Name, i.Type); }
		return rval;
	}


	/// <summary>Adds a row to a table.</summary>
	/// <param name="table">Table.</param>
	/// <param name="values">Values (NULL becomes DBNull).</param>
	private static void _Add(DataTable table, params object?[] values)
	{
		table.Rows.Add(values.Select(m => m ?? DBNull.Value).ToArray());
	}


	/// <summary>Returns if a value matches a restriction.</summary>
	/// <param name="restriction">Restriction, NULL or empty for all values.</param>
	/// <param name="value">Value.</param>
	/// <returns>Returns TRUE if the value matches, otherwise returns FALSE.</returns>
	private static bool _Match(string? restriction, string? value)
	{
		return (string.IsNullOrEmpty(restriction) || (restriction == value));
	}


	/// <summary>Converts a BSON value to JSON.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns the JSON text, NULL if the value is missing or null.</returns>
	private static string? _Json(BsonValue? value)
	{
		if((value == null) || value.IsBsonNull) { return null; }
		return value.ToJson(_JsonSettings);
	}


	/// <summary>Gets a restriction.</summary>
	/// <param name="r">Restrictions.</param>
	/// <param name="index">Index.</param>
	/// <returns>Returns the restriction, NULL if it is not set.</returns>
	private static string? _R(string?[] r, int index)
	{
		return (((index < r.Length) && (!string.IsNullOrEmpty(r[index]))) ? r[index] : null);
	}


	/// <summary>Normalizes a server version (<c>8.0.4</c> becomes <c>08.00.0004</c>).</summary>
	/// <param name="version">Version.</param>
	/// <returns>Returns the normalized version.</returns>
	private static string _NormalizeVersion(string version)
	{
		string[] p = version.Split('.', '-', '+');
		int Part(int i) => (((i < p.Length) && int.TryParse(p[i], NumberStyles.None, CultureInfo.InvariantCulture, out int n)) ? n : 0);
		return Part(0).ToString("00", CultureInfo.InvariantCulture) + "." + Part(1).ToString("00", CultureInfo.InvariantCulture) + "." +
			   Part(2).ToString("0000", CultureInfo.InvariantCulture);
	}


	/// <summary>Gets the collection information of a database.</summary>
	/// <param name="cn">Connection.</param>
	/// <param name="database">Database name.</param>
	/// <param name="name">Collection name, NULL for all.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the information documents, sorted by name.</returns>
	private static async Task<List<BsonDocument>> _ListCollectionsAsync(MongoDbConnection cn, string database, string? name, CancellationToken ct)
	{
		ListCollectionsOptions o = new() { Filter = ((name == null) ? new BsonDocument() : new BsonDocument("name", name)) };
		IAsyncCursor<BsonDocument> c = await cn.Client.GetDatabase(database).ListCollectionsAsync(cn.Session, o, ct).ConfigureAwait(false);
		return (await c.ToListAsync(ct).ConfigureAwait(false)).OrderBy(m => m.GetValue("name", "").AsString, StringComparer.Ordinal).ToList();
	}


	/// <summary>Runs a command.</summary>
	/// <param name="cn">Connection.</param>
	/// <param name="database">Database name.</param>
	/// <param name="command">Command.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the result.</returns>
	private static Task<BsonDocument> _RunAsync(MongoDbConnection cn, string database, BsonDocument command, CancellationToken ct)
	{
		return cn.Client.GetDatabase(database).RunCommandAsync<BsonDocument>(cn.Session, new BsonDocumentCommand<BsonDocument>(command), cancellationToken: ct);
	}


	/// <summary>Gets the type of an index from its keys.</summary>
	/// <param name="keys">Key document.</param>
	/// <returns>Returns the type (<c>regular</c>, <c>text</c>, <c>2dsphere</c>, <c>2d</c>, <c>hashed</c>, <c>wildcard</c>).</returns>
	private static string _IndexType(BsonDocument keys)
	{
		foreach(BsonElement i in keys)
		{
			if(i.Name.EndsWith("$**", StringComparison.Ordinal)) { return "wildcard"; }
			if(i.Value.IsString) { return i.Value.AsString; }
		}
		return "regular";
	}


	/// <summary>Creates the MetaDataCollections table.</summary>
	/// <returns>Returns the table.</returns>
	private static DataTable _MetaDataCollections()
	{
		DataTable rval = _Table(DbMetaDataCollectionNames.MetaDataCollections, (DbMetaDataColumnNames.CollectionName, typeof(string)),
								(DbMetaDataColumnNames.NumberOfRestrictions, typeof(int)), (DbMetaDataColumnNames.NumberOfIdentifierParts, typeof(int)));
		foreach((string Name, string[] Restrictions) i in _Collections) { _Add(rval, i.Name, i.Restrictions.Length, i.Restrictions.Length); }
		return rval;
	}


	/// <summary>Creates the Restrictions table.</summary>
	/// <returns>Returns the table.</returns>
	private static DataTable _Restrictions()
	{
		DataTable rval = _Table(DbMetaDataCollectionNames.Restrictions, ("CollectionName", typeof(string)), ("RestrictionName", typeof(string)),
								("RestrictionDefault", typeof(string)), ("RestrictionNumber", typeof(int)));
		foreach((string Name, string[] Restrictions) i in _Collections)
		{
			for(int k = 0; k < i.Restrictions.Length; k++) { _Add(rval, i.Name, i.Restrictions[k], null, (k + 1)); }
		}
		return rval;
	}


	/// <summary>Creates the DataSourceInformation table.</summary>
	/// <param name="cn">Connection.</param>
	/// <returns>Returns the table.</returns>
	private static DataTable _DataSourceInformation(MongoDbConnection cn)
	{
		DataTable rval = _Table(DbMetaDataCollectionNames.DataSourceInformation,
								(DbMetaDataColumnNames.CompositeIdentifierSeparatorPattern, typeof(string)),
								(DbMetaDataColumnNames.DataSourceProductName, typeof(string)),
								(DbMetaDataColumnNames.DataSourceProductVersion, typeof(string)),
								(DbMetaDataColumnNames.DataSourceProductVersionNormalized, typeof(string)),
								(DbMetaDataColumnNames.GroupByBehavior, typeof(GroupByBehavior)),
								(DbMetaDataColumnNames.IdentifierPattern, typeof(string)),
								(DbMetaDataColumnNames.IdentifierCase, typeof(IdentifierCase)),
								(DbMetaDataColumnNames.OrderByColumnsInSelect, typeof(bool)),
								(DbMetaDataColumnNames.ParameterMarkerFormat, typeof(string)),
								(DbMetaDataColumnNames.ParameterMarkerPattern, typeof(string)),
								(DbMetaDataColumnNames.ParameterNameMaxLength, typeof(int)),
								(DbMetaDataColumnNames.ParameterNamePattern, typeof(string)),
								(DbMetaDataColumnNames.QuotedIdentifierPattern, typeof(string)),
								(DbMetaDataColumnNames.QuotedIdentifierCase, typeof(IdentifierCase)),
								(DbMetaDataColumnNames.StatementSeparatorPattern, typeof(string)),
								(DbMetaDataColumnNames.StringLiteralPattern, typeof(string)),
								(DbMetaDataColumnNames.SupportedJoinOperators, typeof(SupportedJoinOperators)));
		_Add(rval, @"\.", "MongoDB", cn.ServerVersion, _NormalizeVersion(cn.ServerVersion), GroupByBehavior.Unrelated, "^[A-Za-z_$][A-Za-z0-9_$]*$",
			 IdentifierCase.Sensitive, false, "@{0}", "@[A-Za-z_][A-Za-z0-9_]*", 128, "^[A-Za-z_][A-Za-z0-9_]*$", "'(([^'\\\\]|\\\\.)*)'",
			 IdentifierCase.Sensitive, ";", "('([^'\\\\]|\\\\.)*'|\"([^\"\\\\]|\\\\.)*\")", SupportedJoinOperators.None);
		return rval;
	}


	/// <summary>Creates the DataTypes table.</summary>
	/// <returns>Returns the table.</returns>
	private static DataTable _DataTypes()
	{
		DataTable rval = _Table(DbMetaDataCollectionNames.DataTypes, (DbMetaDataColumnNames.TypeName, typeof(string)),
								(DbMetaDataColumnNames.ProviderDbType, typeof(int)), (DbMetaDataColumnNames.DataType, typeof(string)),
								(DbMetaDataColumnNames.CreateFormat, typeof(string)), (DbMetaDataColumnNames.IsBestMatch, typeof(bool)),
								(DbMetaDataColumnNames.IsCaseSensitive, typeof(bool)), (DbMetaDataColumnNames.IsFixedLength, typeof(bool)),
								(DbMetaDataColumnNames.IsLong, typeof(bool)), (DbMetaDataColumnNames.IsNullable, typeof(bool)),
								(DbMetaDataColumnNames.IsSearchable, typeof(bool)), (DbMetaDataColumnNames.IsSearchableWithLike, typeof(bool)),
								(DbMetaDataColumnNames.IsLiteralSupported, typeof(bool)));
		foreach((string Name, BsonType Type, Type DataType, string Format) i in _Types)
		{
			bool fixedLength = i.Type is BsonType.Double or BsonType.ObjectId or BsonType.Boolean or BsonType.DateTime or BsonType.Int32 or BsonType.Timestamp
										 or BsonType.Int64 or BsonType.Decimal128;
			bool isLong = i.Type is BsonType.Document or BsonType.Array or BsonType.String or BsonType.JavaScript || (i.Name == "binData");
			_Add(rval, i.Name, (int) i.Type, i.DataType.FullName, i.Format, (i.Name != "uuid"), (i.Type == BsonType.String), fixedLength, isLong, true,
				 true, (i.Type == BsonType.String), true);
		}
		return rval;
	}


	/// <summary>Creates the Databases table.</summary>
	/// <param name="cn">Connection.</param>
	/// <param name="r">Restrictions.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the table.</returns>
	private static async Task<DataTable> _DatabasesAsync(MongoDbConnection cn, string?[] r, CancellationToken ct)
	{
		DataTable rval = _Table(MongoDbMetaDataCollectionNames.Databases, ("Name", typeof(string)), ("SizeOnDisk", typeof(long)), ("Empty", typeof(bool)));
		IAsyncCursor<BsonDocument> c = await cn.Client.ListDatabasesAsync(cn.Session, ct).ConfigureAwait(false);
		foreach(BsonDocument i in (await c.ToListAsync(ct).ConfigureAwait(false)).OrderBy(m => m["name"].AsString, StringComparer.Ordinal))
		{
			string name = i["name"].AsString;
			if(!_Match(_R(r, 0), name)) { continue; }
			_Add(rval, name, i.GetValue("sizeOnDisk", 0).ToInt64(), i.GetValue("empty", false).ToBoolean());
		}
		return rval;
	}


	/// <summary>Creates the Collections or Views table.</summary>
	/// <param name="cn">Connection.</param>
	/// <param name="r">Restrictions.</param>
	/// <param name="views">Determines if the Views table is created.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the table.</returns>
	private static async Task<DataTable> _CollectionsAsync(MongoDbConnection cn, string?[] r, bool views, CancellationToken ct)
	{
		string db = (_R(r, 0) ?? cn.Database);
		DataTable rval = (views ? _Table(MongoDbMetaDataCollectionNames.Views, ("Database", typeof(string)), ("Name", typeof(string)), ("ViewOn", typeof(string)),
										 ("Pipeline", typeof(string)))
								: _Table(MongoDbMetaDataCollectionNames.Collections, ("Database", typeof(string)), ("Name", typeof(string)), ("Type", typeof(string)),
										 ("Capped", typeof(bool)), ("ReadOnly", typeof(bool)), ("Uuid", typeof(Guid)), ("Validator", typeof(string)),
										 ("ValidationLevel", typeof(string)), ("ValidationAction", typeof(string)), ("Options", typeof(string))));

		foreach(BsonDocument i in await _ListCollectionsAsync(cn, db, _R(r, 1), ct).ConfigureAwait(false))
		{
			string name = i["name"].AsString, type = i.GetValue("type", "collection").AsString;
			BsonDocument o = i.GetValue("options", new BsonDocument()).AsBsonDocument;
			if(views)
			{
				if(type != "view") { continue; }
				_Add(rval, db, name, o.GetValue("viewOn", BsonNull.Value).IsString ? o["viewOn"].AsString : null, _Json(o.GetValue("pipeline", BsonNull.Value)));
				continue;
			}

			if((_R(r, 1) == null) && name.StartsWith("system.", StringComparison.Ordinal)) { continue; }
			if(!_Match(_R(r, 2), type)) { continue; }
			BsonDocument info = i.GetValue("info", new BsonDocument()).AsBsonDocument;
			BsonValue uuid = info.GetValue("uuid", BsonNull.Value);
			_Add(rval, db, name, type, o.GetValue("capped", false).ToBoolean(), info.GetValue("readOnly", false).ToBoolean(),
				 ((uuid is BsonBinaryData b) && (b.Bytes.Length == 16) ? b.ToGuid(GuidRepresentation.Standard) : null),
				 _Json(o.GetValue("validator", BsonNull.Value)), (o.GetValue("validationLevel", BsonNull.Value) as BsonString)?.Value,
				 (o.GetValue("validationAction", BsonNull.Value) as BsonString)?.Value, ((o.ElementCount == 0) ? null : _Json(o)));
		}
		return rval;
	}


	/// <summary>Creates the Indexes or IndexColumns table.</summary>
	/// <param name="cn">Connection.</param>
	/// <param name="r">Restrictions.</param>
	/// <param name="columns">Determines if the IndexColumns table is created.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the table.</returns>
	private static async Task<DataTable> _IndexesAsync(MongoDbConnection cn, string?[] r, bool columns, CancellationToken ct)
	{
		string db = (_R(r, 0) ?? cn.Database);
		DataTable rval = (columns ? _Table(MongoDbMetaDataCollectionNames.IndexColumns, ("Database", typeof(string)), ("Collection", typeof(string)),
										   ("Index", typeof(string)), ("Column", typeof(string)), ("Ordinal", typeof(int)), ("Key", typeof(string)),
										   ("IsDescending", typeof(bool)))
								  : _Table(MongoDbMetaDataCollectionNames.Indexes, ("Database", typeof(string)), ("Collection", typeof(string)),
										   ("Name", typeof(string)), ("Keys", typeof(string)), ("Type", typeof(string)), ("Unique", typeof(bool)),
										   ("Sparse", typeof(bool)), ("Hidden", typeof(bool)), ("PartialFilter", typeof(string)),
										   ("ExpireAfterSeconds", typeof(long)), ("Version", typeof(int))));

		foreach(BsonDocument i in await _ListCollectionsAsync(cn, db, _R(r, 1), ct).ConfigureAwait(false))
		{
			if(i.GetValue("type", "collection").AsString == "view") { continue; }
			string coll = i["name"].AsString;
			IAsyncCursor<BsonDocument> c = await cn.Client.GetDatabase(db).GetCollection<BsonDocument>(coll).Indexes.ListAsync(cn.Session, ct).ConfigureAwait(false);
			foreach(BsonDocument x in await c.ToListAsync(ct).ConfigureAwait(false))
			{
				string name = x.GetValue("name", "").AsString;
				if(!_Match(_R(r, 2), name)) { continue; }
				BsonDocument keys = x.GetValue("key", new BsonDocument()).AsBsonDocument;

				if(columns)
				{
					int n = 0;
					foreach(BsonElement k in keys)
					{
						n++;
						if(!_Match(_R(r, 3), k.Name)) { continue; }
						_Add(rval, db, coll, name, k.Name, n, (k.Value.IsString ? k.Value.AsString : k.Value.ToString()), (k.Value.IsNumeric && (k.Value.ToDouble() < 0)));
					}
					continue;
				}

				BsonValue ttl = x.GetValue("expireAfterSeconds", BsonNull.Value);
				_Add(rval, db, coll, name, _Json(keys), _IndexType(keys), x.GetValue("unique", false).ToBoolean(), x.GetValue("sparse", false).ToBoolean(),
					 x.GetValue("hidden", false).ToBoolean(), _Json(x.GetValue("partialFilterExpression", BsonNull.Value)), (ttl.IsNumeric ? ttl.ToInt64() : null),
					 (x.GetValue("v", BsonNull.Value).IsNumeric ? x["v"].ToInt32() : null));
			}
		}
		return rval;
	}


	/// <summary>Creates the Columns table from a sample of the documents of each collection.</summary>
	/// <param name="cn">Connection.</param>
	/// <param name="r">Restrictions.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the table.</returns>
	private static async Task<DataTable> _ColumnsAsync(MongoDbConnection cn, string?[] r, CancellationToken ct)
	{
		string db = (_R(r, 0) ?? cn.Database);
		int sampleSize = cn._Settings.SchemaSampleSize;
		DataTable rval = _Table(MongoDbMetaDataCollectionNames.Columns, ("Database", typeof(string)), ("Collection", typeof(string)), ("Name", typeof(string)),
								("Ordinal", typeof(int)), ("DataType", typeof(string)), ("BsonTypes", typeof(string)), ("Occurrences", typeof(int)),
								("SampleSize", typeof(int)), ("IsNullable", typeof(bool)), ("IsKey", typeof(bool)));

		foreach(BsonDocument i in await _ListCollectionsAsync(cn, db, _R(r, 1), ct).ConfigureAwait(false))
		{
			string coll = i["name"].AsString;
			if(coll.StartsWith("system.", StringComparison.Ordinal)) { continue; }

			IAsyncCursor<BsonDocument> c = await cn.Client.GetDatabase(db).GetCollection<BsonDocument>(coll)
												   .FindAsync(cn.Session, new BsonDocument(), new FindOptions<BsonDocument, BsonDocument>() { Limit = sampleSize },
															  ct).ConfigureAwait(false);
			List<BsonDocument> docs = await c.ToListAsync(ct).ConfigureAwait(false);

			List<string> order = new();
			Dictionary<string, (Type? Type, SortedSet<string> BsonTypes, int Count, bool Null)> fields = new(StringComparer.Ordinal);
			foreach(BsonDocument d in docs)
			{
				foreach(BsonElement e in d)
				{
					if(!fields.TryGetValue(e.Name, out var f))
					{
						f = (null, new SortedSet<string>(StringComparer.Ordinal), 0, false);
						order.Add(e.Name);
					}
					object v = _Values._FromBson(e.Value);
					if(v is DBNull) { f.Null = true; }
					else
					{
						f.Type = MongoDbDataReader._Unify(f.Type, v.GetType());
						f.BsonTypes.Add(_Values._GetTypeName(e.Value.BsonType));
					}
					f.Count++;
					fields[e.Name] = f;
				}
			}

			if(order.Remove("_id")) { order.Insert(0, "_id"); }
			for(int k = 0; k < order.Count; k++)
			{
				if(!_Match(_R(r, 2), order[k])) { continue; }
				var f = fields[order[k]];
				_Add(rval, db, coll, order[k], (k + 1), (f.Type ?? typeof(object)).FullName, string.Join(",", f.BsonTypes), f.Count, docs.Count,
					 (f.Null || (f.Count < docs.Count)), (order[k] == "_id"));
			}
		}
		return rval;
	}


	/// <summary>Creates the Users table.</summary>
	/// <param name="cn">Connection.</param>
	/// <param name="r">Restrictions.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the table.</returns>
	private static async Task<DataTable> _UsersAsync(MongoDbConnection cn, string?[] r, CancellationToken ct)
	{
		string db = (_R(r, 0) ?? cn.Database);
		DataTable rval = _Table(MongoDbMetaDataCollectionNames.Users, ("Database", typeof(string)), ("Name", typeof(string)), ("UserId", typeof(Guid)),
								("Roles", typeof(string)), ("Mechanisms", typeof(string)));
		BsonDocument res = await _RunAsync(cn, db, new BsonDocument("usersInfo", ((_R(r, 1) == null) ? new BsonInt32(1) : new BsonString(_R(r, 1)!))), ct)
								 .ConfigureAwait(false);
		foreach(BsonDocument i in res.GetValue("users", new BsonArray()).AsBsonArray.OfType<BsonDocument>().OrderBy(m => m.GetValue("user", "").AsString, StringComparer.Ordinal))
		{
			BsonValue id = i.GetValue("userId", BsonNull.Value);
			_Add(rval, i.GetValue("db", db).AsString, i.GetValue("user", "").AsString,
				 (((id is BsonBinaryData b) && (b.Bytes.Length == 16)) ? b.ToGuid(GuidRepresentation.Standard) : null),
				 string.Join(", ", i.GetValue("roles", new BsonArray()).AsBsonArray.OfType<BsonDocument>().Select(m => m.GetValue("role", "").AsString + "@" + m.GetValue("db", "").AsString)),
				 string.Join(", ", i.GetValue("mechanisms", new BsonArray()).AsBsonArray.Select(m => m.ToString())));
		}
		return rval;
	}


	/// <summary>Creates the Roles table.</summary>
	/// <param name="cn">Connection.</param>
	/// <param name="r">Restrictions.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the table.</returns>
	private static async Task<DataTable> _RolesAsync(MongoDbConnection cn, string?[] r, CancellationToken ct)
	{
		string db = (_R(r, 0) ?? cn.Database);
		DataTable rval = _Table(MongoDbMetaDataCollectionNames.Roles, ("Database", typeof(string)), ("Name", typeof(string)), ("IsBuiltin", typeof(bool)),
								("Roles", typeof(string)));
		BsonDocument cmd = new() { { "rolesInfo", ((_R(r, 1) == null) ? new BsonInt32(1) : new BsonString(_R(r, 1)!)) }, { "showBuiltinRoles", true } };
		BsonDocument res = await _RunAsync(cn, db, cmd, ct).ConfigureAwait(false);
		foreach(BsonDocument i in res.GetValue("roles", new BsonArray()).AsBsonArray.OfType<BsonDocument>().OrderBy(m => m.GetValue("role", "").AsString, StringComparer.Ordinal))
		{
			_Add(rval, i.GetValue("db", db).AsString, i.GetValue("role", "").AsString, i.GetValue("isBuiltin", false).ToBoolean(),
				 string.Join(", ", i.GetValue("roles", new BsonArray()).AsBsonArray.OfType<BsonDocument>().Select(m => m.GetValue("role", "").AsString + "@" + m.GetValue("db", "").AsString)));
		}
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets a schema collection.</summary>
	/// <param name="cn">Connection (open).</param>
	/// <param name="collectionName">Name of the schema collection (case-insensitive).</param>
	/// <param name="restrictions">Restrictions, NULL or empty entries for none.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the table.</returns>
	/// <exception cref="ArgumentException">The collection is unknown or there are too many restrictions.</exception>
	internal static async Task<DataTable> _GetAsync(MongoDbConnection cn, string collectionName, string?[]? restrictions, CancellationToken ct)
	{
		ArgumentNullException.ThrowIfNull(collectionName);
		(string Name, string[] Restrictions) c = _Collections.FirstOrDefault(m => m.Name.Equals(collectionName, StringComparison.OrdinalIgnoreCase));
		if(c.Name == null) { throw new ArgumentException("The requested collection (" + collectionName + ") is not defined.", nameof(collectionName)); }

		string?[] r = (restrictions ?? []);
		if(r.Length > c.Restrictions.Length)
		{
			throw new ArgumentException("More restrictions were provided than the requested schema (" + c.Name + ") supports.", nameof(restrictions));
		}

		if(c.Name == DbMetaDataCollectionNames.MetaDataCollections) { return _MetaDataCollections(); }
		if(c.Name == DbMetaDataCollectionNames.DataSourceInformation) { return _DataSourceInformation(cn); }
		if(c.Name == DbMetaDataCollectionNames.DataTypes) { return _DataTypes(); }
		if(c.Name == DbMetaDataCollectionNames.Restrictions) { return _Restrictions(); }

		switch(c.Name)
		{
			case MongoDbMetaDataCollectionNames.Databases: return await _DatabasesAsync(cn, r, ct).ConfigureAwait(false);
			case MongoDbMetaDataCollectionNames.Collections: return await _CollectionsAsync(cn, r, false, ct).ConfigureAwait(false);
			case MongoDbMetaDataCollectionNames.Views: return await _CollectionsAsync(cn, r, true, ct).ConfigureAwait(false);
			case MongoDbMetaDataCollectionNames.Indexes: return await _IndexesAsync(cn, r, false, ct).ConfigureAwait(false);
			case MongoDbMetaDataCollectionNames.IndexColumns: return await _IndexesAsync(cn, r, true, ct).ConfigureAwait(false);
			case MongoDbMetaDataCollectionNames.Columns: return await _ColumnsAsync(cn, r, ct).ConfigureAwait(false);
			case MongoDbMetaDataCollectionNames.Users: return await _UsersAsync(cn, r, ct).ConfigureAwait(false);
			default: return await _RolesAsync(cn, r, ct).ConfigureAwait(false);
		}
	}
}
