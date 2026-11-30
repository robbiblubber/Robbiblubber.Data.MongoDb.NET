namespace Robbiblubber.Data.MongoDb.Shell;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class represents the client in the shell (<c>db.getMongo()</c>).</summary>
public sealed class MongoDbShellClient: IMongoDbResultSource
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="context">Execution context.</param>
	public MongoDbShellClient(MongoDbExecutionContext context)
	{
		Context = context;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the execution context.</summary>
	public MongoDbExecutionContext Context
	{
		get;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbResultSource                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public MongoDbResult ToResult()
	{
		return MongoDbResult.FromValue(new BsonString(ToString()));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] object                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override string ToString()
	{
		return ("mongodb://" + Context.Connection.DataSource);
	}
}



/// <summary>This class represents the session of the connection in the shell (<c>db.getMongo().startSession()</c>). Each
/// connection has exactly one session; it is causally consistent, and its transaction is the transaction of the
/// connection (<see cref="MongoDbConnection.Transaction"/>).</summary>
public sealed class MongoDbShellSession: IMongoDbResultSource
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="context">Execution context.</param>
	public MongoDbShellSession(MongoDbExecutionContext context)
	{
		Context = context;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the execution context.</summary>
	public MongoDbExecutionContext Context
	{
		get;
	}


	/// <summary>Gets the session identifier (<c>{ id: UUID(…) }</c>).</summary>
	public BsonDocument SessionId
	{
		get { return Context.Session.WrappedCoreSession.Id; }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbResultSource                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public MongoDbResult ToResult()
	{
		return MongoDbResult.FromDocuments([SessionId]);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] object                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override string ToString()
	{
		return ("session " + SessionId.ToJson());
	}
}



/// <summary>This class represents a change stream (<c>db.c.watch(…)</c>, <c>db.watch(…)</c>, <c>db.getMongo().watch(…)</c>).
/// It is opened when it is returned as the result of a statement; the data reader then delivers events until it is closed or
/// the command is canceled.</summary>
/// <remarks>Change streams do not use the session of the connection, so that the connection can be used for other commands
/// while a stream is open.</remarks>
public sealed class MongoDbChangeStream: IMongoDbResultSource
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="context">Execution context.</param>
	/// <param name="target">Collection, database or client.</param>
	/// <param name="pipeline">Pipeline applied to the events.</param>
	/// <param name="options">Options.</param>
	public MongoDbChangeStream(MongoDbExecutionContext context, object target, IEnumerable<BsonDocument> pipeline, ChangeStreamOptions options)
	{
		if(target is not (MongoDbShellCollection or MongoDbShellDatabase or MongoDbShellClient))
		{
			throw new ArgumentException("The target must be a collection, a database or the client.", nameof(target));
		}
		Context = context;
		Target = target;
		Pipeline = pipeline.ToList();
		Options = options;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Opens the change stream.</summary>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the cursor.</returns>
	private async Task<IAsyncCursor<BsonDocument>> _OpenAsync(CancellationToken ct)
	{
		PipelineDefinition<ChangeStreamDocument<BsonDocument>, BsonDocument> p = PipelineDefinition<ChangeStreamDocument<BsonDocument>, BsonDocument>.Create(Pipeline);
		return Target switch
		{
			MongoDbShellCollection c => await c.Collection.WatchAsync(p, Options, ct).ConfigureAwait(false),
			MongoDbShellDatabase d => await d.Database.WatchAsync(p, Options, ct).ConfigureAwait(false),
			_ => await Context.Client.WatchAsync(p, Options, ct).ConfigureAwait(false)
		};
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the execution context.</summary>
	public MongoDbExecutionContext Context
	{
		get;
	}


	/// <summary>Gets the target: a <see cref="MongoDbShellCollection"/>, a <see cref="MongoDbShellDatabase"/> or a
	/// <see cref="MongoDbShellClient"/>.</summary>
	public object Target
	{
		get;
	}


	/// <summary>Gets the pipeline applied to the events.</summary>
	public List<BsonDocument> Pipeline
	{
		get;
	}


	/// <summary>Gets the options.</summary>
	public ChangeStreamOptions Options
	{
		get;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbResultSource                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public MongoDbResult ToResult()
	{
		return MongoDbResult.FromChangeStream(_OpenAsync);
	}
}
