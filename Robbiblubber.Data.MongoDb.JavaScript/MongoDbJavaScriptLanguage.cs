namespace Robbiblubber.Data.MongoDb.JavaScript;

using Acornima;



/// <summary>This class implements the JavaScript language (Jint). Scripts use the objects and methods of the shell language
/// (<c>db</c>, collections, cursors, sessions, <c>rs</c>, <c>sh</c>, …) and add variables, functions, loops and conditions.
/// Every expression statement at the top level of the script that has a value produces a result, so that
/// <c>db.people.find()</c> works in both languages; <c>output(value)</c> produces a result from anywhere in the script.
/// <see cref="Instance"/> runs every command in a new scope; <see cref="KeepingGlobals"/> keeps the variables and functions of
/// a connection between its commands, as an interactive shell does.</summary>
public sealed class MongoDbJavaScriptLanguage: IMongoDbLanguage
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="keepGlobals">Keep the globals of a connection between its commands.</param>
	private MongoDbJavaScriptLanguage(bool keepGlobals)
	{
		KeepGlobals = keepGlobals;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public constants                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Language name.</summary>
	public const string NAME = "javascript";



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public static properties                                                                                         //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets the language that runs every command in a new scope.</summary>
	public static MongoDbJavaScriptLanguage Instance
	{
		get;
	} = new(false);


	/// <summary>Gets the language that keeps the global variables and functions of a connection between its commands
	/// (<c>let a = 1</c> in one command, <c>a + 1</c> in the next). Cursors are closed at the end of each command.</summary>
	public static MongoDbJavaScriptLanguage KeepingGlobals
	{
		get;
	} = new(true);



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public static methods                                                                                            //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Returns if a text is a complete script. A text is incomplete if it is invalid only because it ends too early (an
	/// open bracket, string or comment), so that interactive shells can continue on the next line.</summary>
	/// <param name="text">Text.</param>
	/// <returns>Returns TRUE if the text is complete or invalid, FALSE if it needs more input.</returns>
	public static bool IsComplete(string text)
	{
		text ??= "";
		try
		{
			new Parser(_Script._ParserOptions).ParseScript(text);
			return true;
		}
		catch(ParseErrorException ex) { return (ex.Error.Index < text.TrimEnd().Length); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets if the language keeps the globals of a connection between its commands.</summary>
	public bool KeepGlobals
	{
		get;
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [interface] IMongoDbLanguage                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	public string Name
	{
		get { return NAME; }
	}


	/// <inheritdoc/>
	/// <exception cref="MongoDbSyntaxException">The text is not valid JavaScript.</exception>
	public IMongoDbScript Parse(string commandText)
	{
		return _Script._Parse(commandText ?? "", KeepGlobals);
	}
}
