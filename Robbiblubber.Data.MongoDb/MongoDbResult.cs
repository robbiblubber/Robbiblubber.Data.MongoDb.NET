namespace Robbiblubber.Data.MongoDb;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class represents the result of a statement: a stream of documents, a write result or nothing.</summary>
public abstract class MongoDbResult: IAsyncDisposable
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	protected MongoDbResult()
	{}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static members                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Columns of change stream events.</summary>
	private static readonly IReadOnlyList<(string Name, BsonType BsonType, Type Type)> _ChangeStreamColumns =
	[
		("_id", BsonType.Document, typeof(BsonDocument)),
		("operationType", BsonType.String, typeof(string)),
		("clusterTime", BsonType.Timestamp, typeof(BsonTimestamp)),
		("wallTime", BsonType.DateTime, typeof(DateTime)),
		("ns", BsonType.Document, typeof(BsonDocument)),
		("documentKey", BsonType.Document, typeof(BsonDocument)),
		("fullDocument", BsonType.Document, typeof(BsonDocument)),
		("updateDescription", BsonType.Document, typeof(BsonDocument))
	];



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public static methods                                                                                            //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a result without a result set (for example for <c>use</c>).</summary>
	/// <returns>Returns the result.</returns>
	public static MongoDbResult None()
	{
		return new _DocumentResult([], -1, false);
	}


	/// <summary>Creates a result from documents.</summary>
	/// <param name="documents">Documents.</param>
	/// <param name="recordsAffected">Number of affected documents, -1 for queries.</param>
	/// <returns>Returns the result.</returns>
	public static MongoDbResult FromDocuments(IEnumerable<BsonDocument> documents, long recordsAffected = -1)
	{
		return new _DocumentResult(documents.ToList(), recordsAffected, true);
	}


	/// <summary>Creates a result from a cursor that is opened when the result is read.</summary>
	/// <param name="open">Function that opens the cursor.</param>
	/// <returns>Returns the result.</returns>
	public static MongoDbResult FromCursor(Func<CancellationToken, Task<IAsyncCursor<BsonDocument>>> open)
	{
		return new _CursorResult(open, null);
	}


	/// <summary>Creates a result from a change stream. The stream is opened when the data reader moves to the result, and it
	/// delivers events until the reader is closed or the command is canceled.</summary>
	/// <param name="open">Function that opens the change stream cursor.</param>
	/// <returns>Returns the result. Its columns are <c>_id</c>, <c>operationType</c>, <c>clusterTime</c>, <c>wallTime</c>,
	/// <c>ns</c>, <c>documentKey</c>, <c>fullDocument</c>, <c>updateDescription</c> and <c>$more</c> for other fields.</returns>
	public static MongoDbResult FromChangeStream(Func<CancellationToken, Task<IAsyncCursor<BsonDocument>>> open)
	{
		return new _CursorResult(open, _ChangeStreamColumns);
	}


	/// <summary>Creates a result from a value returned by a statement.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns the result. Documents become rows, arrays become one row per element, other values become a row with
	/// a field <c>value</c>.</returns>
	public static MongoDbResult FromValue(object? value)
	{
		switch(value)
		{
			case null: return None();
			case MongoDbResult r: return r;
			case IMongoDbResultSource s: return s.ToResult();
			case BsonDocument d: return FromDocuments([d]);
			case BsonArray a: return FromDocuments(a.Select(m => ((m is BsonDocument d) ? d : new BsonDocument("value", m))));
			case BsonValue v: return FromDocuments([new BsonDocument("value", v)]);
			case IEnumerable<BsonDocument> l: return FromDocuments(l);
		}
		return FromDocuments([new BsonDocument("value", BsonValue.Create(value.ToString()))]);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets or sets the line of the statement that produced this result (1-based, 0 if unknown).</summary>
	public int Line
	{
		get; set;
	}


	/// <summary>Gets or sets the column of the statement that produced this result (1-based, 0 if unknown).</summary>
	public int Column
	{
		get; set;
	}


	/// <summary>Gets or sets the text of the statement that produced this result.</summary>
	public string StatementText
	{
		get; set;
	} = "";


	/// <summary>Gets the number of documents affected by a write, -1 for other statements.</summary>
	public virtual long RecordsAffected
	{
		get { return -1; }
	}


	/// <summary>Gets if this result is a result set. Results that are not result sets are skipped by data readers.</summary>
	public virtual bool IsResultSet
	{
		get { return true; }
	}


	/// <summary>Gets if this result is a stream (a change stream): it does not end by itself, and
	/// <see cref="ReadBatchAsync"/> may return empty batches while it waits for new documents.</summary>
	public virtual bool IsStream
	{
		get { return false; }
	}


	/// <summary>Gets the columns of the result if they are known in advance, NULL if data readers determine them from the
	/// first documents. Fields that are not listed go to the column <c>$more</c>.</summary>
	public virtual IReadOnlyList<(string Name, BsonType BsonType, Type Type)>? PredefinedColumns
	{
		get { return null; }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Reads the next batch of documents.</summary>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the next batch, or NULL if there are no more documents.</returns>
	public abstract ValueTask<IReadOnlyList<BsonDocument>?> ReadBatchAsync(CancellationToken cancellationToken);



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IAsyncDisposable                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Releases the resources of this result.</summary>
	/// <returns>Returns a task.</returns>
	public virtual ValueTask DisposeAsync()
	{
		GC.SuppressFinalize(this);
		return ValueTask.CompletedTask;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [class] _DocumentResult                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>This class implements a result with documents in memory.</summary>
	private sealed class _DocumentResult: MongoDbResult
	{
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// private members                                                                                              //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <summary>Documents.</summary>
		private IReadOnlyList<BsonDocument>? _Documents;

		/// <summary>Affected documents.</summary>
		private readonly long _Affected;

		/// <summary>Result set flag.</summary>
		private readonly bool _IsResultSet;



		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// constructors                                                                                                 //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <summary>Creates a new instance of this class.</summary>
		/// <param name="documents">Documents.</param>
		/// <param name="affected">Affected documents.</param>
		/// <param name="isResultSet">Result set flag.</param>
		public _DocumentResult(IReadOnlyList<BsonDocument> documents, long affected, bool isResultSet)
		{
			_Documents = documents;
			_Affected = affected;
			_IsResultSet = isResultSet;
		}



		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// [override] MongoDbResult                                                                                     //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <inheritdoc/>
		public override long RecordsAffected
		{
			get { return _Affected; }
		}


		/// <inheritdoc/>
		public override bool IsResultSet
		{
			get { return _IsResultSet; }
		}


		/// <inheritdoc/>
		public override ValueTask<IReadOnlyList<BsonDocument>?> ReadBatchAsync(CancellationToken cancellationToken)
		{
			IReadOnlyList<BsonDocument>? rval = _Documents;
			_Documents = null;
			return ValueTask.FromResult(rval);
		}
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [class] _CursorResult                                                                                            //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>This class implements a result that reads from a cursor.</summary>
	private sealed class _CursorResult: MongoDbResult
	{
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// private members                                                                                              //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <summary>Open function.</summary>
		private Func<CancellationToken, Task<IAsyncCursor<BsonDocument>>>? _Open;

		/// <summary>Cursor.</summary>
		private IAsyncCursor<BsonDocument>? _Cursor;

		/// <summary>End flag.</summary>
		private bool _End;

		/// <summary>Columns of a stream, NULL if the result is not a stream.</summary>
		private readonly IReadOnlyList<(string Name, BsonType BsonType, Type Type)>? _StreamColumns;



		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// constructors                                                                                                 //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <summary>Creates a new instance of this class.</summary>
		/// <param name="open">Open function.</param>
		/// <param name="streamColumns">Columns of a stream, NULL if the result is not a stream.</param>
		public _CursorResult(Func<CancellationToken, Task<IAsyncCursor<BsonDocument>>> open, IReadOnlyList<(string Name, BsonType BsonType, Type Type)>? streamColumns)
		{
			_Open = open;
			_StreamColumns = streamColumns;
		}



		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////
		// [override] MongoDbResult                                                                                     //
		//////////////////////////////////////////////////////////////////////////////////////////////////////////////////

		/// <inheritdoc/>
		public override bool IsStream
		{
			get { return (_StreamColumns != null); }
		}


		/// <inheritdoc/>
		public override IReadOnlyList<(string Name, BsonType BsonType, Type Type)>? PredefinedColumns
		{
			get { return _StreamColumns; }
		}


		/// <inheritdoc/>
		public override async ValueTask<IReadOnlyList<BsonDocument>?> ReadBatchAsync(CancellationToken cancellationToken)
		{
			if(_End) { return null; }
			if(_Open != null)
			{
				Func<CancellationToken, Task<IAsyncCursor<BsonDocument>>> open = _Open;
				_Open = null;
				_Cursor = await open(cancellationToken).ConfigureAwait(false);
				if(_StreamColumns != null) { return []; }
			}

			while(await _Cursor!.MoveNextAsync(cancellationToken).ConfigureAwait(false))
			{
				List<BsonDocument> rval = _Cursor.Current.ToList();
				if((rval.Count > 0) || (_StreamColumns != null)) { return rval; }
			}

			_End = true;
			_Cursor.Dispose();
			_Cursor = null;
			return null;
		}


		/// <inheritdoc/>
		public override ValueTask DisposeAsync()
		{
			_End = true;
			_Cursor?.Dispose();
			_Cursor = null;
			return base.DisposeAsync();
		}
	}
}



/// <summary>Objects that can be returned as a result implement this interface (for example cursors).</summary>
public interface IMongoDbResultSource
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// methods                                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates the result for this object.</summary>
	/// <returns>Returns the result.</returns>
	MongoDbResult ToResult();
}
