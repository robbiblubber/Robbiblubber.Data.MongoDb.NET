namespace Robbiblubber.Data.MongoDb;

using System.Data.Common;

using MongoDB.Bson;
using MongoDB.Driver;



/// <summary>This class represents an error reported by the MongoDB provider or the server.</summary>
public class MongoDbException: DbException
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Error labels.</summary>
	private readonly string[] _Labels;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="message">Error message.</param>
	public MongoDbException(string message): this(message, null)
	{}


	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="message">Error message.</param>
	/// <param name="innerException">Inner exception.</param>
	public MongoDbException(string message, Exception? innerException): base(message, innerException)
	{
		_Labels = [];
		ServerCode = -1;
		CodeName = "";
	}


	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="message">Error message.</param>
	/// <param name="innerException">Inner exception.</param>
	/// <param name="serverCode">Server error code.</param>
	/// <param name="codeName">Server error code name.</param>
	/// <param name="labels">Error labels.</param>
	public MongoDbException(string message, Exception? innerException, int serverCode, string? codeName, IEnumerable<string>? labels):
		base(message, innerException)
	{
		ServerCode = serverCode;
		CodeName = (codeName ?? "");
		_Labels = ((labels == null) ? [] : labels.ToArray());
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Converts an exception thrown by the driver into a provider exception.</summary>
	/// <param name="ex">Exception.</param>
	/// <returns>Returns the provider exception, or the original exception if it should not be converted.</returns>
	internal static Exception _Wrap(Exception ex)
	{
		if(ex is MongoDbException) { return ex; }
		if(ex is OperationCanceledException) { return ex; }

		MongoDbException rval;
		switch(ex)
		{
			case MongoAuthenticationException:
				rval = new MongoDbException(ex.Message, ex) { IsAuthenticationError = true }; break;
			case MongoExecutionTimeoutException mt:
				rval = new MongoDbException(ex.Message, ex, mt.Code, mt.CodeName, _GetLabels(ex)) { IsTimeout = true }; break;
			case MongoWriteException mw:
				rval = new MongoDbException((mw.WriteError?.Message ?? mw.WriteConcernError?.Message ?? ex.Message), ex,
											(mw.WriteError?.Code ?? mw.WriteConcernError?.Code ?? -1), null, _GetLabels(ex))
				{
					Details = (mw.WriteError?.Details ?? mw.WriteConcernError?.Details)
				};
				break;
			case MongoBulkWriteException mb:
				string msg = ((mb.WriteErrors.Count > 0) ? mb.WriteErrors[0].Message : (mb.WriteConcernError?.Message ?? ex.Message));
				if(mb.WriteErrors.Count > 1) { msg += " (" + mb.WriteErrors.Count + " write errors)"; }
				rval = new MongoDbException(msg, ex, ((mb.WriteErrors.Count > 0) ? mb.WriteErrors[0].Code : -1), null, _GetLabels(ex))
				{
					Details = _GetBulkDetails(mb)
				};
				break;
			case MongoCommandException mc:
				rval = new MongoDbException(mc.ErrorMessage ?? ex.Message, ex, mc.Code, mc.CodeName, _GetLabels(ex))
				{
					Details = (mc.Result?.GetValue("errInfo", null) as BsonDocument)
				};
				break;
			case MongoConnectionException:
				rval = new MongoDbException(ex.Message, ex, -1, null, _GetLabels(ex)) { _Transient = true }; break;
			case MongoException:
				rval = new MongoDbException(ex.Message, ex, -1, null, _GetLabels(ex)); break;
			case TimeoutException:
				rval = new MongoDbException(ex.Message, ex) { IsTimeout = true, _Transient = true }; break;
			case FormatException:
			case ArgumentException:
			case InvalidOperationException:
			case InvalidCastException:
			case NotSupportedException:
				rval = new MongoDbException(ex.Message, ex); break;
			default:
				return ex;
		}
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the error labels of a driver exception.</summary>
	/// <param name="ex">Exception.</param>
	/// <returns>Returns the labels.</returns>
	private static IEnumerable<string> _GetLabels(Exception ex)
	{
		return ((ex is MongoException me) ? me.ErrorLabels : []);
	}


	/// <summary>Creates the details document of a bulk write error.</summary>
	/// <param name="ex">Exception.</param>
	/// <returns>Returns the details: the write errors with their index and the counts of the writes that succeeded.</returns>
	private static BsonDocument _GetBulkDetails(MongoBulkWriteException ex)
	{
		BsonDocument rval = new()
		{
			{ "writeErrors", new BsonArray(ex.WriteErrors.Select(m =>
				{
					BsonDocument e = new() { { "index", m.Index }, { "code", m.Code }, { "errmsg", m.Message } };
					if(m.Details != null) { e.Add("errInfo", m.Details); }
					return e;
				})) }
		};
		if(ex.WriteConcernError != null) { rval.Add("writeConcernError", new BsonDocument { { "code", ex.WriteConcernError.Code }, { "errmsg", ex.WriteConcernError.Message } }); }
		if((ex is MongoBulkWriteException<BsonDocument> g) && (g.Result != null) && g.Result.IsAcknowledged)
		{
			rval.Add("insertedCount", g.Result.InsertedCount);
			rval.Add("matchedCount", g.Result.MatchedCount);
			rval.Add("modifiedCount", (g.Result.IsModifiedCountAvailable ? g.Result.ModifiedCount : BsonNull.Value));
			rval.Add("deletedCount", g.Result.DeletedCount);
			rval.Add("upsertedCount", g.Result.Upserts.Count);
		}
		return rval;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal properties                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets or sets if the error is transient regardless of its labels.</summary>
	internal bool _Transient
	{
		get; set;
	}


	/// <summary>Gets or sets the batch command that failed, NULL if the error did not occur in a batch.</summary>
	internal MongoDbBatchCommand? _BatchCommand
	{
		get; set;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal methods                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Sets the position of the error if it has none yet.</summary>
	/// <param name="line">Line (1-based).</param>
	/// <param name="column">Column (1-based).</param>
	/// <returns>Returns this instance.</returns>
	internal MongoDbException _At(int line, int column)
	{
		if(Line == 0) { Line = line; Column = column; }
		return this;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the error code reported by the server, -1 if there is none.</summary>
	public int ServerCode
	{
		get;
	}


	/// <summary>Gets the error code name reported by the server, an empty string if there is none.</summary>
	public string CodeName
	{
		get;
	}


	/// <summary>Gets the error labels reported by the server.</summary>
	public IReadOnlyList<string> ErrorLabels
	{
		get { return _Labels; }
	}


	/// <summary>Gets the line in the command text where the error occurred (1-based, 0 if unknown).</summary>
	public int Line
	{
		get; internal set;
	}


	/// <summary>Gets the column in the command text where the error occurred (1-based, 0 if unknown).</summary>
	public int Column
	{
		get; internal set;
	}


	/// <summary>Gets if the error is an authentication error.</summary>
	public bool IsAuthenticationError
	{
		get; internal set;
	}


	/// <summary>Gets details reported by the server, NULL if there are none. For a document that fails validation this is the
	/// <c>errInfo</c> document that names the rules that were not satisfied; for a failed bulk write it lists the write errors
	/// with their index (<c>writeErrors</c>) and the counts of the writes that succeeded.</summary>
	public BsonDocument? Details
	{
		get; internal set;
	}


	/// <summary>Gets if the error is a timeout.</summary>
	public bool IsTimeout
	{
		get; internal set;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] DbException                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	protected override DbBatchCommand? DbBatchCommand
	{
		get { return _BatchCommand; }
	}


	/// <inheritdoc/>
	public override bool IsTransient
	{
		get { return (_Transient || _Labels.Contains("TransientTransactionError") || _Labels.Contains("RetryableWriteError")); }
	}
}
