namespace Robbiblubber.Data.MongoDb;



/// <summary>This class represents a syntax error in a command text.</summary>
public class MongoDbSyntaxException: MongoDbException
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="message">Error message.</param>
	/// <param name="line">Line (1-based).</param>
	/// <param name="column">Column (1-based).</param>
	public MongoDbSyntaxException(string message, int line, int column): base(message)
	{
		Line = line;
		Column = column;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal properties                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets or sets if the error is caused by the end of the text (an incomplete statement).</summary>
	internal bool _Incomplete
	{
		get; set;
	}
}
