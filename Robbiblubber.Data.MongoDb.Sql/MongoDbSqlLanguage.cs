namespace Robbiblubber.Data.MongoDb.Sql;

using System.Runtime.CompilerServices;

using Robbiblubber.Data.MongoDb.Shell;



/// <summary>This class implements the SQL language. Each SQL statement is translated into the shell language (see
/// <see cref="MongoDbSqlTranslator"/>) and the translation is executed, so the results are those of the shown MQL.
/// <see cref="Instance"/> executes quietly; <see cref="RaisingTranslation"/> raises the translation of each statement as an
/// info message before executing it.</summary>
public sealed class MongoDbSqlLanguage: IMongoDbLanguage
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="raiseTranslation">Raise the translation as an info message.</param>
    private MongoDbSqlLanguage(bool raiseTranslation)
    {
        RaiseTranslation = raiseTranslation;
    }



    //#H public constants

    /// <summary>Language name.</summary>
    public const string NAME = "sql";



    //#H public static properties

    /// <summary>Gets the language that executes the translations quietly.</summary>
    public static MongoDbSqlLanguage Instance
    {
        get;
    } = new(false);


    /// <summary>Gets the language that raises the translation of each statement as an info message.</summary>
    public static MongoDbSqlLanguage RaisingTranslation
    {
        get;
    } = new(true);



    //#H public properties

    /// <summary>Gets if the translation of each statement is raised as an info message.</summary>
    public bool RaiseTranslation
    {
        get;
    }



    //#H [interface] IMongoDbLanguage

    /// <inheritdoc/>
    public string Name
    {
        get { return NAME; }
    }


    /// <inheritdoc/>
    public IMongoDbScript Parse(string commandText)
    {
        IReadOnlyList<MongoDbSqlStatement> statements = MongoDbSqlTranslator.Translate(commandText ?? "");
        if(statements.Count == 0) { throw new MongoDbSyntaxException("Not an SQL statement.", 1, 1); }

        List<(MongoDbSqlStatement, IMongoDbScript)> scripts = [];
        foreach(MongoDbSqlStatement i in statements)
        {
            try
            {
                scripts.Add((i, MongoDbShellLanguage.Instance.Parse(i.Shell)));
            }
            catch(MongoDbSyntaxException ex)
            {
                throw new MongoDbSyntaxException("The translation is invalid: " + ex.Message + " (" + i.Shell + ")", i.Line, i.Column);
            }
        }
        return new _Script(scripts, RaiseTranslation);
    }



    //#H [class] _Script

    /// <summary>This class implements a translated SQL script.</summary>
    private sealed class _Script: IMongoDbScript
    {
        //#H private members

        /// <summary>Statements and their shell scripts.</summary>
        private readonly List<(MongoDbSqlStatement Statement, IMongoDbScript Script)> _Statements;

        /// <summary>Raise the translation as an info message.</summary>
        private readonly bool _Raise;



        //#H constructors

        /// <summary>Creates a new instance of this class.</summary>
        /// <param name="statements">Statements and their shell scripts.</param>
        /// <param name="raise">Raise the translation as an info message.</param>
        public _Script(List<(MongoDbSqlStatement, IMongoDbScript)> statements, bool raise)
        {
            _Statements = statements;
            _Raise = raise;
        }



        //#H [interface] IMongoDbScript

        /// <inheritdoc/>
        public async IAsyncEnumerable<MongoDbResult> ExecuteAsync(MongoDbExecutionContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach((MongoDbSqlStatement statement, IMongoDbScript script) in _Statements)
            {
                if(_Raise) { context.RaiseMessage(statement.Shell, statement.Line); }
                await foreach(MongoDbResult i in script.ExecuteAsync(context, cancellationToken).ConfigureAwait(false)) { yield return i; }
            }
        }
    }
}
