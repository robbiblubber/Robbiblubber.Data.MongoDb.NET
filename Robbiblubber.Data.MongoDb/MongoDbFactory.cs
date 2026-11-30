namespace Robbiblubber.Data.MongoDb;

using System.Data.Common;



/// <summary>This class implements the provider factory for MongoDB.</summary>
public sealed class MongoDbFactory: DbProviderFactory
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	private MongoDbFactory()
	{}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public static properties                                                                                         //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the factory instance.</summary>
	public static MongoDbFactory Instance
	{
		get;
	} = new();


	/// <summary>Gets the invariant name of the provider.</summary>
	public static string InvariantName
	{
		get { return "Robbiblubber.Data.MongoDb"; }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public static methods                                                                                            //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Registers the factory with <see cref="DbProviderFactories"/>.</summary>
	public static void Register()
	{
		DbProviderFactories.RegisterFactory(InvariantName, Instance);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] DbProviderFactory                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override bool CanCreateDataSourceEnumerator
	{
		get { return false; }
	}


	/// <inheritdoc/>
	public override bool CanCreateBatch
	{
		get { return true; }
	}


	/// <inheritdoc/>
	public override DbBatch CreateBatch()
	{
		return new MongoDbBatch();
	}


	/// <inheritdoc/>
	public override DbBatchCommand CreateBatchCommand()
	{
		return new MongoDbBatchCommand();
	}


	/// <inheritdoc/>
	public override DbCommand CreateCommand()
	{
		return new MongoDbCommand();
	}


	/// <inheritdoc/>
	public override DbConnection CreateConnection()
	{
		return new MongoDbConnection();
	}


	/// <inheritdoc/>
	public override DbConnectionStringBuilder CreateConnectionStringBuilder()
	{
		return new MongoDbConnectionStringBuilder();
	}


	/// <inheritdoc/>
	public override DbParameter CreateParameter()
	{
		return new MongoDbParameter();
	}


	/// <inheritdoc/>
	public override DbDataSource CreateDataSource(string connectionString)
	{
		return new MongoDbDataSource(connectionString);
	}
}
