namespace Robbiblubber.Data.MongoDb.Sql;



/// <summary>This is the base class for expression nodes.</summary>
internal abstract class _SqlNode
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="token">First token.</param>
    protected _SqlNode(_SqlToken token)
    {
        Token = token;
    }



    //#H public properties

    /// <summary>Gets the first token (for error positions).</summary>
    public _SqlToken Token
    {
        get;
    }


    /// <summary>Gets a canonical text that is equal for equal expressions (used to match GROUP BY expressions).</summary>
    public abstract string Key
    {
        get;
    }


    /// <summary>Gets the child nodes.</summary>
    public virtual IEnumerable<_SqlNode> Children
    {
        get { return []; }
    }



    //#H public methods

    /// <summary>Returns if the node or one of its descendants matches a condition.</summary>
    /// <param name="predicate">Condition.</param>
    /// <returns>Returns TRUE if a node matches, otherwise returns FALSE.</returns>
    public bool Any(Func<_SqlNode, bool> predicate)
    {
        return (predicate(this) || Children.Any(m => m.Any(predicate)));
    }
}



/// <summary>Literal kinds.</summary>
internal enum _SqlLiteralKind: int
{
    /// <summary>NULL.</summary>
    NULL = 0,

    /// <summary>TRUE or FALSE.</summary>
    BOOLEAN = 1,

    /// <summary>Number.</summary>
    NUMBER = 2,

    /// <summary>String.</summary>
    STRING = 3,

    /// <summary>Date and time (<c>DATE '…'</c>, <c>TIMESTAMP '…'</c>).</summary>
    DATE = 4,

    /// <summary>Object ID (<c>ObjectId('…')</c>).</summary>
    OBJECTID = 5
}



/// <summary>This class represents a literal.</summary>
internal sealed class _SqlLiteral: _SqlNode
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="token">Token.</param>
    /// <param name="kind">Kind.</param>
    /// <param name="value">Value text (number text, string value, "true"/"false").</param>
    public _SqlLiteral(_SqlToken token, _SqlLiteralKind kind, string value): base(token)
    {
        Kind = kind;
        Value = value;
    }



    //#H public properties

    /// <summary>Gets the kind.</summary>
    public _SqlLiteralKind Kind
    {
        get;
    }


    /// <summary>Gets the value text.</summary>
    public string Value
    {
        get;
    }


    /// <inheritdoc/>
    public override string Key
    {
        get { return "L" + (int) Kind + ":" + Value; }
    }
}



/// <summary>This class represents a parameter (<c>@name</c>).</summary>
internal sealed class _SqlParameter: _SqlNode
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="token">Token.</param>
    public _SqlParameter(_SqlToken token): base(token)
    {}



    //#H public properties

    /// <summary>Gets the parameter name.</summary>
    public string Name
    {
        get { return Token.Text; }
    }


    /// <inheritdoc/>
    public override string Key
    {
        get { return "@" + Name; }
    }
}



/// <summary>This class represents a field path (<c>a</c>, <c>a.b.c</c>).</summary>
internal sealed class _SqlPath: _SqlNode
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="token">First token.</param>
    /// <param name="segments">Segments.</param>
    public _SqlPath(_SqlToken token, List<string> segments): base(token)
    {
        Segments = segments;
    }



    //#H public properties

    /// <summary>Gets or sets the segments (the translator removes collection aliases).</summary>
    public List<string> Segments
    {
        get; set;
    }


    /// <summary>Gets the dotted path.</summary>
    public string Path
    {
        get { return string.Join(".", Segments); }
    }


    /// <inheritdoc/>
    public override string Key
    {
        get { return "P:" + Path; }
    }
}



/// <summary>This class represents a star (<c>*</c> or <c>alias.*</c>) in the select list.</summary>
internal sealed class _SqlStar: _SqlNode
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="token">Token.</param>
    /// <param name="qualifier">Qualifier or NULL.</param>
    public _SqlStar(_SqlToken token, string? qualifier): base(token)
    {
        Qualifier = qualifier;
    }



    //#H public properties

    /// <summary>Gets the qualifier (collection name or alias) or NULL.</summary>
    public string? Qualifier
    {
        get;
    }


    /// <inheritdoc/>
    public override string Key
    {
        get { return "*"; }
    }
}



/// <summary>This class represents a unary operation (<c>-x</c>, <c>NOT x</c>).</summary>
internal sealed class _SqlUnary: _SqlNode
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="token">Operator token.</param>
    /// <param name="op">Operator ("-" or "NOT").</param>
    /// <param name="operand">Operand.</param>
    public _SqlUnary(_SqlToken token, string op, _SqlNode operand): base(token)
    {
        Operator = op;
        Operand = operand;
    }



    //#H public properties

    /// <summary>Gets the operator.</summary>
    public string Operator
    {
        get;
    }


    /// <summary>Gets the operand.</summary>
    public _SqlNode Operand
    {
        get;
    }


    /// <inheritdoc/>
    public override string Key
    {
        get { return "(" + Operator + " " + Operand.Key + ")"; }
    }


    /// <inheritdoc/>
    public override IEnumerable<_SqlNode> Children
    {
        get { return [Operand]; }
    }
}



/// <summary>This class represents a binary operation.</summary>
internal sealed class _SqlBinary: _SqlNode
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="token">Operator token.</param>
    /// <param name="op">Operator (OR, AND, =, &lt;&gt;, &lt;, &lt;=, &gt;, &gt;=, +, -, *, /, %, ||).</param>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    public _SqlBinary(_SqlToken token, string op, _SqlNode left, _SqlNode right): base(token)
    {
        Operator = op;
        Left = left;
        Right = right;
    }



    //#H public properties

    /// <summary>Gets the operator.</summary>
    public string Operator
    {
        get;
    }


    /// <summary>Gets the left operand.</summary>
    public _SqlNode Left
    {
        get;
    }


    /// <summary>Gets the right operand.</summary>
    public _SqlNode Right
    {
        get;
    }


    /// <inheritdoc/>
    public override string Key
    {
        get { return "(" + Left.Key + " " + Operator + " " + Right.Key + ")"; }
    }


    /// <inheritdoc/>
    public override IEnumerable<_SqlNode> Children
    {
        get { return [Left, Right]; }
    }
}



/// <summary>This class represents an IN predicate.</summary>
internal sealed class _SqlIn: _SqlNode
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="token">IN token.</param>
    /// <param name="operand">Operand.</param>
    /// <param name="items">List items.</param>
    /// <param name="not">NOT IN.</param>
    public _SqlIn(_SqlToken token, _SqlNode operand, List<_SqlNode> items, bool not): base(token)
    {
        Operand = operand;
        Items = items;
        Not = not;
    }



    //#H public properties

    /// <summary>Gets the operand.</summary>
    public _SqlNode Operand
    {
        get;
    }


    /// <summary>Gets the list items.</summary>
    public List<_SqlNode> Items
    {
        get;
    }


    /// <summary>Gets if the predicate is negated.</summary>
    public bool Not
    {
        get;
    }


    /// <inheritdoc/>
    public override string Key
    {
        get { return "(" + Operand.Key + (Not ? " NOT" : "") + " IN (" + string.Join(", ", Items.Select(m => m.Key)) + "))"; }
    }


    /// <inheritdoc/>
    public override IEnumerable<_SqlNode> Children
    {
        get { return Items.Prepend(Operand); }
    }
}



/// <summary>This class represents a LIKE predicate.</summary>
internal sealed class _SqlLike: _SqlNode
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="token">LIKE token.</param>
    /// <param name="operand">Operand.</param>
    /// <param name="pattern">Pattern.</param>
    /// <param name="escape">Escape character or '\0'.</param>
    /// <param name="ignoreCase">ILIKE (case-insensitive).</param>
    /// <param name="not">NOT LIKE.</param>
    public _SqlLike(_SqlToken token, _SqlNode operand, string pattern, char escape, bool ignoreCase, bool not): base(token)
    {
        Operand = operand;
        Pattern = pattern;
        Escape = escape;
        IgnoreCase = ignoreCase;
        Not = not;
    }



    //#H public properties

    /// <summary>Gets the operand.</summary>
    public _SqlNode Operand
    {
        get;
    }


    /// <summary>Gets the pattern.</summary>
    public string Pattern
    {
        get;
    }


    /// <summary>Gets the escape character or '\0'.</summary>
    public char Escape
    {
        get;
    }


    /// <summary>Gets if the comparison is case-insensitive.</summary>
    public bool IgnoreCase
    {
        get;
    }


    /// <summary>Gets if the predicate is negated.</summary>
    public bool Not
    {
        get;
    }


    /// <inheritdoc/>
    public override string Key
    {
        get { return "(" + Operand.Key + (Not ? " NOT" : "") + (IgnoreCase ? " ILIKE '" : " LIKE '") + Pattern + "' " + Escape + ")"; }
    }


    /// <inheritdoc/>
    public override IEnumerable<_SqlNode> Children
    {
        get { return [Operand]; }
    }
}



/// <summary>This class represents a BETWEEN predicate.</summary>
internal sealed class _SqlBetween: _SqlNode
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="token">BETWEEN token.</param>
    /// <param name="operand">Operand.</param>
    /// <param name="low">Lower bound.</param>
    /// <param name="high">Upper bound.</param>
    /// <param name="not">NOT BETWEEN.</param>
    public _SqlBetween(_SqlToken token, _SqlNode operand, _SqlNode low, _SqlNode high, bool not): base(token)
    {
        Operand = operand;
        Low = low;
        High = high;
        Not = not;
    }



    //#H public properties

    /// <summary>Gets the operand.</summary>
    public _SqlNode Operand
    {
        get;
    }


    /// <summary>Gets the lower bound.</summary>
    public _SqlNode Low
    {
        get;
    }


    /// <summary>Gets the upper bound.</summary>
    public _SqlNode High
    {
        get;
    }


    /// <summary>Gets if the predicate is negated.</summary>
    public bool Not
    {
        get;
    }


    /// <inheritdoc/>
    public override string Key
    {
        get { return "(" + Operand.Key + (Not ? " NOT" : "") + " BETWEEN " + Low.Key + " AND " + High.Key + ")"; }
    }


    /// <inheritdoc/>
    public override IEnumerable<_SqlNode> Children
    {
        get { return [Operand, Low, High]; }
    }
}



/// <summary>This class represents an IS [NOT] NULL or IS [NOT] MISSING predicate.</summary>
internal sealed class _SqlIs: _SqlNode
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="token">IS token.</param>
    /// <param name="operand">Operand.</param>
    /// <param name="missing">IS MISSING instead of IS NULL.</param>
    /// <param name="not">IS NOT.</param>
    public _SqlIs(_SqlToken token, _SqlNode operand, bool missing, bool not): base(token)
    {
        Operand = operand;
        Missing = missing;
        Not = not;
    }



    //#H public properties

    /// <summary>Gets the operand.</summary>
    public _SqlNode Operand
    {
        get;
    }


    /// <summary>Gets if the predicate tests for a missing field (otherwise for NULL or missing).</summary>
    public bool Missing
    {
        get;
    }


    /// <summary>Gets if the predicate is negated.</summary>
    public bool Not
    {
        get;
    }


    /// <inheritdoc/>
    public override string Key
    {
        get { return "(" + Operand.Key + (Not ? " IS NOT " : " IS ") + (Missing ? "MISSING)" : "NULL)"); }
    }


    /// <inheritdoc/>
    public override IEnumerable<_SqlNode> Children
    {
        get { return [Operand]; }
    }
}



/// <summary>This class represents a function call.</summary>
internal sealed class _SqlCall: _SqlNode
{
    //#H public constants

    /// <summary>Aggregate functions.</summary>
    public static readonly HashSet<string> AGGREGATES = new(StringComparer.Ordinal) { "COUNT", "SUM", "AVG", "MIN", "MAX" };



    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="token">Name token.</param>
    /// <param name="args">Arguments.</param>
    /// <param name="star">The argument is <c>*</c> (<c>COUNT(*)</c>).</param>
    public _SqlCall(_SqlToken token, List<_SqlNode> args, bool star): base(token)
    {
        Arguments = args;
        Star = star;
    }



    //#H public properties

    /// <summary>Gets the function name in upper case.</summary>
    public string Name
    {
        get { return Token.Text.ToUpperInvariant(); }
    }


    /// <summary>Gets the arguments.</summary>
    public List<_SqlNode> Arguments
    {
        get;
    }


    /// <summary>Gets if the argument is <c>*</c>.</summary>
    public bool Star
    {
        get;
    }


    /// <summary>Gets if the function is an aggregate function.</summary>
    public bool IsAggregate
    {
        get { return AGGREGATES.Contains(Name); }
    }


    /// <inheritdoc/>
    public override string Key
    {
        get { return Name + "(" + (Star ? "*" : string.Join(", ", Arguments.Select(m => m.Key))) + ")"; }
    }


    /// <inheritdoc/>
    public override IEnumerable<_SqlNode> Children
    {
        get { return Arguments; }
    }
}



/// <summary>This class represents a select list item.</summary>
internal sealed class _SqlSelectItem
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="expression">Expression.</param>
    /// <param name="alias">Alias or NULL.</param>
    public _SqlSelectItem(_SqlNode expression, string? alias)
    {
        Expression = expression;
        Alias = alias;
    }



    //#H public properties

    /// <summary>Gets the expression.</summary>
    public _SqlNode Expression
    {
        get;
    }


    /// <summary>Gets the alias or NULL.</summary>
    public string? Alias
    {
        get;
    }
}



/// <summary>This class represents an ORDER BY item.</summary>
internal sealed class _SqlOrderItem
{
    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="expression">Expression.</param>
    /// <param name="descending">Descending order.</param>
    public _SqlOrderItem(_SqlNode expression, bool descending)
    {
        Expression = expression;
        Descending = descending;
    }



    //#H public properties

    /// <summary>Gets the expression.</summary>
    public _SqlNode Expression
    {
        get;
    }


    /// <summary>Gets if the order is descending.</summary>
    public bool Descending
    {
        get;
    }
}



/// <summary>This class represents a JOIN.</summary>
internal sealed class _SqlJoin
{
    //#H public properties

    /// <summary>Gets or sets the JOIN token.</summary>
    public _SqlToken Token
    {
        get; set;
    } = null!;


    /// <summary>Gets or sets if the join is a LEFT JOIN (otherwise an INNER JOIN).</summary>
    public bool Left
    {
        get; set;
    }


    /// <summary>Gets or sets the database name or NULL for the current database.</summary>
    public string? Database
    {
        get; set;
    }


    /// <summary>Gets or sets the collection name.</summary>
    public string Collection
    {
        get; set;
    } = "";


    /// <summary>Gets or sets the alias or NULL.</summary>
    public string? Alias
    {
        get; set;
    }


    /// <summary>Gets the name of the field that holds the joined document (the alias or the collection name).</summary>
    public string Name
    {
        get { return (Alias ?? Collection); }
    }


    /// <summary>Gets or sets the ON condition.</summary>
    public _SqlNode On
    {
        get; set;
    } = null!;
}



/// <summary>Statement kinds.</summary>
internal enum _SqlStatementKind: int
{
    /// <summary>SELECT.</summary>
    SELECT = 0,

    /// <summary>INSERT.</summary>
    INSERT = 1,

    /// <summary>UPDATE.</summary>
    UPDATE = 2,

    /// <summary>DELETE.</summary>
    DELETE = 3
}



/// <summary>This class represents a statement (SELECT, INSERT, UPDATE or DELETE).</summary>
internal sealed class _SqlStatement
{
    //#H public properties

    /// <summary>Gets or sets the first token.</summary>
    public _SqlToken Token
    {
        get; set;
    } = null!;


    /// <summary>Gets or sets the statement kind.</summary>
    public _SqlStatementKind Kind
    {
        get; set;
    }


    /// <summary>Gets the columns of an INSERT.</summary>
    public List<_SqlPath> Columns
    {
        get;
    } = [];


    /// <summary>Gets the rows of an INSERT (values in the order of the columns).</summary>
    public List<List<_SqlNode>> Rows
    {
        get;
    } = [];


    /// <summary>Gets the assignments of an UPDATE.</summary>
    public List<(_SqlPath Path, _SqlNode Value)> Assignments
    {
        get;
    } = [];


    /// <summary>Gets or sets if the statement is SELECT DISTINCT.</summary>
    public bool Distinct
    {
        get; set;
    }


    /// <summary>Gets the select list.</summary>
    public List<_SqlSelectItem> Items
    {
        get;
    } = [];


    /// <summary>Gets or sets the database name or NULL for the current database.</summary>
    public string? Database
    {
        get; set;
    }


    /// <summary>Gets or sets the collection name.</summary>
    public string Collection
    {
        get; set;
    } = "";


    /// <summary>Gets or sets the collection alias or NULL.</summary>
    public string? Alias
    {
        get; set;
    }


    /// <summary>Gets the joins of a SELECT.</summary>
    public List<_SqlJoin> Joins
    {
        get;
    } = [];


    /// <summary>Gets or sets the WHERE condition or NULL.</summary>
    public _SqlNode? Where
    {
        get; set;
    }


    /// <summary>Gets the GROUP BY expressions.</summary>
    public List<_SqlNode> GroupBy
    {
        get;
    } = [];


    /// <summary>Gets or sets the HAVING condition or NULL.</summary>
    public _SqlNode? Having
    {
        get; set;
    }


    /// <summary>Gets the ORDER BY items.</summary>
    public List<_SqlOrderItem> OrderBy
    {
        get;
    } = [];


    /// <summary>Gets or sets the LIMIT (number or parameter) or NULL.</summary>
    public _SqlNode? Limit
    {
        get; set;
    }


    /// <summary>Gets or sets the OFFSET (number or parameter) or NULL.</summary>
    public _SqlNode? Offset
    {
        get; set;
    }
}
