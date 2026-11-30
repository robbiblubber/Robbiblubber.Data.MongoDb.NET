namespace Robbiblubber.Data.MongoDb.Samples.Shell;

using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Text;

using MongoDB.Bson;
using MongoDB.Bson.IO;

using Robbiblubber.Data.MongoDb;
using Robbiblubber.Data.MongoDb.JavaScript;
using Robbiblubber.Data.MongoDb.Shell;



/// <summary>This class implements a small mongosh-like shell on top of the ADO.NET provider.</summary>
public sealed class MongoShell
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private constants                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Maximum width of a table cell.</summary>
	private const int _MAX_CELL = 40;

	/// <summary>Number of rows used to determine the column widths.</summary>
	private const int _WIDTH_SAMPLE = 50;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private members                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Connection.</summary>
	private MongoDbConnection? _Connection;

	/// <summary>Output.</summary>
	private TextWriter _Out = Console.Out;

	/// <summary>Parameters.</summary>
	private readonly Dictionary<string, BsonValue> _Parameters = new();

	/// <summary>JSON output flag.</summary>
	private bool _Json;

	/// <summary>Timing flag.</summary>
	private bool _Timing;

	/// <summary>Result shape.</summary>
	private MongoDbResultShape? _Shape;

	/// <summary>Command timeout.</summary>
	private int? _Timeout;

	/// <summary>Language of the commands, NULL for automatic selection.</summary>
	private string? _Language;

	/// <summary>Cancellation token source of the running command.</summary>
	private CancellationTokenSource? _Running;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Formats a value for a table cell.</summary>
	/// <param name="value">Value.</param>
	/// <returns>Returns the text.</returns>
	private static string _Format(object? value)
	{
		string rval = value switch
		{
			null or DBNull => "null",
			DateTime d => d.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
			double d => d.ToString("R", CultureInfo.InvariantCulture),
			bool b => (b ? "true" : "false"),
			BsonValue b => b.ToJson(new JsonWriterSettings() { OutputMode = JsonOutputMode.Shell }),
			byte[] a => "<" + a.Length + " bytes>",
			IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
			_ => (value.ToString() ?? "")
		};
		rval = rval.Replace("\r", "").Replace('\n', ' ').Replace('\t', ' ');
		return ((rval.Length > _MAX_CELL) ? (rval[..(_MAX_CELL - 1)] + "…") : rval);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Writes a line.</summary>
	/// <param name="text">Text.</param>
	private void _Line(string text = "")
	{
		_Out.WriteLine(text);
	}


	/// <summary>Opens a connection.</summary>
	/// <param name="connectionString">Connection string.</param>
	/// <returns>Returns TRUE if the connection has been opened, otherwise returns FALSE.</returns>
	private async Task<bool> _ConnectAsync(string connectionString)
	{
		MongoDbConnection c;
		try
		{
			// the sample shell works with local files (GridFS, import, export, dump) unless the connection string says otherwise
			MongoDbConnectionStringBuilder b = new(connectionString);
			if(!b.ContainsKey("Allow File Access")) { b.AllowFileAccess = true; }
			c = new(b.ConnectionString);
		}
		catch(ArgumentException ex)
		{
			_Line("Cannot connect: " + ex.Message);
			return false;
		}
		c.InfoMessage += (s, e) => _Line("-- " + e.Message);
		c.UseJavaScript(keepGlobals: true, preferJavaScript: true);           // variables stay defined, as in mongosh
		try
		{
			await c.OpenAsync();
		}
		catch(Exception ex)
		{
			_Line("Cannot connect: " + ex.Message);
			await c.DisposeAsync();
			return false;
		}

		if(_Connection != null) { await _Connection.DisposeAsync(); }
		_Connection = c;
		_Line("Connected to " + c.DataSource + ", MongoDB " + c.ServerVersion + " (" + c.ClusterType + "), database " + c.Database + ".");
		return true;
	}


	/// <summary>Returns if the input is complete in the selected language (in automatic mode in both languages).</summary>
	/// <param name="text">Input.</param>
	/// <returns>Returns TRUE if the input is complete.</returns>
	private bool _IsComplete(string text)
	{
		return _Language switch
		{
			"shell" => MongoDbShellLanguage.IsComplete(text),
			MongoDbJavaScriptLanguage.NAME => MongoDbJavaScriptLanguage.IsComplete(text),
			_ => (MongoDbShellLanguage.IsComplete(text) && MongoDbJavaScriptLanguage.IsComplete(text))
		};
	}


	/// <summary>Executes a meta command.</summary>
	/// <param name="line">Line.</param>
	/// <returns>Returns FALSE if the shell should exit, otherwise returns TRUE.</returns>
	private async Task<bool> _MetaAsync(string line)
	{
		string[] w = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		string arg = ((w.Length > 1) ? w[1] : "");
		switch(w[0].ToLowerInvariant())
		{
			case ".exit":
			case ".quit":
				return false;
			case ".help":
				_Line(".connect <cs>           connect to another server");
				_Line(".format table|json      output format (" + (_Json ? "json" : "table") + ")");
				_Line(".shape columns|document result shape (" + (_Shape?.ToString().ToLowerInvariant() ?? "connection default") + ")");
				_Line(".param <name> <value>   set a parameter, value in shell syntax (e.g. .param age 30)");
				_Line(".params                 list parameters; .clear removes them");
				_Line(".timeout <seconds>      command timeout (0 = none)");
				_Line(".timing on|off          show the execution time");
				_Line(".tx begin|commit|rollback");
				_Line(".schema [<name> [<restriction> …]]  show a schema collection (- for no restriction)");
				_Line(".cd [<directory>]       show or change the directory for local files (" + Environment.CurrentDirectory + ")");
				_Line(".lang auto|shell|js     language of the commands (" + (_Language ?? "auto") + ")");
				_Line(".exit                   quit");
				_Line("Statements end with ';' or a line break; incomplete input continues on the next line. Ctrl+C cancels.");
				_Line("Commands are JavaScript or shell syntax (show, use, @parameters); variables and functions stay defined.");
				break;
			case ".connect":
				await _ConnectAsync(arg);
				break;
			case ".lang":
				switch(arg.ToLowerInvariant())
				{
					case "": break;
					case "auto": _Language = null; break;
					case "shell": _Language = MongoDbShellLanguage.Instance.Name; break;
					case "js":
					case "javascript":
						_Language = MongoDbJavaScriptLanguage.NAME;
						break;
					default: _Line("Usage: .lang auto|shell|js"); break;
				}
				_Line("-- language " + (_Language ?? "auto"));
				break;
			case ".format":
				_Json = arg.Equals("json", StringComparison.OrdinalIgnoreCase);
				break;
			case ".shape":
				_Shape = (arg.StartsWith("doc", StringComparison.OrdinalIgnoreCase) ? MongoDbResultShape.DOCUMENT : MongoDbResultShape.COLUMNS);
				break;
			case ".param":
				string[] p = arg.Split(' ', 2, StringSplitOptions.TrimEntries);
				if(p.Length < 2) { _Line("Usage: .param <name> <value>"); break; }
				try
				{
					await using MongoDbCommand cmd = _Connection!.CreateCommand("({ value: " + p[1] + " })");
					cmd.Language = MongoDbShellLanguage.Instance.Name;
					cmd.ResultShape = MongoDbResultShape.DOCUMENT;
					await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
					await r.ReadAsync();
					BsonDocument d = r.GetDocument();
					_Parameters[p[0].TrimStart('@')] = d["value"];
				}
				catch(Exception ex) { _Line("Invalid value: " + ex.Message); }
				break;
			case ".params":
				foreach(KeyValuePair<string, BsonValue> i in _Parameters) { _Line("@" + i.Key + " = " + _Format(i.Value)); }
				break;
			case ".clear":
				_Parameters.Clear();
				break;
			case ".cd":
				if(arg.Length > 0)
				{
					try
					{
						Environment.CurrentDirectory = Path.GetFullPath(Environment.ExpandEnvironmentVariables(arg.Trim('"', '\'')));
					}
					catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
					{
						_Line("Cannot change the directory: " + ex.Message);
						break;
					}
				}
				_Line("-- " + Environment.CurrentDirectory);
				break;
			case ".timeout":
				if(int.TryParse(arg, out int t) && (t >= 0)) { _Timeout = t; } else { _Line("Usage: .timeout <seconds>"); }
				break;
			case ".timing":
				_Timing = (!arg.Equals("off", StringComparison.OrdinalIgnoreCase));
				break;
			case ".tx":
				try
				{
					switch(arg.ToLowerInvariant())
					{
						case "begin": _Connection!.BeginTransaction(); _Line("-- transaction started"); break;
						case "commit": await (_Connection!.Transaction ?? throw new InvalidOperationException("No transaction.")).CommitAsync(); _Line("-- committed"); break;
						case "rollback": await (_Connection!.Transaction ?? throw new InvalidOperationException("No transaction.")).RollbackAsync(); _Line("-- rolled back"); break;
						default: _Line("Usage: .tx begin|commit|rollback"); break;
					}
				}
				catch(Exception ex) { _Line("Error: " + ex.Message); }
				break;
			case ".schema":
				try
				{
					string[] a = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
					string?[] restrictions = a.Skip(1).Select(m => ((m == "-") ? null : m)).ToArray();
					using DataTable table = await _Connection!.GetSchemaAsync(((a.Length == 0) ? DbMetaDataCollectionNames.MetaDataCollections : a[0]), restrictions);
					using DataTableReader r = table.CreateDataReader();
					await _PrintTableAsync(r, CancellationToken.None);
				}
				catch(MongoDbException ex) { _PrintError("", ex); }
				catch(Exception ex) { _Line("Error: " + ex.Message); }
				break;
			default:
				_Line("Unknown command " + w[0] + ". Type .help.");
				break;
		}
		return true;
	}


	/// <summary>Executes a command text and prints the results.</summary>
	/// <param name="text">Command text.</param>
	/// <returns>Returns a task.</returns>
	private async Task _ExecuteAsync(string text)
	{
		await using MongoDbCommand cmd = _Connection!.CreateCommand(text);
		cmd.Language = _Language;
		cmd.ResultShape = _Shape;
		if(_Timeout.HasValue) { cmd.CommandTimeout = _Timeout.Value; }
		foreach(KeyValuePair<string, BsonValue> i in _Parameters) { cmd.Parameters.AddWithValue(i.Key, i.Value); }

		Stopwatch sw = Stopwatch.StartNew();
		using CancellationTokenSource cts = new();
		_Running = cts;
		try
		{
			await using MongoDbDataReader r = await cmd.ExecuteReaderAsync(cts.Token);
			bool more = (r.CurrentResult != null);
			while(more)
			{
				if(r.IsStream) { await _PrintStreamAsync(r, cts.Token); }
				else if(_Json) { await _PrintJsonAsync(r, cts.Token); }
				else { await _PrintTableAsync(r, cts.Token); }
				more = await r.NextResultAsync(cts.Token);
			}
			await r.CloseAsync();
			if(r.RecordsAffected >= 0) { _Line("(" + r.RecordsAffected + " affected)"); }
		}
		catch(OperationCanceledException) { _Line("Canceled."); }
		catch(MongoDbException ex) { _PrintError(text, ex); }
		catch(Exception ex) { _Line("Error: " + ex.Message); }
		finally { _Running = null; }

		if(_Timing) { _Line("Elapsed: " + sw.ElapsedMilliseconds + " ms"); }
	}


	/// <summary>Prints an error with its position.</summary>
	/// <param name="text">Command text.</param>
	/// <param name="ex">Exception.</param>
	private void _PrintError(string text, MongoDbException ex)
	{
		StringBuilder msg = new("Error");
		if(ex.Line > 0) { msg.Append(" (line " + ex.Line + ", column " + ex.Column + ")"); }
		if(ex.ServerCode >= 0) { msg.Append(" [" + ex.ServerCode + ((ex.CodeName.Length > 0) ? (" " + ex.CodeName) : "") + "]"); }
		msg.Append(": " + ex.Message);
		_Line(msg.ToString());

		string[] lines = text.Replace("\r", "").Split('\n');
		if((ex.Line > 0) && (ex.Line <= lines.Length))
		{
			_Line("  " + lines[ex.Line - 1]);
			_Line("  " + new string(' ', Math.Max(0, ex.Column - 1)) + "^");
		}
		if(ex.Details != null) { _Line("  Details: " + ex.Details.ToJson(new JsonWriterSettings() { OutputMode = JsonOutputMode.Shell })); }
	}


	/// <summary>Prints the events of a change stream, one line per event, as they arrive.</summary>
	/// <param name="r">Reader.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns a task.</returns>
	private async Task _PrintStreamAsync(MongoDbDataReader r, CancellationToken ct)
	{
		_Line("-- watching, Ctrl+C to stop");
		JsonWriterSettings s = new() { OutputMode = JsonOutputMode.Shell };
		while(await r.ReadAsync(ct))
		{
			BsonDocument d = r.GetDocument();
			d.Remove("_id");
			_Line(d.ToJson(s));
		}
	}


	/// <summary>Prints the current result as JSON.</summary>
	/// <param name="r">Reader.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns a task.</returns>
	private async Task _PrintJsonAsync(MongoDbDataReader r, CancellationToken ct)
	{
		JsonWriterSettings s = new() { OutputMode = JsonOutputMode.Shell, Indent = true };
		int n = 0;
		while(await r.ReadAsync(ct))
		{
			_Line(r.GetDocument().ToJson(s));
			n++;
		}
		_Line("(" + n + " document" + ((n == 1) ? "" : "s") + ")");
	}


	/// <summary>Prints the current result as a table.</summary>
	/// <param name="r">Reader.</param>
	/// <param name="ct">Cancellation token.</param>
	/// <returns>Returns a task.</returns>
	private async Task _PrintTableAsync(DbDataReader r, CancellationToken ct)
	{
		int cols = r.FieldCount;
		if(cols == 0)
		{
			_Line("(0 rows)");
			_Line();
			return;
		}
		int[] width = new int[cols];
		for(int i = 0; i < cols; i++) { width[i] = Math.Min(_MAX_CELL, r.GetName(i).Length); }

		List<string[]> buffer = new();
		int n = 0;
		bool reading = true;
		while(reading && (buffer.Count < _WIDTH_SAMPLE))
		{
			if(!await r.ReadAsync(ct)) { reading = false; break; }
			string[] row = new string[cols];
			for(int i = 0; i < cols; i++)
			{
				row[i] = _Format(r.GetValue(i));
				width[i] = Math.Max(width[i], row[i].Length);
			}
			buffer.Add(row);
		}

		string Row(IEnumerable<string> cells) => string.Join(" | ", cells.Select((m, i) => m.PadRight(width[i])));
		_Line(Row(Enumerable.Range(0, cols).Select(m => _Format(r.GetName(m)))));
		_Line(string.Join("-+-", width.Select(m => new string('-', m))));
		foreach(string[] i in buffer) { _Line(Row(i)); n++; }

		while(reading && await r.ReadAsync(ct))
		{
			string[] row = new string[cols];
			for(int i = 0; i < cols; i++)
			{
				string v = _Format(r.GetValue(i));
				row[i] = ((v.Length > width[i]) ? (v[..Math.Max(0, width[i] - 1)] + "…") : v);
			}
			_Line(Row(row));
			n++;
		}
		_Line("(" + n + " row" + ((n == 1) ? "" : "s") + ")");
		_Line();
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public methods                                                                                                   //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Runs the shell.</summary>
	/// <param name="connectionString">Connection string.</param>
	/// <param name="input">Input.</param>
	/// <param name="output">Output.</param>
	/// <returns>Returns the exit code.</returns>
	public async Task<int> RunAsync(string connectionString, TextReader input, TextWriter output)
	{
		_Out = output;
		_Line("Robbiblubber.Data.MongoDb sample shell. Type .help for help.");
		if(!await _ConnectAsync(connectionString)) { return 1; }

		Console.CancelKeyPress += (s, e) =>
		{
			if(_Running != null)
			{
				e.Cancel = true;
				_Running.Cancel();
			}
		};

		StringBuilder text = new();
		while(true)
		{
			_Out.Write((text.Length == 0) ? (_Connection!.Database + ((_Connection.Transaction != null) ? "*" : "") + "> ") : "... ");
			string? line = await input.ReadLineAsync();
			if(line == null) { break; }

			if((text.Length == 0) && line.TrimStart().StartsWith('.'))
			{
				if(!await _MetaAsync(line.Trim())) { break; }
				continue;
			}

			text.AppendLine(line);
			string t = text.ToString();
			if(string.IsNullOrWhiteSpace(t)) { text.Clear(); continue; }
			if((line.Length > 0) && (!_IsComplete(t))) { continue; }

			text.Clear();
			await _ExecuteAsync(t.TrimEnd());
		}

		if(_Connection != null) { await _Connection.DisposeAsync(); }
		return 0;
	}
}
