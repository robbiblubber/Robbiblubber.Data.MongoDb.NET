namespace Robbiblubber.Data.MongoDb;

using System.Collections.Concurrent;
using System.Data.Common;

using MongoDB.Driver;

using Robbiblubber.Data.MongoDb.Shell;



/// <summary>This class provides a data source for MongoDB connections. A data source owns a <see cref="MongoClient"/>, which
/// is thread-safe and pools its connections; all connections of the data source share it.</summary>
public sealed class MongoDbDataSource: DbDataSource
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static members                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Shared data sources by connection string.</summary>
	private static readonly ConcurrentDictionary<string, MongoDbDataSource> _Shared = new();



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Connection string.</summary>
	private readonly string _ConnectionString;

	/// <summary>Client.</summary>
	private MongoClient? _Client;

	/// <summary>Lock object.</summary>
	private readonly object _Lock = new();

	/// <summary>Languages.</summary>
	private readonly List<IMongoDbLanguage> _Languages = [MongoDbShellLanguage.Instance];



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="connectionString">Connection string or MongoDB URI.</param>
	/// <exception cref="ArgumentException">The connection string is invalid.</exception>
	public MongoDbDataSource(string connectionString)
	{
		Settings = new MongoDbConnectionStringBuilder(connectionString);
		_ConnectionString = Settings.ConnectionString;
		ClientSettings = Settings._ToClientSettings();
		ClientSettings.Freeze();
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the shared data source for a connection string.</summary>
	/// <param name="connectionString">Connection string.</param>
	/// <returns>Returns the data source.</returns>
	internal static MongoDbDataSource _GetShared(string connectionString)
	{
		if(_Shared.TryGetValue(connectionString, out MongoDbDataSource? rval)) { return rval; }

		rval = new(connectionString) { _IsShared = true };
		if(!_Shared.TryAdd(connectionString, rval))
		{
			rval.Dispose();
			rval = _Shared[connectionString];
		}
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal properties                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets or sets if this data source is shared by connections created from a connection string.</summary>
	internal bool _IsShared
	{
		get; private set;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public static methods                                                                                            //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Disposes the shared clients of all connections created from connection strings.</summary>
	/// <remarks>Open connections of these clients fail on their next operation; new connections create new clients.</remarks>
	public static void ClearAllPools()
	{
		foreach(string i in _Shared.Keys.ToList())
		{
			if(_Shared.TryRemove(i, out MongoDbDataSource? ds)) { ds._DisposeClient(); }
		}
	}


	/// <summary>Disposes the shared client for a connection string.</summary>
	/// <param name="connectionString">Connection string.</param>
	public static void ClearPool(string connectionString)
	{
		string cs = new MongoDbConnectionStringBuilder(connectionString).ConnectionString;
		if(_Shared.TryRemove(cs, out MongoDbDataSource? ds)) { ds._DisposeClient(); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Disposes the client.</summary>
	private void _DisposeClient()
	{
		lock(_Lock)
		{
			_Client?.Dispose();
			_Client = null;
		}
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the settings of this data source.</summary>
	public MongoDbConnectionStringBuilder Settings
	{
		get;
	}


	/// <summary>Gets the (frozen) client settings of this data source.</summary>
	public MongoClientSettings ClientSettings
	{
		get;
	}


	/// <summary>Gets the client of this data source. The client is created on first use.</summary>
	public IMongoClient Client
	{
		get
		{
			lock(_Lock)
			{
				return (_Client ??= new MongoClient(ClientSettings));
			}
		}
	}


	/// <summary>Gets the languages that new connections of this data source use, in the order in which they are tried.</summary>
	/// <remarks>The shell language is the first entry by default. Extensions add their languages here or on a connection.</remarks>
	public IList<IMongoDbLanguage> Languages
	{
		get { return _Languages; }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new connection.</summary>
	/// <returns>Returns the connection.</returns>
	public new MongoDbConnection CreateConnection()
	{
		return new MongoDbConnection(this);
	}


	/// <summary>Creates and opens a new connection.</summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the connection.</returns>
	public new async ValueTask<MongoDbConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
	{
		MongoDbConnection rval = CreateConnection();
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


	/// <summary>Creates a new command on a new connection that is opened on execution and closed with the reader.</summary>
	/// <param name="commandText">Command text.</param>
	/// <returns>Returns the command.</returns>
	public new MongoDbCommand CreateCommand(string? commandText = null)
	{
		return new MongoDbCommand(commandText, CreateConnection()) { _OwnsConnection = true };
	}


	/// <summary>Creates a batch with its own connection, which is opened when the batch is executed and closed with its
	/// data reader.</summary>
	/// <returns>Returns the batch.</returns>
	public new MongoDbBatch CreateBatch()
	{
		return new MongoDbBatch(CreateConnection()) { _OwnsConnection = true };
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] DbDataSource                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override string ConnectionString
	{
		get { return _ConnectionString; }
	}


	/// <inheritdoc/>
	protected override DbConnection CreateDbConnection()
	{
		return CreateConnection();
	}


	/// <inheritdoc/>
	protected override DbBatch CreateDbBatch()
	{
		return CreateBatch();
	}


	/// <inheritdoc/>
	protected override DbCommand CreateDbCommand(string? commandText = null)
	{
		return CreateCommand(commandText);
	}


	/// <inheritdoc/>
	protected override void Dispose(bool disposing)
	{
		if(disposing && (!_IsShared)) { _DisposeClient(); }
		base.Dispose(disposing);
	}
}
