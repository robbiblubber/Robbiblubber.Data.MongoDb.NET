namespace Robbiblubber.Data.MongoDb.Shell;

using MongoDB.Bson;



/// <summary>This class represents the replica set helpers in the shell (<c>rs</c>). Only reading methods are available; changes
/// to the replica set go through <c>db.adminCommand(…)</c>.</summary>
public sealed class MongoDbShellReplicaSet: IMongoDbResultSource
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="context">Execution context.</param>
	public MongoDbShellReplicaSet(MongoDbExecutionContext context)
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
		return MongoDbResult.FromValue(new BsonString("rs: status(), conf(), hello(), printReplicationInfo(), printSecondaryReplicationInfo()"));
	}
}



/// <summary>This class represents the sharding helpers in the shell (<c>sh</c>). Only reading methods are available; they
/// require a connection to a <c>mongos</c>.</summary>
public sealed class MongoDbShellSharding: IMongoDbResultSource
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="context">Execution context.</param>
	public MongoDbShellSharding(MongoDbExecutionContext context)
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
		return MongoDbResult.FromValue(new BsonString("sh: status(), getBalancerState(), isBalancerRunning(), getShardedDataDistribution()"));
	}
}
