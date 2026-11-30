namespace Robbiblubber.Data.MongoDb.UnitTests;

using MongoDB.Bson;



/// <summary>This class is the base class for tests with a server. The tests run only if the environment variable
/// <c>RQOON_TEST_MONGODB</c> holds a connection string. Each fixture works in its own database, which is dropped afterwards.
/// </summary>
public abstract class _ServerTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private constants                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Name of the environment variable with the connection string of the test server.</summary>
	private const string _ENVIRONMENT_VARIABLE = "RQOON_TEST_MONGODB";



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// protected methods                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Executes a command and returns all documents of the first result.</summary>
	/// <param name="text">Command text.</param>
	/// <param name="parameters">Parameters as name/value pairs.</param>
	/// <returns>Returns the documents.</returns>
	protected async Task<List<BsonDocument>> _QueryAsync(string text, params (string Name, object? Value)[] parameters)
	{
		await using MongoDbCommand cmd = Connection.CreateCommand(text);
		foreach((string Name, object? Value) i in parameters) { cmd.Parameters.AddWithValue(i.Name, i.Value); }

		List<BsonDocument> rval = new();
		await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
		while(await r.ReadAsync()) { rval.Add(r.GetDocument()); }
		return rval;
	}


	/// <summary>Executes a command without reading results.</summary>
	/// <param name="text">Command text.</param>
	/// <returns>Returns the number of affected documents.</returns>
	protected async Task<int> _ExecuteAsync(string text)
	{
		await using MongoDbCommand cmd = Connection.CreateCommand(text);
		return await cmd.ExecuteNonQueryAsync();
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public static properties                                                                                         //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the connection string of the test server, NULL if there is none.</summary>
	public static string? ConnectionString
	{
		get
		{
			string? rval = Environment.GetEnvironmentVariable(_ENVIRONMENT_VARIABLE);
			return (string.IsNullOrWhiteSpace(rval) ? null : rval);
		}
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the open connection.</summary>
	public MongoDbConnection Connection
	{
		get; private set;
	} = null!;


	/// <summary>Gets the name of the test database.</summary>
	public string DatabaseName
	{
		get; private set;
	} = "";



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// setup methods                                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Opens the connection and creates the test database name.</summary>
	/// <returns>Returns a task.</returns>
	[OneTimeSetUp]
	public async Task OpenAsync()
	{
		if(ConnectionString == null) { Assert.Ignore(_ENVIRONMENT_VARIABLE + " is not set."); }

		DatabaseName = "rbtest_" + GetType().Name.ToLowerInvariant() + "_" + Guid.NewGuid().ToString("N")[..8];
		Connection = new MongoDbConnection(ConnectionString);
		await Connection.OpenAsync();
		Connection.ChangeDatabase(DatabaseName);
	}


	/// <summary>Drops the test database and closes the connection.</summary>
	/// <returns>Returns a task.</returns>
	[OneTimeTearDown]
	public async Task CloseAsync()
	{
		if(Connection == null) { return; }
		try
		{
			await Connection.Client.DropDatabaseAsync(DatabaseName);
		}
		catch(Exception) {}
		await Connection.DisposeAsync();
	}


	/// <summary>Switches back to the test database before each test.</summary>
	[SetUp]
	public void ResetDatabase()
	{
		if(Connection.Transaction != null) { Connection.Transaction.Rollback(); }
		Connection.ChangeDatabase(DatabaseName);
	}
}
