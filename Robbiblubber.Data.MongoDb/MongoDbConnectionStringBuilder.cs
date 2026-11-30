namespace Robbiblubber.Data.MongoDb;

using System.ComponentModel;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

using MongoDB.Driver;
using MongoDB.Driver.Core.Compression;
using MongoDB.Driver.Core.Configuration;



/// <summary>This class provides a connection string builder for MongoDB connections.</summary>
/// <remarks>A connection string is either a MongoDB URI (<c>mongodb://…</c> or <c>mongodb+srv://…</c>) or a list of
/// key/value pairs. The key <c>Uri</c> takes a URI that is combined with the other keys; explicit keys override the values
/// in the URI.</remarks>
public sealed class MongoDbConnectionStringBuilder: DbConnectionStringBuilder
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private constants                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Default database.</summary>
	private const string _DEFAULT_DATABASE = "test";

	/// <summary>Default schema sample size.</summary>
	private const int _DEFAULT_SAMPLE_SIZE = 100;



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static members                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Canonical keywords by synonym.</summary>
	private static readonly Dictionary<string, string> _Keywords = new(StringComparer.OrdinalIgnoreCase);



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// constructors                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Initializes the class.</summary>
	static MongoDbConnectionStringBuilder()
	{
		_AddKeyword("Uri", "Url", "Connection Uri");
		_AddKeyword("Host", "Server", "Address", "Data Source", "Hosts");
		_AddKeyword("Port");
		_AddKeyword("Database", "Initial Catalog", "Db");
		_AddKeyword("User", "User ID", "Uid", "Username", "User Name");
		_AddKeyword("Password", "Pwd");
		_AddKeyword("Auth Source", "AuthSource", "Authentication Source");
		_AddKeyword("Auth Mechanism", "AuthMechanism", "Authentication Mechanism");
		_AddKeyword("Replica Set", "ReplicaSet");
		_AddKeyword("Direct Connection", "DirectConnection");
		_AddKeyword("Use Srv", "Srv");
		_AddKeyword("Tls", "Ssl", "Encrypt");
		_AddKeyword("Tls Insecure", "TlsInsecure", "Trust Server Certificate", "TrustServerCertificate");
		_AddKeyword("Tls Certificate File", "TlsCertificateFile", "TlsCertificateKeyFile", "Certificate File");
		_AddKeyword("Tls Certificate Password", "TlsCertificatePassword", "TlsCertificateKeyFilePassword", "Certificate Password");
		_AddKeyword("Tls CA File", "TlsCAFile", "CA File");
		_AddKeyword("App Name", "AppName", "Application Name");
		_AddKeyword("Read Preference", "ReadPreference");
		_AddKeyword("Write Concern", "W", "WriteConcern");
		_AddKeyword("Retry Writes", "RetryWrites");
		_AddKeyword("Retry Reads", "RetryReads");
		_AddKeyword("Connect Timeout", "Connection Timeout", "ConnectTimeout", "Timeout");
		_AddKeyword("Server Selection Timeout", "ServerSelectionTimeout");
		_AddKeyword("Command Timeout", "Default Command Timeout");
		_AddKeyword("Max Pool Size", "MaxPoolSize");
		_AddKeyword("Min Pool Size", "MinPoolSize");
		_AddKeyword("Compressors");
		_AddKeyword("Result Shape", "ResultShape");
		_AddKeyword("Schema Sample Size", "SampleSize");
		_AddKeyword("Allow File Access", "AllowFileAccess");
	}


	/// <summary>Creates a new instance of this class.</summary>
	public MongoDbConnectionStringBuilder()
	{}


	/// <summary>Creates a new instance of this class.</summary>
	/// <param name="connectionString">Connection string or MongoDB URI.</param>
	public MongoDbConnectionStringBuilder(string? connectionString)
	{
		ConnectionString = (connectionString ?? "");
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Adds a keyword with its synonyms.</summary>
	/// <param name="keyword">Canonical keyword.</param>
	/// <param name="synonyms">Synonyms.</param>
	private static void _AddKeyword(string keyword, params string[] synonyms)
	{
		_Keywords[keyword] = keyword;
		foreach(string i in synonyms) { _Keywords[i] = keyword; }
	}


	/// <summary>Returns the canonical keyword for a keyword.</summary>
	/// <param name="keyword">Keyword.</param>
	/// <returns>Returns the canonical keyword.</returns>
	/// <exception cref="ArgumentException">The keyword is not supported.</exception>
	private static string _Canonical(string keyword)
	{
		ArgumentNullException.ThrowIfNull(keyword);
		if(_Keywords.TryGetValue(keyword.Trim(), out string? rval)) { return rval; }
		throw new ArgumentException("Keyword not supported: '" + keyword + "'.", nameof(keyword));
	}


	/// <summary>Returns if a string is a MongoDB URI.</summary>
	/// <param name="s">String.</param>
	/// <returns>Returns TRUE if the string is a URI, otherwise returns FALSE.</returns>
	private static bool _IsUri(string s)
	{
		s = s.TrimStart();
		return (s.StartsWith("mongodb://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("mongodb+srv://", StringComparison.OrdinalIgnoreCase));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private methods                                                                                                  //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets a string value.</summary>
	/// <param name="keyword">Canonical keyword.</param>
	/// <returns>Returns the value or an empty string.</returns>
	private string _GetString(string keyword)
	{
		return (base.TryGetValue(keyword, out object? v) ? (Convert.ToString(v, CultureInfo.InvariantCulture) ?? "") : "");
	}


	/// <summary>Gets a nullable Boolean value.</summary>
	/// <param name="keyword">Canonical keyword.</param>
	/// <returns>Returns the value or NULL if it is not set.</returns>
	private bool? _GetBool(string keyword)
	{
		string v = _GetString(keyword).Trim();
		if(v.Length == 0) { return null; }
		if(v.Equals("yes", StringComparison.OrdinalIgnoreCase) || (v == "1")) { return true; }
		if(v.Equals("no", StringComparison.OrdinalIgnoreCase) || (v == "0")) { return false; }
		if(bool.TryParse(v, out bool rval)) { return rval; }
		throw new ArgumentException("Invalid value for '" + keyword + "': '" + v + "'.");
	}


	/// <summary>Gets a nullable integer value.</summary>
	/// <param name="keyword">Canonical keyword.</param>
	/// <returns>Returns the value or NULL if it is not set.</returns>
	private int? _GetInt(string keyword)
	{
		string v = _GetString(keyword).Trim();
		if(v.Length == 0) { return null; }
		if(int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rval) && (rval >= 0)) { return rval; }
		throw new ArgumentException("Invalid value for '" + keyword + "': '" + v + "'.");
	}


	/// <summary>Sets a value; NULL or an empty string removes the key.</summary>
	/// <param name="keyword">Canonical keyword.</param>
	/// <param name="value">Value.</param>
	private void _Set(string keyword, object? value)
	{
		if((value == null) || ((value is string s) && (s.Length == 0))) { base.Remove(keyword); }
		else if(value is bool b) { base[keyword] = (b ? "true" : "false"); }
		else { base[keyword] = Convert.ToString(value, CultureInfo.InvariantCulture); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// internal methods                                                                                                 //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates the MongoDB URL builder for this connection string.</summary>
	/// <returns>Returns the URL builder.</returns>
	/// <exception cref="ArgumentException">The connection string is invalid.</exception>
	internal MongoUrlBuilder _ToUrlBuilder()
	{
		MongoUrlBuilder rval;
		try
		{
			rval = ((Uri.Length > 0) ? new MongoUrlBuilder(Uri) : new MongoUrlBuilder());
		}
		catch(Exception ex) { throw new ArgumentException("Invalid MongoDB URI: " + ex.Message, ex); }

		if(Host.Length > 0)
		{
			int dport = (Port ?? 27017);
			List<MongoServerAddress> servers = new();
			foreach(string i in Host.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
			{
				int k = i.LastIndexOf(':');
				if((k > 0) && (!i.EndsWith(']')))
				{
					if(!int.TryParse(i[(k + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int p))
					{
						throw new ArgumentException("Invalid host: '" + i + "'.");
					}
					servers.Add(new(i[..k], p));
				}
				else { servers.Add(new(i, dport)); }
			}
			rval.Servers = servers;
		}
		else if(Port.HasValue) { rval.Servers = rval.Servers.Select(m => new MongoServerAddress(m.Host, Port.Value)).ToList(); }

		if(UseSrv.HasValue) { rval.Scheme = (UseSrv.Value ? ConnectionStringScheme.MongoDBPlusSrv : ConnectionStringScheme.MongoDB); }
		if(Database.Length > 0) { rval.DatabaseName = Database; }
		if(User.Length > 0) { rval.Username = User; }
		if(base.ContainsKey("Password")) { rval.Password = Password; }
		if(AuthSource.Length > 0) { rval.AuthenticationSource = AuthSource; }
		if(AuthMechanism.Length > 0) { rval.AuthenticationMechanism = AuthMechanism; }
		if(ReplicaSet.Length > 0) { rval.ReplicaSetName = ReplicaSet; }
		if(DirectConnection.HasValue) { rval.DirectConnection = DirectConnection.Value; }
		if(Tls.HasValue) { rval.UseTls = Tls.Value; }
		if(TlsInsecure.HasValue) { rval.AllowInsecureTls = TlsInsecure.Value; }
		if(AppName.Length > 0) { rval.ApplicationName = AppName; }
		if(ReadPreference.Length > 0)
		{
			if(!Enum.TryParse(ReadPreference, true, out ReadPreferenceMode mode))
			{
				throw new ArgumentException("Invalid read preference: '" + ReadPreference + "'.");
			}
			rval.ReadPreference = new(mode);
		}
		if(WriteConcern.Length > 0)
		{
			try
			{
				rval.W = MongoDB.Driver.WriteConcern.WValue.Parse(WriteConcern);
			}
			catch(Exception ex) { throw new ArgumentException("Invalid write concern: '" + WriteConcern + "'.", ex); }
		}
		if(RetryWrites.HasValue) { rval.RetryWrites = RetryWrites.Value; }
		if(RetryReads.HasValue) { rval.RetryReads = RetryReads.Value; }
		if(ConnectTimeout.HasValue) { rval.ConnectTimeout = TimeSpan.FromSeconds(ConnectTimeout.Value); }
		if(ServerSelectionTimeout.HasValue) { rval.ServerSelectionTimeout = TimeSpan.FromSeconds(ServerSelectionTimeout.Value); }
		if(MaxPoolSize.HasValue) { rval.MaxConnectionPoolSize = MaxPoolSize.Value; }
		if(MinPoolSize.HasValue) { rval.MinConnectionPoolSize = MinPoolSize.Value; }
		if(Compressors.Length > 0)
		{
			List<CompressorConfiguration> l = new();
			foreach(string i in Compressors.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
			{
				if(!Enum.TryParse(i, true, out CompressorType t)) { throw new ArgumentException("Invalid compressor: '" + i + "'."); }
				l.Add(new(t));
			}
			rval.Compressors = l;
		}

		return rval;
	}


	/// <summary>Creates the client settings for this connection string.</summary>
	/// <returns>Returns the client settings.</returns>
	/// <exception cref="ArgumentException">The connection string is invalid.</exception>
	internal MongoClientSettings _ToClientSettings()
	{
		MongoClientSettings rval;
		try
		{
			rval = MongoClientSettings.FromUrl(_ToUrlBuilder().ToMongoUrl());
		}
		catch(ArgumentException) { throw; }
		catch(Exception ex) { throw new ArgumentException("Invalid connection string: " + ex.Message, ex); }

		if((TlsCertificateFile.Length == 0) && (TlsCAFile.Length == 0)) { return rval; }

		SslSettings ssl = (rval.SslSettings?.Clone() ?? new SslSettings());
		if(TlsCertificateFile.Length > 0) { ssl.ClientCertificates = [_LoadCertificate(TlsCertificateFile, TlsCertificatePassword)]; }
		if(TlsCAFile.Length > 0)
		{
			X509Certificate2Collection authorities = new();
			try
			{
				authorities.ImportFromPemFile(TlsCAFile);
			}
			catch(Exception ex) { throw new ArgumentException("The CA file '" + TlsCAFile + "' could not be read: " + ex.Message, ex); }
			if(authorities.Count == 0) { throw new ArgumentException("The CA file '" + TlsCAFile + "' contains no certificates."); }

			bool insecure = (TlsInsecure ?? false);
			ssl.ServerCertificateValidationCallback = (sender, certificate, chain, errors) => _Validate(certificate, errors, authorities, insecure);
		}
		rval.SslSettings = ssl;
		rval.UseTls = true;
		return rval;
	}


	/// <summary>Loads a client certificate with its private key.</summary>
	/// <param name="file">File: PKCS #12 (<c>.pfx</c>, <c>.p12</c>) or PEM with the certificate and the key.</param>
	/// <param name="password">Password of the file or the key, empty if there is none.</param>
	/// <returns>Returns the certificate.</returns>
	/// <exception cref="ArgumentException">The file cannot be read.</exception>
	private static X509Certificate2 _LoadCertificate(string file, string password)
	{
		try
		{
			string ext = Path.GetExtension(file).ToLowerInvariant();
			if((ext == ".pfx") || (ext == ".p12"))
			{
#if NET9_0_OR_GREATER
				return X509CertificateLoader.LoadPkcs12FromFile(file, ((password.Length == 0) ? null : password));
#else
				return new X509Certificate2(file, ((password.Length == 0) ? null : password));
#endif
			}

			using X509Certificate2 pem = ((password.Length == 0) ? X509Certificate2.CreateFromPemFile(file) : X509Certificate2.CreateFromEncryptedPemFile(file, password));
			if(!pem.HasPrivateKey) { throw new ArgumentException("The file contains no private key."); }

			// keys read from PEM are ephemeral; TLS on Windows needs a key that can be stored
#if NET9_0_OR_GREATER
			return X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pkcs12), null);
#else
			return new X509Certificate2(pem.Export(X509ContentType.Pkcs12));
#endif
		}
		catch(Exception ex) { throw new ArgumentException("The certificate file '" + file + "' could not be read: " + ex.Message, ex); }
	}


	/// <summary>Validates the certificate of a server against the authorities of the CA file.</summary>
	/// <param name="certificate">Certificate.</param>
	/// <param name="errors">Errors that the system has found.</param>
	/// <param name="authorities">Authorities.</param>
	/// <param name="insecure">Determines if invalid certificates and host names are accepted.</param>
	/// <returns>Returns TRUE if the certificate is valid.</returns>
	private static bool _Validate(X509Certificate? certificate, SslPolicyErrors errors, X509Certificate2Collection authorities, bool insecure)
	{
		if(insecure || (errors == SslPolicyErrors.None)) { return true; }
		if((certificate == null) || ((errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != SslPolicyErrors.None)) { return false; }

		using X509Chain chain = new();
		chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
		chain.ChainPolicy.CustomTrustStore.AddRange(authorities);
		chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
#if NET9_0_OR_GREATER
		using X509Certificate2 c = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
#else
		using X509Certificate2 c = new(certificate);
#endif
		return chain.Build(c);
	}


	/// <summary>Gets the initial database of the connection.</summary>
	/// <returns>Returns the database name.</returns>
	internal string _GetInitialDatabase()
	{
		string? rval = _ToUrlBuilder().DatabaseName;
		return (string.IsNullOrEmpty(rval) ? _DEFAULT_DATABASE : rval);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// public properties                                                                                                //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Gets or sets a MongoDB URI that is combined with the other settings.</summary>
	[Category("Source"), DisplayName("Uri"), Description("MongoDB URI (mongodb:// or mongodb+srv://); other settings override its values.")]
	[RefreshProperties(RefreshProperties.All)]
	public string Uri
	{
		get { return _GetString("Uri"); }
		set
		{
			if((!string.IsNullOrEmpty(value)) && (!_IsUri(value))) { throw new ArgumentException("Invalid MongoDB URI: '" + value + "'."); }
			_Set("Uri", value);
		}
	}


	/// <summary>Gets or sets the host or a comma-separated list of hosts, optionally with ports (<c>host:port</c>).</summary>
	[Category("Source"), DisplayName("Host"), Description("Host or comma-separated list of hosts, optionally with port (host:port).")]
	public string Host
	{
		get { return _GetString("Host"); }
		set { _Set("Host", value); }
	}


	/// <summary>Gets or sets the default port for hosts without a port.</summary>
	[Category("Source"), DisplayName("Port"), Description("Default port for hosts without a port (27017).")]
	public int? Port
	{
		get { return _GetInt("Port"); }
		set { _Set("Port", value); }
	}


	/// <summary>Gets or sets the initial database.</summary>
	[Category("Source"), DisplayName("Database"), Description("Initial database (test if not set).")]
	public string Database
	{
		get { return _GetString("Database"); }
		set { _Set("Database", value); }
	}


	/// <summary>Gets or sets if the host name is resolved by a DNS SRV lookup (mongodb+srv).</summary>
	[Category("Source"), DisplayName("Use Srv"), Description("Resolve the host by DNS SRV lookup (mongodb+srv).")]
	public bool? UseSrv
	{
		get { return _GetBool("Use Srv"); }
		set { _Set("Use Srv", value); }
	}


	/// <summary>Gets or sets the replica set name.</summary>
	[Category("Source"), DisplayName("Replica Set"), Description("Replica set name.")]
	public string ReplicaSet
	{
		get { return _GetString("Replica Set"); }
		set { _Set("Replica Set", value); }
	}


	/// <summary>Gets or sets if the client connects directly to the host without discovering the deployment.</summary>
	[Category("Source"), DisplayName("Direct Connection"), Description("Connect directly to the host without discovery.")]
	public bool? DirectConnection
	{
		get { return _GetBool("Direct Connection"); }
		set { _Set("Direct Connection", value); }
	}


	/// <summary>Gets or sets the user name.</summary>
	[Category("Security"), DisplayName("User"), Description("User name.")]
	public string User
	{
		get { return _GetString("User"); }
		set { _Set("User", value); }
	}


	/// <summary>Gets or sets the password.</summary>
	[Category("Security"), DisplayName("Password"), Description("Password."), PasswordPropertyText(true)]
	public string Password
	{
		get { return _GetString("Password"); }
		set { _Set("Password", value); }
	}


	/// <summary>Gets or sets the authentication database.</summary>
	[Category("Security"), DisplayName("Auth Source"), Description("Authentication database (admin by default).")]
	public string AuthSource
	{
		get { return _GetString("Auth Source"); }
		set { _Set("Auth Source", value); }
	}


	/// <summary>Gets or sets the authentication mechanism.</summary>
	[Category("Security"), DisplayName("Auth Mechanism"), Description("Authentication mechanism (SCRAM-SHA-256, SCRAM-SHA-1, MONGODB-X509, PLAIN, GSSAPI, MONGODB-AWS, MONGODB-OIDC).")]
	public string AuthMechanism
	{
		get { return _GetString("Auth Mechanism"); }
		set { _Set("Auth Mechanism", value); }
	}


	/// <summary>Gets or sets if TLS is used.</summary>
	[Category("Security"), DisplayName("Tls"), Description("Use TLS.")]
	public bool? Tls
	{
		get { return _GetBool("Tls"); }
		set { _Set("Tls", value); }
	}


	/// <summary>Gets or sets if invalid server certificates and host names are accepted.</summary>
	[Category("Security"), DisplayName("Tls Insecure"), Description("Accept invalid server certificates and host names.")]
	public bool? TlsInsecure
	{
		get { return _GetBool("Tls Insecure"); }
		set { _Set("Tls Insecure", value); }
	}


	/// <summary>Gets or sets the client certificate with its private key: a PKCS #12 file (<c>.pfx</c>, <c>.p12</c>) or a PEM
	/// file with the certificate and the key, as for <c>tlsCertificateKeyFile</c> of mongosh. Needed for X.509 authentication
	/// (<c>MONGODB-X509</c>).</summary>
	[Category("Security"), DisplayName("Tls Certificate File"), Description("Client certificate with private key (.pfx, .p12 or .pem).")]
	public string TlsCertificateFile
	{
		get { return _GetString("Tls Certificate File"); }
		set { _Set("Tls Certificate File", value); }
	}


	/// <summary>Gets or sets the password of the client certificate file or of its key.</summary>
	[Category("Security"), DisplayName("Tls Certificate Password"), Description("Password of the client certificate file.")]
	[PasswordPropertyText(true)]
	public string TlsCertificatePassword
	{
		get { return _GetString("Tls Certificate Password"); }
		set { _Set("Tls Certificate Password", value); }
	}


	/// <summary>Gets or sets a PEM file with the certificates of the authorities that the certificate of the server is checked
	/// against, in addition to the trusted authorities of the system, as for <c>tlsCAFile</c> of mongosh.</summary>
	[Category("Security"), DisplayName("Tls CA File"), Description("PEM file with the authorities that the server certificate is checked against.")]
	public string TlsCAFile
	{
		get { return _GetString("Tls CA File"); }
		set { _Set("Tls CA File", value); }
	}


	/// <summary>Gets or sets the application name reported to the server.</summary>
	[Category("Advanced"), DisplayName("App Name"), Description("Application name reported to the server.")]
	public string AppName
	{
		get { return _GetString("App Name"); }
		set { _Set("App Name", value); }
	}


	/// <summary>Gets or sets the read preference (Primary, PrimaryPreferred, Secondary, SecondaryPreferred, Nearest).</summary>
	[Category("Advanced"), DisplayName("Read Preference"), Description("Read preference (Primary, PrimaryPreferred, Secondary, SecondaryPreferred, Nearest).")]
	public string ReadPreference
	{
		get { return _GetString("Read Preference"); }
		set { _Set("Read Preference", value); }
	}


	/// <summary>Gets or sets the write concern (<c>majority</c> or a number).</summary>
	[Category("Advanced"), DisplayName("Write Concern"), Description("Write concern (majority or a number of nodes).")]
	public string WriteConcern
	{
		get { return _GetString("Write Concern"); }
		set { _Set("Write Concern", value); }
	}


	/// <summary>Gets or sets if writes are retried once on network errors.</summary>
	[Category("Advanced"), DisplayName("Retry Writes"), Description("Retry writes once on network errors.")]
	public bool? RetryWrites
	{
		get { return _GetBool("Retry Writes"); }
		set { _Set("Retry Writes", value); }
	}


	/// <summary>Gets or sets if reads are retried once on network errors.</summary>
	[Category("Advanced"), DisplayName("Retry Reads"), Description("Retry reads once on network errors.")]
	public bool? RetryReads
	{
		get { return _GetBool("Retry Reads"); }
		set { _Set("Retry Reads", value); }
	}


	/// <summary>Gets or sets the connect timeout in seconds.</summary>
	[Category("Advanced"), DisplayName("Connect Timeout"), Description("Connect timeout in seconds.")]
	public int? ConnectTimeout
	{
		get { return _GetInt("Connect Timeout"); }
		set { _Set("Connect Timeout", value); }
	}


	/// <summary>Gets or sets the server selection timeout in seconds.</summary>
	[Category("Advanced"), DisplayName("Server Selection Timeout"), Description("Server selection timeout in seconds (30 by default).")]
	public int? ServerSelectionTimeout
	{
		get { return _GetInt("Server Selection Timeout"); }
		set { _Set("Server Selection Timeout", value); }
	}


	/// <summary>Gets or sets the default command timeout in seconds (0 means no timeout).</summary>
	[Category("Advanced"), DisplayName("Command Timeout"), Description("Default command timeout in seconds (0 = none).")]
	public int CommandTimeout
	{
		get { return (_GetInt("Command Timeout") ?? 0); }
		set
		{
			ArgumentOutOfRangeException.ThrowIfNegative(value);
			_Set("Command Timeout", ((value == 0) ? null : value));
		}
	}


	/// <summary>Gets or sets the maximum connection pool size.</summary>
	[Category("Pooling"), DisplayName("Max Pool Size"), Description("Maximum connection pool size (100 by default).")]
	public int? MaxPoolSize
	{
		get { return _GetInt("Max Pool Size"); }
		set { _Set("Max Pool Size", value); }
	}


	/// <summary>Gets or sets the minimum connection pool size.</summary>
	[Category("Pooling"), DisplayName("Min Pool Size"), Description("Minimum connection pool size.")]
	public int? MinPoolSize
	{
		get { return _GetInt("Min Pool Size"); }
		set { _Set("Min Pool Size", value); }
	}


	/// <summary>Gets or sets a comma-separated list of compressors (zstd, snappy, zlib).</summary>
	[Category("Advanced"), DisplayName("Compressors"), Description("Comma-separated list of compressors (zstd, snappy, zlib).")]
	public string Compressors
	{
		get { return _GetString("Compressors"); }
		set { _Set("Compressors", value); }
	}


	/// <summary>Gets or sets the default result shape of data readers.</summary>
	[Category("Results"), DisplayName("Result Shape"), Description("Default result shape (Columns or Document).")]
	public MongoDbResultShape ResultShape
	{
		get
		{
			string v = _GetString("Result Shape").Trim();
			if(v.Length == 0) { return MongoDbResultShape.COLUMNS; }
			if(Enum.TryParse(v, true, out MongoDbResultShape rval) && Enum.IsDefined(rval)) { return rval; }
			throw new ArgumentException("Invalid result shape: '" + v + "'.");
		}
		set
		{
			if(!Enum.IsDefined(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
			_Set("Result Shape", ((value == MongoDbResultShape.COLUMNS) ? null : value.ToString()));
		}
	}


	/// <summary>Gets or sets the number of documents used to determine the columns of a result.</summary>
	[Category("Results"), DisplayName("Schema Sample Size"), Description("Number of documents used to determine the columns of a result (100).")]
	public int SchemaSampleSize
	{
		get { return (_GetInt("Schema Sample Size") ?? _DEFAULT_SAMPLE_SIZE); }
		set
		{
			ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
			_Set("Schema Sample Size", ((value == _DEFAULT_SAMPLE_SIZE) ? null : value));
		}
	}



	/// <summary>Gets or sets if shell commands may read and write files on this computer (GridFS <c>putFile</c>/<c>getFile</c>,
	/// import, export, dump and restore). The library classes (<see cref="MongoDbGridFS"/>, <see cref="MongoDbExport"/>,
	/// <see cref="MongoDbImport"/>) work with streams and do not need this setting.</summary>
	[Category("Security"), DisplayName("Allow File Access"), Description("Allow shell commands to read and write local files (false).")]
	public bool AllowFileAccess
	{
		get { return (_GetBool("Allow File Access") ?? false); }
		set { _Set("Allow File Access", (value ? true : null)); }
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [override] DbConnectionStringBuilder                                                                             //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <inheritdoc/>
	[AllowNull]
	public override object this[string keyword]
	{
		get
		{
			string k = _Canonical(keyword);
			return (base.TryGetValue(k, out object? rval) ? rval : "");
		}
		set
		{
			string k = _Canonical(keyword);
			if((k == "Uri") && (value is string s) && (s.Length > 0) && (!_IsUri(s)))
			{
				throw new ArgumentException("Invalid MongoDB URI: '" + s + "'.");
			}
			_Set(k, value);
		}
	}


	/// <inheritdoc/>
	[AllowNull]
	public new string ConnectionString
	{
		get { return base.ConnectionString; }
		set
		{
			value ??= "";
			if(_IsUri(value))
			{
				base.Clear();
				_Set("Uri", value.Trim());
				return;
			}

			base.ConnectionString = value;
			foreach(string i in base.Keys.Cast<string>().ToList())
			{
				string k = _Canonical(i);
				if(k != i)
				{
					object v = base[i];
					base.Remove(i);
					base[k] = v;
				}
			}
			string uri = _GetString("Uri");
			if((uri.Length > 0) && (!_IsUri(uri))) { throw new ArgumentException("Invalid MongoDB URI: '" + uri + "'."); }
		}
	}


	/// <inheritdoc/>
	public override bool ContainsKey(string keyword)
	{
		return (_Keywords.TryGetValue(keyword, out string? k) && base.ContainsKey(k));
	}


	/// <inheritdoc/>
	public override bool Remove(string keyword)
	{
		return (_Keywords.TryGetValue(keyword, out string? k) && base.Remove(k));
	}


	/// <inheritdoc/>
	public override bool TryGetValue(string keyword, [NotNullWhen(true)] out object? value)
	{
		if(_Keywords.TryGetValue(keyword, out string? k)) { return base.TryGetValue(k, out value); }
		value = null;
		return false;
	}


	/// <inheritdoc/>
	public override bool ShouldSerialize(string keyword)
	{
		return ContainsKey(keyword);
	}
}
