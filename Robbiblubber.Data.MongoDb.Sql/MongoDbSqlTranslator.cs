namespace Robbiblubber.Data.MongoDb.Sql;



/// <summary>This class translates SQL into the shell language (MQL). The supported subset is SELECT with INNER and LEFT JOIN,
/// WHERE, GROUP BY, HAVING, ORDER BY, LIMIT and OFFSET, and simple INSERT, UPDATE and DELETE on one collection; subqueries and
/// DDL are not supported. Simple queries become <c>find()</c>, all others an aggregation pipeline.</summary>
/// <remarks>
/// <para>Names: unquoted keywords are case-insensitive, field and collection names are case-sensitive (as in MongoDB). Names
/// that contain dots or are keywords are quoted: <c>"fs.files"</c>, <c>`order`</c> or <c>[order]</c>. <c>FROM other.coll</c>
/// queries the database <c>other</c>, <c>FROM db.coll</c> the current database (as in the shell); dotted field paths (<c>address.city</c>) address embedded documents.</para>
/// <para>NULL and missing fields: <c>IS NULL</c> is true for NULL and for missing fields (as <c>{ f: null }</c> in MongoDB);
/// <c>IS MISSING</c> is true for missing fields only. <c>&lt;&gt;</c>, <c>NOT IN</c> and <c>NOT LIKE</c> are true for missing
/// fields, unlike SQL. Comparisons with NULL (<c>= NULL</c>) are rejected.</para>
/// <para>Arrays: a condition on an array field is true if one element matches (<c>tags = 'x'</c> finds documents whose
/// <c>tags</c> contain <c>'x'</c>).</para>
/// <para>Changes: <c>INSERT INTO c (a, b.x) VALUES (…), (…)</c> becomes <c>insertOne()</c> or <c>insertMany()</c>; dotted
/// columns become embedded documents and NULL is stored as null. <c>UPDATE c SET a = 1, n = n + 1 WHERE …</c> becomes
/// <c>updateMany()</c> with <c>$set</c> and <c>$inc</c>, or with an update pipeline if a value is computed from fields (all values
/// are computed from the document before the change, as in SQL). <c>DELETE FROM c WHERE …</c> becomes <c>deleteMany()</c>;
/// without WHERE, all documents are changed or deleted.</para>
/// <para>Joins: <c>FROM people p [LEFT] JOIN orders o ON o.person = p._id</c> becomes <c>$lookup</c> and <c>$unwind</c>; the
/// joined document is the field named by the alias (<c>o.total</c>), fields without alias are fields of the first collection.
/// An ON with one equality uses <c>localField</c>/<c>foreignField</c>, other conditions a pipeline with <c>$expr</c>. Joined
/// collections must be in the same database. Conditions of WHERE on the first collection run before the joins. As in MongoDB,
/// a missing or NULL join field matches documents where the other field is missing or NULL too; RIGHT, FULL and CROSS JOIN are
/// not supported.</para>
/// <para>Column names: in pipelines, dotted fields without alias are named by their last segment (<c>o.total</c> becomes
/// <c>total</c>); <c>find()</c> returns them as embedded documents, as MongoDB does.</para>
/// <para>LIKE is case-sensitive; ILIKE is case-insensitive. Aggregates without GROUP BY return no row (instead of one row with
/// COUNT 0) if no document matches.</para>
/// </remarks>
public static class MongoDbSqlTranslator
{
    //#H public static methods

    /// <summary>Returns if a text is an SQL statement (it starts with SELECT, INSERT INTO, UPDATE name or DELETE FROM; comments are
    /// skipped).</summary>
    /// <param name="text">Text.</param>
    /// <returns>Returns TRUE if the text starts with an SQL statement, otherwise returns FALSE.</returns>
    public static bool IsSql(string text)
    {
        return _SqlParser._IsSql(text ?? "");
    }


    /// <summary>Translates SQL text into shell statements.</summary>
    /// <param name="sql">SQL text with one or more statements, separated by semicolons.</param>
    /// <returns>Returns the translated statements.</returns>
    /// <exception cref="MongoDbSyntaxException">The text is invalid or uses an unsupported construct.</exception>
    public static IReadOnlyList<MongoDbSqlStatement> Translate(string sql)
    {
        sql ??= "";
        List<MongoDbSqlStatement> rval = [];
        foreach((_SqlStatement s, int offset, int length) in _SqlParser._Parse(sql))
        {
            rval.Add(new(sql.Substring(offset, length), _SqlTranslator._Translate(s), offset, length, s.Token.Line, s.Token.Column));
        }
        return rval;
    }


    /// <summary>Translates SQL text into shell text (the statements on separate lines).</summary>
    /// <param name="sql">SQL text.</param>
    /// <returns>Returns the shell text.</returns>
    /// <exception cref="MongoDbSyntaxException">The text is invalid or uses an unsupported construct.</exception>
    public static string ToShell(string sql)
    {
        return string.Join("\n", Translate(sql).Select(m => m.Shell));
    }
}
