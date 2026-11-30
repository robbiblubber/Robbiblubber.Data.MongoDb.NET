namespace Robbiblubber.Data.MongoDb.UnitTests;

using System.Data;
using System.Data.Common;

using MongoDB.Bson;

using Robbiblubber.Data.MongoDb.Shell;



/// <summary>This class tests connections, data sources, the factory, transactions and extensions.</summary>
[TestFixture]
[NonParallelizable]
public class ConnectionTests: _ServerTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: connections                                                                                        //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests opening and closing, state and server information.</summary>
	[Test]
	public async Task OpenCloseAsync()
	{
		await using MongoDbConnection c = new(ConnectionString);
		List<ConnectionState> states = new();
		c.StateChange += (s, e) => states.Add(e.CurrentState);

		await c.OpenAsync();
		Assert.That(c.State, Is.EqualTo(ConnectionState.Open));
		Assert.That(c.ServerVersion, Does.Match(@"^\d+\.\d+"));
		Assert.That(c.SupportsTransactions, Is.True, "The test server must be a replica set.");
		await c.CloseAsync();
		Assert.That(states, Is.EqualTo(new[] { ConnectionState.Connecting, ConnectionState.Open, ConnectionState.Closed }));
		Assert.That(() => c.ServerVersion, Throws.InvalidOperationException);
	}


	/// <summary>Tests that connection errors surface on open.</summary>
	[Test]
	public async Task OpenErrorAsync()
	{
		using MongoDbConnection c = new("Host=127.0.0.1:1; Server Selection Timeout=1; Connect Timeout=1");
		MongoDbException ex = (await Assert.ThrowsAsync<MongoDbException>(async () => await c.OpenAsync()))!;
		Assert.That(ex.IsTimeout, Is.True);
		Assert.That(c.State, Is.EqualTo(ConnectionState.Closed));
	}


	/// <summary>Tests that connections with the same connection string share a client.</summary>
	[Test]
	public async Task SharedClientAsync()
	{
		await using MongoDbConnection a = await MongoDbConnection.OpenAsync(ConnectionString!);
		await using MongoDbConnection b = await MongoDbConnection.OpenAsync(ConnectionString!);
		Assert.That(a.Client, Is.SameAs(b.Client));
		Assert.That(a.Session, Is.Not.SameAs(b.Session));
	}


	/// <summary>Tests the data source and the factory.</summary>
	[Test]
	public async Task DataSourceAndFactoryAsync()
	{
		await using(MongoDbDataSource ds = new(ConnectionString!))
		{
			await using DbCommand cmd = ds.CreateCommand("db.getSiblingDB('" + DatabaseName + "').x.countDocuments()");
			Assert.That(await cmd.ExecuteScalarAsync(), Is.EqualTo(0L));
			Assert.That(cmd.Connection!.State, Is.EqualTo(ConnectionState.Closed), "The connection is closed with the reader.");
		}

		MongoDbFactory.Register();
		DbProviderFactory f = DbProviderFactories.GetFactory(MongoDbFactory.InvariantName);
		await using DbConnection c = f.CreateConnection()!;
		c.ConnectionString = ConnectionString;
		await c.OpenAsync();
		await using DbCommand k = c.CreateCommand();
		k.CommandText = "db.version()";
		Assert.That(await k.ExecuteScalarAsync(), Is.EqualTo(((MongoDbConnection) c).ServerVersion));
	}


	/// <summary>Tests the database of a connection.</summary>
	[Test]
	public async Task DatabaseAsync()
	{
		await using MongoDbConnection c = new(ConnectionString);
		Assert.That(c.Database, Is.EqualTo(new MongoDbConnectionStringBuilder(ConnectionString)._GetInitialDatabase()));
		await c.OpenAsync();
		c.ChangeDatabase("other");
		Assert.That(c.Database, Is.EqualTo("other"));
		Assert.That(() => c.ChangeDatabase("a.b"), Throws.ArgumentException);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: transactions                                                                                       //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests commit and rollback.</summary>
	[Test]
	public async Task TransactionsAsync()
	{
		await _ExecuteAsync("db.tx.drop(); db.createCollection('tx')");

		await using(MongoDbTransaction t = Connection.BeginTransaction())
		{
			await _ExecuteAsync("db.tx.insertOne({ _id: 1 })");
			await using(MongoDbConnection other = await MongoDbConnection.OpenAsync(ConnectionString!))
			{
				await using MongoDbCommand k = other.CreateCommand("db.getSiblingDB('" + DatabaseName + "').tx.countDocuments()");
				Assert.That(await k.ExecuteScalarAsync(), Is.EqualTo(0L), "Uncommitted data is not visible.");
			}
			await t.RollbackAsync();
		}
		Assert.That(await _QueryAsync("db.tx.find()"), Is.Empty);

		await using(MongoDbTransaction t = Connection.BeginTransaction(IsolationLevel.Snapshot))
		{
			await _ExecuteAsync("db.tx.insertOne({ _id: 2 })");
			await t.CommitAsync();
			Assert.That(() => t.Commit(), Throws.InvalidOperationException);
		}
		Assert.That(await _QueryAsync("db.tx.find()"), Has.Count.EqualTo(1));
		Assert.That(Connection.Transaction, Is.Null);
	}


	/// <summary>Tests that disposing a transaction rolls it back.</summary>
	[Test]
	public async Task TransactionDisposeAsync()
	{
		await _ExecuteAsync("db.tx2.drop(); db.createCollection('tx2')");
		using(Connection.BeginTransaction())
		{
			await _ExecuteAsync("db.tx2.insertOne({ _id: 1 })");
		}
		Assert.That(await _QueryAsync("db.tx2.find()"), Is.Empty);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: extensions                                                                                         //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests a method registered by discovery.</summary>
	[Test]
	public async Task CustomMethodAsync()
	{
		MongoDbMethods.Discover([typeof(_HelloMethod)]);
		Assert.That(MongoDbMethods.GetNames(typeof(MongoDbShellCollection)), Does.Contain("hello"));
		Assert.That((await _QueryAsync("db.people.hello('Alex')"))[0]["value"].AsString, Is.EqualTo("Hello Alex from people"));
	}


	/// <summary>Tests a language registered on a connection.</summary>
	[Test]
	public async Task CustomLanguageAsync()
	{
		await using MongoDbConnection c = await MongoDbConnection.OpenAsync(ConnectionString!);
		c.Languages.Add(new _UpperLanguage());

		await using MongoDbCommand cmd = c.CreateCommand("hello world");
		Assert.That(await cmd.ExecuteScalarAsync(), Is.EqualTo("HELLO WORLD"), "Auto mode falls back to the next language.");

		cmd.CommandText = "db.getName()";
		cmd.Language = "upper";
		Assert.That(await cmd.ExecuteScalarAsync(), Is.EqualTo("DB.GETNAME()"));

		cmd.Language = "sql";
		Assert.That(async () => await cmd.ExecuteScalarAsync(), Throws.InvalidOperationException);
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [class] _HelloMethod                                                                                             //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>This class implements a test method.</summary>
	[MongoDbMethod(typeof(MongoDbShellCollection), "hello")]
	public sealed class _HelloMethod: IMongoDbMethod
	{
		/// <inheritdoc/>
		public ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
		{
			call.CheckArguments(1, 1);
			return ValueTask.FromResult<object?>(new BsonString("Hello " + call.GetRequiredString(0) + " from " + call.GetTarget<MongoDbShellCollection>().Name));
		}
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// [class] _UpperLanguage                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>This class implements a test language that returns the command text in upper case.</summary>
	public sealed class _UpperLanguage: IMongoDbLanguage, IMongoDbScript
	{
		/// <summary>Command text.</summary>
		private string _Text = "";

		/// <inheritdoc/>
		public string Name
		{
			get { return "upper"; }
		}

		/// <inheritdoc/>
		public IMongoDbScript Parse(string commandText)
		{
			return new _UpperLanguage() { _Text = commandText };
		}

		/// <inheritdoc/>
		public async IAsyncEnumerable<MongoDbResult> ExecuteAsync(MongoDbExecutionContext context, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
		{
			await Task.Yield();
			yield return MongoDbResult.FromValue(new BsonString(_Text.ToUpperInvariant()));
		}
	}
}
