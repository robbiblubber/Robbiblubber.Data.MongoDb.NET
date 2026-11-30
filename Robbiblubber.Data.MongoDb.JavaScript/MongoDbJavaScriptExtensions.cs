namespace Robbiblubber.Data.MongoDb.JavaScript;



/// <summary>This class provides extension methods that enable the JavaScript language.</summary>
public static class MongoDbJavaScriptExtensions
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Adds the JavaScript language to a language list (replacing it if it is there already).</summary>
	/// <param name="languages">Languages.</param>
	/// <param name="keepGlobals">Keep the globals of a connection between its commands.</param>
	/// <param name="preferJavaScript">Try JavaScript before the other languages.</param>
	private static void _Add(IList<IMongoDbLanguage> languages, bool keepGlobals, bool preferJavaScript)
	{
		for(int i = (languages.Count - 1); i >= 0; i--)
		{
			if(languages[i] is MongoDbJavaScriptLanguage) { languages.RemoveAt(i); }
		}
		MongoDbJavaScriptLanguage lang = (keepGlobals ? MongoDbJavaScriptLanguage.KeepingGlobals : MongoDbJavaScriptLanguage.Instance);
		if(preferJavaScript) { languages.Insert(0, lang); } else { languages.Add(lang); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public static methods                                                                                            //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Enables JavaScript on a connection. By default the language is added after the shell language: commands that
	/// are valid in the shell language run as before, all others run as JavaScript (unless <see cref="MongoDbCommand.Language"/>
	/// selects one language). With <paramref name="preferJavaScript"/> JavaScript is tried first and the shell language runs
	/// only what JavaScript cannot parse (<c>show dbs</c>, <c>use x</c>, <c>@parameters</c>); this suits interactive shells
	/// that keep their globals, where <c>a</c> must find the variable <c>a</c> of an earlier command.</summary>
	/// <param name="connection">Connection.</param>
	/// <param name="keepGlobals">Keep the global variables and functions between the commands of the connection (as an
	/// interactive shell does); by default every command runs in a new scope.</param>
	/// <param name="preferJavaScript">Try JavaScript before the shell language.</param>
	/// <returns>Returns the connection.</returns>
	public static MongoDbConnection UseJavaScript(this MongoDbConnection connection, bool keepGlobals = false, bool preferJavaScript = false)
	{
		ArgumentNullException.ThrowIfNull(connection);
		_Add(connection.Languages, keepGlobals, preferJavaScript);
		return connection;
	}


	/// <summary>Enables JavaScript for all connections of a data source (see
	/// <see cref="UseJavaScript(MongoDbConnection, bool, bool)"/>).</summary>
	/// <param name="dataSource">Data source.</param>
	/// <param name="keepGlobals">Keep the global variables and functions between the commands of each connection.</param>
	/// <param name="preferJavaScript">Try JavaScript before the shell language.</param>
	/// <returns>Returns the data source.</returns>
	public static MongoDbDataSource UseJavaScript(this MongoDbDataSource dataSource, bool keepGlobals = false, bool preferJavaScript = false)
	{
		ArgumentNullException.ThrowIfNull(dataSource);
		_Add(dataSource.Languages, keepGlobals, preferJavaScript);
		return dataSource;
	}
}
