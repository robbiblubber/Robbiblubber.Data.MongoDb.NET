namespace Robbiblubber.Data.MongoDb.Sql;

using System.Globalization;

using static _SqlWriter;



/// <summary>This class translates a SELECT statement into shell text: <c>find()</c> for simple queries, <c>aggregate()</c> for
/// queries with GROUP BY, aggregate functions, DISTINCT, aliases or computed columns.</summary>
internal sealed class _SqlTranslator
{
    //#H private constants

    /// <summary>Indentation of pipeline stages.</summary>
    private const string _INDENT = "    ";



    //#H private members

    /// <summary>Statement.</summary>
    private readonly _SqlStatement _Statement;

    /// <summary>Expressions refer to the documents produced by $group.</summary>
    private bool _Grouped;

    /// <summary>Group keys (expression key, field name in _id).</summary>
    private readonly List<(string Key, string Name)> _GroupKeys = [];

    /// <summary>Aggregates (expression key, field name, call).</summary>
    private readonly List<(string Key, string Name, _SqlCall Call)> _Aggregates = [];

    /// <summary>Output columns (name, item, is an unaliased path).</summary>
    private readonly List<(string Name, _SqlSelectItem Item)> _Outputs = [];

    /// <summary>The select list contains a star.</summary>
    private bool _Star;

    /// <summary>Name of the joined collection whose $lookup pipeline is translated, NULL outside of $lookup.</summary>
    private string? _LookupInner;

    /// <summary>Variables of the $lookup pipeline that is translated (variable, field path of the outer document).</summary>
    private readonly List<(string Name, string Path)> _LookupLet = [];

    /// <summary>Operator documents created for field conditions, by their text (to merge conditions on the same field).</summary>
    private readonly Dictionary<string, List<(string Op, string Value)>> _Operators = new(StringComparer.Ordinal);



    //#H constructors

    /// <summary>Creates a new instance of this class.</summary>
    /// <param name="select">Statement.</param>
    private _SqlTranslator(_SqlStatement select)
    {
        _Statement = select;
    }



    //#H internal static methods

    /// <summary>Translates a statement.</summary>
    /// <param name="select">Statement.</param>
    /// <returns>Returns the shell text.</returns>
    /// <exception cref="MongoDbSyntaxException">The statement uses an unsupported construct.</exception>
    internal static string _Translate(_SqlStatement select)
    {
        return new _SqlTranslator(select)._Run();
    }



    //#H private static methods

    /// <summary>Creates an error at a node.</summary>
    /// <param name="message">Message.</param>
    /// <param name="node">Node.</param>
    /// <returns>Returns the exception.</returns>
    private static MongoDbSyntaxException _Error(string message, _SqlNode node)
    {
        return new MongoDbSyntaxException(message, node.Token.Line, node.Token.Column);
    }


    /// <summary>Flattens a chain of binary operations with the same operator.</summary>
    /// <param name="node">Node.</param>
    /// <param name="op">Operator.</param>
    /// <returns>Returns the operands.</returns>
    private static List<_SqlNode> _Flatten(_SqlNode node, string op)
    {
        if((node is _SqlBinary b) && (b.Operator == op)) { return [.. _Flatten(b.Left, op), .. _Flatten(b.Right, op)]; }
        return [node];
    }


    /// <summary>Returns the value text of a literal or parameter.</summary>
    /// <param name="node">Node.</param>
    /// <returns>Returns the value text, or NULL if the node is not a literal or parameter.</returns>
    private static string? _Value(_SqlNode node)
    {
        if(node is _SqlParameter p) { return ("@" + p.Name); }
        if(node is not _SqlLiteral l) { return null; }
        return l.Kind switch
        {
            _SqlLiteralKind.STRING => _String(l.Value),
            _SqlLiteralKind.DATE => "ISODate(" + _String(l.Value) + ")",
            _SqlLiteralKind.OBJECTID => "ObjectId(" + _String(l.Value) + ")",
            _ => l.Value
        };
    }


    /// <summary>Returns if a node is the NULL literal.</summary>
    /// <param name="node">Node.</param>
    /// <returns>Returns TRUE if the node is NULL.</returns>
    private static bool _IsNull(_SqlNode node)
    {
        return ((node is _SqlLiteral l) && (l.Kind == _SqlLiteralKind.NULL));
    }


    /// <summary>Returns a name that is not used yet.</summary>
    /// <param name="name">Proposed name.</param>
    /// <param name="used">Names in use.</param>
    /// <returns>Returns the name.</returns>
    private static string _Unique(string name, ICollection<string> used)
    {
        string rval = name;
        for(int i = 2; used.Contains(rval); i++) { rval = name + "_" + i.ToString(CultureInfo.InvariantCulture); }
        used.Add(rval);
        return rval;
    }


    /// <summary>Returns the proposed field name of an aggregate.</summary>
    /// <param name="call">Call.</param>
    /// <returns>Returns the name.</returns>
    private static string _AggregateName(_SqlCall call)
    {
        string rval = call.Name.ToLowerInvariant();
        if((call.Arguments.Count == 1) && (call.Arguments[0] is _SqlPath p)) { rval += "_" + p.Segments[^1]; }
        return rval;
    }



    //#H private methods

    /// <summary>Translates the statement.</summary>
    /// <returns>Returns the shell text.</returns>
    private string _Run()
    {
        _Normalize();
        switch(_Statement.Kind)
        {
            case _SqlStatementKind.INSERT: return _Insert();
            case _SqlStatementKind.UPDATE: return _Update();
            case _SqlStatementKind.DELETE: return _Target() + ".deleteMany(" + ((_Statement.Where == null) ? "{}" : _Doc(_Query(_Statement.Where))) + ")";
        }

        bool hasAgg = _Statement.Items.Any(m => _HasAggregate(m.Expression)) || ((_Statement.Having != null) && _HasAggregate(_Statement.Having)) ||
                      _Statement.OrderBy.Any(m => _HasAggregate(_ResolveOrder(m.Expression)));
        if(_Statement.Where != null) { _CheckNoAggregate(_Statement.Where, "WHERE"); }
        foreach(_SqlNode i in _Statement.GroupBy) { _CheckNoAggregate(i, "GROUP BY"); }

        List<_SqlNode> groupBy = _Statement.GroupBy.Select(_ResolveOrder).ToList();
        if(_Statement.Distinct)
        {
            if(_Star) { throw new MongoDbSyntaxException("SELECT DISTINCT * is not supported; name the fields.", _Statement.Token.Line, _Statement.Token.Column); }
            if(hasAgg || (groupBy.Count > 0))
            {
                throw new MongoDbSyntaxException("SELECT DISTINCT cannot be combined with GROUP BY or aggregate functions.", _Statement.Token.Line, _Statement.Token.Column);
            }
            groupBy = _Statement.Items.Select(m => m.Expression).ToList();
        }

        bool grouped = (hasAgg || (groupBy.Count > 0));
        if((_Statement.Having != null) && (!grouped)) { throw _Error("HAVING needs GROUP BY or an aggregate function.", _Statement.Having); }
        if(grouped && _Star)
        {
            throw new MongoDbSyntaxException("'*' cannot be combined with GROUP BY or aggregate functions.", _Statement.Token.Line, _Statement.Token.Column);
        }

        _NameOutputs();

        string target = _Target();
        if((!grouped) && (_Statement.Joins.Count == 0))
        {
            string? find = _TryFind(target);
            if(find != null) { return find; }
        }
        _FlattenOutputNames();
        return target + ".aggregate([\n" + string.Join(",\n", _Pipeline(groupBy, grouped).Select(m => _INDENT + m)) + "\n])";
    }


    /// <summary>Removes collection names and aliases from paths, and checks stars.</summary>
    private void _Normalize()
    {
        string qualifier = (_Statement.Alias ?? _Statement.Collection);
        void _Strip(_SqlNode? n)
        {
            if(n == null) { return; }
            foreach(_SqlNode i in _Descendants(n))
            {
                if((i is _SqlPath p) && (p.Segments.Count > 1) && (p.Segments[0] == qualifier)) { p.Segments = p.Segments.Skip(1).ToList(); }
            }
        }

        HashSet<string> names = new(StringComparer.Ordinal) { qualifier };
        foreach(_SqlJoin i in _Statement.Joins)
        {
            if(!names.Add(i.Name))
            {
                throw new MongoDbSyntaxException("The name '" + i.Name + "' is used twice; give the collections different aliases.", i.Token.Line, i.Token.Column);
            }
            if(i.Database != _Statement.Database)
            {
                throw new MongoDbSyntaxException("JOIN works only with collections of the same database.", i.Token.Line, i.Token.Column);
            }
            _Strip(i.On);
        }

        for(int n = 0; n < _Statement.Items.Count; n++)
        {
            _SqlSelectItem i = _Statement.Items[n];
            if(i.Expression is _SqlStar s)
            {
                if((s.Qualifier != null) && _Statement.Joins.Any(m => m.Name == s.Qualifier))
                {
                    _Statement.Items[n] = new(new _SqlPath(s.Token, [s.Qualifier]), null);      // o.* is the joined document
                    continue;
                }
                if((s.Qualifier != null) && (s.Qualifier != qualifier)) { throw _Error("Unknown collection or alias '" + s.Qualifier + "'.", s); }
                if((s.Qualifier != null) && (_Statement.Joins.Count > 0)) { throw _Error("'" + s.Qualifier + ".*' is not supported with JOIN; use '*' or name the fields.", s); }
                _Star = true;
            }
            _Strip(i.Expression);
        }
        _Strip(_Statement.Where);
        foreach(_SqlNode i in _Statement.GroupBy) { _Strip(i); }
        _Strip(_Statement.Having);
        foreach(_SqlOrderItem i in _Statement.OrderBy) { _Strip(i.Expression); }
        foreach(_SqlPath i in _Statement.Columns) { _Strip(i); }
        foreach((_SqlPath path, _SqlNode value) in _Statement.Assignments) { _Strip(path); _Strip(value); }
    }


    /// <summary>Checks that field paths do not repeat or contain each other (<c>a</c> and <c>a.b</c>).</summary>
    /// <param name="paths">Paths.</param>
    /// <exception cref="MongoDbSyntaxException">Two paths collide.</exception>
    private static void _CheckPaths(IEnumerable<_SqlPath> paths)
    {
        List<string> seen = [];
        foreach(_SqlPath i in paths)
        {
            string p = i.Path;
            if(p.StartsWith('$') || i.Segments.Any(m => m.Length == 0)) { throw _Error("Invalid field name '" + p + "'.", i); }
            if(seen.Any(m => (m == p) || p.StartsWith(m + ".") || m.StartsWith(p + ".")))
            {
                throw _Error("Field '" + p + "' collides with another field of the statement.", i);
            }
            seen.Add(p);
        }
    }


    /// <summary>Translates an INSERT into <c>insertOne()</c> or <c>insertMany()</c>. Dotted columns become embedded documents;
    /// NULL values are stored as null.</summary>
    /// <returns>Returns the shell text.</returns>
    private string _Insert()
    {
        _CheckPaths(_Statement.Columns);
        List<string> docs = [];
        foreach(List<_SqlNode> row in _Statement.Rows)
        {
            List<(List<string> Path, string Value)> fields = [];
            for(int i = 0; i < row.Count; i++)
            {
                string v = _Value(row[i]) ?? throw _Error("INSERT needs values (literals or parameters); expressions are not supported.", row[i]);
                fields.Add((_Statement.Columns[i].Segments, v));
            }
            docs.Add(_Nest(fields));
        }
        return _Target() + ((docs.Count == 1) ? (".insertOne(" + docs[0] + ")") : (".insertMany(" + _Array(docs) + ")"));
    }


    /// <summary>Writes a document from fields with paths, nesting dotted paths in the order of their first segment.</summary>
    /// <param name="fields">Fields (path segments, value).</param>
    /// <returns>Returns the document.</returns>
    private static string _Nest(List<(List<string> Path, string Value)> fields)
    {
        List<(string, string)> pairs = [];
        foreach(string key in fields.Select(m => m.Path[0]).Distinct())
        {
            List<(List<string> Path, string Value)> sub = fields.Where(m => m.Path[0] == key).ToList();
            if((sub.Count == 1) && (sub[0].Path.Count == 1)) { pairs.Add((key, sub[0].Value)); continue; }
            pairs.Add((key, _Nest(sub.Select(m => (m.Path.Skip(1).ToList(), m.Value)).ToList())));
        }
        return _Doc(pairs);
    }


    /// <summary>Translates an UPDATE into <c>updateMany()</c>: values with <c>$set</c>, <c>a = a + n</c> with <c>$inc</c>,
    /// and an update pipeline if a value is computed from fields.</summary>
    /// <returns>Returns the shell text.</returns>
    private string _Update()
    {
        _CheckPaths(_Statement.Assignments.Select(m => m.Path));
        foreach((_SqlPath _, _SqlNode value) in _Statement.Assignments) { _CheckNoAggregate(value, "UPDATE"); }

        string filter = ((_Statement.Where == null) ? "{}" : _Doc(_Query(_Statement.Where)));
        List<(string, string)> set = [], inc = [];
        bool pipeline = false;
        foreach((_SqlPath path, _SqlNode value) in _Statement.Assignments)
        {
            string? v = _Value(value), n = _Increment(path, value);
            if(v != null) { set.Add((path.Path, v)); }
            else if(n != null) { inc.Add((path.Path, n)); }
            else { pipeline = true; }
        }

        if(pipeline)
        {
            List<(string, string)> stage = _Statement.Assignments.Select(m => (m.Path.Path, _ProjectValue(m.Value))).ToList();
            return _Target() + ".updateMany(" + filter + ", " + _Array([_Doc("$set", _Doc(stage))]) + ")";
        }

        List<(string, string)> update = [];
        if(set.Count > 0) { update.Add(("$set", _Doc(set))); }
        if(inc.Count > 0) { update.Add(("$inc", _Doc(inc))); }
        return _Target() + ".updateMany(" + filter + ", " + _Doc(update) + ")";
    }


    /// <summary>Returns the increment of an assignment <c>a = a + n</c>, <c>a = n + a</c> or <c>a = a - n</c>.</summary>
    /// <param name="path">Field.</param>
    /// <param name="value">Value.</param>
    /// <returns>Returns the increment, NULL if the assignment is no increment by a number or parameter.</returns>
    private static string? _Increment(_SqlPath path, _SqlNode value)
    {
        if(value is not _SqlBinary { Operator: "+" or "-" } b) { return null; }

        bool IsNumber(_SqlNode n) { return ((n is _SqlLiteral { Kind: _SqlLiteralKind.NUMBER }) || (n is _SqlParameter)); }
        bool IsField(_SqlNode n) { return ((n is _SqlPath p) && (p.Path == path.Path)); }

        if(IsField(b.Left) && IsNumber(b.Right))
        {
            if(b.Operator == "+") { return _Value(b.Right); }
            if(b.Right is _SqlLiteral l) { return (l.Value.StartsWith('-') ? l.Value[1..] : ("-" + l.Value)); }
            return null;
        }
        if((b.Operator == "+") && IsNumber(b.Left) && IsField(b.Right)) { return _Value(b.Left); }
        return null;
    }


    /// <summary>Returns a node and all its descendants.</summary>
    /// <param name="node">Node.</param>
    /// <returns>Returns the nodes.</returns>
    private static IEnumerable<_SqlNode> _Descendants(_SqlNode node)
    {
        yield return node;
        foreach(_SqlNode i in node.Children)
        {
            foreach(_SqlNode k in _Descendants(i)) { yield return k; }
        }
    }


    /// <summary>Returns if an expression contains an aggregate function.</summary>
    /// <param name="node">Node.</param>
    /// <returns>Returns TRUE if the expression contains an aggregate.</returns>
    private static bool _HasAggregate(_SqlNode node)
    {
        return node.Any(m => (m is _SqlCall c) && c.IsAggregate);
    }


    /// <summary>Throws an error if an expression contains an aggregate function.</summary>
    /// <param name="node">Node.</param>
    /// <param name="clause">Clause name.</param>
    /// <exception cref="MongoDbSyntaxException">The expression contains an aggregate.</exception>
    private static void _CheckNoAggregate(_SqlNode node, string clause)
    {
        _SqlNode? a = _Descendants(node).FirstOrDefault(m => (m is _SqlCall c) && c.IsAggregate);
        if(a != null)
        {
            throw _Error("Aggregate functions are not allowed in " + clause + ((clause == "WHERE") ? "; use HAVING." : "."), a);
        }
    }


    /// <summary>Resolves an ORDER BY or GROUP BY item that refers to a select item by position or alias.</summary>
    /// <param name="node">Node.</param>
    /// <returns>Returns the expression.</returns>
    private _SqlNode _ResolveOrder(_SqlNode node)
    {
        if((node is _SqlLiteral l) && (l.Kind == _SqlLiteralKind.NUMBER) && int.TryParse(l.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n))
        {
            if((n < 1) || (n > _Statement.Items.Count)) { throw _Error("Column position " + n + " is out of range.", node); }
            _SqlNode rval = _Statement.Items[n - 1].Expression;
            if(rval is _SqlStar) { throw _Error("Column position " + n + " refers to '*'.", node); }
            return rval;
        }
        if((node is _SqlPath p) && (p.Segments.Count == 1))
        {
            _SqlSelectItem? i = _Statement.Items.FirstOrDefault(m => m.Alias == p.Segments[0]);
            if(i != null) { return i.Expression; }
        }
        return node;
    }


    /// <summary>Names the output columns.</summary>
    private void _NameOutputs()
    {
        HashSet<string> used = new(StringComparer.Ordinal);
        int n = 0;
        foreach(_SqlSelectItem i in _Statement.Items)
        {
            n++;
            if(i.Expression is _SqlStar) { continue; }
            string name = i.Alias ?? (i.Expression switch
            {
                _SqlPath p => p.Path,
                _SqlCall c when c.IsAggregate => _AggregateName(c),
                _SqlCall c => c.Name.ToLowerInvariant(),
                _ => "expr" + n.ToString(CultureInfo.InvariantCulture)
            });
            if(name.StartsWith('$')) { throw _Error("Column names must not start with '$'.", i.Expression); }
            if(used.Contains(name) && (i.Alias != null || i.Expression is _SqlPath))
            {
                throw _Error("Duplicate column name '" + name + "'.", i.Expression);
            }
            _Outputs.Add((_Unique(name, used), i));
        }
    }


    /// <summary>Names the output columns of dotted paths without alias by their last segment (<c>o.total</c> becomes
    /// <c>total</c>), because a pipeline would otherwise nest them in documents. <c>find()</c> keeps the paths, as MongoDB
    /// does.</summary>
    private void _FlattenOutputNames()
    {
        HashSet<string> used = new(_Outputs.Select(m => m.Name), StringComparer.Ordinal);
        for(int i = 0; i < _Outputs.Count; i++)
        {
            (string name, _SqlSelectItem item) = _Outputs[i];
            if((item.Alias != null) || (item.Expression is not _SqlPath { Segments.Count: > 1 } p)) { continue; }
            used.Remove(name);
            _Outputs[i] = (_Unique(p.Segments[^1], used), item);
        }
    }


    /// <summary>Returns the collection expression.</summary>
    /// <returns>Returns the shell text.</returns>
    private string _Target()
    {
        string rval = ((_Statement.Database == null) ? "db" : ("db.getSiblingDB(" + _String(_Statement.Database) + ")"));
        if(_IsBare(_Statement.Collection) && (!_Statement.Collection.StartsWith('$'))) { return rval + "." + _Statement.Collection; }
        return rval + ".getCollection(" + _String(_Statement.Collection) + ")";
    }


    /// <summary>Returns a skip or limit value.</summary>
    /// <param name="node">Node.</param>
    /// <returns>Returns the shell text.</returns>
    private static string _Count(_SqlNode node)
    {
        return _Value(node)!;
    }


    /// <summary>Translates the statement into <c>find()</c> if that is possible.</summary>
    /// <param name="target">Collection expression.</param>
    /// <returns>Returns the shell text, or NULL if the statement needs a pipeline.</returns>
    private string? _TryFind(string target)
    {
        if(_Statement.Items.Any(m => (m.Alias != null) || (m.Expression is not (_SqlPath or _SqlStar)))) { return null; }
        if(_Star && (_Statement.Items.Count > 1)) { return null; }

        List<(string, string)> sort = [];
        foreach(_SqlOrderItem i in _Statement.OrderBy)
        {
            if(_ResolveOrder(i.Expression) is not _SqlPath p) { return null; }
            sort.Add((p.Path, (i.Descending ? "-1" : "1")));
        }

        string filter = ((_Statement.Where == null) ? "{}" : _Doc(_Query(_Statement.Where)));
        string rval = target + ".find(" + filter;
        if(!_Star) { rval += ", " + _Doc(_Inclusion()); }
        rval += ")";

        if(sort.Count > 0) { rval += ".sort(" + _Doc(sort) + ")"; }
        if(_Statement.Offset != null) { rval += ".skip(" + _Count(_Statement.Offset) + ")"; }
        if(_Statement.Limit != null) { rval += ".limit(" + _Count(_Statement.Limit) + ")"; }
        return rval;
    }


    /// <summary>Returns the inclusion projection for a select list of paths.</summary>
    /// <returns>Returns the projection pairs.</returns>
    private List<(string, string)> _Inclusion()
    {
        List<(string, string)> rval = [];
        foreach((string name, _SqlSelectItem _) in _Outputs)
        {
            if(rval.Any(m => (m.Item1 == name) || name.StartsWith(m.Item1 + ".") || m.Item1.StartsWith(name + ".")))
            {
                throw _Error("Path '" + name + "' collides with another selected path.", _Outputs.First(m => m.Name == name).Item.Expression);
            }
            rval.Add((name, "1"));
        }
        if(!_Outputs.Any(m => (m.Name == "_id") || m.Name.StartsWith("_id."))) { rval.Add(("_id", "0")); }
        return rval;
    }


    /// <summary>Builds the aggregation pipeline.</summary>
    /// <param name="groupBy">Group expressions.</param>
    /// <param name="grouped">The statement groups.</param>
    /// <returns>Returns the stages.</returns>
    private List<string> _Pipeline(List<_SqlNode> groupBy, bool grouped)
    {
        List<string> rval = [];
        if(_Statement.Joins.Count == 0)
        {
            if(_Statement.Where != null) { rval.Add(_Doc("$match", _Doc(_Query(_Statement.Where)))); }
        }
        else
        {
            // conditions on the collection itself are filtered before the lookups, all others after them
            HashSet<string> joined = new(_Statement.Joins.Select(m => m.Name), StringComparer.Ordinal);
            List<_SqlNode> conds = ((_Statement.Where == null) ? [] : _Flatten(_Statement.Where, "AND"));
            List<_SqlNode> pre = conds.Where(m => !_RefersTo(m, joined)).ToList(), after = conds.Where(m => _RefersTo(m, joined)).ToList();
            if(pre.Count > 0) { rval.Add(_Doc("$match", _Doc(_Query(_And(pre))))); }

            HashSet<string> available = new(StringComparer.Ordinal);
            foreach(_SqlJoin i in _Statement.Joins)
            {
                rval.AddRange(_Lookup(i, joined, available));
                available.Add(i.Name);
            }
            if(after.Count > 0) { rval.Add(_Doc("$match", _Doc(_Query(_And(after))))); }
        }

        if(grouped)
        {
            rval.Add(_Group(groupBy));
            _Grouped = true;
            if(_Statement.Having != null) { rval.Add(_Doc("$match", _Doc(_Query(_Statement.Having)))); }
        }

        // the output (projection); NULL if the documents are passed through (SELECT *); all columns are computed, because
        // $project puts included fields first (in the order of the document) and computed fields after them
        string? project = null;
        if(!_Star)
        {
            List<(string, string)> p = [];
            foreach((string name, _SqlSelectItem item) in _Outputs) { p.Add((name, _ProjectValue(item.Expression))); }
            if(!_Outputs.Any(m => (m.Name == "_id") || m.Name.StartsWith("_id."))) { p.Insert(0, ("_id", "0")); }
            project = _Doc("$project", _Doc(p));
        }
        else
        {
            List<(string, string)> add = _Outputs.Where(m => !((m.Item.Alias == null) && (m.Item.Expression is _SqlPath)))
                                                 .Select(m => (m.Name, _ProjectValue(m.Item.Expression))).ToList();
            if(add.Count > 0) { rval.Add(_Doc("$addFields", _Doc(add))); }
        }

        // sorting after the projection works if all keys are output columns
        List<(string, string)>? post = (project == null) ? null : [];
        if(post != null)
        {
            foreach(_SqlOrderItem i in _Statement.OrderBy)
            {
                string? name = _OutputOf(i.Expression);
                if(name == null) { post = null; break; }
                post.Add((name, (i.Descending ? "-1" : "1")));
            }
        }

        if(post != null)
        {
            rval.Add(project!);
            if(post.Count > 0) { rval.Add(_Doc("$sort", _Doc(post))); }
            _AddPaging(rval);
        }
        else
        {
            List<(string, string)> sort = [], temp = [];
            foreach(_SqlOrderItem i in _Statement.OrderBy)
            {
                _SqlNode e = _ResolveOrder(i.Expression);
                string? f = (_Star ? _OutputOf(i.Expression) : null) ?? _Field(e);
                if(f == null)
                {
                    f = "_sort" + temp.Count.ToString(CultureInfo.InvariantCulture);
                    temp.Add((f, _Expr(e)));
                }
                sort.Add((f, (i.Descending ? "-1" : "1")));
            }
            if(temp.Count > 0) { rval.Add(_Doc("$addFields", _Doc(temp))); }
            if(sort.Count > 0) { rval.Add(_Doc("$sort", _Doc(sort))); }
            _AddPaging(rval);
            if(project != null) { rval.Add(project); }
            else if(temp.Count > 0) { rval.Add(_Doc("$unset", _Array(temp.Select(m => _String(m.Item1))))); }
        }
        return rval;
    }


    /// <summary>Returns if an expression refers to one of the given names (as first segment of a path).</summary>
    /// <param name="node">Expression.</param>
    /// <param name="names">Names.</param>
    /// <returns>Returns TRUE if a path starts with one of the names.</returns>
    private static bool _RefersTo(_SqlNode node, ICollection<string> names)
    {
        return node.Any(m => (m is _SqlPath p) && names.Contains(p.Segments[0]));
    }


    /// <summary>Combines conditions with AND.</summary>
    /// <param name="nodes">Conditions (at least one).</param>
    /// <returns>Returns the condition.</returns>
    private static _SqlNode _And(List<_SqlNode> nodes)
    {
        _SqlNode rval = nodes[0];
        for(int i = 1; i < nodes.Count; i++) { rval = new _SqlBinary(nodes[i].Token, "AND", rval, nodes[i]); }
        return rval;
    }


    /// <summary>Builds the $lookup and $unwind stages of a join. An ON condition that compares one field of the joined collection
    /// with one field of the documents so far becomes <c>localField</c>/<c>foreignField</c>; other conditions become a
    /// pipeline with <c>$expr</c> and variables for the fields of the documents so far.</summary>
    /// <param name="join">Join.</param>
    /// <param name="joined">Names of all joined collections.</param>
    /// <param name="available">Names of the collections joined before this one.</param>
    /// <returns>Returns the stages.</returns>
    private List<string> _Lookup(_SqlJoin join, HashSet<string> joined, HashSet<string> available)
    {
        string inner = join.Name;
        _SqlPath? later = _Descendants(join.On).OfType<_SqlPath>().FirstOrDefault(m => joined.Contains(m.Segments[0]) && (m.Segments[0] != inner) && (!available.Contains(m.Segments[0])));
        if(later != null) { throw _Error("'" + later.Segments[0] + "' is joined after '" + inner + "'; its fields cannot be used in this ON.", later); }
        _CheckNoAggregate(join.On, "ON");

        List<(string, string)> lookup = [("from", _String(join.Collection))];
        bool IsInner(_SqlNode n) { return ((n is _SqlPath p) && (p.Segments.Count > 1) && (p.Segments[0] == inner)); }
        bool IsOuter(_SqlNode n) { return ((n is _SqlPath p) && (p.Segments[0] != inner)); }

        if((join.On is _SqlBinary { Operator: "=" } b) && ((IsInner(b.Left) && IsOuter(b.Right)) || (IsInner(b.Right) && IsOuter(b.Left))))
        {
            _SqlPath i = (_SqlPath) (IsInner(b.Left) ? b.Left : b.Right), o = (_SqlPath) (IsInner(b.Left) ? b.Right : b.Left);
            lookup.Add(("localField", _String(o.Path)));
            lookup.Add(("foreignField", _String(string.Join(".", i.Segments.Skip(1)))));
        }
        else
        {
            if(!_RefersTo(join.On, [inner])) { throw _Error("The ON condition must use a field of '" + inner + "'.", join.On); }
            _LookupInner = inner;
            _LookupLet.Clear();
            try
            {
                string expr = _Expr(join.On);
                if(_LookupLet.Count > 0) { lookup.Add(("let", _Doc(_LookupLet.Select(m => (m.Name, _String("$" + m.Path)))))); }
                lookup.Add(("pipeline", _Array([_Doc("$match", _Doc("$expr", expr))])));
            }
            finally { _LookupInner = null; }
        }
        lookup.Add(("as", _String(inner)));

        string unwind = (join.Left ? _Doc([("path", _String("$" + inner)), ("preserveNullAndEmptyArrays", "true")]) : _String("$" + inner));
        return [_Doc("$lookup", _Doc(lookup)), _Doc("$unwind", unwind)];
    }


    /// <summary>Adds the $skip and $limit stages.</summary>
    /// <param name="stages">Stages.</param>
    private void _AddPaging(List<string> stages)
    {
        if(_Statement.Offset != null) { stages.Add(_Doc("$skip", _Count(_Statement.Offset))); }
        if(_Statement.Limit != null) { stages.Add(_Doc("$limit", _Count(_Statement.Limit))); }
    }


    /// <summary>Returns the output column an ORDER BY item refers to.</summary>
    /// <param name="node">ORDER BY expression.</param>
    /// <returns>Returns the output name or NULL.</returns>
    private string? _OutputOf(_SqlNode node)
    {
        _SqlNode e = _ResolveOrder(node);
        foreach((string name, _SqlSelectItem item) in _Outputs)
        {
            if(ReferenceEquals(item.Expression, e) || (item.Expression.Key == e.Key)) { return name; }
        }
        return null;
    }


    /// <summary>Builds the $group stage and registers the group keys and aggregates.</summary>
    /// <param name="groupBy">Group expressions.</param>
    /// <returns>Returns the stage.</returns>
    private string _Group(List<_SqlNode> groupBy)
    {
        HashSet<string> used = new(StringComparer.Ordinal) { "_id" };
        List<(string, string)> id = [];
        HashSet<string> keyNames = new(StringComparer.Ordinal);
        foreach(_SqlNode i in groupBy)
        {
            if(_GroupKeys.Any(m => m.Key == i.Key)) { continue; }
            string name = _Outputs.FirstOrDefault(m => m.Item.Expression.Key == i.Key).Name ??
                          ((i is _SqlPath p) ? p.Path : ("key" + _GroupKeys.Count.ToString(CultureInfo.InvariantCulture)));
            name = _Unique(name.Replace('.', '_'), keyNames);
            _GroupKeys.Add((i.Key, name));
            id.Add((name, _Expr(i)));
        }

        List<(string, string)> fields = [("_id", ((id.Count == 0) ? "null" : _Doc(id)))];
        IEnumerable<_SqlNode> sources = _Statement.Items.Select(m => m.Expression).Concat(_Statement.OrderBy.Select(m => _ResolveOrder(m.Expression)));
        if(_Statement.Having != null) { sources = sources.Append(_Statement.Having); }
        foreach(_SqlNode i in sources.SelectMany(_Descendants))
        {
            if((i is not _SqlCall c) || (!c.IsAggregate) || _Aggregates.Any(m => m.Key == c.Key)) { continue; }

            foreach(_SqlNode k in c.Arguments)
            {
                _SqlNode? nested = _Descendants(k).FirstOrDefault(m => (m is _SqlCall a) && a.IsAggregate);
                if(nested != null) { throw _Error("Aggregate functions cannot be nested.", nested); }
            }
            if((!c.Star) && (c.Arguments.Count != 1)) { throw _Error(c.Name + " needs one argument.", c); }

            string? output = _Outputs.FirstOrDefault(m => m.Item.Expression.Key == c.Key).Name;
            string name = _Unique((output ?? _AggregateName(c)).Replace('.', '_'), used);
            _Aggregates.Add((c.Key, name, c));

            string acc;
            if(c.Star) { acc = _Doc("$sum", "1"); }
            else if(c.Name == "COUNT")
            {
                string x = _Expr(c.Arguments[0]);
                acc = _Doc("$sum", _Doc("$cond", _Array([_Doc("$in", _Array([_Doc("$type", x), "[\"null\", \"missing\"]"])), "0", "1"])));
            }
            else { acc = _Doc("$" + c.Name.ToLowerInvariant(), _Expr(c.Arguments[0])); }
            fields.Add((name, acc));
        }
        return _Doc("$group", _Doc(fields));
    }


    /// <summary>Returns the field name of a registered aggregate.</summary>
    /// <param name="call">Call.</param>
    /// <returns>Returns the field name or NULL.</returns>
    private string? _AggregateField(_SqlCall call)
    {
        return _Aggregates.FirstOrDefault(m => m.Key == call.Key).Name;
    }


    /// <summary>Returns the field path of a node in the current documents (a path, or after $group a group key or aggregate).</summary>
    /// <param name="node">Node.</param>
    /// <returns>Returns the field path or NULL.</returns>
    private string? _Field(_SqlNode node)
    {
        if(!_Grouped) { return ((node is _SqlPath p) ? p.Path : null); }

        string? key = _GroupKeys.FirstOrDefault(m => m.Key == node.Key).Name;
        if(key != null) { return "_id." + key; }
        if((node is _SqlCall c) && c.IsAggregate) { return _AggregateField(c); }
        return null;
    }


    /// <summary>Returns the value of a projected column.</summary>
    /// <param name="node">Expression.</param>
    /// <returns>Returns the shell text.</returns>
    private string _ProjectValue(_SqlNode node)
    {
        string rval = _Expr(node);
        if((node is _SqlLiteral l) && (l.Kind is _SqlLiteralKind.NUMBER or _SqlLiteralKind.BOOLEAN)) { return _Doc("$literal", rval); }
        if(node is _SqlParameter) { return _Doc("$literal", rval); }
        return rval;
    }


    //#H private methods (query)

    /// <summary>Translates a condition into a query filter.</summary>
    /// <param name="node">Condition.</param>
    /// <returns>Returns the filter pairs.</returns>
    private List<(string Key, string Value)> _Query(_SqlNode node)
    {
        switch(node)
        {
            case _SqlBinary { Operator: "AND" }:
                {
                    List<List<(string Key, string Value)>> parts = _Flatten(node, "AND").Select(_Query).ToList();
                    List<(string Key, string Value)> all = _Merge(parts.SelectMany(m => m));
                    if(all.Select(m => m.Key).Distinct().Count() == all.Count) { return all; }
                    return [("$and", _Array(parts.Select(m => _Doc(m))))];
                }
            case _SqlBinary { Operator: "OR" }:
                return [("$or", _Array(_Flatten(node, "OR").Select(m => _Doc(_Query(m)))))];
            case _SqlUnary { Operator: "NOT" } u:
                {
                    (string Field, string Op)? c = _Condition(u.Operand);
                    if(c != null)
                    {
                        string op = c.Value.Op;
                        if(u.Operand is _SqlBinary { Operator: "=" }) { return [(c.Value.Field, _Doc("$ne", op))]; }
                        return [(c.Value.Field, _Doc("$not", op))];
                    }
                    if(u.Operand is _SqlIs i)
                    {
                        List<(string, string)>? r = _Is(new _SqlIs(i.Token, i.Operand, i.Missing, !i.Not));
                        if(r != null) { return r; }
                    }
                    return [("$nor", _Array([_Doc(_Query(u.Operand))]))];
                }
            case _SqlIs i:
                return (_Is(i) ?? [("$expr", _Expr(node))]);
        }

        (string Field, string Op)? cond = _Condition(node);
        if(cond != null) { return [(cond.Value.Field, cond.Value.Op)]; }

        if(node is _SqlBinary { Operator: "=" or "<>" } b)
        {
            if(_IsNull(b.Right) || _IsNull(b.Left)) { throw _Error("Comparisons with NULL are never true; use IS NULL or IS NOT NULL.", b); }
            if(b.Operator == "<>")
            {
                string? f = _Field(b.Left), v = _Value(b.Right);
                if((f == null) || (v == null)) { f = _Field(b.Right); v = _Value(b.Left); }
                if((f != null) && (v != null)) { return [(f, _OperatorDoc([("$ne", v)]))]; }
            }
        }

        string? field = _Field(node);
        if((field != null) && (node is _SqlPath)) { return [(field, "true")]; }
        return [("$expr", _Expr(node))];
    }


    /// <summary>Merges conditions on the same field that use different operators
    /// (<c>{ age: { $gte: 18 } }</c> and <c>{ age: { $lt: 65 } }</c> become <c>{ age: { $gte: 18, $lt: 65 } }</c>).</summary>
    /// <param name="pairs">Filter pairs.</param>
    /// <returns>Returns the merged pairs (keys may still repeat if they cannot be merged).</returns>
    private List<(string Key, string Value)> _Merge(IEnumerable<(string Key, string Value)> pairs)
    {
        List<(string Key, string Value)> rval = [];
        foreach((string key, string value) in pairs)
        {
            int n = rval.FindIndex(m => m.Key == key);
            if((n >= 0) && (!key.StartsWith('$')) && _Operators.TryGetValue(rval[n].Value, out List<(string Op, string Value)>? a) &&
               _Operators.TryGetValue(value, out List<(string Op, string Value)>? b) && (!a.Any(m => b.Any(k => k.Op == m.Op))))
            {
                rval[n] = (key, _OperatorDoc([.. a, .. b]));
                continue;
            }
            rval.Add((key, value));
        }
        return rval;
    }


    /// <summary>Writes an operator document and registers it for merging.</summary>
    /// <param name="ops">Operators and values.</param>
    /// <returns>Returns the document.</returns>
    private string _OperatorDoc(List<(string Op, string Value)> ops)
    {
        string rval = _Doc(ops);
        _Operators[rval] = ops;
        return rval;
    }


    /// <summary>Translates a predicate on a field into a field condition (<c>{ field: condition }</c>), if possible.
    /// Negating the condition with <c>$not</c> is valid for all results except equality.</summary>
    /// <param name="node">Predicate.</param>
    /// <returns>Returns the field and its condition, or NULL if the predicate needs <c>$expr</c>.</returns>
    private (string Field, string Op)? _Condition(_SqlNode node)
    {
        switch(node)
        {
            case _SqlBinary b when (b.Operator is "=" or "<" or "<=" or ">" or ">="):
                {
                    string op = b.Operator;
                    string? f = _Field(b.Left), v = _Value(b.Right);
                    if((f == null) || (v == null))
                    {
                        f = _Field(b.Right);
                        v = _Value(b.Left);
                        op = op switch { "<" => ">", "<=" => ">=", ">" => "<", ">=" => "<=", _ => op };
                    }
                    if((f == null) || (v == null)) { return null; }
                    if(v == "null") { throw _Error("Comparisons with NULL are never true; use IS NULL or IS NOT NULL.", b); }
                    return op switch
                    {
                        "=" => (f, v),
                        "<" => (f, _OperatorDoc([("$lt", v)])),
                        "<=" => (f, _OperatorDoc([("$lte", v)])),
                        ">" => (f, _OperatorDoc([("$gt", v)])),
                        _ => (f, _OperatorDoc([("$gte", v)]))
                    };
                }
            case _SqlIn i when (!i.Not):
                {
                    string? f = _Field(i.Operand);
                    List<string?> v = i.Items.Select(_Value).ToList();
                    if((f == null) || v.Any(m => m == null)) { return null; }
                    return (f, _OperatorDoc([("$in", _Array(v!))]));
                }
            case _SqlIn i:
                {
                    string? f = _Field(i.Operand);
                    List<string?> v = i.Items.Select(_Value).ToList();
                    if((f == null) || v.Any(m => m == null)) { return null; }
                    return (f, _OperatorDoc([("$nin", _Array(v!))]));
                }
            case _SqlLike l:
                {
                    string? f = _Field(l.Operand);
                    if(f == null) { return null; }
                    string re = _Regex(l.Pattern, l.Escape, l.IgnoreCase);
                    return (f, (l.Not ? _Doc("$not", re) : re));
                }
            case _SqlBetween b:
                {
                    string? f = _Field(b.Operand), lo = _Value(b.Low), hi = _Value(b.High);
                    if((f == null) || (lo == null) || (hi == null)) { return null; }
                    if(b.Not) { return (f, _Doc("$not", _Doc([("$gte", lo), ("$lte", hi)]))); }
                    return (f, _OperatorDoc([("$gte", lo), ("$lte", hi)]));
                }
        }
        return null;
    }


    /// <summary>Translates an IS [NOT] NULL / MISSING predicate into a filter.</summary>
    /// <param name="node">Predicate.</param>
    /// <returns>Returns the filter pairs or NULL if the operand is not a field.</returns>
    private List<(string, string)>? _Is(_SqlIs node)
    {
        string? f = _Field(node.Operand);
        if(f == null) { return null; }
        if(node.Missing) { return [(f, _OperatorDoc([("$exists", (node.Not ? "true" : "false"))]))]; }
        return [(f, (node.Not ? _OperatorDoc([("$ne", "null")]) : "null"))];
    }



    //#H private methods (expressions)

    /// <summary>Translates an expression into an aggregation expression.</summary>
    /// <param name="node">Expression.</param>
    /// <returns>Returns the shell text.</returns>
    private string _Expr(_SqlNode node)
    {
        if(_Grouped)
        {
            string? f = _Field(node);
            if(f != null) { return _String("$" + f); }
        }

        switch(node)
        {
            case _SqlLiteral l:
                return (((l.Kind == _SqlLiteralKind.STRING) && l.Value.StartsWith('$')) ? _Doc("$literal", _Value(l)!) : _Value(l)!);
            case _SqlParameter:
                return _Value(node)!;
            case _SqlPath p when (_LookupInner != null):
                if(p.Segments[0] == _LookupInner) { return ((p.Segments.Count == 1) ? _String("$$ROOT") : _String("$" + string.Join(".", p.Segments.Skip(1)))); }
                {
                    string v = _LookupLet.FirstOrDefault(m => m.Path == p.Path).Name ?? ("v" + _LookupLet.Count.ToString(CultureInfo.InvariantCulture));
                    if(!_LookupLet.Any(m => m.Name == v)) { _LookupLet.Add((v, p.Path)); }
                    return _String("$$" + v);
                }
            case _SqlPath p:
                if(_Grouped) { throw _Error("Field '" + p.Path + "' must appear in GROUP BY or in an aggregate function.", p); }
                return _String("$" + p.Path);
            case _SqlStar:
                throw _Error("'*' is not allowed here.", node);
            case _SqlUnary { Operator: "NOT" } u:
                return _Doc("$not", _Array([_Expr(u.Operand)]));
            case _SqlUnary u:
                return _Doc("$multiply", _Array(["-1", _Expr(u.Operand)]));
            case _SqlBinary b:
                return b.Operator switch
                {
                    "AND" => _Doc("$and", _Array(_Flatten(b, "AND").Select(_Expr))),
                    "OR" => _Doc("$or", _Array(_Flatten(b, "OR").Select(_Expr))),
                    "+" => _Doc("$add", _Array(_Flatten(b, "+").Select(_Expr))),
                    "*" => _Doc("$multiply", _Array(_Flatten(b, "*").Select(_Expr))),
                    "||" => _Doc("$concat", _Array(_Flatten(b, "||").Select(_Expr))),
                    "-" => _Doc("$subtract", _Array([_Expr(b.Left), _Expr(b.Right)])),
                    "/" => _Doc("$divide", _Array([_Expr(b.Left), _Expr(b.Right)])),
                    "%" => _Doc("$mod", _Array([_Expr(b.Left), _Expr(b.Right)])),
                    _ => _Compare(b)
                };
            case _SqlIn i:
                {
                    string rval = _Doc("$in", _Array([_Expr(i.Operand), _Array(i.Items.Select(_Expr))]));
                    return (i.Not ? _Doc("$not", _Array([rval])) : rval);
                }
            case _SqlLike l:
                {
                    string rval = _Doc("$regexMatch", _Doc([("input", _Expr(l.Operand)), ("regex", _Regex(l.Pattern, l.Escape, l.IgnoreCase))]));
                    return (l.Not ? _Doc("$not", _Array([rval])) : rval);
                }
            case _SqlBetween b:
                {
                    string x = _Expr(b.Operand);
                    string rval = _Doc("$and", _Array([_Doc("$gte", _Array([x, _Expr(b.Low)])), _Doc("$lte", _Array([x, _Expr(b.High)]))]));
                    return (b.Not ? _Doc("$not", _Array([rval])) : rval);
                }
            case _SqlIs i:
                {
                    string t = _Doc("$type", _Expr(i.Operand));
                    string rval = (i.Missing ? _Doc("$eq", _Array([t, "\"missing\""])) : _Doc("$in", _Array([t, "[\"null\", \"missing\"]"])));
                    return (i.Not ? _Doc("$not", _Array([rval])) : rval);
                }
            case _SqlCall c:
                if(c.IsAggregate) { throw _Error("Aggregate functions are only allowed in the select list, HAVING and ORDER BY.", c); }
                return _Function(c);
        }
        throw _Error("Unsupported expression.", node);
    }


    /// <summary>Translates a comparison into an aggregation expression.</summary>
    /// <param name="node">Comparison.</param>
    /// <returns>Returns the shell text.</returns>
    private string _Compare(_SqlBinary node)
    {
        if(_IsNull(node.Left) || _IsNull(node.Right)) { throw _Error("Comparisons with NULL are never true; use IS NULL or IS NOT NULL.", node); }
        string op = node.Operator switch
        {
            "=" => "$eq", "<>" => "$ne", "<" => "$lt", "<=" => "$lte", ">" => "$gt", ">=" => "$gte",
            _ => throw _Error("Unsupported operator '" + node.Operator + "'.", node)
        };
        return _Doc(op, _Array([_Expr(node.Left), _Expr(node.Right)]));
    }


    /// <summary>Translates a scalar function call.</summary>
    /// <param name="call">Call.</param>
    /// <returns>Returns the shell text.</returns>
    private string _Function(_SqlCall call)
    {
        List<string> a = call.Arguments.Select(_Expr).ToList();
        void _Args(int min, int max)
        {
            if((a.Count < min) || (a.Count > max))
            {
                string n = ((min == max) ? min.ToString(CultureInfo.InvariantCulture) : (min + " to " + max));
                throw _Error(call.Name + " needs " + n + " argument" + ((max == 1) ? "" : "s") + ".", call);
            }
        }
        string _One(string op)
        {
            _Args(1, 1);
            return _Doc(op, a[0]);
        }

        switch(call.Name)
        {
            case "UPPER": case "UCASE": return _One("$toUpper");
            case "LOWER": case "LCASE": return _One("$toLower");
            case "LENGTH": case "CHAR_LENGTH": case "CHARACTER_LENGTH": case "LEN": return _One("$strLenCP");
            case "TRIM": _Args(1, 1); return _Doc("$trim", _Doc("input", a[0]));
            case "LTRIM": _Args(1, 1); return _Doc("$ltrim", _Doc("input", a[0]));
            case "RTRIM": _Args(1, 1); return _Doc("$rtrim", _Doc("input", a[0]));
            case "SUBSTRING": case "SUBSTR":
                {
                    _Args(2, 3);
                    string start = (((call.Arguments[1] is _SqlLiteral l) && (l.Kind == _SqlLiteralKind.NUMBER) && int.TryParse(l.Value, out int s)) ?
                                    Math.Max(s - 1, 0).ToString(CultureInfo.InvariantCulture) : _Doc("$subtract", _Array([a[1], "1"])));
                    string len = ((a.Count == 3) ? a[2] : _Doc("$strLenCP", a[0]));
                    return _Doc("$substrCP", _Array([a[0], start, len]));
                }
            case "CONCAT": _Args(1, int.MaxValue); return _Doc("$concat", _Array(a));
            case "COALESCE": case "IFNULL": case "NVL": _Args(2, int.MaxValue); return _Doc("$ifNull", _Array(a));
            case "ABS": return _One("$abs");
            case "CEIL": case "CEILING": return _One("$ceil");
            case "FLOOR": return _One("$floor");
            case "SQRT": return _One("$sqrt");
            case "ROUND": _Args(1, 2); return _Doc("$round", _Array(a));
            case "POWER": case "POW": _Args(2, 2); return _Doc("$pow", _Array(a));
            case "MOD": _Args(2, 2); return _Doc("$mod", _Array(a));
            case "YEAR": return _One("$year");
            case "MONTH": return _One("$month");
            case "DAY": case "DAYOFMONTH": return _One("$dayOfMonth");
            case "HOUR": return _One("$hour");
            case "MINUTE": return _One("$minute");
            case "SECOND": return _One("$second");
            case "NOW": _Args(0, 0); return _String("$$NOW");
        }
        throw _Error("Unknown function " + call.Name + ".", call);
    }
}
