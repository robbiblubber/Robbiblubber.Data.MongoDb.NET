namespace Robbiblubber.Data.MongoDb;

using System.Data;
using System.Data.Common;

using MongoDB.Driver;



/// <summary>This class implements a MongoDB transaction on the session of a connection.</summary>
public sealed class MongoDbTransaction: DbTransaction
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Connection.</summary>
	private MongoDbConnection? _Connection;

	/// <summary>Isolation level.</summary>
	private readonly IsolationLevel _IsolationLevel;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="connection">Connection.</param>
	/// <param name="isolationLevel">Isolation level.</param>
	/// <param name="options">Transaction options.</param>
	internal MongoDbTransaction(MongoDbConnection connection, IsolationLevel isolationLevel, TransactionOptions options)
	{
		_Connection = connection;
		_IsolationLevel = isolationLevel;
		Options = options;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the connection and ends the transaction.</summary>
	/// <returns>Returns the connection.</returns>
	/// <exception cref="InvalidOperationException">The transaction has already ended.</exception>
	private MongoDbConnection _End()
	{
		MongoDbConnection rval = (_Connection ?? throw new InvalidOperationException("The transaction has already been committed or rolled back."));
		_Connection = null;
		rval._Transaction = null;
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the connection of the transaction, NULL if the transaction has ended.</summary>
	public new MongoDbConnection? Connection
	{
		get { return _Connection; }
	}


	/// <summary>Gets the MongoDB transaction options.</summary>
	public TransactionOptions Options
	{
		get;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] DbTransaction                                                                                         //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	protected override DbConnection? DbConnection
	{
		get { return _Connection; }
	}


	/// <inheritdoc/>
	public override IsolationLevel IsolationLevel
	{
		get { return _IsolationLevel; }
	}


	/// <inheritdoc/>
	public override bool SupportsSavepoints
	{
		get { return false; }
	}


	/// <inheritdoc/>
	public override void Commit()
	{
		CommitAsync().GetAwaiter().GetResult();
	}


	/// <inheritdoc/>
	public override async Task CommitAsync(CancellationToken cancellationToken = default)
	{
		MongoDbConnection c = _End();
		try
		{
			await c.Session.CommitTransactionAsync(cancellationToken).ConfigureAwait(false);
		}
		catch(Exception ex)
		{
			Exception e = MongoDbException._Wrap(ex);
			if(e == ex) { throw; }
			throw e;
		}
	}


	/// <inheritdoc/>
	public override void Rollback()
	{
		RollbackAsync().GetAwaiter().GetResult();
	}


	/// <inheritdoc/>
	public override async Task RollbackAsync(CancellationToken cancellationToken = default)
	{
		MongoDbConnection c = _End();
		try
		{
			if(c.Session.IsInTransaction) { await c.Session.AbortTransactionAsync(cancellationToken).ConfigureAwait(false); }
		}
		catch(Exception ex)
		{
			Exception e = MongoDbException._Wrap(ex);
			if(e == ex) { throw; }
			throw e;
		}
	}


	/// <inheritdoc/>
	protected override void Dispose(bool disposing)
	{
		if(disposing && (_Connection != null))
		{
			try
			{
				Rollback();
			}
			catch(Exception) {}
		}
		base.Dispose(disposing);
	}
}
