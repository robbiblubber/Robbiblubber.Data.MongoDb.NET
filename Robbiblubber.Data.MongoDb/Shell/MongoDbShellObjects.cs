namespace Robbiblubber.Data.MongoDb.Shell;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>Shell objects with properties implement this interface (<c>db.users</c>, <c>db.logs.archive</c>).</summary>
public interface IMongoDbShellObject
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// methods                                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets a member that is not a method call.</summary>
	/// <param name="name">Member name.</param>
	/// <returns>Returns the member value.</returns>
	/// <exception cref="MongoDbException">The object has no such member.</exception>
	object? GetMember(string name);
}



/// <summary>This class represents a database in the shell (<c>db</c>, <c>db.getSiblingDB("x")</c>).</summary>
public sealed class MongoDbShellDatabase: IMongoDbShellObject, IMongoDbResultSource
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="context">Execution context.</param>
	/// <param name="name">Database name.</param>
	public MongoDbShellDatabase(MongoDbExecutionContext context, string name)
	{
		Context = context;
		Name = name;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the execution context.</summary>
	public MongoDbExecutionContext Context
	{
		get;
	}


	/// <summary>Gets the database name.</summary>
	public string Name
	{
		get;
	}


	/// <summary>Gets the database.</summary>
	public IMongoDatabase Database
	{
		get { return Context.GetDatabase(Name); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets a collection.</summary>
	/// <param name="name">Collection name.</param>
	/// <returns>Returns the collection.</returns>
	public MongoDbShellCollection GetCollection(string name)
	{
		return new MongoDbShellCollection(this, name);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbShellObject                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public object? GetMember(string name)
	{
		return GetCollection(name);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbResultSource                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public MongoDbResult ToResult()
	{
		return MongoDbResult.FromValue(new BsonString(Name));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] object                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override string ToString()
	{
		return Name;
	}
}



/// <summary>This class represents a collection in the shell (<c>db.users</c>).</summary>
public sealed class MongoDbShellCollection: IMongoDbShellObject, IMongoDbResultSource
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="database">Database.</param>
	/// <param name="name">Collection name.</param>
	public MongoDbShellCollection(MongoDbShellDatabase database, string name)
	{
		Database = database;
		Name = name;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the database.</summary>
	public MongoDbShellDatabase Database
	{
		get;
	}


	/// <summary>Gets the execution context.</summary>
	public MongoDbExecutionContext Context
	{
		get { return Database.Context; }
	}


	/// <summary>Gets the collection name.</summary>
	public string Name
	{
		get;
	}


	/// <summary>Gets the full name (<c>database.collection</c>).</summary>
	public string FullName
	{
		get { return (Database.Name + "." + Name); }
	}


	/// <summary>Gets the collection.</summary>
	public IMongoCollection<BsonDocument> Collection
	{
		get { return Database.Database.GetCollection<BsonDocument>(Name); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbShellObject                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public object? GetMember(string name)
	{
		return new MongoDbShellCollection(Database, Name + "." + name);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbResultSource                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public MongoDbResult ToResult()
	{
		return MongoDbResult.FromValue(new BsonString(FullName));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] object                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override string ToString()
	{
		return FullName;
	}
}



/// <summary>This class is the base class for cursors. Cursor methods change the cursor until it is executed; it is executed
/// when it is returned as the result of a statement.</summary>
public abstract class MongoDbCursor: IMongoDbResultSource
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="context">Execution context.</param>
	protected MongoDbCursor(MongoDbExecutionContext context)
	{
		Context = context;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// protected methods                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Opens the cursor on the server.</summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the driver cursor.</returns>
	protected abstract Task<IAsyncCursor<BsonDocument>> _OpenAsync(CancellationToken cancellationToken);


	/// <summary>Gets the database the command of the cursor runs on.</summary>
	protected abstract IMongoDatabase _CommandDatabase
	{
		get;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the execution context.</summary>
	public MongoDbExecutionContext Context
	{
		get;
	}


	/// <summary>Gets if the cursor has been executed.</summary>
	public bool IsExecuted
	{
		get; private set;
	}


	/// <summary>Gets or sets the explain verbosity (<c>queryPlanner</c>, <c>executionStats</c> or <c>allPlansExecution</c>).
	/// If it is set, executing the cursor returns the explain document instead of the documents
	/// (<c>db.c.explain().find(…)</c>).</summary>
	public string? ExplainVerbosity
	{
		get; set;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Throws an exception if the cursor has been executed.</summary>
	/// <exception cref="InvalidOperationException">The cursor has been executed.</exception>
	public void CheckModifiable()
	{
		if(IsExecuted) { throw new InvalidOperationException("The cursor has already been executed."); }
	}


	/// <summary>Executes the cursor.</summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the driver cursor.</returns>
	public async Task<IAsyncCursor<BsonDocument>> OpenAsync(CancellationToken cancellationToken)
	{
		CheckModifiable();
		IsExecuted = true;
		if(ExplainVerbosity != null)
		{
			BsonDocument plan = await _Explain._RunAsync(Context, _CommandDatabase, ToCommand(), ExplainVerbosity, cancellationToken).ConfigureAwait(false);
			return new _DocumentCursor([plan]);
		}
		return await _OpenAsync(cancellationToken).ConfigureAwait(false);
	}


	/// <summary>Creates the server command that corresponds to the cursor (<c>find</c> or <c>aggregate</c>).</summary>
	/// <returns>Returns the command document.</returns>
	public abstract BsonDocument ToCommand();


	/// <summary>Executes the cursor with <c>explain</c>.</summary>
	/// <param name="verbosity">Verbosity (<c>queryPlanner</c>, <c>executionStats</c> or <c>allPlansExecution</c>).</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the explain document.</returns>
	public async Task<BsonDocument> ExplainAsync(string verbosity, CancellationToken cancellationToken)
	{
		CheckModifiable();
		ExplainVerbosity = verbosity;
		return (await ToListAsync(cancellationToken).ConfigureAwait(false))[0];
	}


	/// <summary>Executes the cursor and reads all documents.</summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the documents.</returns>
	public async Task<List<BsonDocument>> ToListAsync(CancellationToken cancellationToken)
	{
		using IAsyncCursor<BsonDocument> c = await OpenAsync(cancellationToken).ConfigureAwait(false);
		return await c.ToListAsync(cancellationToken).ConfigureAwait(false);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbResultSource                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public MongoDbResult ToResult()
	{
		return MongoDbResult.FromCursor(OpenAsync);
	}
}



/// <summary>This class represents a find cursor (<c>db.c.find(…)</c>).</summary>
public sealed class MongoDbFindCursor: MongoDbCursor
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="collection">Collection.</param>
	/// <param name="filter">Filter.</param>
	public MongoDbFindCursor(MongoDbShellCollection collection, BsonDocument? filter): base(collection.Context)
	{
		Collection = collection;
		Filter = (filter ?? new());
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// protected methods                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	protected override Task<IAsyncCursor<BsonDocument>> _OpenAsync(CancellationToken cancellationToken)
	{
		return Collection.Collection.FindAsync(Context.Session, new BsonDocumentFilterDefinition<BsonDocument>(Filter), Options, cancellationToken);
	}


	/// <inheritdoc/>
	protected override IMongoDatabase _CommandDatabase
	{
		get { return Collection.Database.Database; }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] MongoDbCursor                                                                                         //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override BsonDocument ToCommand()
	{
		FindOptions<BsonDocument, BsonDocument> o = Options;
		BsonDocument rval = new() { { "find", Collection.Name }, { "filter", Filter } };
		if(Sort != null) { rval.Add("sort", Sort); }
		if(Projection != null) { rval.Add("projection", Projection); }
		if(o.Hint != null) { rval.Add("hint", o.Hint); }
		if(o.Skip.HasValue) { rval.Add("skip", o.Skip.Value); }
		if((o.Limit ?? 0) != 0)
		{
			rval.Add("limit", Math.Abs(o.Limit!.Value));
			if(o.Limit.Value < 0) { rval.Add("singleBatch", true); }
		}
		if(o.BatchSize.HasValue) { rval.Add("batchSize", o.BatchSize.Value); }
		if(o.Comment != null) { rval.Add("comment", o.Comment); }
		if(o.MaxTime.HasValue) { rval.Add("maxTimeMS", (long) o.MaxTime.Value.TotalMilliseconds); }
		if(o.Collation != null) { rval.Add("collation", o.Collation.ToBsonDocument()); }
		if(o.AllowDiskUse.HasValue) { rval.Add("allowDiskUse", o.AllowDiskUse.Value); }
		if(o.AllowPartialResults.HasValue) { rval.Add("allowPartialResults", o.AllowPartialResults.Value); }
		if(o.NoCursorTimeout.HasValue) { rval.Add("noCursorTimeout", o.NoCursorTimeout.Value); }
		if(o.ReturnKey.HasValue) { rval.Add("returnKey", o.ReturnKey.Value); }
		if(o.ShowRecordId.HasValue) { rval.Add("showRecordId", o.ShowRecordId.Value); }
		if(o.Min != null) { rval.Add("min", o.Min); }
		if(o.Max != null) { rval.Add("max", o.Max); }
		if(o.Let != null) { rval.Add("let", o.Let); }
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the collection.</summary>
	public MongoDbShellCollection Collection
	{
		get;
	}


	/// <summary>Gets or sets the filter.</summary>
	public BsonDocument Filter
	{
		get; set;
	}


	/// <summary>Gets the find options.</summary>
	public FindOptions<BsonDocument, BsonDocument> Options
	{
		get;
	} = new();


	/// <summary>Gets or sets the sort document.</summary>
	public BsonDocument? Sort
	{
		get { return (Options.Sort as BsonDocumentSortDefinition<BsonDocument>)?.Document; }
		set { Options.Sort = ((value == null) ? null : new BsonDocumentSortDefinition<BsonDocument>(value)); }
	}


	/// <summary>Gets or sets the projection document.</summary>
	public BsonDocument? Projection
	{
		get { return (Options.Projection as BsonDocumentProjectionDefinition<BsonDocument, BsonDocument>)?.Document; }
		set { Options.Projection = ((value == null) ? null : new BsonDocumentProjectionDefinition<BsonDocument, BsonDocument>(value)); }
	}
}



/// <summary>This class represents an aggregation cursor (<c>db.c.aggregate(…)</c>, <c>db.aggregate(…)</c>).</summary>
public sealed class MongoDbAggregateCursor: MongoDbCursor
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class for a collection.</summary>
	/// <param name="collection">Collection.</param>
	/// <param name="pipeline">Pipeline.</param>
	public MongoDbAggregateCursor(MongoDbShellCollection collection, IEnumerable<BsonDocument> pipeline): base(collection.Context)
	{
		Collection = collection;
		Pipeline = pipeline.ToList();
	}


	/// <summary>Creates a new instance of this class for a database.</summary>
	/// <param name="database">Database.</param>
	/// <param name="pipeline">Pipeline.</param>
	public MongoDbAggregateCursor(MongoDbShellDatabase database, IEnumerable<BsonDocument> pipeline): base(database.Context)
	{
		Database = database;
		Pipeline = pipeline.ToList();
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// protected methods                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	protected override async Task<IAsyncCursor<BsonDocument>> _OpenAsync(CancellationToken cancellationToken)
	{
		bool output = ((Pipeline.Count > 0) && (Pipeline[^1].Contains("$out") || Pipeline[^1].Contains("$merge")));
		if(Collection != null)
		{
			PipelineDefinition<BsonDocument, BsonDocument> p = PipelineDefinition<BsonDocument, BsonDocument>.Create(Pipeline);
			if(output)
			{
				await Collection.Collection.AggregateToCollectionAsync(Context.Session, p, Options, cancellationToken).ConfigureAwait(false);
				return new _DocumentCursor([]);
			}
			return await Collection.Collection.AggregateAsync(Context.Session, p, Options, cancellationToken).ConfigureAwait(false);
		}

		PipelineDefinition<NoPipelineInput, BsonDocument> q = PipelineDefinition<NoPipelineInput, BsonDocument>.Create(Pipeline);
		if(output)
		{
			await Database!.Database.AggregateToCollectionAsync(Context.Session, q, Options, cancellationToken).ConfigureAwait(false);
			return new _DocumentCursor([]);
		}
		return await Database!.Database.AggregateAsync(Context.Session, q, Options, cancellationToken).ConfigureAwait(false);
	}


	/// <inheritdoc/>
	protected override IMongoDatabase _CommandDatabase
	{
		get { return (Collection?.Database.Database ?? Database!.Database); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] MongoDbCursor                                                                                         //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override BsonDocument ToCommand()
	{
		AggregateOptions o = Options;
		BsonDocument rval = new()
		{
			{ "aggregate", ((Collection == null) ? new BsonInt32(1) : new BsonString(Collection.Name)) },
			{ "pipeline", new BsonArray(Pipeline) },
			{ "cursor", (o.BatchSize.HasValue ? new BsonDocument("batchSize", o.BatchSize.Value) : new BsonDocument()) }
		};
		if(o.AllowDiskUse.HasValue) { rval.Add("allowDiskUse", o.AllowDiskUse.Value); }
		if(o.BypassDocumentValidation.HasValue) { rval.Add("bypassDocumentValidation", o.BypassDocumentValidation.Value); }
		if(o.Collation != null) { rval.Add("collation", o.Collation.ToBsonDocument()); }
		if(o.Comment != null) { rval.Add("comment", o.Comment); }
		if(o.Hint != null) { rval.Add("hint", o.Hint); }
		if(o.Let != null) { rval.Add("let", o.Let); }
		if(o.MaxTime.HasValue) { rval.Add("maxTimeMS", (long) o.MaxTime.Value.TotalMilliseconds); }
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the collection, NULL for database aggregations.</summary>
	public MongoDbShellCollection? Collection
	{
		get;
	}


	/// <summary>Gets the database, NULL for collection aggregations.</summary>
	public MongoDbShellDatabase? Database
	{
		get;
	}


	/// <summary>Gets the pipeline.</summary>
	public List<BsonDocument> Pipeline
	{
		get;
	}


	/// <summary>Gets the aggregation options.</summary>
	public AggregateOptions Options
	{
		get;
	} = new();


}



/// <summary>This class implements a cursor over documents in memory.</summary>
internal sealed class _DocumentCursor: IAsyncCursor<BsonDocument>
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Documents, NULL when they have been returned.</summary>
	private IReadOnlyList<BsonDocument>? _Documents;

	/// <summary>Current batch.</summary>
	private IReadOnlyList<BsonDocument> _Current = [];



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="documents">Documents.</param>
	public _DocumentCursor(IReadOnlyList<BsonDocument> documents)
	{
		_Documents = documents;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IAsyncCursor<BsonDocument>                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public IEnumerable<BsonDocument> Current
	{
		get { return _Current; }
	}


	/// <inheritdoc/>
	public bool MoveNext(CancellationToken cancellationToken = default)
	{
		if((_Documents == null) || (_Documents.Count == 0)) { _Documents = null; _Current = []; return false; }
		_Current = _Documents;
		_Documents = null;
		return true;
	}


	/// <inheritdoc/>
	public Task<bool> MoveNextAsync(CancellationToken cancellationToken = default)
	{
		return Task.FromResult(MoveNext(cancellationToken));
	}


	/// <inheritdoc/>
	public void Dispose()
	{}
}



/// <summary>This class represents the object returned by <c>db.c.explain(verbosity)</c>. Its methods return the explain
/// document of the corresponding collection method instead of executing it.</summary>
public sealed class MongoDbShellExplainable: IMongoDbResultSource
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="collection">Collection.</param>
	/// <param name="verbosity">Verbosity.</param>
	public MongoDbShellExplainable(MongoDbShellCollection collection, string verbosity)
	{
		Collection = collection;
		Verbosity = verbosity;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the collection.</summary>
	public MongoDbShellCollection Collection
	{
		get;
	}


	/// <summary>Gets or sets the verbosity (<c>queryPlanner</c>, <c>executionStats</c> or <c>allPlansExecution</c>).</summary>
	public string Verbosity
	{
		get; set;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbResultSource                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public MongoDbResult ToResult()
	{
		return MongoDbResult.FromValue(new BsonString("Explainable(" + Collection.FullName + ")"));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] object                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override string ToString()
	{
		return ("Explainable(" + Collection.FullName + ")");
	}
}



/// <summary>This class provides helpers for <c>explain</c>.</summary>
internal static class _Explain
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static members                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Verbosity levels.</summary>
	internal static readonly string[] _VERBOSITIES = ["queryPlanner", "executionStats", "allPlansExecution"];



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the verbosity from an argument like mongosh: missing means <c>queryPlanner</c>, TRUE means
	/// <c>allPlansExecution</c>, FALSE means <c>queryPlanner</c>.</summary>
	/// <param name="call">Call.</param>
	/// <param name="v">Argument value.</param>
	/// <returns>Returns the verbosity.</returns>
	/// <exception cref="MongoDbException">The value is not a verbosity.</exception>
	internal static string _Verbosity(MongoDbMethodCall call, BsonValue? v)
	{
		if((v == null) || v.IsBsonNull) { return _VERBOSITIES[0]; }
		if(v.IsBoolean) { return (v.AsBoolean ? _VERBOSITIES[2] : _VERBOSITIES[0]); }
		if(v.IsString)
		{
			string? rval = _VERBOSITIES.FirstOrDefault(m => m.Equals(v.AsString, StringComparison.OrdinalIgnoreCase));
			if(rval != null) { return rval; }
		}
		throw call.Error("The verbosity must be one of " + string.Join(", ", _VERBOSITIES.Select(m => "'" + m + "'")) + ".");
	}


	/// <summary>Runs a command with <c>explain</c>.</summary>
	/// <param name="context">Execution context.</param>
	/// <param name="database">Database.</param>
	/// <param name="command">Command.</param>
	/// <param name="verbosity">Verbosity.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the explain document.</returns>
	internal static async Task<BsonDocument> _RunAsync(MongoDbExecutionContext context, IMongoDatabase database, BsonDocument command, string verbosity,
													   CancellationToken ct)
	{
		BsonDocument explain = new() { { "explain", command }, { "verbosity", verbosity } };
		return Methods._Options._Clean(await database.RunCommandAsync<BsonDocument>(context.Session, new BsonDocumentCommand<BsonDocument>(explain),
																					 cancellationToken: ct).ConfigureAwait(false));
	}
}
