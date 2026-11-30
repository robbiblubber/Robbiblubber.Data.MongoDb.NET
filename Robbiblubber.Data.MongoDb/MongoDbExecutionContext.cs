namespace Robbiblubber.Data.MongoDb;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class provides the context for executing a command: connection, session, current database and parameters.
/// </summary>
public sealed class MongoDbExecutionContext
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="command">Command.</param>
	internal MongoDbExecutionContext(MongoDbCommand command)
	{
		Command = command;
		Connection = command.Connection!;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the command.</summary>
	public MongoDbCommand Command
	{
		get;
	}


	/// <summary>Gets the connection.</summary>
	public MongoDbConnection Connection
	{
		get;
	}


	/// <summary>Gets the client.</summary>
	public IMongoClient Client
	{
		get { return Connection.Client; }
	}


	/// <summary>Gets the session of the connection. All operations should use it, so that transactions and causal consistency
	/// work.</summary>
	/// <remarks>If the command runs outside the transaction (<see cref="MongoDbCommand.NoTransaction"/>) while a transaction is
	/// open, this is a second session of the connection without a transaction.</remarks>
	public IClientSessionHandle Session
	{
		get { return ((Command.NoTransaction && Connection.Session.IsInTransaction) ? Connection._GetSeparateSession() : Connection.Session); }
	}


	/// <summary>Gets the current database.</summary>
	public IMongoDatabase Database
	{
		get { return Connection.MongoDatabase; }
	}


	/// <summary>Gets the result shape of the command.</summary>
	public MongoDbResultShape ResultShape
	{
		get { return Command._GetResultShape(); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets a database.</summary>
	/// <param name="name">Database name.</param>
	/// <returns>Returns the database.</returns>
	public IMongoDatabase GetDatabase(string name)
	{
		return Client.GetDatabase(name);
	}


	/// <summary>Changes the current database of the connection.</summary>
	/// <param name="name">Database name.</param>
	public void ChangeDatabase(string name)
	{
		Connection.ChangeDatabase(name);
	}


	/// <summary>Raises an information message on the connection.</summary>
	/// <param name="message">Message.</param>
	/// <param name="line">Line in the command text (1-based, 0 if unknown).</param>
	public void RaiseMessage(string message, int line = 0)
	{
		Connection._OnInfoMessage(new(message, line));
	}


	/// <summary>Gets the value of a parameter.</summary>
	/// <param name="name">Parameter name with or without prefix (<c>@</c> or <c>:</c>).</param>
	/// <returns>Returns the BSON value, or NULL if there is no such parameter.</returns>
	/// <exception cref="InvalidCastException">The parameter value cannot be converted to BSON.</exception>
	public BsonValue? GetParameter(string name)
	{
		int i = Command.Parameters.IndexOf(name);
		if(i < 0) { return null; }
		return _Values._ToBson(Command.Parameters[i].Value);
	}
}
