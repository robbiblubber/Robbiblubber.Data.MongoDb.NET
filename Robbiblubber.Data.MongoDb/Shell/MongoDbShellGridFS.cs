namespace Robbiblubber.Data.MongoDb.Shell;

using MongoDB.Bson;



/// <summary>This class represents a GridFS bucket in the shell (<c>db.getGridFS('fs')</c>).</summary>
public sealed class MongoDbShellGridFS: IMongoDbResultSource
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="database">Database.</param>
	/// <param name="bucketName">Bucket name.</param>
	/// <param name="chunkSize">Chunk size in bytes for new files.</param>
	public MongoDbShellGridFS(MongoDbShellDatabase database, string bucketName, int chunkSize = MongoDbGridFS.DEFAULT_CHUNK_SIZE)
	{
		Database = database;
		GridFS = new MongoDbGridFS(database.Context.Connection, bucketName, database.Name, chunkSize);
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


	/// <summary>Gets the GridFS bucket.</summary>
	public MongoDbGridFS GridFS
	{
		get;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbResultSource                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public MongoDbResult ToResult()
	{
		return MongoDbResult.FromValue(new BsonString("GridFS " + Database.Name + "." + GridFS.BucketName + ": find(), list(), get(), put(), getFile(), putFile(), " +
													  "rename(), delete(), drop()"));
	}
}
