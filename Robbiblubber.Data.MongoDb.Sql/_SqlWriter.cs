namespace Robbiblubber.Data.MongoDb.Sql;

using System.Text;
using System.Text.RegularExpressions;



/// <summary>This class provides methods that write shell language text.</summary>
internal static partial class _SqlWriter
{
    //#H private static methods

    /// <summary>Returns the pattern for names that can be written without quotes.</summary>
    /// <returns>Returns the regular expression.</returns>
    [GeneratedRegex(@"^[A-Za-z_$][A-Za-z0-9_$]*$")]
    private static partial Regex _Bare();



    //#H internal static methods

    /// <summary>Returns if a name can be written without quotes (as a document key or a property).</summary>
    /// <param name="name">Name.</param>
    /// <returns>Returns TRUE if the name needs no quotes.</returns>
    internal static bool _IsBare(string name)
    {
        return _Bare().IsMatch(name);
    }


    /// <summary>Writes a string literal.</summary>
    /// <param name="value">Value.</param>
    /// <returns>Returns the literal.</returns>
    internal static string _String(string value)
    {
        StringBuilder rval = new("\"");
        foreach(char c in value)
        {
            switch(c)
            {
                case '"': rval.Append("\\\""); break;
                case '\\': rval.Append("\\\\"); break;
                case '\n': rval.Append("\\n"); break;
                case '\r': rval.Append("\\r"); break;
                case '\t': rval.Append("\\t"); break;
                default:
                    if(c < ' ') { rval.Append("\\u").Append(((int) c).ToString("x4")); } else { rval.Append(c); }
                    break;
            }
        }
        return rval.Append('"').ToString();
    }


    /// <summary>Writes a document key.</summary>
    /// <param name="key">Key.</param>
    /// <returns>Returns the key, quoted if necessary.</returns>
    internal static string _Key(string key)
    {
        return (_IsBare(key) ? key : _String(key));
    }


    /// <summary>Writes a document.</summary>
    /// <param name="pairs">Key/value pairs (values are shell text).</param>
    /// <returns>Returns the document.</returns>
    internal static string _Doc(IEnumerable<(string Key, string Value)> pairs)
    {
        List<string> p = pairs.Select(m => _Key(m.Key) + ": " + m.Value).ToList();
        return ((p.Count == 0) ? "{}" : ("{ " + string.Join(", ", p) + " }"));
    }


    /// <summary>Writes a document with one key.</summary>
    /// <param name="key">Key.</param>
    /// <param name="value">Value (shell text).</param>
    /// <returns>Returns the document.</returns>
    internal static string _Doc(string key, string value)
    {
        return _Doc([(key, value)]);
    }


    /// <summary>Writes an array.</summary>
    /// <param name="items">Items (shell text).</param>
    /// <returns>Returns the array.</returns>
    internal static string _Array(IEnumerable<string> items)
    {
        return ("[" + string.Join(", ", items) + "]");
    }


    /// <summary>Writes a regular expression for a LIKE pattern. <c>%</c> matches any text, <c>_</c> one character; the
    /// expression is anchored unless the pattern starts or ends with <c>%</c>.</summary>
    /// <param name="pattern">LIKE pattern.</param>
    /// <param name="escape">Escape character or '\0'.</param>
    /// <param name="ignoreCase">Case-insensitive.</param>
    /// <returns>Returns the regular expression literal.</returns>
    internal static string _Regex(string pattern, char escape, bool ignoreCase)
    {
        List<(bool Wild, string Text)> parts = [];
        for(int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            if((c == escape) && (escape != '\0') && (i + 1 < pattern.Length)) { parts.Add((false, pattern[++i].ToString())); }
            else if(c == '%') { if((parts.Count == 0) || (parts[^1] != (true, "%"))) { parts.Add((true, "%")); } }
            else if(c == '_') { parts.Add((true, "_")); }
            else { parts.Add((false, c.ToString())); }
        }

        bool anchorStart = true, anchorEnd = true;
        if((parts.Count > 0) && (parts[0] == (true, "%"))) { anchorStart = false; parts.RemoveAt(0); }
        if((parts.Count > 0) && (parts[^1] == (true, "%"))) { anchorEnd = false; parts.RemoveAt(parts.Count - 1); }

        StringBuilder rval = new("/");
        bool dot = false;
        if(anchorStart) { rval.Append('^'); }
        foreach((bool wild, string text) in parts)
        {
            if(wild)
            {
                rval.Append((text == "%") ? ".*" : ".");
                dot = true;
            }
            else if("\\^$.|?*+()[]{}/".Contains(text[0])) { rval.Append('\\').Append(text); }
            else if(text[0] == '\n') { rval.Append("\\n"); }
            else if(text[0] == '\r') { rval.Append("\\r"); }
            else { rval.Append(text); }
        }
        if(anchorEnd) { rval.Append('$'); }
        if(rval.Length == 1) { rval.Append('^'); }
        rval.Append('/');
        if(ignoreCase) { rval.Append('i'); }
        if(dot) { rval.Append('s'); }
        return rval.ToString();
    }
}
