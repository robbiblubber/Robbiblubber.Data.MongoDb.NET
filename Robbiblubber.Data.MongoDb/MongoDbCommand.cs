namespace Robbiblubber.Data.MongoDb;

using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;



/// <summary>This class implements a MongoDB command. The command text uses the syntax of mongosh, for example
/// <c>db.users.find({ age: { $gt: @age } }).sort({ name: 1 }).limit(10)</c>; several statements are separated by semicolons or
/// line breaks and produce one result each.</summary>
public sealed class MongoDbCommand: DbCommand
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Command text.</summary>
	private string _CommandText = "";

	/// <summary>Language name.</summary>
	private string? _Language;

	/// <summary>Command timeout.</summary>
	private int? _CommandTimeout;

	/// <summary>Connection.</summary>
	private MongoDbConnection? _Connection;

	/// <summary>Prepared script.</summary>
	private IMongoDbScript? _Prepared;

	/// <summary>Current data reader.</summary>
	private MongoDbDataReader? _Reader;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	public MongoDbCommand()
	{}


	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="commandText">Command text.</param>
	public MongoDbCommand(string? commandText)
	{
		CommandText = commandText;
	}


	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="commandText">Command text.</param>
	/// <param name="connection">Connection.</param>
	public MongoDbCommand(string? commandText, MongoDbConnection? connection)
	{
		CommandText = commandText;
		_Connection = connection;
	}



	/// <summary>Creates a new instance of this class for a command of a batch.</summary>
	/// <param name="commandText">Command text.</param>
	/// <param name="connection">Connection.</param>
	/// <param name="parameters">Parameters of the batch command.</param>
	internal MongoDbCommand(string? commandText, MongoDbConnection connection, MongoDbParameterCollection parameters)
	{
		CommandText = commandText;
		_Connection = connection;
		Parameters = parameters;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Parses the command text.</summary>
	/// <returns>Returns the script.</returns>
	/// <exception cref="InvalidOperationException">The language is not available on the connection.</exception>
	/// <exception cref="MongoDbSyntaxException">The command text is invalid.</exception>
	private IMongoDbScript _Parse()
	{
		if(_Prepared != null) { return _Prepared; }

		IList<IMongoDbLanguage> languages = _Connection!.Languages;
		if(_Language != null)
		{
			IMongoDbLanguage lang = (languages.FirstOrDefault(m => string.Equals(m.Name, _Language, StringComparison.OrdinalIgnoreCase)) ??
									 throw new InvalidOperationException("Language '" + _Language + "' is not available on this connection."));
			return lang.Parse(_CommandText);
		}

		MongoDbSyntaxException? best = null;
		foreach(IMongoDbLanguage i in languages)                  // the language that got furthest wins, the shell language on a tie
		{
			try
			{
				return i.Parse(_CommandText);
			}
			catch(MongoDbSyntaxException ex)
			{
				if((best == null) || (ex.Line > best.Line) || ((ex.Line == best.Line) && (ex.Column > best.Column)) ||
				   ((ex.Line == best.Line) && (ex.Column == best.Column) && (i is Shell.MongoDbShellLanguage))) { best = ex; }
			}
		}
		throw (best ?? new MongoDbSyntaxException("No language available.", 0, 0));
	}


	/// <summary>Checks if the command can be executed.</summary>
	/// <exception cref="InvalidOperationException">The command cannot be executed.</exception>
	private void _CheckExecutable()
	{
		if(_Connection == null) { throw new InvalidOperationException("The command has no connection."); }
		if((_Reader != null) && (!_Reader.IsClosed)) { throw new InvalidOperationException("The command has an open data reader."); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal properties                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets or sets if the command owns its connection (opened on execution, closed with the reader).</summary>
	internal bool _OwnsConnection
	{
		get; set;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal methods                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Parses the command text, or returns the prepared script.</summary>
	/// <returns>Returns the script.</returns>
	/// <exception cref="InvalidOperationException">The language is not available on the connection.</exception>
	/// <exception cref="MongoDbSyntaxException">The command text is invalid.</exception>
	internal IMongoDbScript _GetScript()
	{
		return _Parse();
	}


	/// <summary>Gets the effective result shape.</summary>
	/// <returns>Returns the result shape.</returns>
	internal MongoDbResultShape _GetResultShape()
	{
		return (ResultShape ?? (_Connection?._Settings.ResultShape ?? MongoDbResultShape.COLUMNS));
	}


	/// <summary>Gets the effective schema sample size.</summary>
	/// <returns>Returns the sample size.</returns>
	internal int _GetSampleSize()
	{
		return (_Connection?._Settings.SchemaSampleSize ?? 100);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets or sets the connection.</summary>
	[DefaultValue(null)]
	public new MongoDbConnection? Connection
	{
		get { return _Connection; }
		set
		{
			if((_Reader != null) && (!_Reader.IsClosed)) { throw new InvalidOperationException("The command has an open data reader."); }
			_Connection = value;
			_Prepared = null;
		}
	}


	/// <summary>Gets the parameters.</summary>
	[DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
	public new MongoDbParameterCollection Parameters
	{
		get; private set;
	} = new();


	/// <summary>Gets or sets the transaction. Commands always run in the transaction of their connection; if set, it must be that
	/// transaction.</summary>
	[Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
	public new MongoDbTransaction? Transaction
	{
		get; set;
	}


	/// <summary>Gets or sets the result shape; NULL uses the setting of the connection.</summary>
	[DefaultValue(null)]
	public MongoDbResultShape? ResultShape
	{
		get; set;
	}


	/// <summary>Gets or sets if the command runs outside the open transaction of the connection.</summary>
	/// <remarks>The server refuses most commands in a transaction (<c>listCollections</c>, <c>drop</c>, <c>createIndexes</c> on
	/// existing collections, user management …) and aborts the transaction when they are sent. With this option, the command
	/// uses a second session of the connection while a transaction is open; its changes are not part of the transaction and stay
	/// when it is rolled back. Without an open transaction, the option has no effect.</remarks>
	[DefaultValue(false)]
	public bool NoTransaction
	{
		get; set;
	}


	/// <summary>Gets or sets the language of the command text; NULL tries the languages of the connection in order.</summary>
	[DefaultValue(null)]
	public string? Language
	{
		get { return _Language; }
		set
		{
			_Language = (string.IsNullOrWhiteSpace(value) ? null : value.Trim());
			_Prepared = null;
		}
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new parameter.</summary>
	/// <returns>Returns the parameter.</returns>
	public new MongoDbParameter CreateParameter()
	{
		return new MongoDbParameter();
	}


	/// <summary>Executes the command and returns a data reader.</summary>
	/// <returns>Returns the data reader.</returns>
	public new MongoDbDataReader ExecuteReader()
	{
		return ExecuteReaderAsync(CommandBehavior.Default, CancellationToken.None).GetAwaiter().GetResult();
	}


	/// <summary>Executes the command and returns a data reader.</summary>
	/// <param name="behavior">Command behavior.</param>
	/// <returns>Returns the data reader.</returns>
	public new MongoDbDataReader ExecuteReader(CommandBehavior behavior)
	{
		return ExecuteReaderAsync(behavior, CancellationToken.None).GetAwaiter().GetResult();
	}


	/// <summary>Executes the command and returns a data reader.</summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the data reader.</returns>
	public new Task<MongoDbDataReader> ExecuteReaderAsync(CancellationToken cancellationToken = default)
	{
		return ExecuteReaderAsync(CommandBehavior.Default, cancellationToken);
	}


	/// <summary>Executes the command and returns a data reader.</summary>
	/// <param name="behavior">Command behavior.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the data reader.</returns>
	public new async Task<MongoDbDataReader> ExecuteReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken = default)
	{
		_CheckExecutable();
		if(_OwnsConnection)
		{
			behavior |= CommandBehavior.CloseConnection;
			if(_Connection!.State == ConnectionState.Closed) { await _Connection.OpenAsync(cancellationToken).ConfigureAwait(false); }
		}
		if(_Connection!.State != ConnectionState.Open) { throw new InvalidOperationException("The connection is not open."); }
		if((Transaction != null) && (Transaction != _Connection.Transaction))
		{
			throw new InvalidOperationException("The transaction does not belong to the connection of the command.");
		}

		IMongoDbScript script = _Parse();
		MongoDbDataReader rval = new(this, new MongoDbExecutionContext(this), script, behavior, CommandTimeout);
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
	// [override] DbCommand                                                                                             //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	[AllowNull, DefaultValue("")]
	public override string CommandText
	{
		get { return _CommandText; }
		set
		{
			_CommandText = (value ?? "");
			_Prepared = null;
		}
	}


	/// <inheritdoc/>
	/// <remarks>The timeout applies to each round trip (executing a statement, reading a batch). 0 means no timeout.</remarks>
	public override int CommandTimeout
	{
		get { return (_CommandTimeout ?? (_Connection?._Settings.CommandTimeout ?? 0)); }
		set
		{
			ArgumentOutOfRangeException.ThrowIfNegative(value);
			_CommandTimeout = value;
		}
	}


	/// <inheritdoc/>
	/// <remarks>Only <see cref="CommandType.Text"/> is supported.</remarks>
	[DefaultValue(CommandType.Text)]
	public override CommandType CommandType
	{
		get { return CommandType.Text; }
		set { if(value != CommandType.Text) { throw new NotSupportedException("Only CommandType.Text is supported."); } }
	}


	/// <inheritdoc/>
	[Browsable(false), DefaultValue(true)]
	public override bool DesignTimeVisible
	{
		get; set;
	} = true;


	/// <inheritdoc/>
	[DefaultValue(UpdateRowSource.None)]
	public override UpdateRowSource UpdatedRowSource
	{
		get; set;
	} = UpdateRowSource.None;


	/// <inheritdoc/>
	protected override DbConnection? DbConnection
	{
		get { return _Connection; }
		set { Connection = (MongoDbConnection?) value; }
	}


	/// <inheritdoc/>
	protected override DbParameterCollection DbParameterCollection
	{
		get { return Parameters; }
	}


	/// <inheritdoc/>
	protected override DbTransaction? DbTransaction
	{
		get { return Transaction; }
		set { Transaction = (MongoDbTransaction?) value; }
	}


	/// <inheritdoc/>
	public override void Cancel()
	{
		_Reader?._Cancel();
	}


	/// <inheritdoc/>
	protected override DbParameter CreateDbParameter()
	{
		return CreateParameter();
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
	/// <returns>Returns the number of affected documents (inserted, matched or deleted), -1 if no statement was a write.</returns>
	public override async Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken)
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
	/// <returns>Returns the first column of the first row of the first result, or NULL if there is none.</returns>
	public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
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
	public override void Prepare()
	{
		if(_Connection == null) { throw new InvalidOperationException("The command has no connection."); }
		_Prepared = null;
		_Prepared = _Parse();
	}
}
