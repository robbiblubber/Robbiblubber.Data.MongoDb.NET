namespace Robbiblubber.Data.MongoDb;

using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;



/// <summary>This class implements a MongoDB connection.</summary>
/// <remarks>A connection holds a client session, so that its operations are causally consistent and can run in a
/// transaction. Connections created from a connection string share one client per connection string.</remarks>
public sealed class MongoDbConnection: DbConnection
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Connection string.</summary>
	private string _ConnectionString = "";

	/// <summary>Data source.</summary>
	private MongoDbDataSource? _DataSource;

	/// <summary>Data source given in the constructor.</summary>
	private readonly MongoDbDataSource? _FixedDataSource;

	/// <summary>Session.</summary>
	private IClientSessionHandle? _Session;

	/// <summary>Second session for commands outside the transaction, NULL if none has been needed yet.</summary>
	private IClientSessionHandle? _SeparateSession;

	/// <summary>Client.</summary>
	private IMongoClient? _Client;

	/// <summary>Current database name.</summary>
	private string _Database = "";

	/// <summary>Connection state.</summary>
	private ConnectionState _State = ConnectionState.Closed;

	/// <summary>Server version.</summary>
	private string _ServerVersion = "";

	/// <summary>Languages.</summary>
	private List<IMongoDbLanguage>? _Languages;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	public MongoDbConnection()
	{}


	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="connectionString">Connection string or MongoDB URI.</param>
	public MongoDbConnection(string? connectionString)
	{
		ConnectionString = connectionString;
	}


	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="dataSource">Data source.</param>
	internal MongoDbConnection(MongoDbDataSource dataSource)
	{
		_FixedDataSource = dataSource;
		_ConnectionString = dataSource.ConnectionString;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Begins a transaction.</summary>
	/// <param name="options">Transaction options.</param>
	/// <param name="isolationLevel">Isolation level reported by the transaction.</param>
	/// <returns>Returns the transaction.</returns>
	/// <exception cref="InvalidOperationException">The connection is not open or already has a transaction.</exception>
	/// <exception cref="NotSupportedException">The deployment does not support transactions.</exception>
	private MongoDbTransaction _BeginTransaction(TransactionOptions options, IsolationLevel isolationLevel)
	{
		_CheckOpen();
		if(_Transaction != null) { throw new InvalidOperationException("The connection already has a transaction."); }
		if(!SupportsTransactions) { throw new NotSupportedException("Transactions require a replica set or a sharded cluster."); }

		_Session!.StartTransaction(options);
		return (_Transaction = new MongoDbTransaction(this, isolationLevel, options));
	}


	/// <summary>Throws an exception if the connection is not open.</summary>
	/// <exception cref="InvalidOperationException">The connection is not open.</exception>
	private void _CheckOpen()
	{
		if(_State != ConnectionState.Open) { throw new InvalidOperationException("The connection is not open."); }
	}


	/// <summary>Sets the connection state.</summary>
	/// <param name="state">State.</param>
	private void _SetState(ConnectionState state)
	{
		if(state == _State) { return; }
		ConnectionState old = _State;
		_State = state;
		OnStateChange(new(old, state));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal properties                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the settings of the connection.</summary>
	internal MongoDbConnectionStringBuilder _Settings
	{
		get { return ((_FixedDataSource ?? _DataSource)?.Settings ?? new MongoDbConnectionStringBuilder(_ConnectionString)); }
	}


	/// <summary>Gets or sets the current transaction.</summary>
	internal MongoDbTransaction? _Transaction
	{
		get; set;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal methods                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the second session of the connection, for commands outside the transaction.</summary>
	/// <returns>Returns the session; it is created on first use and disposed when the connection is closed.</returns>
	internal IClientSessionHandle _GetSeparateSession()
	{
		_CheckOpen();
		return (_SeparateSession ??= _Client!.StartSession(new ClientSessionOptions() { CausalConsistency = true }));
	}


	/// <summary>Kills the operations of the session of this connection that are still running on the server, after a command
	/// has been canceled or has timed out. The driver closes the connection of a canceled operation, which usually makes the
	/// server interrupt it; this is the safety net for operations that do not notice. Errors are ignored; the method gives up
	/// after five seconds.</summary>
	/// <returns>Returns a task.</returns>
	internal async Task _KillOwnOperationsAsync()
	{
		if((_Client == null) || (_Session == null)) { return; }
		try
		{
			using CancellationTokenSource cts = new(TimeSpan.FromSeconds(5));
			BsonValue id = _Session.WrappedCoreSession.Id["id"];
			IMongoDatabase admin = _Client.GetDatabase("admin");
			BsonDocument[] pipeline =
			[
				new BsonDocument("$currentOp", new BsonDocument { { "allUsers", false }, { "idleConnections", false } }),
				new BsonDocument("$match", new BsonDocument("lsid.id", id))
			];
			IAsyncCursor<BsonDocument> c = await admin.AggregateAsync(PipelineDefinition<NoPipelineInput, BsonDocument>.Create(pipeline), cancellationToken: cts.Token)
													  .ConfigureAwait(false);
			foreach(BsonDocument i in await c.ToListAsync(cts.Token).ConfigureAwait(false))
			{
				if(!i.TryGetValue("opid", out BsonValue op)) { continue; }
				await admin.RunCommandAsync<BsonDocument>(new BsonDocument { { "killOp", 1 }, { "op", op } }, cancellationToken: cts.Token).ConfigureAwait(false);
			}
		}
		catch(Exception) {}
	}


	/// <summary>Raises the <see cref="InfoMessage"/> event.</summary>
	/// <param name="e">Event arguments.</param>
	internal void _OnInfoMessage(MongoDbInfoMessageEventArgs e)
	{
		InfoMessage?.Invoke(this, e);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public events                                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Occurs when a statement produces an information message (for example <c>use</c>).</summary>
	public event EventHandler<MongoDbInfoMessageEventArgs>? InfoMessage;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the client of the connection.</summary>
	/// <exception cref="InvalidOperationException">The connection is not open.</exception>
	[Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
	public IMongoClient Client
	{
		get
		{
			_CheckOpen();
			return _Client!;
		}
	}


	/// <summary>Gets the session of the connection.</summary>
	/// <exception cref="InvalidOperationException">The connection is not open.</exception>
	[Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
	public IClientSessionHandle Session
	{
		get
		{
			_CheckOpen();
			return _Session!;
		}
	}


	/// <summary>Gets the current database.</summary>
	/// <exception cref="InvalidOperationException">The connection is not open.</exception>
	[Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
	public IMongoDatabase MongoDatabase
	{
		get { return Client.GetDatabase(_Database); }
	}


	/// <summary>Gets the type of the deployment the connection is connected to.</summary>
	[Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
	public ClusterType ClusterType
	{
		get { return ((_Client == null) ? ClusterType.Unknown : _Client.Cluster.Description.Type); }
	}


	/// <summary>Gets if the deployment supports transactions (replica set, sharded cluster or load balancer).</summary>
	[Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
	public bool SupportsTransactions
	{
		get { return ClusterType is ClusterType.ReplicaSet or ClusterType.Sharded or ClusterType.LoadBalanced; }
	}


	/// <summary>Gets the languages of the connection, in the order in which they are tried.</summary>
	[Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
	public IList<IMongoDbLanguage> Languages
	{
		get { return (_Languages ??= new((_FixedDataSource ?? _DataSource)?.Languages ?? [Shell.MongoDbShellLanguage.Instance])); }
	}


	/// <summary>Gets the current transaction, NULL if there is none.</summary>
	[Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
	public MongoDbTransaction? Transaction
	{
		get { return _Transaction; }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new command.</summary>
	/// <param name="commandText">Command text.</param>
	/// <returns>Returns the command.</returns>
	public MongoDbCommand CreateCommand(string? commandText)
	{
		return new MongoDbCommand(commandText, this);
	}


	/// <summary>Creates a new command.</summary>
	/// <returns>Returns the command.</returns>
	public new MongoDbCommand CreateCommand()
	{
		return new MongoDbCommand(null, this);
	}


	/// <summary>Creates a new batch.</summary>
	/// <returns>Returns the batch.</returns>
	public new MongoDbBatch CreateBatch()
	{
		return new MongoDbBatch(this);
	}


	/// <summary>Begins a transaction.</summary>
	/// <returns>Returns the transaction.</returns>
	public new MongoDbTransaction BeginTransaction()
	{
		return BeginTransaction(IsolationLevel.Unspecified);
	}


	/// <summary>Begins a transaction.</summary>
	/// <param name="isolationLevel">Isolation level: <see cref="IsolationLevel.Snapshot"/> reads with read concern snapshot, other
	/// levels with read concern majority.</param>
	/// <returns>Returns the transaction.</returns>
	/// <exception cref="InvalidOperationException">The connection is not open or already has a transaction.</exception>
	/// <exception cref="NotSupportedException">The deployment does not support transactions.</exception>
	public new MongoDbTransaction BeginTransaction(IsolationLevel isolationLevel)
	{
		ReadConcern rc = ((isolationLevel == IsolationLevel.Snapshot) ? ReadConcern.Snapshot : ReadConcern.Majority);
		return _BeginTransaction(new TransactionOptions(rc, writeConcern: MongoDB.Driver.WriteConcern.WMajority),
								 ((isolationLevel == IsolationLevel.Unspecified) ? IsolationLevel.Snapshot : isolationLevel));
	}


	/// <summary>Begins a transaction with MongoDB transaction options (read concern, write concern, read preference, maximum
	/// commit time).</summary>
	/// <param name="options">Transaction options. Options that are not set default to read concern majority and write concern
	/// majority.</param>
	/// <returns>Returns the transaction.</returns>
	/// <exception cref="InvalidOperationException">The connection is not open or already has a transaction.</exception>
	/// <exception cref="NotSupportedException">The deployment does not support transactions.</exception>
	public MongoDbTransaction BeginTransaction(TransactionOptions options)
	{
		ArgumentNullException.ThrowIfNull(options);
		options = new TransactionOptions((options.ReadConcern ?? ReadConcern.Majority), options.ReadPreference,
										 (options.WriteConcern ?? MongoDB.Driver.WriteConcern.WMajority), options.MaxCommitTime);
		IsolationLevel level = ((options.ReadConcern.Level == ReadConcernLevel.Snapshot) ? IsolationLevel.Snapshot : IsolationLevel.ReadCommitted);
		return _BeginTransaction(options, level);
	}


	/// <summary>Creates and opens a connection from a connection string.</summary>
	/// <param name="connectionString">Connection string.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the open connection.</returns>
	public static async Task<MongoDbConnection> OpenAsync(string connectionString, CancellationToken cancellationToken = default)
	{
		MongoDbConnection rval = new(connectionString);
		try
		{
			await rval.OpenAsync(cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			await rval.DisposeAsync().ConfigureAwait(false);
			throw;
		}
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] DbConnection                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	[AllowNull, DefaultValue(""), RefreshProperties(RefreshProperties.All)]
	public override string ConnectionString
	{
		get { return _ConnectionString; }
		set
		{
			if(_State != ConnectionState.Closed) { throw new InvalidOperationException("The connection string cannot be changed while the connection is open."); }
			if(_FixedDataSource != null) { throw new InvalidOperationException("The connection string of a data source connection cannot be changed."); }
			_ConnectionString = (value ?? "");
			_DataSource = null;
			_Languages = null;
		}
	}


	/// <inheritdoc/>
	public override int ConnectionTimeout
	{
		get { return (_Settings.ConnectTimeout ?? 30); }
	}


	/// <inheritdoc/>
	public override string Database
	{
		get { return ((_State == ConnectionState.Open) ? _Database : _Settings._GetInitialDatabase()); }
	}


	/// <inheritdoc/>
	public override string DataSource
	{
		get
		{
			try
			{
				MongoUrlBuilder u = _Settings._ToUrlBuilder();
				return string.Join(",", u.Servers.Select(m => m.Host + ":" + m.Port));
			}
			catch(ArgumentException) { return ""; }
		}
	}


	/// <inheritdoc/>
	public override string ServerVersion
	{
		get
		{
			_CheckOpen();
			return _ServerVersion;
		}
	}


	/// <inheritdoc/>
	[Browsable(false)]
	public override ConnectionState State
	{
		get { return _State; }
	}


	/// <inheritdoc/>
	protected override DbProviderFactory DbProviderFactory
	{
		get { return MongoDbFactory.Instance; }
	}


	/// <inheritdoc/>
	public override void ChangeDatabase(string databaseName)
	{
		_CheckOpen();
		if(string.IsNullOrWhiteSpace(databaseName)) { throw new ArgumentException("Database name must not be empty.", nameof(databaseName)); }
		if(databaseName.IndexOfAny(['/', '\\', '.', ' ', '"', '$', '\0']) >= 0)
		{
			throw new ArgumentException("Invalid database name: '" + databaseName + "'.", nameof(databaseName));
		}
		_Database = databaseName;
	}


	/// <inheritdoc/>
	public override void Open()
	{
		OpenAsync(CancellationToken.None).GetAwaiter().GetResult();
	}


	/// <inheritdoc/>
	public override async Task OpenAsync(CancellationToken cancellationToken)
	{
		if(_State != ConnectionState.Closed) { throw new InvalidOperationException("The connection is already open."); }

		_SetState(ConnectionState.Connecting);
		try
		{
			MongoDbDataSource ds = (_FixedDataSource ?? (_DataSource ??= MongoDbDataSource._GetShared(new MongoDbConnectionStringBuilder(_ConnectionString).ConnectionString)));
			_Client = ds.Client;
			_Database = ds.Settings._GetInitialDatabase();

			IMongoDatabase admin = _Client.GetDatabase("admin");
			await admin.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1), cancellationToken: cancellationToken).ConfigureAwait(false);
			BsonDocument info = await admin.RunCommandAsync<BsonDocument>(new BsonDocument("buildInfo", 1), cancellationToken: cancellationToken).ConfigureAwait(false);
			_ServerVersion = (info.TryGetValue("version", out BsonValue v) ? v.ToString()! : "");

			_Session = await _Client.StartSessionAsync(new ClientSessionOptions() { CausalConsistency = true }, cancellationToken).ConfigureAwait(false);
		}
		catch(Exception ex)
		{
			_Client = null;
			_SetState(ConnectionState.Closed);
			Exception e = MongoDbException._Wrap(ex);
			if(e == ex) { throw; }
			throw e;
		}
		_SetState(ConnectionState.Open);
	}


	/// <inheritdoc/>
	public override void Close()
	{
		CloseAsync().GetAwaiter().GetResult();
	}


	/// <inheritdoc/>
	public override async Task CloseAsync()
	{
		if(_State == ConnectionState.Closed) { return; }

		if(_Transaction != null)
		{
			try
			{
				await _Transaction.RollbackAsync().ConfigureAwait(false);
			}
			catch(Exception) {}
			_Transaction = null;
		}

		_Session?.Dispose();
		_Session = null;
		_SeparateSession?.Dispose();
		_SeparateSession = null;
		_Client = null;
		_SetState(ConnectionState.Closed);
	}


	/// <inheritdoc/>
	/// <remarks>Returns the MetaDataCollections table. See <see cref="MongoDbMetaDataCollectionNames"/> for the collections
	/// specific to MongoDB.</remarks>
	public override DataTable GetSchema()
	{
		return GetSchemaAsync(DbMetaDataCollectionNames.MetaDataCollections, null, CancellationToken.None).GetAwaiter().GetResult();
	}


	/// <inheritdoc/>
	public override DataTable GetSchema(string collectionName)
	{
		return GetSchemaAsync(collectionName, null, CancellationToken.None).GetAwaiter().GetResult();
	}


	/// <inheritdoc/>
	/// <remarks>A missing Database restriction means the current database. The command timeout of the connection string
	/// applies. The Columns collection reads the first documents of
	/// each collection (<see cref="MongoDbConnectionStringBuilder.SchemaSampleSize"/>).</remarks>
	public override DataTable GetSchema(string collectionName, string?[] restrictionValues)
	{
		return GetSchemaAsync(collectionName, restrictionValues, CancellationToken.None).GetAwaiter().GetResult();
	}


	/// <inheritdoc/>
	public override Task<DataTable> GetSchemaAsync(CancellationToken cancellationToken = default)
	{
		return GetSchemaAsync(DbMetaDataCollectionNames.MetaDataCollections, null, cancellationToken);
	}


	/// <inheritdoc/>
	public override Task<DataTable> GetSchemaAsync(string collectionName, CancellationToken cancellationToken = default)
	{
		return GetSchemaAsync(collectionName, null, cancellationToken);
	}


	/// <inheritdoc/>
	public override async Task<DataTable> GetSchemaAsync(string collectionName, string?[]? restrictionValues, CancellationToken cancellationToken = default)
	{
		_CheckOpen();
		int timeout = _Settings.CommandTimeout;
		using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		if(timeout > 0) { cts.CancelAfter(TimeSpan.FromSeconds(timeout)); }
		try
		{
			return await _Schema._GetAsync(this, collectionName, restrictionValues, cts.Token).ConfigureAwait(false);
		}
		catch(ArgumentException) { throw; }
		catch(OperationCanceledException ex) when (cts.IsCancellationRequested && (!cancellationToken.IsCancellationRequested))
		{
			throw new MongoDbException("The command timeout expired.", ex) { IsTimeout = true };
		}
		catch(Exception ex)
		{
			Exception x = MongoDbException._Wrap(ex);
			if(x == ex) { throw; }
			throw x;
		}
	}


	/// <inheritdoc/>
	protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
	{
		return BeginTransaction(isolationLevel);
	}


	/// <inheritdoc/>
	public override bool CanCreateBatch
	{
		get { return true; }
	}


	/// <inheritdoc/>
	protected override DbBatch CreateDbBatch()
	{
		return CreateBatch();
	}


	/// <inheritdoc/>
	protected override DbCommand CreateDbCommand()
	{
		return CreateCommand();
	}


	/// <inheritdoc/>
	protected override void Dispose(bool disposing)
	{
		if(disposing) { Close(); }
		base.Dispose(disposing);
	}


	/// <inheritdoc/>
	public override async ValueTask DisposeAsync()
	{
		await CloseAsync().ConfigureAwait(false);
		await base.DisposeAsync().ConfigureAwait(false);
	}
}
