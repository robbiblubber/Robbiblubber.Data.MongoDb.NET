namespace Robbiblubber.Data.MongoDb;



/// <summary>Command languages implement this interface. The shell language is built in; extensions (JavaScript, SQL) register
/// their languages on a data source or a connection.</summary>
public interface IMongoDbLanguage
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// properties                                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the language name (for example <c>shell</c>, <c>javascript</c> or <c>sql</c>).</summary>
	string Name { get; }



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// methods                                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Parses a command text.</summary>
	/// <param name="commandText">Command text.</param>
	/// <returns>Returns the parsed script.</returns>
	/// <exception cref="MongoDbSyntaxException">The command text is not valid in this language.</exception>
	IMongoDbScript Parse(string commandText);
}



/// <summary>Parsed command texts implement this interface.</summary>
public interface IMongoDbScript
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// methods                                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Executes the script. Each statement produces a result; results are produced when the reader moves to them.</summary>
	/// <param name="context">Execution context.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>Returns the results.</returns>
	IAsyncEnumerable<MongoDbResult> ExecuteAsync(MongoDbExecutionContext context, CancellationToken cancellationToken);
}
