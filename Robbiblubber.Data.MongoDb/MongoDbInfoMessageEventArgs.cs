namespace Robbiblubber.Data.MongoDb;



/// <summary>This class provides arguments for the <see cref="MongoDbConnection.InfoMessage"/> event.</summary>
public class MongoDbInfoMessageEventArgs: EventArgs
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="message">Message.</param>
	/// <param name="line">Line in the command text (1-based, 0 if unknown).</param>
	public MongoDbInfoMessageEventArgs(string message, int line = 0)
	{
		Message = message;
		Line = line;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the message.</summary>
	public string Message
	{
		get;
	}


	/// <summary>Gets the line in the command text the message refers to (1-based, 0 if unknown).</summary>
	public int Line
	{
		get;
	}
}
