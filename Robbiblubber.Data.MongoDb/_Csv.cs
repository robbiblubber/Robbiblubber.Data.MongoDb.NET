namespace Robbiblubber.Data.MongoDb;

using System.Globalization;
using System.Text;

using MongoDB.Bson;
using MongoDB.Bson.IO;



/// <summary>This class provides the CSV and TSV helpers of import and export.</summary>
internal static class _Csv
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal static methods                                                                                          //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets a value by a dotted path (<c>address.street</c>, <c>tags.0</c>).</summary>
	/// <param name="doc">Document.</param>
	/// <param name="path">Path.</param>
	/// <returns>Returns the value or NULL if the path does not exist.</returns>
	internal static BsonValue? _Get(BsonDocument doc, string path)
	{
		BsonValue cur = doc;
		foreach(string i in path.Split('.'))
		{
			if(cur is BsonDocument d)
			{
				if(!d.TryGetValue(i, out BsonValue? v)) { return null; }
				cur = v;
			}
			else if((cur is BsonArray a) && int.TryParse(i, NumberStyles.None, CultureInfo.InvariantCulture, out int k) && (k < a.Count)) { cur = a[k]; }
			else { return null; }
		}
		return cur;
	}


	/// <summary>Sets a value by a dotted path and creates the documents on the way.</summary>
	/// <param name="doc">Document.</param>
	/// <param name="path">Path.</param>
	/// <param name="value">Value.</param>
	internal static void _Set(BsonDocument doc, string path, BsonValue value)
	{
		string[] parts = path.Split('.');
		BsonDocument cur = doc;
		for(int i = 0; i < parts.Length - 1; i++)
		{
			if((!cur.TryGetValue(parts[i], out BsonValue? v)) || (v is not BsonDocument next))
			{
				next = new BsonDocument();
				cur[parts[i]] = next;
			}
			cur = next;
		}
		cur[parts[^1]] = value;
	}


	/// <summary>Formats a value for a CSV or TSV cell, like <c>mongoexport</c>.</summary>
	/// <param name="v">Value, NULL for a missing field.</param>
	/// <returns>Returns the text.</returns>
	internal static string _Format(BsonValue? v)
	{
		if((v == null) || v.IsBsonNull || v.IsBsonUndefined) { return ""; }
		switch(v.BsonType)
		{
			case BsonType.String:
				return v.AsString;
			case BsonType.Int32:
				return v.AsInt32.ToString(CultureInfo.InvariantCulture);
			case BsonType.Int64:
				return v.AsInt64.ToString(CultureInfo.InvariantCulture);
			case BsonType.Double:
				return v.AsDouble.ToString("R", CultureInfo.InvariantCulture);
			case BsonType.Decimal128:
				return v.AsDecimal128.ToString();
			case BsonType.Boolean:
				return (v.AsBoolean ? "true" : "false");
			case BsonType.ObjectId:
				return "ObjectId(" + v.AsObjectId.ToString() + ")";
			case BsonType.DateTime:
				return v.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
		}
		return v.ToJson(new JsonWriterSettings { OutputMode = JsonOutputMode.RelaxedExtendedJson });
	}


	/// <summary>Quotes a cell if needed.</summary>
	/// <param name="s">Text.</param>
	/// <param name="separator">Separator.</param>
	/// <returns>Returns the cell.</returns>
	internal static string _Quote(string s, char separator)
	{
		if(separator == '\t') { return s.Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n"); }
		if(s.IndexOfAny([separator, '"', '\r', '\n']) < 0) { return s; }
		return "\"" + s.Replace("\"", "\"\"") + "\"";
	}


	/// <summary>Reads one record. CSV supports quoted cells with separators, quotes and line breaks; TSV splits at tabs.</summary>
	/// <param name="r">Reader.</param>
	/// <param name="separator">Separator.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns the cells, NULL at the end of the input.</returns>
	internal static async Task<List<string>?> _ReadRecordAsync(TextReader r, char separator, CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		string? line = await r.ReadLineAsync(ct).ConfigureAwait(false);
		if(line == null) { return null; }

		List<string> rval = new();
		if(separator == '\t')
		{
			rval.AddRange(line.Split('\t'));
			return rval;
		}

		StringBuilder cell = new();
		bool quoted = false;
		int i = 0;
		while(true)
		{
			if(i >= line.Length)
			{
				if(!quoted) { break; }
				line = await r.ReadLineAsync(ct).ConfigureAwait(false);
				if(line == null) { throw new MongoDbException("Unexpected end of input in a quoted CSV cell."); }
				cell.Append('\n');
				i = 0;
				continue;
			}

			char c = line[i++];
			if(quoted)
			{
				if(c == '"')
				{
					if((i < line.Length) && (line[i] == '"')) { cell.Append('"'); i++; }
					else { quoted = false; }
				}
				else { cell.Append(c); }
			}
			else if(c == '"') { quoted = true; }
			else if(c == separator) { rval.Add(cell.ToString()); cell.Clear(); }
			else { cell.Append(c); }
		}
		rval.Add(cell.ToString());
		return rval;
	}


	/// <summary>Parses a header cell with an optional type (<c>name.int32()</c>, <c>born.date_ms(yyyy-MM-dd)</c>).</summary>
	/// <param name="header">Header cell.</param>
	/// <param name="withTypes">Determines if the header has types.</param>
	/// <returns>Returns the field name, the type and its argument.</returns>
	/// <exception cref="MongoDbException">The type is missing or invalid.</exception>
	internal static (string Name, string Type, string Argument) _ParseHeader(string header, bool withTypes)
	{
		if(!withTypes) { return (header, "auto", ""); }

		int close = header.LastIndexOf(')');
		int open = ((close > 0) ? header.LastIndexOf('(', close) : -1);
		int dot = ((open > 0) ? header.LastIndexOf('.', open) : -1);
		if((close != header.Length - 1) || (dot <= 0))
		{
			throw new MongoDbException("Column '" + header + "' has no type; expected name.type(), for example 'age.int32()'.");
		}
		string type = header[(dot + 1)..open];
		if(type is not ("auto" or "string" or "int32" or "int64" or "double" or "decimal" or "boolean" or "date" or "date_go" or "date_ms" or "date_oracle" or "binary"))
		{
			throw new MongoDbException("Unknown column type '" + type + "' in '" + header + "'.");
		}
		return (header[..dot], type, header[(open + 1)..close]);
	}


	/// <summary>Converts a Go time layout (<c>2006-01-02T15:04:05Z07:00</c>) into a .NET format.</summary>
	/// <param name="layout">Go layout.</param>
	/// <returns>Returns the .NET format.</returns>
	internal static string _GoLayout(string layout)
	{
		(string Go, string Net)[] map =
		[
			("2006", "yyyy"), ("January", "MMMM"), ("Jan", "MMM"), ("Monday", "dddd"), ("Mon", "ddd"), ("Z07:00", "K"), ("-07:00", "zzz"),
			("-0700", "zzz"), ("MST", "'UTC'"), (".000000", ".ffffff"), (".000", ".fff"), ("01", "MM"), ("02", "dd"), ("15", "HH"), ("03", "hh"),
			("04", "mm"), ("05", "ss"), ("06", "yy"), ("PM", "tt"), ("_2", "%d"), ("1", "%M"), ("2", "%d"), ("3", "%h"), ("4", "%m"), ("5", "%s")
		];
		StringBuilder rval = new();
		int i = 0;
		while(i < layout.Length)
		{
			bool found = false;
			foreach((string Go, string Net) m in map)
			{
				if(string.CompareOrdinal(layout, i, m.Go, 0, m.Go.Length) == 0)
				{
					rval.Append(m.Net);
					i += m.Go.Length;
					found = true;
					break;
				}
			}
			if(found) { continue; }
			char c = layout[i++];
			if(char.IsLetter(c) || (c == '\'') || (c == '\\') || (c == '%')) { rval.Append('\\'); }
			rval.Append(c);
		}
		return rval.ToString();
	}


	/// <summary>Converts a cell into a BSON value.</summary>
	/// <param name="s">Cell text.</param>
	/// <param name="type">Type.</param>
	/// <param name="argument">Type argument.</param>
	/// <returns>Returns the value.</returns>
	/// <exception cref="FormatException">The text does not match the type.</exception>
	internal static BsonValue _Convert(string s, string type, string argument)
	{
		CultureInfo c = CultureInfo.InvariantCulture;
		switch(type)
		{
			case "string":
				return new BsonString(s);
			case "int32":
				return new BsonInt32(int.Parse(s, NumberStyles.Integer, c));
			case "int64":
				return new BsonInt64(long.Parse(s, NumberStyles.Integer, c));
			case "double":
				return new BsonDouble(double.Parse(s, NumberStyles.Float, c));
			case "decimal":
				return new BsonDecimal128(Decimal128.Parse(s));
			case "boolean":
				return (BsonBoolean) (s.Trim().ToLowerInvariant() switch
				{
					"true" or "1" or "yes" or "t" => true,
					"false" or "0" or "no" or "f" or "" => false,
					_ => throw new FormatException("'" + s + "' is not a Boolean value.")
				});
			case "date":
			case "date_go":
				return _Date(s, (argument.Length == 0) ? "" : _GoLayout(argument));
			case "date_ms":
				return _Date(s, argument);
			case "date_oracle":
				return _Date(s, argument.Replace("YYYY", "yyyy").Replace("YY", "yy").Replace("MON", "MMM").Replace("DD", "dd").Replace("HH24", "HH")
										.Replace("MI", "mm").Replace("SS", "ss"));
			case "binary":
				return new BsonBinaryData(argument.ToLowerInvariant() switch
				{
					"hex" => Convert.FromHexString(s),
					"" or "base64" => Convert.FromBase64String(s),
					_ => throw new FormatException("Binary encoding must be base64 or hex.")
				});
		}

		// auto: numbers like mongoimport, otherwise string
		if((s.Length > 0) && (s.Length < 20) && long.TryParse(s, NumberStyles.AllowLeadingSign, c, out long l) && (s.TrimStart('-').Length == 1 || !s.TrimStart('-').StartsWith('0')))
		{
			return ((l >= int.MinValue) && (l <= int.MaxValue)) ? new BsonInt32((int) l) : new BsonInt64(l);
		}
		if((s.Length > 0) && (s.Length < 40) && (s.IndexOfAny(['.', 'e', 'E']) >= 0) && (!s.EndsWith('.')) && double.TryParse(s, NumberStyles.Float, c, out double d))
		{
			return new BsonDouble(d);
		}
		return new BsonString(s);
	}


	/// <summary>Parses a date.</summary>
	/// <param name="s">Text.</param>
	/// <param name="format">.NET format, empty for ISO 8601.</param>
	/// <returns>Returns the date.</returns>
	private static BsonDateTime _Date(string s, string format)
	{
		DateTimeStyles st = DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal;
		DateTime d = ((format.Length == 0) ? DateTime.Parse(s, CultureInfo.InvariantCulture, st) : DateTime.ParseExact(s, format, CultureInfo.InvariantCulture, st));
		return new BsonDateTime(d);
	}
}
