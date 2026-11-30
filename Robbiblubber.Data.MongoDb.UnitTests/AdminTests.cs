namespace Robbiblubber.Data.MongoDb.UnitTests;

using MongoDB.Bson;



/// <summary>This class tests users, roles, server commands, the profiler, logs and the replica set helpers.</summary>
[TestFixture]
[NonParallelizable]
public class AdminTests: _ServerTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// setup methods                                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Removes the test collection.</summary>
	/// <returns>Returns a task.</returns>
	[SetUp]
	public async Task DropItemsAsync()
	{
		await _ExecuteAsync("db.items.drop()");
	}


	/// <summary>Removes users and roles of the test database; dropping a database keeps them.</summary>
	/// <returns>Returns a task.</returns>
	[TearDown]
	public async Task DropUsersAsync()
	{
		Connection.ChangeDatabase(DatabaseName);
		await _ExecuteAsync("db.dropAllUsers()");
		await _ExecuteAsync("db.dropAllRoles()");
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: users                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests creating, reading, changing and dropping users.</summary>
	[Test]
	public async Task UsersAsync()
	{
		List<BsonDocument> r = await _QueryAsync("db.createUser({ user: 'ann', pwd: 'secret', roles: ['read'], customData: { team: 'a' } })");
		Assert.That(r[0]["ok"].ToInt32(), Is.EqualTo(1));
		Assert.That(r[0].Contains("$clusterTime"), Is.False);

		BsonDocument u = (await _QueryAsync("db.getUser('ann')"))[0];
		Assert.That(u["user"].AsString, Is.EqualTo("ann"));
		Assert.That(u["db"].AsString, Is.EqualTo(DatabaseName));
		Assert.That(u["customData"]["team"].AsString, Is.EqualTo("a"));
		Assert.That(u["roles"].AsBsonArray.Select(m => m["role"].AsString), Is.EqualTo(new[] { "read" }));

		await _ExecuteAsync("db.grantRolesToUser('ann', ['readWrite', { role: 'read', db: 'admin' }], { w: 1 })");
		u = (await _QueryAsync("db.getUser('ann')"))[0];
		Assert.That(u["roles"].AsBsonArray.Select(m => m["role"].AsString + "@" + m["db"].AsString),
					Is.EquivalentTo(new[] { "read@" + DatabaseName, "readWrite@" + DatabaseName, "read@admin" }));

		await _ExecuteAsync("db.revokeRolesFromUser('ann', [{ role: 'read', db: 'admin' }, 'read'])");
		await _ExecuteAsync("db.updateUser('ann', { customData: { team: 'b' } })");
		await _ExecuteAsync("db.changeUserPassword('ann', 'other')");
		u = (await _QueryAsync("db.getUser('ann', { showCredentials: true })"))[0];
		Assert.That(u["roles"].AsBsonArray.Select(m => m["role"].AsString), Is.EqualTo(new[] { "readWrite" }));
		Assert.That(u["customData"]["team"].AsString, Is.EqualTo("b"));
		Assert.That(u.Contains("credentials"), Is.True);

		await _ExecuteAsync("db.createUser({ user: 'bob', pwd: 'x', roles: [] })");
		r = await _QueryAsync("db.getUsers()");
		Assert.That(r[0]["users"].AsBsonArray.Select(m => m["user"].AsString), Is.EquivalentTo(new[] { "ann", "bob" }));
		r = await _QueryAsync("db.getUsers({ filter: { user: 'bob' } }).users");
		Assert.That(r.Select(m => m["user"].AsString), Is.EqualTo(new[] { "bob" }));

		await _ExecuteAsync("db.dropUser('bob')");
		r = await _QueryAsync("db.getUser('bob')");
		Assert.That(r[0]["value"].IsBsonNull, Is.True);

		r = await _QueryAsync("db.dropAllUsers()");
		Assert.That(r[0]["n"].ToInt32(), Is.EqualTo(1));
	}


	/// <summary>Tests errors of the user methods.</summary>
	[Test]
	public async Task UserErrorsAsync()
	{
		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.createUser({ pwd: 'x' })"));
		Assert.That(ex!.Message, Does.Contain("needs a 'user' name"));

		ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.createUser({ user: 'x', pwd: 'x', role: [] })"));
		Assert.That(ex!.Message, Does.Contain("Unknown user field 'role'"));

		ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.grantRolesToUser('x', 'read')"));
		Assert.That(ex!.Message, Does.Contain("roles must be an array"));

		ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.dropUser('x', { w: 1, x: 2 })"));
		Assert.That(ex!.Message, Does.Contain("Unknown write concern option 'x'"));

		ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.dropUser('nobody')"));
		Assert.That(ex!.ServerCode, Is.EqualTo(11));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: roles                                                                                              //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests creating, reading, changing and dropping roles.</summary>
	[Test]
	public async Task RolesAsync()
	{
		await _ExecuteAsync("db.createRole({ role: 'reader', privileges: [{ resource: { db: '" + DatabaseName + "', collection: '' }, actions: ['find'] }] })");
		await _ExecuteAsync("db.createRole({ role: 'writer', privileges: [], roles: ['reader'] })");

		BsonDocument role = (await _QueryAsync("db.getRole('writer', { showPrivileges: true })"))[0];
		Assert.That(role["roles"].AsBsonArray.Select(m => m["role"].AsString), Is.EqualTo(new[] { "reader" }));
		Assert.That(role["inheritedPrivileges"].AsBsonArray.SelectMany(m => m["actions"].AsBsonArray).Select(m => m.AsString), Is.EqualTo(new[] { "find" }));

		await _ExecuteAsync("db.grantPrivilegesToRole('writer', [{ resource: { db: '" + DatabaseName + "', collection: 'items' }, actions: ['insert', 'update'] }])");
		await _ExecuteAsync("db.revokePrivilegesFromRole('writer', [{ resource: { db: '" + DatabaseName + "', collection: 'items' }, actions: ['update'] }])");
		await _ExecuteAsync("db.grantRolesToRole('writer', ['read'])");
		await _ExecuteAsync("db.revokeRolesFromRole('writer', ['reader'])");
		role = (await _QueryAsync("db.getRole('writer', { showPrivileges: true })"))[0];
		Assert.That(role["roles"].AsBsonArray.Select(m => m["role"].AsString), Is.EqualTo(new[] { "read" }));
		Assert.That(role["privileges"].AsBsonArray.Single()["actions"].AsBsonArray.Select(m => m.AsString), Is.EqualTo(new[] { "insert" }));

		await _ExecuteAsync("db.updateRole('writer', { privileges: [], roles: [] })");
		role = (await _QueryAsync("db.getRole('writer')"))[0];
		Assert.That(role["roles"].AsBsonArray.Count, Is.EqualTo(0));

		List<BsonDocument> r = await _QueryAsync("db.getRoles().roles");
		Assert.That(r.Select(m => m["role"].AsString), Is.EquivalentTo(new[] { "reader", "writer" }));
		r = await _QueryAsync("db.getRoles({ showBuiltinRoles: true }).roles");
		Assert.That(r.Select(m => m["role"].AsString), Does.Contain("dbOwner"));

		await _ExecuteAsync("db.createUser({ user: 'carl', pwd: 'x', roles: ['writer'] })");
		BsonDocument u = (await _QueryAsync("db.getUser('carl')"))[0];
		Assert.That(u["roles"][0]["role"].AsString, Is.EqualTo("writer"));

		await _ExecuteAsync("db.dropRole('reader')");
		Assert.That((await _QueryAsync("db.getRole('reader')"))[0]["value"].IsBsonNull, Is.True);
		r = await _QueryAsync("db.dropAllRoles({ w: 'majority' })");
		Assert.That(r[0]["n"].ToInt32(), Is.EqualTo(1));
	}


	/// <summary>Tests errors of the role methods.</summary>
	[Test]
	public async Task RoleErrorsAsync()
	{
		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.createRole({ privileges: [] })"));
		Assert.That(ex!.Message, Does.Contain("needs a 'role' name"));

		ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.grantPrivilegesToRole('x', ['find'])"));
		Assert.That(ex!.Message, Does.Contain("privileges must contain { resource, actions } documents"));

		ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.getRole('x', { showUsers: true })"));
		Assert.That(ex!.Message, Does.Contain("Unknown option 'showUsers'"));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: server commands                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests the server information commands.</summary>
	[Test]
	public async Task ServerCommandsAsync()
	{
		BsonDocument s = (await _QueryAsync("db.serverStatus({ repl: 0, metrics: 0 })"))[0];
		Assert.That(s["ok"].ToInt32(), Is.EqualTo(1));
		Assert.That(s.Contains("uptime"), Is.True);
		Assert.That(s.Contains("metrics"), Is.False);
		Assert.That(s.Contains("$clusterTime"), Is.False);

		Assert.That((await _QueryAsync("db.hello()"))[0]["isWritablePrimary"].AsBoolean, Is.True);
		Assert.That((await _QueryAsync("db.isMaster()"))[0]["ismaster"].AsBoolean, Is.True);
		Assert.That((await _QueryAsync("db.hostInfo()"))[0].Contains("system"), Is.True);
		Assert.That((await _QueryAsync("db.serverBuildInfo()"))[0]["version"].AsString, Does.StartWith("8."));
		Assert.That((await _QueryAsync("db.serverCmdLineOpts()"))[0].Contains("argv"), Is.True);

		await _ExecuteAsync("db.items.insertMany([{ _id: 1 }, { _id: 2 }])");
		BsonDocument st = (await _QueryAsync("db.stats()"))[0];
		Assert.That(st["db"].AsString, Is.EqualTo(DatabaseName));
		Assert.That(st["objects"].ToInt32(), Is.GreaterThanOrEqualTo(2));
		Assert.That((await _QueryAsync("db.stats(1024)"))[0]["scaleFactor"].ToInt32(), Is.EqualTo(1024));
		Assert.That((await _QueryAsync("db.stats({ scale: 1048576 })"))[0]["scaleFactor"].ToInt32(), Is.EqualTo(1048576));

		List<BsonDocument> cmds = await _QueryAsync("db.listCommands()");
		BsonDocument find = cmds.Single(m => m["name"] == "find");
		Assert.That(find["adminOnly"].AsBoolean, Is.False);
		Assert.That(cmds.Select(m => m["name"].AsString), Is.Ordered.Using((IComparer<string>) StringComparer.Ordinal));
	}


	/// <summary>Tests reading and setting log levels.</summary>
	[Test]
	public async Task LogLevelsAsync()
	{
		BsonDocument c = (await _QueryAsync("db.getLogComponents()"))[0];
		Assert.That(c.Contains("verbosity"), Is.True);
		Assert.That(c["storage"]["journal"]["verbosity"].ToInt32(), Is.EqualTo(-1));

		try
		{
			await _ExecuteAsync("db.setLogLevel(2, 'storage.journal')");
			c = (await _QueryAsync("db.getLogComponents()"))[0];
			Assert.That(c["storage"]["journal"]["verbosity"].ToInt32(), Is.EqualTo(2));
		}
		finally
		{
			BsonDocument r = (await _QueryAsync("db.setLogLevel(-1, 'storage.journal')"))[0];
			Assert.That(r["was"]["storage"]["journal"]["verbosity"].ToInt32(), Is.EqualTo(2));
		}
	}


	/// <summary>Tests <c>show logs</c> and <c>show log</c>.</summary>
	[Test]
	public async Task ShowLogAsync()
	{
		List<BsonDocument> r = await _QueryAsync("show logs");
		Assert.That(r.Select(m => m["name"].AsString), Is.EquivalentTo(new[] { "global", "startupWarnings" }));

		r = await _QueryAsync("show log");
		Assert.That(r.Count, Is.GreaterThan(0));
		Assert.That(r[0]["t"].IsValidDateTime, Is.True);
		Assert.That(r[0].Contains("msg"), Is.True);

		Assert.That((await _QueryAsync("show log startupWarnings")).Count, Is.GreaterThanOrEqualTo(0));

		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("show log nothing"));
		Assert.That(ex!.Message, Does.Contain("nothing"));
	}


	/// <summary>Tests locking and unlocking the server.</summary>
	[Test]
	public async Task FsyncLockAsync()
	{
		BsonDocument r = (await _QueryAsync("db.fsyncLock()"))[0];
		try
		{
			Assert.That(r["lockCount"].ToInt32(), Is.EqualTo(1));
		}
		finally
		{
			r = (await _QueryAsync("db.fsyncUnlock()"))[0];
		}
		Assert.That(r["lockCount"].ToInt32(), Is.EqualTo(0));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: profiler                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests the profiler methods and <c>show profile</c>.</summary>
	[Test]
	public async Task ProfilerAsync()
	{
		try
		{
			Assert.That((await _QueryAsync("db.getProfilingLevel()"))[0]["value"].ToInt32(), Is.EqualTo(0));

			BsonDocument r = (await _QueryAsync("db.setProfilingLevel(2, 0)"))[0];
			Assert.That(r["was"].ToInt32(), Is.EqualTo(0));
			BsonDocument s = (await _QueryAsync("db.getProfilingStatus()"))[0];
			Assert.That(s["was"].ToInt32(), Is.EqualTo(2));
			Assert.That(s["slowms"].ToInt32(), Is.EqualTo(0));
			Assert.That(s.Contains("ok"), Is.False);

			await _ExecuteAsync("db.items.insertOne({ _id: 1 })");
			await _QueryAsync("db.items.find({ $where: 'sleep(20) || true' })");
			List<BsonDocument> p = await _QueryAsync("show profile");
			Assert.That(p.Count, Is.GreaterThan(0));
			Assert.That(p.Any(m => m["op"] == "query"), Is.True);

			await _ExecuteAsync("db.setProfilingLevel(1, { slowms: 250, sampleRate: 0.5 })");
			s = (await _QueryAsync("db.getProfilingStatus()"))[0];
			Assert.That(s["slowms"].ToInt32(), Is.EqualTo(250));
			Assert.That(s["sampleRate"].ToDouble(), Is.EqualTo(0.5));

			MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("db.setProfilingLevel(3)"));
			Assert.That(ex!.Message, Does.Contain("0, 1 or 2"));
		}
		finally
		{
			await _ExecuteAsync("db.setProfilingLevel(0, { slowms: 100, sampleRate: 1 })");
		}
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: replica set and sharding                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests the replica set helpers.</summary>
	[Test]
	public async Task ReplicaSetAsync()
	{
		BsonDocument hello = (await _QueryAsync("db.hello()"))[0];
		if(!hello.Contains("setName")) { Assert.Ignore("The test server is not a replica set."); }

		BsonDocument st = (await _QueryAsync("rs.status()"))[0];
		Assert.That(st["set"].AsString, Is.EqualTo(hello["setName"].AsString));
		Assert.That(st["members"].AsBsonArray.Any(m => m["stateStr"] == "PRIMARY"), Is.True);
		Assert.That(st.Contains("$clusterTime"), Is.False);

		Assert.That((await _QueryAsync("rs.conf()"))[0]["_id"].AsString, Is.EqualTo(hello["setName"].AsString));
		Assert.That((await _QueryAsync("rs.config()"))[0].Contains("members"), Is.True);
		Assert.That((await _QueryAsync("rs.hello()"))[0]["setName"], Is.EqualTo(hello["setName"]));

		BsonDocument info = (await _QueryAsync("db.getReplicationInfo()"))[0];
		Assert.That(info["configuredLogSizeMB"].ToDouble(), Is.GreaterThan(0));
		Assert.That(info["timeDiff"].ToInt64(), Is.GreaterThanOrEqualTo(0));
		Assert.That(info["tLast"].ToUniversalTime(), Is.GreaterThanOrEqualTo(info["tFirst"].ToUniversalTime()));

		BsonDocument print = (await _QueryAsync("rs.printReplicationInfo()"))[0];
		Assert.That(print["configured oplog size"].AsString, Does.EndWith(" MB"));
		Assert.That(print["log length start to end"].AsString, Does.Contain(" secs ("));

		List<BsonDocument> sec = await _QueryAsync("rs.printSecondaryReplicationInfo()");
		Assert.That(sec.Count, Is.EqualTo(st["members"].AsBsonArray.Count(m => (m["stateStr"] != "PRIMARY") && (m["stateStr"] != "ARBITER"))));

		Assert.That((await _QueryAsync("rs"))[0]["value"].AsString, Does.StartWith("rs: status()"));

		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("rs.stepDown()"));
		Assert.That(ex!.Message, Does.Contain("only read"));
	}


	/// <summary>Tests that the sharding helpers need a mongos.</summary>
	[Test]
	public async Task ShardingNeedsMongosAsync()
	{
		if((await _QueryAsync("db.hello()"))[0].GetValue("msg", "") == "isdbgrid") { Assert.Ignore("The test server is a mongos."); }

		MongoDbException? ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("sh.status()"));
		Assert.That(ex!.Message, Does.Contain("needs a connection to a mongos"));

		ex = await Assert.ThrowsAsync<MongoDbException>(async () => await _ExecuteAsync("sh.enableSharding('x')"));
		Assert.That(ex!.Message, Does.Contain("only read"));
	}
}
