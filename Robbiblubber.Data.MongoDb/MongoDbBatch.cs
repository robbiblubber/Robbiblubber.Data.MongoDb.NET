namespace Robbiblubber.Data.MongoDb;

using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using MongoDB.Bson;



/// <summary>This class implements a batch of commands that are executed one after another with one data reader.</summary>
/// <remarks>All commands are parsed before the first one is executed, so that a syntax error executes nothing. Each command
/// has its own parameters. An error names the failing command in <see cref="DbException.BatchCommand"/>; the commands before
/// it have been executed (use a transaction to undo them).</remarks>
public sealed class MongoDbBatch: DbBatch
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Timeout in seconds, NULL for the default of the connection.</summary>
	private int? _Timeout;

	/// <summary>Data reader of the last execution.</summary>
	private MongoDbDataReader? _Reader;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	public MongoDbBatch()
	{}


	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="connection">Connection.</param>
	public MongoDbBatch(MongoDbConnection? connection)
	{
		Connection = connection;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Executes the commands.</summary>
	/// <param name="items">Batch commands with their commands and scripts.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the results.</returns>
	private static async IAsyncEnumerable<MongoDbResult> _ExecuteAsync(List<(MongoDbBatchCommand Batch, MongoDbCommand Command, IMongoDbScript Script)> items,
																	   [EnumeratorCancellation] CancellationToken ct)
	{
		foreach((MongoDbBatchCommand Batch, MongoDbCommand Command, IMongoDbScript Script) i in items)
		{
			IAsyncEnumerator<MongoDbResult> e = i.Script.ExecuteAsync(new MongoDbExecutionContext(i.Command), ct).GetAsyncEnumerator(ct);
			try
			{
				while(true)
				{
					bool more;
					try
					{
						more = await e.MoveNextAsync().ConfigureAwait(false);
					}
					catch(Exception ex) { throw _Tag(ex, i.Batch); }
					if(!more) { break; }

					MongoDbResult r = e.Current;
					if(r.RecordsAffected >= 0) { i.Batch._RecordsAffected = (Math.Max(i.Batch._RecordsAffected, 0) + (int) r.RecordsAffected); }
					yield return new _BatchResult(r, i.Batch);
				}
			}
			finally { await e.DisposeAsync().ConfigureAwait(false); }
		}
	}


	/// <summary>Converts an exception and assigns the batch command to it.</summary>
	/// <param name="ex">Exception.</param>
	/// <param name="command">Batch command.</param>
	/// <returns>Returns the exception to throw.</returns>
	internal static Exception _Tag(Exception ex, MongoDbBatchCommand command)
	{
		Exception rval = MongoDbException._Wrap(ex);
		if(rval is MongoDbException m) { m._BatchCommand ??= command; }
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Throws an exception if the batch cannot be executed.</summary>
	/// <exception cref="InvalidOperationException">The batch cannot be executed.</exception>
	private void _CheckExecutable()
	{
		if(Connection == null) { throw new InvalidOperationException("The batch has no connection."); }
		if((_Reader != null) && (!_Reader.IsClosed)) { throw new InvalidOperationException("The batch has an open data reader."); }
		if(BatchCommands.Count == 0) { throw new InvalidOperationException("The batch has no commands."); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal properties                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets or sets if the batch owns its connection (batches of a data source).</summary>
	internal bool _OwnsConnection
	{
		get; set;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the commands of the batch.</summary>
	public new MongoDbBatchCommandCollection BatchCommands
	{
		get;
	} = new();


	/// <summary>Gets or sets the connection.</summary>
	public new MongoDbConnection? Connection
	{
		get; set;
	}


	/// <summary>Gets or sets the transaction. It must be the transaction of the connection; commands run in the transaction
	/// of the connection anyway.</summary>
	public new MongoDbTransaction? Transaction
	{
		get; set;
	}


	/// <summary>Gets or sets the result shape, NULL for the default of the connection.</summary>
	public MongoDbResultShape? ResultShape
	{
		get; set;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a batch command.</summary>
	/// <returns>Returns the batch command.</returns>
	public new MongoDbBatchCommand CreateBatchCommand()
	{
		return new MongoDbBatchCommand();
	}


	/// <summary>Executes the batch and returns a data reader.</summary>
	/// <param name="behavior">Command behavior.</param>
	/// <returns>Returns the data reader.</returns>
	public new MongoDbDataReader ExecuteReader(CommandBehavior behavior = CommandBehavior.Default)
	{
		return ExecuteReaderAsync(behavior, CancellationToken.None).GetAwaiter().GetResult();
	}


	/// <summary>Executes the batch and returns a data reader.</summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the data reader.</returns>
	public new Task<MongoDbDataReader> ExecuteReaderAsync(CancellationToken cancellationToken = default)
	{
		return ExecuteReaderAsync(CommandBehavior.Default, cancellationToken);
	}


	/// <summary>Executes the batch and returns a data reader.</summary>
	/// <param name="behavior">Command behavior.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the data reader.</returns>
	/// <exception cref="InvalidOperationException">The batch cannot be executed.</exception>
	/// <exception cref="MongoDbSyntaxException">A command text is invalid; <see cref="DbException.BatchCommand"/> names it.</exception>
	public new async Task<MongoDbDataReader> ExecuteReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken = default)
	{
		_CheckExecutable();
		MongoDbConnection cn = Connection!;
		if(_OwnsConnection)
		{
			behavior |= CommandBehavior.CloseConnection;
			if(cn.State == ConnectionState.Closed) { await cn.OpenAsync(cancellationToken).ConfigureAwait(false); }
		}
		if(cn.State != ConnectionState.Open) { throw new InvalidOperationException("The connection is not open."); }
		if((Transaction != null) && (Transaction != cn.Transaction)) { throw new InvalidOperationException("The transaction does not belong to the connection of the batch."); }

		List<(MongoDbBatchCommand Batch, MongoDbCommand Command, IMongoDbScript Script)> items = new();
		foreach(MongoDbBatchCommand i in BatchCommands)
		{
			i._RecordsAffected = -1;
			MongoDbCommand cmd = new(i.CommandText, cn, i.Parameters) { ResultShape = ResultShape, Language = i.Language };
			try
			{
				items.Add((i, cmd, cmd._GetScript()));
			}
			catch(Exception ex) { throw _Tag(ex, i); }
		}

		MongoDbResultShape shape = (ResultShape ?? cn._Settings.ResultShape);
		MongoDbDataReader rval = new(cn, m => _ExecuteAsync(items, m), behavior, Timeout, shape, cn._Settings.SchemaSampleSize);
		_Reader = rval;
		try
		{
			await rval._InitializeAsync(cancellationToken).ConfigureAwait(false);
		}
		catch
		{
			await rval._AbortAsync().ConfigureAwait(false);
			throw;
		}
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] DbBatch                                                                                               //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	protected override DbBatchCommandCollection DbBatchCommands
	{
		get { return BatchCommands; }
	}


	/// <inheritdoc/>
	protected override DbConnection? DbConnection
	{
		get { return Connection; }
		set { Connection = (MongoDbConnection?) value; }
	}


	/// <inheritdoc/>
	protected override DbTransaction? DbTransaction
	{
		get { return Transaction; }
		set { Transaction = (MongoDbTransaction?) value; }
	}


	/// <inheritdoc/>
	/// <remarks>The timeout applies to each server round trip, like <see cref="MongoDbCommand.CommandTimeout"/>.</remarks>
	public override int Timeout
	{
		get { return (_Timeout ?? (Connection?._Settings.CommandTimeout ?? 0)); }
		set
		{
			ArgumentOutOfRangeException.ThrowIfNegative(value);
			_Timeout = value;
		}
	}


	/// <inheritdoc/>
	public override void Cancel()
	{
		_Reader?._Cancel();
	}


	/// <inheritdoc/>
	protected override DbBatchCommand CreateDbBatchCommand()
	{
		return CreateBatchCommand();
	}


	/// <inheritdoc/>
	protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
	{
		return ExecuteReader(behavior);
	}


	/// <inheritdoc/>
	protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken)
	{
		return await ExecuteReaderAsync(behavior, cancellationToken).ConfigureAwait(false);
	}


	/// <inheritdoc/>
	public override int ExecuteNonQuery()
	{
		return ExecuteNonQueryAsync(CancellationToken.None).GetAwaiter().GetResult();
	}


	/// <inheritdoc/>
	public override async Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken = default)
	{
		MongoDbDataReader r = await ExecuteReaderAsync(CommandBehavior.Default, cancellationToken).ConfigureAwait(false);
		await using(r.ConfigureAwait(false))
		{
			while(await r.NextResultAsync(cancellationToken).ConfigureAwait(false)) {}
			await r.CloseAsync().ConfigureAwait(false);
			return r.RecordsAffected;
		}
	}


	/// <inheritdoc/>
	public override object? ExecuteScalar()
	{
		return ExecuteScalarAsync(CancellationToken.None).GetAwaiter().GetResult();
	}


	/// <inheritdoc/>
	public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken = default)
	{
		MongoDbDataReader r = await ExecuteReaderAsync(CommandBehavior.Default, cancellationToken).ConfigureAwait(false);
		await using(r.ConfigureAwait(false))
		{
			object? rval = null;
			if((r.FieldCount > 0) && await r.ReadAsync(cancellationToken).ConfigureAwait(false)) { rval = r.GetValue(0); }
			await r.CloseAsync().ConfigureAwait(false);
			return rval;
		}
	}


	/// <inheritdoc/>
	/// <remarks>Checks the syntax of all commands.</remarks>
	public override void Prepare()
	{
		if(Connection == null) { throw new InvalidOperationException("The batch has no connection."); }
		foreach(MongoDbBatchCommand i in BatchCommands)
		{
			try
			{
				new MongoDbCommand(i.CommandText, Connection, i.Parameters) { Language = i.Language }._GetScript();
			}
			catch(Exception ex) { throw _Tag(ex, i); }
		}
	}


	/// <inheritdoc/>
	public override Task PrepareAsync(CancellationToken cancellationToken = default)
	{
		Prepare();
		return Task.CompletedTask;
	}


	/// <inheritdoc/>
	public override void Dispose()
	{
		_Reader?.Dispose();
		_Reader = null;
		if(_OwnsConnection) { Connection?.Dispose(); }
		base.Dispose();
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [class] _BatchResult                                                                                             //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>This class wraps the results of a batch command, so that errors name the batch command.</summary>
	private sealed class _BatchResult: MongoDbResult
	{
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// private members                                                                                              //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <summary>Result.</summary>
		private readonly MongoDbResult _Inner;

		/// <summary>Batch command.</summary>
		private readonly MongoDbBatchCommand _Command;



		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// constructors                                                                                                 //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <summary>Creates a new instance of this class.</summary>
		/// <param name="inner">Result.</param>
		/// <param name="command">Batch command.</param>
		public _BatchResult(MongoDbResult inner, MongoDbBatchCommand command)
		{
			_Inner = inner;
			_Command = command;
			Line = inner.Line;
			Column = inner.Column;
			StatementText = inner.StatementText;
		}



		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// [override] MongoDbResult                                                                                     //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <inheritdoc/>
		public override long RecordsAffected
		{
			get { return _Inner.RecordsAffected; }
		}


		/// <inheritdoc/>
		public override bool IsResultSet
		{
			get { return _Inner.IsResultSet; }
		}


		/// <inheritdoc/>
		public override bool IsStream
		{
			get { return _Inner.IsStream; }
		}


		/// <inheritdoc/>
		public override IReadOnlyList<(string Name, BsonType BsonType, Type Type)>? PredefinedColumns
		{
			get { return _Inner.PredefinedColumns; }
		}


		/// <inheritdoc/>
		public override async ValueTask<IReadOnlyList<BsonDocument>?> ReadBatchAsync(CancellationToken cancellationToken)
		{
			try
			{
				return await _Inner.ReadBatchAsync(cancellationToken).ConfigureAwait(false);
			}
			catch(Exception ex) { throw _Tag(ex, _Command); }
		}


		/// <inheritdoc/>
		public override async ValueTask DisposeAsync()
		{
			await _Inner.DisposeAsync().ConfigureAwait(false);
			await base.DisposeAsync().ConfigureAwait(false);
		}
	}
}



/// <summary>This class implements a command of a <see cref="MongoDbBatch"/>.</summary>
public sealed class MongoDbBatchCommand: DbBatchCommand
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Command text.</summary>
	private string _CommandText = "";



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	public MongoDbBatchCommand()
	{}


	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="commandText">Command text.</param>
	public MongoDbBatchCommand(string? commandText)
	{
		CommandText = commandText;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal properties                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets or sets the number of affected documents, -1 if there were no writes.</summary>
	internal int _RecordsAffected
	{
		get; set;
	} = -1;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the parameters.</summary>
	public new MongoDbParameterCollection Parameters
	{
		get;
	} = new();


	/// <summary>Gets or sets the language of the command text, NULL to use the first language of the connection that can
	/// parse it.</summary>
	public string? Language
	{
		get; set;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] DbBatchCommand                                                                                        //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	[AllowNull]
	public override string CommandText
	{
		get { return _CommandText; }
		set { _CommandText = (value ?? ""); }
	}


	/// <inheritdoc/>
	public override CommandType CommandType
	{
		get { return CommandType.Text; }
		set { if(value != CommandType.Text) { throw new NotSupportedException("Only CommandType.Text is supported."); } }
	}


	/// <inheritdoc/>
	/// <remarks>The number of documents inserted, matched or deleted by this command, -1 if it has not been executed or did
	/// not write.</remarks>
	public override int RecordsAffected
	{
		get { return _RecordsAffected; }
	}


	/// <inheritdoc/>
	protected override DbParameterCollection DbParameterCollection
	{
		get { return Parameters; }
	}


	/// <inheritdoc/>
	public override bool CanCreateParameter
	{
		get { return true; }
	}


	/// <inheritdoc/>
	public override DbParameter CreateParameter()
	{
		return new MongoDbParameter();
	}
}



/// <summary>This class implements the command collection of a <see cref="MongoDbBatch"/>.</summary>
public sealed class MongoDbBatchCommandCollection: DbBatchCommandCollection
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Commands.</summary>
	private readonly List<MongoDbBatchCommand> _Commands = new();



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Checks the type of a batch command.</summary>
	/// <param name="item">Batch command.</param>
	/// <returns>Returns the batch command.</returns>
	/// <exception cref="ArgumentException">The command is not a <see cref="MongoDbBatchCommand"/>.</exception>
	private static MongoDbBatchCommand _Check(DbBatchCommand item)
	{
		ArgumentNullException.ThrowIfNull(item);
		return ((item as MongoDbBatchCommand) ?? throw new ArgumentException("The command must be a MongoDbBatchCommand.", nameof(item)));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets or sets a command.</summary>
	/// <param name="index">Index.</param>
	/// <returns>Returns the command.</returns>
	public new MongoDbBatchCommand this[int index]
	{
		get { return _Commands[index]; }
		set { _Commands[index] = _Check(value); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Adds a command.</summary>
	/// <param name="commandText">Command text.</param>
	/// <returns>Returns the command.</returns>
	public MongoDbBatchCommand Add(string commandText)
	{
		MongoDbBatchCommand rval = new(commandText);
		_Commands.Add(rval);
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] DbBatchCommandCollection                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override int Count
	{
		get { return _Commands.Count; }
	}


	/// <inheritdoc/>
	public override bool IsReadOnly
	{
		get { return false; }
	}


	/// <inheritdoc/>
	public override void Add(DbBatchCommand item)
	{
		_Commands.Add(_Check(item));
	}


	/// <inheritdoc/>
	public override void Clear()
	{
		_Commands.Clear();
	}


	/// <inheritdoc/>
	public override bool Contains(DbBatchCommand item)
	{
		return ((item is MongoDbBatchCommand c) && _Commands.Contains(c));
	}


	/// <inheritdoc/>
	public override void CopyTo(DbBatchCommand[] array, int arrayIndex)
	{
		ArgumentNullException.ThrowIfNull(array);
		for(int i = 0; i < _Commands.Count; i++) { array[arrayIndex + i] = _Commands[i]; }
	}


	/// <inheritdoc/>
	public override IEnumerator<DbBatchCommand> GetEnumerator()
	{
		return _Commands.GetEnumerator();
	}


	/// <inheritdoc/>
	public override int IndexOf(DbBatchCommand item)
	{
		return ((item is MongoDbBatchCommand c) ? _Commands.IndexOf(c) : -1);
	}


	/// <inheritdoc/>
	public override void Insert(int index, DbBatchCommand item)
	{
		_Commands.Insert(index, _Check(item));
	}


	/// <inheritdoc/>
	public override bool Remove(DbBatchCommand item)
	{
		return ((item is MongoDbBatchCommand c) && _Commands.Remove(c));
	}


	/// <inheritdoc/>
	public override void RemoveAt(int index)
	{
		_Commands.RemoveAt(index);
	}


	/// <inheritdoc/>
	protected override DbBatchCommand GetBatchCommand(int index)
	{
		return _Commands[index];
	}


	/// <inheritdoc/>
	protected override void SetBatchCommand(int index, DbBatchCommand batchCommand)
	{
		_Commands[index] = _Check(batchCommand);
	}
}
