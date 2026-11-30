namespace Robbiblubber.Data.MongoDb.Sql;



/// <summary>This class provides extension methods that enable the SQL language.</summary>
public static class MongoDbSqlExtensions
{
    //#H private static methods

    /// <summary>Adds the SQL language to a language list (replacing it if it is there already).</summary>
    /// <param name="languages">Languages.</param>
    /// <param name="raiseTranslation">Raise the translation of each statement as an info message.</param>
    private static void _Add(IList<IMongoDbLanguage> languages, bool raiseTranslation)
    {
        for(int i = (languages.Count - 1); i >= 0; i--)
        {
            if(languages[i] is MongoDbSqlLanguage) { languages.RemoveAt(i); }
        }
        languages.Add(raiseTranslation ? MongoDbSqlLanguage.RaisingTranslation : MongoDbSqlLanguage.Instance);
    }



    //#H public static methods

    /// <summary>Enables SQL on a connection. Commands that start with SELECT, INSERT INTO, UPDATE or DELETE FROM are translated into the shell language and
    /// executed; all other commands run as before (unless <see cref="MongoDbCommand.Language"/> selects one language).</summary>
    /// <param name="connection">Connection.</param>
    /// <param name="raiseTranslation">Raise the translation of each statement as an info message.</param>
    /// <returns>Returns the connection.</returns>
    public static MongoDbConnection UseSql(this MongoDbConnection connection, bool raiseTranslation = false)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _Add(connection.Languages, raiseTranslation);
        return connection;
    }


    /// <summary>Enables SQL for all connections of a data source (see <see cref="UseSql(MongoDbConnection, bool)"/>).</summary>
    /// <param name="dataSource">Data source.</param>
    /// <param name="raiseTranslation">Raise the translation of each statement as an info message.</param>
    /// <returns>Returns the data source.</returns>
    public static MongoDbDataSource UseSql(this MongoDbDataSource dataSource, bool raiseTranslation = false)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _Add(dataSource.Languages, raiseTranslation);
        return dataSource;
    }
}
