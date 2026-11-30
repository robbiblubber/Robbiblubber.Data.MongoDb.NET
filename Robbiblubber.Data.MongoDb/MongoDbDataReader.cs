namespace Robbiblubber.Data.MongoDb;

using System.Collections;
using System.Collections.ObjectModel;
using System.Data;
using System.Data.Common;
using System.Globalization;

using MongoDB.Bson;
using MongoDB.Bson.Serialization;



/// <summary>This class implements a data reader for MongoDB results. Documents are read in batches from the server while the
/// reader advances.</summary>
/// <remarks>With <see cref="MongoDbResultShape.COLUMNS"/>, the columns are taken from the first documents of a result (see
/// <see cref="MongoDbConnectionStringBuilder.SchemaSampleSize"/>). If the result has more documents than the sample, an
/// additional column <c>$more</c> holds the fields of a document that are not columns.</remarks>
public sealed class MongoDbDataReader: DbDataReader, IDbColumnSchemaGenerator
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private constants                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Name of the column for additional fields.</summary>
	private const string _MORE_COLUMN = "$more";

	/// <summary>Name of the document column.</summary>
	private const string _DOCUMENT_COLUMN = "document";



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Connection, NULL for nested readers.</summary>
	private readonly MongoDbConnection? _Connection;

	/// <summary>Command behavior.</summary>
	private readonly CommandBehavior _Behavior;

	/// <summary>Timeout in seconds.</summary>
	private readonly int _Timeout;

	/// <summary>Result shape.</summary>
	private readonly MongoDbResultShape _Shape;

	/// <summary>Schema sample size.</summary>
	private readonly int _SampleSize;

	/// <summary>Execution cancellation token source.</summary>
	private readonly CancellationTokenSource _Cts = new();

	/// <summary>Result source.</summary>
	private readonly IAsyncEnumerable<MongoDbResult> _Source;

	/// <summary>Result enumerator.</summary>
	private IAsyncEnumerator<MongoDbResult>? _Results;

	/// <summary>Current result.</summary>
	private MongoDbResult? _Result;

	/// <summary>Documents read from the server and not yet returned.</summary>
	private readonly Queue<BsonDocument> _Queue = new();

	/// <summary>End of result flag.</summary>
	private bool _ResultEnd;

	/// <summary>Current row.</summary>
	private BsonDocument? _Row;

	/// <summary>Values of the current row.</summary>
	private object?[]? _RowValues;

	/// <summary>Columns.</summary>
	private readonly List<_Column> _Columns = new();

	/// <summary>Ordinals by column name.</summary>
	private readonly Dictionary<string, int> _Ordinals = new();

	/// <summary>Column names as a set.</summary>
	private readonly HashSet<string> _ColumnNames = new();

	/// <summary>Ordinal of the additional fields column, -1 if there is none.</summary>
	private int _MoreOrdinal = -1;

	/// <summary>Affected documents.</summary>
	private long _Affected = -1;

	/// <summary>Has rows flag.</summary>
	private bool _HasRows;

	/// <summary>Number of rows read in the current result.</summary>
	private int _RowsRead;

	/// <summary>Closed flag.</summary>
	private bool _Closed;

	/// <summary>Faulted flag.</summary>
	private bool _Faulted;

	/// <summary>Canceled by the user flag.</summary>
	private bool _UserCanceled;

	/// <summary>Depth.</summary>
	private readonly int _Depth;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="command">Command.</param>
	/// <param name="context">Execution context.</param>
	/// <param name="script">Script.</param>
	/// <param name="behavior">Command behavior.</param>
	/// <param name="timeout">Timeout in seconds.</param>
	internal MongoDbDataReader(MongoDbCommand command, MongoDbExecutionContext context, IMongoDbScript script, CommandBehavior behavior, int timeout)
	{
		_Connection = command.Connection;
		_Behavior = behavior;
		_Timeout = timeout;
		_Shape = command._GetResultShape();
		_SampleSize = command._GetSampleSize();
		_Source = script.ExecuteAsync(context, _Cts.Token);
	}


	/// <summary>Creates a new instance of this class for a batch.</summary>
	/// <param name="connection">Connection.</param>
	/// <param name="source">Function that creates the result source for a cancellation token.</param>
	/// <param name="behavior">Command behavior.</param>
	/// <param name="timeout">Timeout in seconds.</param>
	/// <param name="shape">Result shape.</param>
	/// <param name="sampleSize">Sample size.</param>
	internal MongoDbDataReader(MongoDbConnection connection, Func<CancellationToken, IAsyncEnumerable<MongoDbResult>> source, CommandBehavior behavior, int timeout,
							   MongoDbResultShape shape, int sampleSize)
	{
		_Connection = connection;
		_Behavior = behavior;
		_Timeout = timeout;
		_Shape = shape;
		_SampleSize = sampleSize;
		_Source = source(_Cts.Token);
	}


	/// <summary>Creates a new instance of this class for nested documents.</summary>
	/// <param name="documents">Documents.</param>
	/// <param name="shape">Result shape.</param>
	/// <param name="sampleSize">Sample size.</param>
	/// <param name="depth">Depth.</param>
	private MongoDbDataReader(IEnumerable<BsonDocument> documents, MongoDbResultShape shape, int sampleSize, int depth)
	{
		_Shape = shape;
		_SampleSize = Math.Max(sampleSize, documents.Count());
		_Depth = depth;
		_Source = _Single(MongoDbResult.FromDocuments(documents));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Unifies two column types.</summary>
	/// <param name="a">Type a, NULL if unknown.</param>
	/// <param name="b">Type b.</param>
	/// <returns>Returns the common type.</returns>
	internal static Type _Unify(Type? a, Type b)
	{
		if((a == null) || (a == b)) { return b; }
		if(((a == typeof(int)) && (b == typeof(long))) || ((a == typeof(long)) && (b == typeof(int)))) { return typeof(long); }
		if((a == typeof(int) || a == typeof(long) || a == typeof(double)) && (b == typeof(int) || b == typeof(long) || b == typeof(double)))
		{
			return typeof(double);
		}
		return typeof(object);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Returns a single result as an asynchronous sequence.</summary>
	/// <param name="result">Result.</param>
	/// <returns>Returns the sequence.</returns>
	private static async IAsyncEnumerable<MongoDbResult> _Single(MongoDbResult result)
	{
		await Task.CompletedTask.ConfigureAwait(false);
		yield return result;
	}


	/// <summary>Returns if a value is numeric.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns TRUE if the value is numeric, otherwise returns FALSE.</returns>
	private static bool _IsNumeric(object value)
	{
		return value is int or long or double or decimal;
	}





	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Throws an exception if the reader is closed.</summary>
	/// <exception cref="InvalidOperationException">The reader is closed.</exception>
	private void _CheckOpen()
	{
		if(_Closed) { throw new InvalidOperationException("The data reader is closed."); }
	}


	/// <summary>Throws an exception if there is no current row.</summary>
	/// <exception cref="InvalidOperationException">There is no current row.</exception>
	private void _CheckRow()
	{
		_CheckOpen();
		if(_Row == null) { throw new InvalidOperationException("No data exists for the row/column."); }
	}


	/// <summary>Runs a step that communicates with the server, with timeout and cancellation.</summary>
	/// <typeparam name="T">Result type.</typeparam>
	/// <param name="step">Step.</param>
	/// <param name="cancellationToken">Cancellation token of the caller.</param>
	/// <returns>Returns the step result.</returns>
	private async ValueTask<T> _StepAsync<T>(Func<CancellationToken, ValueTask<T>> step, CancellationToken cancellationToken)
	{
		if(_Faulted) { throw new InvalidOperationException("The data reader has failed and cannot be used anymore."); }
		cancellationToken.ThrowIfCancellationRequested();

		CancellationTokenRegistration reg = default;
		if(cancellationToken.CanBeCanceled) { reg = cancellationToken.Register(static m => ((CancellationTokenSource) m!).Cancel(), _Cts); }
		if(_Timeout > 0) { _Cts.CancelAfter(TimeSpan.FromSeconds(_Timeout)); }
		try
		{
			return await step(_Cts.Token).ConfigureAwait(false);
		}
		catch(Exception ex)
		{
			_Faulted = true;
			if(_Cts.IsCancellationRequested)
			{
				if(_Connection != null) { await _Connection._KillOwnOperationsAsync().ConfigureAwait(false); }
				if(cancellationToken.IsCancellationRequested) { throw new OperationCanceledException("The operation was canceled.", ex, cancellationToken); }
				if(_UserCanceled) { throw new OperationCanceledException("The command was canceled.", ex); }
				throw new MongoDbException("The command timeout expired.", ex) { IsTimeout = true };
			}

			Exception e = MongoDbException._Wrap(ex);
			if((e is MongoDbException me) && (_Result != null)) { me._At(_Result.Line, _Result.Column); }
			if(e == ex) { throw; }
			throw e;
		}
		finally
		{
			await reg.DisposeAsync().ConfigureAwait(false);
			if((_Timeout > 0) && (!_Cts.IsCancellationRequested)) { _Cts.CancelAfter(Timeout.InfiniteTimeSpan); }
		}
	}


	/// <summary>Reads the next batch of the current result into the queue.</summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns TRUE if documents have been added, otherwise returns FALSE.</returns>
	private async ValueTask<bool> _FetchAsync(CancellationToken cancellationToken)
	{
		if(_ResultEnd || (_Result == null)) { return false; }

		MongoDbResult r = _Result;
		IReadOnlyList<BsonDocument>? batch = await _StepAsync(m => r.ReadBatchAsync(m), cancellationToken).ConfigureAwait(false);
		if(batch == null)
		{
			_ResultEnd = true;
			return false;
		}
		foreach(BsonDocument i in batch) { _Queue.Enqueue(i); }
		return (batch.Count > 0);
	}


	/// <summary>Releases the current result.</summary>
	/// <returns>Returns a task.</returns>
	private async ValueTask _ReleaseResultAsync()
	{
		if(_Result != null) { await _Result.DisposeAsync().ConfigureAwait(false); }
		_Result = null;
		_Queue.Clear();
		_Row = null;
		_RowValues = null;
		_Columns.Clear();
		_Ordinals.Clear();
		_ColumnNames.Clear();
		_MoreOrdinal = -1;
		_HasRows = false;
		_RowsRead = 0;
		_ResultEnd = false;
	}


	/// <summary>Moves to the next result set.</summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns TRUE if there is another result set, otherwise returns FALSE.</returns>
	private async Task<bool> _MoveNextResultAsync(CancellationToken cancellationToken)
	{
		await _ReleaseResultAsync().ConfigureAwait(false);
		if(_Results == null) { return false; }

		while(true)
		{
			IAsyncEnumerator<MongoDbResult> e = _Results;
			if(!await _StepAsync(m => e.MoveNextAsync(), cancellationToken).ConfigureAwait(false))
			{
				await _Results.DisposeAsync().ConfigureAwait(false);
				_Results = null;
				return false;
			}

			MongoDbResult r = _Results.Current;
			if(r.RecordsAffected >= 0) { _Affected = (Math.Max(_Affected, 0) + r.RecordsAffected); }
			if(!r.IsResultSet)
			{
				await r.DisposeAsync().ConfigureAwait(false);
				continue;
			}

			_Result = r;
			await _PrimeAsync(cancellationToken).ConfigureAwait(false);
			return true;
		}
	}


	/// <summary>Reads the first documents of the current result and determines the columns.</summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns a task.</returns>
	private async Task _PrimeAsync(CancellationToken cancellationToken)
	{
		IReadOnlyList<(string Name, BsonType BsonType, Type Type)>? predefined = _Result!.PredefinedColumns;
		if(_Result.IsStream)
		{
			await _FetchAsync(cancellationToken).ConfigureAwait(false);
			_HasRows = true;
		}
		else
		{
			int n = ((_Shape == MongoDbResultShape.DOCUMENT) ? 1 : ((predefined == null) ? _SampleSize : 1));
			while((_Queue.Count < n) && (!_ResultEnd)) { await _FetchAsync(cancellationToken).ConfigureAwait(false); }
			_HasRows = (_Queue.Count > 0);
		}

		if(_Shape == MongoDbResultShape.DOCUMENT)
		{
			_AddColumn(_DOCUMENT_COLUMN).Type = typeof(BsonDocument);
			_Columns[0].BsonTypes.Add(BsonType.Document);
			return;
		}

		if(predefined != null)
		{
			foreach((string Name, BsonType BsonType, Type Type) i in predefined)
			{
				_Column c = _AddColumn(i.Name);
				c.Type = i.Type;
				c.BsonTypes.Add(i.BsonType);
			}
			_AddMoreColumn();
			return;
		}

		foreach(BsonDocument i in _Queue)
		{
			if(i.Contains("_id")) { _AddColumn("_id"); break; }
		}

		int k = 0;
		foreach(BsonDocument i in _Queue)
		{
			if(k++ >= _SampleSize) { break; }
			foreach(BsonElement j in i)
			{
				_Column c = (_Ordinals.TryGetValue(j.Name, out int o) ? _Columns[o] : _AddColumn(j.Name));
				c.BsonTypes.Add(j.Value.BsonType);
				object v = _Values._FromBson(j.Value);
				if(v is not DBNull) { c.Type = _Unify(c.Type, v.GetType()); }
			}
		}

		if(!_ResultEnd) { _AddMoreColumn(); }
	}


	/// <summary>Adds the column for the fields that are not columns.</summary>
	private void _AddMoreColumn()
	{
		string name = _MORE_COLUMN;
		for(int i = 2; _Ordinals.ContainsKey(name); i++) { name = _MORE_COLUMN + i.ToString(CultureInfo.InvariantCulture); }
		_Column c = _AddColumn(name);
		c.Type = typeof(BsonDocument);
		c.BsonTypes.Add(BsonType.Document);
		c.IsMore = true;
		_MoreOrdinal = c.Ordinal;
	}


	/// <summary>Adds a column.</summary>
	/// <param name="name">Name.</param>
	/// <returns>Returns the column.</returns>
	private _Column _AddColumn(string name)
	{
		_Column rval = new(name, _Columns.Count);
		_Columns.Add(rval);
		_Ordinals[name] = rval.Ordinal;
		_ColumnNames.Add(name);
		return rval;
	}


	/// <summary>Moves to the next row.</summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns TRUE if there is another row, otherwise returns FALSE.</returns>
	private async Task<bool> _ReadAsync(CancellationToken cancellationToken)
	{
		_CheckOpen();
		_Row = null;
		_RowValues = null;
		if(_Result == null) { return false; }
		if(((_Behavior & CommandBehavior.SingleRow) != 0) && (_RowsRead > 0)) { return false; }

		while((_Queue.Count == 0) && (!_ResultEnd)) { await _FetchAsync(cancellationToken).ConfigureAwait(false); }
		if(_Queue.Count == 0) { return false; }

		_Row = _Queue.Dequeue();
		_RowsRead++;
		return true;
	}


	/// <summary>Gets the values of the current row.</summary>
	/// <returns>Returns the values.</returns>
	private object?[] _GetValues()
	{
		_CheckRow();
		if(_RowValues != null) { return _RowValues; }

		_RowValues = new object?[_Columns.Count];
		if(_Shape == MongoDbResultShape.DOCUMENT)
		{
			_RowValues[0] = _Row;
			return _RowValues;
		}

		foreach(_Column i in _Columns)
		{
			if(i.IsMore) { continue; }
			object v = (_Row!.TryGetValue(i.Name, out BsonValue b) ? _Values._FromBson(b) : DBNull.Value);
			if((v is not DBNull) && (i.Type != null) && (v.GetType() != i.Type))
			{
				if((i.Type == typeof(long)) && (v is int n)) { v = (long) n; }
				else if((i.Type == typeof(double)) && (v is int or long)) { v = Convert.ToDouble(v, CultureInfo.InvariantCulture); }
			}
			_RowValues[i.Ordinal] = v;
		}

		if(_MoreOrdinal >= 0)
		{
			BsonDocument more = new();
			foreach(BsonElement i in _Row!)
			{
				if(!_ColumnNames.Contains(i.Name)) { more.Add(i); }
			}
			_RowValues[_MoreOrdinal] = ((more.ElementCount > 0) ? more : DBNull.Value);
		}
		return _RowValues;
	}


	/// <summary>Gets a value that must not be null.</summary>
	/// <param name="ordinal">Ordinal.</param>
	/// <returns>Returns the value.</returns>
	/// <exception cref="InvalidCastException">The value is null.</exception>
	private object _GetNonNull(int ordinal)
	{
		object? rval = GetValue(ordinal);
		if((rval == null) || (rval is DBNull)) { throw new InvalidCastException("Data is null. This method cannot be called on null values."); }
		return rval;
	}


	/// <summary>Gets a numeric value.</summary>
	/// <param name="ordinal">Ordinal.</param>
	/// <returns>Returns the value.</returns>
	/// <exception cref="InvalidCastException">The value is not numeric.</exception>
	private object _GetNumeric(int ordinal)
	{
		object rval = _GetNonNull(ordinal);
		if(!_IsNumeric(rval)) { throw new InvalidCastException("Value of type " + rval.GetType().Name + " is not numeric."); }
		return rval;
	}


	/// <summary>Converts a value for a column of a nested reader.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns the documents of the nested reader.</returns>
	/// <exception cref="InvalidCastException">The value is not a document or an array.</exception>
	private static IEnumerable<BsonDocument> _GetNested(BsonValue? value)
	{
		if(value is BsonDocument d) { return [d]; }
		if(value is BsonArray a) { return a.Select(m => ((m is BsonDocument d) ? d : new BsonDocument("value", m))).ToList(); }
		throw new InvalidCastException("The value is not a document or an array.");
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal methods                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Starts the execution and moves to the first result set.</summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns a task.</returns>
	internal async Task _InitializeAsync(CancellationToken cancellationToken)
	{
		_Results = _Source.GetAsyncEnumerator(_Cts.Token);
		await _MoveNextResultAsync(cancellationToken).ConfigureAwait(false);
	}


	/// <summary>Closes the reader without executing the remaining statements.</summary>
	/// <returns>Returns a task.</returns>
	internal async Task _AbortAsync()
	{
		_Faulted = true;
		await CloseAsync().ConfigureAwait(false);
	}


	/// <summary>Cancels the execution.</summary>
	internal void _Cancel()
	{
		_UserCanceled = true;
		try
		{
			_Cts.Cancel();
		}
		catch(ObjectDisposedException) {}
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the current result, NULL if there is none.</summary>
	public MongoDbResult? CurrentResult
	{
		get { return _Result; }
	}


	/// <summary>Gets if the current result is a stream (<c>watch()</c>): <see cref="DbDataReader.Read"/> waits for the next
	/// event and only returns FALSE when the stream is invalidated. Close the reader or cancel the command to stop.</summary>
	public bool IsStream
	{
		get { return (_Result?.IsStream ?? false); }
	}


	/// <summary>Gets the result shape of the reader.</summary>
	public MongoDbResultShape ResultShape
	{
		get { return _Shape; }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the current document.</summary>
	/// <returns>Returns the document.</returns>
	/// <exception cref="InvalidOperationException">There is no current row.</exception>
	public BsonDocument GetDocument()
	{
		_CheckRow();
		return _Row!;
	}


	/// <summary>Gets the BSON value of a column.</summary>
	/// <param name="ordinal">Ordinal.</param>
	/// <returns>Returns the value, NULL if the field is missing.</returns>
	public BsonValue? GetBsonValue(int ordinal)
	{
		_CheckRow();
		_Column c = _Columns[ordinal];
		if(_Shape == MongoDbResultShape.DOCUMENT) { return _Row; }
		if(c.IsMore) { return ((GetValue(ordinal) is BsonDocument d) ? d : null); }
		return (_Row!.TryGetValue(c.Name, out BsonValue rval) ? rval : null);
	}


	/// <summary>Gets the BSON types found in a column.</summary>
	/// <param name="ordinal">Ordinal.</param>
	/// <returns>Returns the types.</returns>
	public IReadOnlyCollection<BsonType> GetBsonTypes(int ordinal)
	{
		_CheckOpen();
		return _Columns[ordinal].BsonTypes;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] DbDataReader                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public override object this[int ordinal]
	{
		get { return GetValue(ordinal); }
	}


	/// <inheritdoc/>
	public override object this[string name]
	{
		get { return GetValue(GetOrdinal(name)); }
	}


	/// <inheritdoc/>
	public override int Depth
	{
		get { return _Depth; }
	}


	/// <inheritdoc/>
	public override int FieldCount
	{
		get
		{
			_CheckOpen();
			return _Columns.Count;
		}
	}


	/// <inheritdoc/>
	public override bool HasRows
	{
		get
		{
			_CheckOpen();
			return _HasRows;
		}
	}


	/// <inheritdoc/>
	public override bool IsClosed
	{
		get { return _Closed; }
	}


	/// <inheritdoc/>
	/// <remarks>Returns the sum of inserted, matched (updates and replacements) and deleted documents of the statements executed
	/// so far, -1 if no statement was a write.</remarks>
	public override int RecordsAffected
	{
		get { return ((_Affected > int.MaxValue) ? int.MaxValue : (int) _Affected); }
	}


	/// <inheritdoc/>
	public override bool GetBoolean(int ordinal)
	{
		object v = _GetNonNull(ordinal);
		return ((v is bool b) ? b : throw new InvalidCastException("Value of type " + v.GetType().Name + " is not a Boolean."));
	}


	/// <inheritdoc/>
	public override byte GetByte(int ordinal)
	{
		return Convert.ToByte(_GetNumeric(ordinal), CultureInfo.InvariantCulture);
	}


	/// <inheritdoc/>
	public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length)
	{
		object v = _GetNonNull(ordinal);
		byte[] data = (v switch { byte[] a => a, Guid g => g.ToByteArray(), ObjectId o => o.ToByteArray(),
								  _ => throw new InvalidCastException("Value of type " + v.GetType().Name + " is not binary.") });
		if(buffer == null) { return data.Length; }
		if((dataOffset < 0) || (dataOffset > data.Length)) { throw new ArgumentOutOfRangeException(nameof(dataOffset)); }

		int n = (int) Math.Min(length, data.Length - dataOffset);
		Array.Copy(data, dataOffset, buffer, bufferOffset, n);
		return n;
	}


	/// <inheritdoc/>
	public override char GetChar(int ordinal)
	{
		string s = GetString(ordinal);
		return ((s.Length == 1) ? s[0] : throw new InvalidCastException("Value is not a single character."));
	}


	/// <inheritdoc/>
	public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length)
	{
		string s = GetString(ordinal);
		if(buffer == null) { return s.Length; }
		if((dataOffset < 0) || (dataOffset > s.Length)) { throw new ArgumentOutOfRangeException(nameof(dataOffset)); }

		int n = (int) Math.Min(length, s.Length - dataOffset);
		s.CopyTo((int) dataOffset, buffer, bufferOffset, n);
		return n;
	}


	/// <inheritdoc/>
	public override string GetDataTypeName(int ordinal)
	{
		_CheckOpen();
		List<BsonType> t = _Columns[ordinal].BsonTypes.Where(m => (m != BsonType.Null) && (m != BsonType.Undefined)).ToList();
		if(t.Count == 0) { return "null"; }
		if(t.Count == 1) { return _Values._GetTypeName(t[0]); }
		return "mixed";
	}


	/// <inheritdoc/>
	public override DateTime GetDateTime(int ordinal)
	{
		object v = _GetNonNull(ordinal);
		return ((v is DateTime d) ? d : throw new InvalidCastException("Value of type " + v.GetType().Name + " is not a DateTime."));
	}


	/// <inheritdoc/>
	public override decimal GetDecimal(int ordinal)
	{
		return Convert.ToDecimal(_GetNumeric(ordinal), CultureInfo.InvariantCulture);
	}


	/// <inheritdoc/>
	public override double GetDouble(int ordinal)
	{
		return Convert.ToDouble(_GetNumeric(ordinal), CultureInfo.InvariantCulture);
	}


	/// <inheritdoc/>
	public override IEnumerator GetEnumerator()
	{
		return new DbEnumerator(this, closeReader: false);
	}


	/// <inheritdoc/>
	public override Type GetFieldType(int ordinal)
	{
		_CheckOpen();
		return (_Columns[ordinal].Type ?? typeof(object));
	}


	/// <inheritdoc/>
	public override float GetFloat(int ordinal)
	{
		return Convert.ToSingle(_GetNumeric(ordinal), CultureInfo.InvariantCulture);
	}


	/// <inheritdoc/>
	public override Guid GetGuid(int ordinal)
	{
		object v = _GetNonNull(ordinal);
		return ((v is Guid g) ? g : throw new InvalidCastException("Value of type " + v.GetType().Name + " is not a Guid."));
	}


	/// <inheritdoc/>
	public override short GetInt16(int ordinal)
	{
		return Convert.ToInt16(_GetNumeric(ordinal), CultureInfo.InvariantCulture);
	}


	/// <inheritdoc/>
	public override int GetInt32(int ordinal)
	{
		return Convert.ToInt32(_GetNumeric(ordinal), CultureInfo.InvariantCulture);
	}


	/// <inheritdoc/>
	public override long GetInt64(int ordinal)
	{
		return Convert.ToInt64(_GetNumeric(ordinal), CultureInfo.InvariantCulture);
	}


	/// <inheritdoc/>
	public override string GetName(int ordinal)
	{
		_CheckOpen();
		return _Columns[ordinal].Name;
	}


	/// <inheritdoc/>
	public override int GetOrdinal(string name)
	{
		_CheckOpen();
		if(_Ordinals.TryGetValue(name, out int rval)) { return rval; }
		foreach(_Column i in _Columns)
		{
			if(string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)) { return i.Ordinal; }
		}
		throw new IndexOutOfRangeException("No column named '" + name + "'.");
	}


	/// <inheritdoc/>
	public override string GetString(int ordinal)
	{
		object v = _GetNonNull(ordinal);
		return v switch
		{
			string s => s,
			ObjectId o => o.ToString(),
			Guid g => g.ToString(),
			_ => throw new InvalidCastException("Value of type " + v.GetType().Name + " is not a string.")
		};
	}


	/// <inheritdoc/>
	public override object GetValue(int ordinal)
	{
		return (_GetValues()[ordinal] ?? DBNull.Value);
	}


	/// <inheritdoc/>
	public override int GetValues(object[] values)
	{
		object?[] v = _GetValues();
		int n = Math.Min(values.Length, v.Length);
		for(int i = 0; i < n; i++) { values[i] = (v[i] ?? DBNull.Value); }
		return n;
	}


	/// <inheritdoc/>
	public override bool IsDBNull(int ordinal)
	{
		return (GetValue(ordinal) is DBNull);
	}


	/// <inheritdoc/>
	public override T GetFieldValue<T>(int ordinal)
	{
		Type t = typeof(T);
		if(t == typeof(object)) { return (T) GetValue(ordinal); }

		if(typeof(BsonValue).IsAssignableFrom(t))
		{
			BsonValue b = (GetBsonValue(ordinal) ?? BsonNull.Value);
			if(b is T bt) { return bt; }
			throw new InvalidCastException("BSON value of type " + b.BsonType + " cannot be converted to " + t.Name + ".");
		}

		object v = GetValue(ordinal);
		if(v is T rval) { return rval; }

		Type? u = Nullable.GetUnderlyingType(t);
		if(v is DBNull)
		{
			if((!t.IsValueType) || (u != null)) { return default!; }
			throw new InvalidCastException("Data is null. This method cannot be called on null values.");
		}
		u ??= t;

		if(_IsNumeric(v) && (u == typeof(int) || u == typeof(long) || u == typeof(short) || u == typeof(byte) ||
							 u == typeof(double) || u == typeof(float) || u == typeof(decimal)))
		{
			return (T) Convert.ChangeType(v, u, CultureInfo.InvariantCulture);
		}
		if((u == typeof(DateTimeOffset)) && (v is DateTime dt)) { return (T) (object) new DateTimeOffset(dt); }
		if((u == typeof(string)) && (v is ObjectId or Guid)) { return (T) (object) v.ToString()!; }

		if((v is BsonDocument doc) && (!t.IsValueType)) { return BsonSerializer.Deserialize<T>(doc); }
		throw new InvalidCastException("Value of type " + v.GetType().Name + " cannot be converted to " + t.Name + ".");
	}


	/// <inheritdoc/>
	protected override DbDataReader GetDbDataReader(int ordinal)
	{
		MongoDbDataReader rval = new(_GetNested(GetBsonValue(ordinal)), _Shape, _SampleSize, (_Depth + 1));
		rval._InitializeAsync(CancellationToken.None).GetAwaiter().GetResult();
		return rval;
	}


	/// <summary>Returns a data reader for a nested document or array.</summary>
	/// <param name="ordinal">Ordinal.</param>
	/// <returns>Returns the data reader.</returns>
	public new MongoDbDataReader GetData(int ordinal)
	{
		return (MongoDbDataReader) GetDbDataReader(ordinal);
	}


	/// <inheritdoc/>
	public override DataTable GetSchemaTable()
	{
		_CheckOpen();
		DataTable rval = new("SchemaTable");
		rval.Columns.Add(SchemaTableColumn.ColumnName, typeof(string));
		rval.Columns.Add(SchemaTableColumn.ColumnOrdinal, typeof(int));
		rval.Columns.Add(SchemaTableColumn.ColumnSize, typeof(int));
		rval.Columns.Add(SchemaTableColumn.NumericPrecision, typeof(short));
		rval.Columns.Add(SchemaTableColumn.NumericScale, typeof(short));
		rval.Columns.Add(SchemaTableColumn.DataType, typeof(Type));
		rval.Columns.Add(SchemaTableColumn.ProviderType, typeof(string));
		rval.Columns.Add(SchemaTableColumn.IsLong, typeof(bool));
		rval.Columns.Add(SchemaTableColumn.AllowDBNull, typeof(bool));
		rval.Columns.Add(SchemaTableColumn.IsUnique, typeof(bool));
		rval.Columns.Add(SchemaTableColumn.IsKey, typeof(bool));
		rval.Columns.Add(SchemaTableColumn.BaseColumnName, typeof(string));
		rval.Columns.Add(SchemaTableOptionalColumn.IsReadOnly, typeof(bool));
		rval.Columns.Add("DataTypeName", typeof(string));

		foreach(_Column i in _Columns)
		{
			bool key = ((i.Name == "_id") && (_Shape == MongoDbResultShape.COLUMNS));
			Type type = (i.Type ?? typeof(object));
			rval.Rows.Add(i.Name, i.Ordinal, -1, DBNull.Value, DBNull.Value, type, GetDataTypeName(i.Ordinal),
						  ((type == typeof(BsonDocument)) || (type == typeof(BsonArray)) || (type == typeof(byte[]))), (!key), key, key,
						  (i.IsMore ? DBNull.Value : i.Name), i.IsMore, GetDataTypeName(i.Ordinal));
		}
		return rval;
	}


	/// <inheritdoc/>
	public override bool NextResult()
	{
		return NextResultAsync(CancellationToken.None).GetAwaiter().GetResult();
	}


	/// <inheritdoc/>
	public override Task<bool> NextResultAsync(CancellationToken cancellationToken)
	{
		_CheckOpen();
		return _MoveNextResultAsync(cancellationToken);
	}


	/// <inheritdoc/>
	public override bool Read()
	{
		_CheckOpen();
		if((_Queue.Count > 0) && (_Result != null) && (((_Behavior & CommandBehavior.SingleRow) == 0) || (_RowsRead == 0)))
		{
			_Row = _Queue.Dequeue();
			_RowValues = null;
			_RowsRead++;
			return true;
		}
		return _ReadAsync(CancellationToken.None).GetAwaiter().GetResult();
	}


	/// <inheritdoc/>
	public override Task<bool> ReadAsync(CancellationToken cancellationToken)
	{
		return _ReadAsync(cancellationToken);
	}


	/// <inheritdoc/>
	public override void Close()
	{
		CloseAsync().GetAwaiter().GetResult();
	}


	/// <inheritdoc/>
	/// <remarks>Closing executes the statements the reader has not reached yet; their results are discarded.</remarks>
	public override async Task CloseAsync()
	{
		if(_Closed) { return; }

		Exception? error = null;
		try
		{
			await _ReleaseResultAsync().ConfigureAwait(false);
			if((_Results != null) && (!_Faulted))
			{
				while(await _MoveNextResultAsync(CancellationToken.None).ConfigureAwait(false)) {}
			}
		}
		catch(Exception ex) { error = ex; }

		_Closed = true;
		try
		{
			await _ReleaseResultAsync().ConfigureAwait(false);
			if(_Results != null) { await _Results.DisposeAsync().ConfigureAwait(false); }
		}
		catch(Exception) {}
		_Results = null;
		_Cts.Dispose();

		if(((_Behavior & CommandBehavior.CloseConnection) != 0) && (_Connection != null))
		{
			await _Connection.CloseAsync().ConfigureAwait(false);
		}
		if(error != null) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error); }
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
		Dispose(false);
		GC.SuppressFinalize(this);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IDbColumnSchemaGenerator                                                                             //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public ReadOnlyCollection<DbColumn> GetColumnSchema()
	{
		_CheckOpen();
		return new(_Columns.Select(m => (DbColumn) new _DbColumn(m, GetDataTypeName(m.Ordinal), (m.Name == "_id") && (_Shape == MongoDbResultShape.COLUMNS))).ToList());
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [class] _Column                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>This class represents a column.</summary>
	private sealed class _Column
	{
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// constructors                                                                                                 //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <summary>Creates a new instance of this class.</summary>
		/// <param name="name">Name.</param>
		/// <param name="ordinal">Ordinal.</param>
		public _Column(string name, int ordinal)
		{
			Name = name;
			Ordinal = ordinal;
		}



		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// public properties                                                                                            //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <summary>Gets the column name.</summary>
		public string Name
		{
			get;
		}


		/// <summary>Gets the ordinal.</summary>
		public int Ordinal
		{
			get;
		}


		/// <summary>Gets or sets the .NET type, NULL if unknown.</summary>
		public Type? Type
		{
			get; set;
		}


		/// <summary>Gets the BSON types found in the sample.</summary>
		public HashSet<BsonType> BsonTypes
		{
			get;
		} = new();


		/// <summary>Gets or sets if this is the additional fields column.</summary>
		public bool IsMore
		{
			get; set;
		}
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [class] _DbColumn                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>This class provides column schema information.</summary>
	private sealed class _DbColumn: DbColumn
	{
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// constructors                                                                                                 //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <summary>Creates a new instance of this class.</summary>
		/// <param name="column">Column.</param>
		/// <param name="typeName">Data type name.</param>
		/// <param name="key">Key flag.</param>
		public _DbColumn(_Column column, string typeName, bool key)
		{
			ColumnName = column.Name;
			ColumnOrdinal = column.Ordinal;
			DataType = (column.Type ?? typeof(object));
			DataTypeName = typeName;
			AllowDBNull = (!key);
			IsKey = key;
			IsUnique = key;
			IsReadOnly = column.IsMore;
			BaseColumnName = (column.IsMore ? null : column.Name);
			IsLong = ((DataType == typeof(BsonDocument)) || (DataType == typeof(BsonArray)) || (DataType == typeof(byte[])));
		}
	}
}
