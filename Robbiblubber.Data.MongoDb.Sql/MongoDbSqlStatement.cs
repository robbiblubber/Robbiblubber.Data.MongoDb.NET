namespace Robbiblubber.Data.MongoDb.Sql;



/// <summary>This class represents a translated SQL statement.</summary>
public sealed class MongoDbSqlStatement
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="sql">SQL text.</param>
    /// <param name="shell">Shell text (MQL).</param>
    /// <param name="offset">Offset in the source text.</param>
    /// <param name="length">Length in the source text.</param>
    /// <param name="line">Line in the source text (1-based).</param>
    /// <param name="column">Column in the source text (1-based).</param>
    internal MongoDbSqlStatement(string sql, string shell, int offset, int length, int line, int column)
    {
        Sql = sql;
        Shell = shell;
        Offset = offset;
        Length = length;
        Line = line;
        Column = column;
    }



    //#H public properties

    /// <summary>Gets the SQL text of the statement.</summary>
    public string Sql
    {
        get;
    }


    /// <summary>Gets the translation in the shell language (MQL), for example
    /// <c>db.people.find({ age: { $gt: 30 } }, { name: 1, _id: 0 })</c>. This is the text that is executed.</summary>
    public string Shell
    {
        get;
    }


    /// <summary>Gets the offset of the statement in the source text.</summary>
    public int Offset
    {
        get;
    }


    /// <summary>Gets the length of the statement in the source text.</summary>
    public int Length
    {
        get;
    }


    /// <summary>Gets the line of the statement in the source text (1-based).</summary>
    public int Line
    {
        get;
    }


    /// <summary>Gets the column of the statement in the source text (1-based).</summary>
    public int Column
    {
        get;
    }
}
