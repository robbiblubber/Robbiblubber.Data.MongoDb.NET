# robbiblubber.org MongoDB Data Provider

The robbiblubber.org MongoDB Data Provider is an ADO.NET provider for MongoDB.
Commands are written in the syntax of the MongoDB Shell (mongosh), so
everything that works in the shell works in a `DbCommand` as well: CRUD,
aggregation, indexes, validation, users and roles, explain, sessions and
transactions, change streams, GridFS, import, export, dump and restore. The
provider is fully asynchronous and is built on the official MongoDB C# driver.

JavaScript and SQL are available as extensions
(`Robbiblubber.Data.MongoDb.JavaScript`, `Robbiblubber.Data.MongoDb.Sql`).

The library targets .NET 8 and .NET 10 and contains no platform-dependent code.

The repository can be found at https://github.com/robbiblubber/Robbiblubber.Data.MongoDb.NET.
For general information see http://robbiblubber.org/.

The robbiblubber.org MongoDB Data Provider is provided under the MIT license
and may be used without restrictions under the conditions of this license
agreement.


## Connecting

A connection string is either a MongoDB URI or a list of key/value pairs.
`Uri=` combines a URI with other keys; explicit keys override the values in
the URI. Unknown keys throw an `ArgumentException`.

```csharp
using Robbiblubber.Data.MongoDb;

await using MongoDbConnection cn = await MongoDbConnection.OpenAsync("mongodb://localhost:27017/?replicaSet=rs0");

string cs = "Host=db1:27017,db2:27017; Replica Set=rs0; Database=shop; User=ann; Password=secret; Command Timeout=30";
await using MongoDbConnection other = new(cs);
await other.OpenAsync();

Console.WriteLine(other.ServerVersion + " " + other.ClusterType);    // e.g. "8.0.4 ReplicaSet"
other.ChangeDatabase("archive");
```

`MongoDbConnectionStringBuilder` knows the usual keys and their synonyms:
`Host`, `Port`, `Database` (default `test`), `User`, `Password`,
`Auth Source`, `Auth Mechanism`, `Replica Set`, `Direct Connection`,
`Use Srv`, `Tls`, `Tls Insecure`, `Tls Certificate File`,
`Tls Certificate Password`, `Tls CA File`, `App Name`, `Read Preference`,
`Write Concern`, `Retry Writes`, `Retry Reads`, `Connect Timeout`,
`Server Selection Timeout`, `Max Pool Size`, `Min Pool Size` and
`Compressors`. Settings of the provider itself are `Command Timeout`
(seconds per server round trip, 0 = none), `Result Shape`,
`Schema Sample Size` and `Allow File Access`.

Client certificates can be PFX/P12 or PEM files (also encrypted); a
certificate enables TLS. The CA file checks the server certificate against
your own certificate authority.

A `MongoDbDataSource` owns the `MongoClient`. Connections with the same
connection string share one client, so creating connections is cheap. The
factory can be registered with `DbProviderFactories`:

```csharp
await using MongoDbDataSource ds = new("mongodb://localhost:27017/shop");
await using MongoDbConnection cn = await ds.OpenConnectionAsync();

MongoDbFactory.Register();                             // invariant name "Robbiblubber.Data.MongoDb"
DbProviderFactory f = DbProviderFactories.GetFactory(MongoDbFactory.InvariantName);
```

Each connection has its own client session with causal consistency. The
driver objects are accessible through `Client`, `Session` and
`MongoDatabase`.


## Commands

The command text is one or more shell statements, separated by semicolons or
line breaks. Each statement returns a result:

```csharp
await using MongoDbCommand cmd = cn.CreateCommand("db.people.insertMany([{ name: 'Ann', age: 31 }, { name: 'Bob', age: 42 }])");
int n = await cmd.ExecuteNonQueryAsync();              // 2

cmd.CommandText = "db.people.countDocuments({ age: { $gt: 30 } })";
long count = (long) (await cmd.ExecuteScalarAsync())!;

cmd.CommandText = "db.orders.find({ total: { $gte: 100 } }).sort({ total: -1 }).limit(10)";
await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
```

The parser understands the shell syntax: comments, both kinds of quotes,
regular expressions, unquoted keys, trailing commas, `db.a.b` and
`db["a.b"]` for the collection `a.b`, `use`, and
`show dbs|collections|users|roles|profile|logs`. Chains may continue on the
next line. Syntax errors throw a `MongoDbSyntaxException` with line and
column.

Supported are, among others:

- **Collections**: `find`, `findOne`, `insertOne`, `insertMany`,
  `updateOne`, `updateMany`, `replaceOne`, `deleteOne`, `deleteMany`,
  `findOneAndUpdate/Replace/Delete`, `countDocuments`,
  `estimatedDocumentCount`, `distinct`, `aggregate` (also with `$out` and
  `$merge`), `bulkWrite`, `renameCollection`, `drop`, `stats`, `validate`.
- **Cursors**: `sort`, `limit`, `skip`, `projection`, `hint`, `collation`,
  `comment`, `maxTimeMS`, `batchSize`, `allowDiskUse`, `count`, `toArray`,
  `explain` and more. A chain is folded into one server call.
- **Indexes**: `createIndex`, `createIndexes`, `getIndexes`, `dropIndex`,
  `dropIndexes`, `hideIndex`, `unhideIndex`, with all index options.
- **Databases**: `createCollection` (validators, capped collections, time
  series, clustered collections), `createView`, `runCommand`, `adminCommand`,
  `getSiblingDB`, `getCollectionNames`, `stats`, `serverStatus`, `currentOp`,
  `killOp`, profiler and log functions.
- **Users and roles**: `createUser`, `updateUser`, `grantRolesToUser`,
  `changeUserPassword`, `createRole`, `grantPrivilegesToRole` and the other
  user and role methods.
- **Replica sets and sharding** (read-only): `rs.status()`, `rs.conf()`,
  `sh.status()` and others.
- **Values**: `ObjectId`, `ISODate`, `new Date`, `NumberInt`, `NumberLong`,
  `NumberDecimal`, `UUID`, `BinData`, `Timestamp`, `MinKey`, `MaxKey`,
  `DBRef` and `RegExp`.

Unknown options are rejected before anything is sent to the server
(`Unknown option 'x'`). Write results look like those of mongosh
(`acknowledged`, `insertedIds`, `matchedCount`, …); `RecordsAffected` counts
inserted, matched and deleted documents.

`CommandTimeout` applies to each server round trip. `Cancel()` and a
`CancellationToken` stop a command; the connection remains usable.


### Parameters

Parameters are written as `@name` and inserted as BSON values, never as text,
so they cannot change the statement. .NET values are converted to their BSON
types; dictionaries become documents and lists become arrays:

```csharp
await using MongoDbCommand cmd = cn.CreateCommand("db.people.find({ city: @city, age: { $in: @ages } })");
cmd.Parameters.AddWithValue("city", "Wien");
cmd.Parameters.AddWithValue("@ages", new[] { 31, 42 });

cmd.CommandText = "db.people.find(@filter)";
cmd.Parameters.AddWithValue("filter", new Dictionary<string, object> { { "name", "Bob" } });
```


## Reading results

By default the reader returns one column per top-level field (`COLUMNS`). The
columns are taken from the first documents of a result (`Schema Sample Size`,
100 by default), `_id` first; fields that appear only later are returned in
the column `$more`. Mixed types are unified (`int` and `long` become `long`,
mixed numbers `double`, everything else `object`). With `DOCUMENT` the reader
has one column `document` with the whole document.

```csharp
cmd.CommandText = "db.people.find()";
cmd.ResultShape = MongoDbResultShape.COLUMNS;

await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
while(await r.ReadAsync())
{
    string name = r.GetString(r.GetOrdinal("name"));
    BsonDocument doc = r.GetDocument();                           // the whole document
    BsonValue? id = r.GetBsonValue(0);
    Address a = r.GetFieldValue<Address>(r.GetOrdinal("address"));    // BsonSerializer

    using(MongoDbDataReader sub = r.GetData(r.GetOrdinal("address")))  // embedded document or array
    {
        while(sub.Read()) { … }
    }
}
```

`GetDataTypeName()` returns the BSON type (or `mixed`), `GetSchemaTable()`
and `GetColumnSchema()` describe the columns, and `DataTable.Load()` works.
Scalar values (counts, `getName()`, …) are returned as a row with the field
`value`. Several statements return several results (`NextResultAsync()`);
closing the reader executes the remaining statements.


## Transactions

Transactions need a replica set or a sharded cluster (`SupportsTransactions`);
on a standalone server `BeginTransaction()` throws a
`NotSupportedException`. Commands always run in the transaction of their
connection:

```csharp
await using MongoDbTransaction tx = cn.BeginTransaction();
await cn.CreateCommand("db.accounts.updateOne({ _id: 1 }, { $inc: { balance: -50 } })").ExecuteNonQueryAsync();
await cn.CreateCommand("db.accounts.updateOne({ _id: 2 }, { $inc: { balance: 50 } })").ExecuteNonQueryAsync();
await tx.CommitAsync();
```

Transactions use read concern majority (`IsolationLevel.Snapshot`: snapshot)
and write concern majority; `BeginTransaction(TransactionOptions)` takes the
options of the driver. The shell methods `db.getMongo().startSession()`,
`startTransaction()`, `commitTransaction()` and `abortTransaction()` work on
the same session, so ADO.NET and shell commands can be mixed.
`MongoDbCommand.NoTransaction` runs a command outside of an open transaction,
e.g. `createIndex`, which MongoDB rejects inside transactions.


## Batches

`MongoDbBatch` executes several commands with their own parameters in one
call. All commands are parsed first, so a syntax error executes nothing:

```csharp
await using MongoDbBatch batch = cn.CreateBatch();
batch.BatchCommands.Add("db.b.insertMany(@docs)").Parameters.AddWithValue("docs", docs);
batch.BatchCommands.Add("db.b.updateMany({ _id: { $gt: @min } }, { $set: { big: true } })").Parameters.AddWithValue("min", 1);
batch.BatchCommands.Add("db.b.find({ big: true })");

await using MongoDbDataReader r = await batch.ExecuteReaderAsync();
```

`RecordsAffected` is available per command and as a total. If a command
fails, `DbException.BatchCommand` names it.


## Change streams

`watch()` on a collection, a database or the cluster returns a stream with
fixed columns (`_id`, `operationType`, `clusterTime`, `wallTime`, `ns`,
`documentKey`, `fullDocument`, `updateDescription`, `$more`). `ReadAsync()`
waits for the next event; the stream ends with `Close()`, `Cancel()` or the
cancellation token. Streams do not use the session of the connection, so the
connection can be used while a stream is open.

```csharp
await using MongoDbCommand cmd = cn.CreateCommand("db.orders.watch([{ $match: { operationType: 'insert' } }])");
await using MongoDbDataReader r = await cmd.ExecuteReaderAsync(token);
while(await r.ReadAsync(token)) { Console.WriteLine(r.GetDocument()); }    // r.IsStream is TRUE
```


## Errors and messages

Server errors throw a `MongoDbException` with `ServerCode`, `CodeName`,
`ErrorLabels`, `IsTimeout` and `IsAuthenticationError`. `Details` contains
what the server reports in addition, e.g. the rule that failed for a
document that does not pass validation, or the single errors of a
`bulkWrite`. `Line` and `Column` point to the statement in the command text.

Info messages (e.g. `switched to db shop`) are raised by the `InfoMessage`
event of the connection.


## Schema

`GetSchema()` returns `MetaDataCollections`, `DataSourceInformation`,
`DataTypes` and `Restrictions` as well as the collections named in
`MongoDbMetaDataCollectionNames`: `Databases`, `Collections`, `Views`,
`Indexes`, `IndexColumns`, `Columns` (fields of the first documents of each
collection), `Users` and `Roles`. Without the database restriction the current
database is used.

```csharp
DataTable collections = await cn.GetSchemaAsync(MongoDbMetaDataCollectionNames.Collections);
DataTable columns = await cn.GetSchemaAsync(MongoDbMetaDataCollectionNames.Columns, ["shop", "people"]);
```


## GridFS

`MongoDbGridFS` stores files in a bucket (`fs` by default). Ids are BSON
values (ObjectId by default); revision -1 is the newest, 0 the oldest:

```csharp
MongoDbGridFS fs = new(cn);

BsonValue id = await fs.UploadAsync("report.pdf", File.OpenRead("report.pdf"), new BsonDocument("author", "ann"));
await fs.DownloadAsync("report.pdf", File.Create("copy.pdf"));
byte[] data = await fs.DownloadBytesAsync(id);
await fs.RenameAsync("report.pdf", "report-2026.pdf");
await fs.DeleteAsync(id);
```

In the shell, `db.getGridFS()` offers `find`, `list`, `get`, `put`,
`putFile`, `getFile`, `rename`, `delete` and `drop`.


## Import, export, dump and restore

`MongoDbExport` and `MongoDbImport` read and write JSON lines, JSON arrays,
CSV, TSV and BSON in the formats of mongoexport and mongoimport. JSON is
written relaxed (as mongoexport), canonical (lossless) or in shell notation.
Imports support the modes `INSERT`, `UPSERT`, `MERGE` and `DELETE`, typed CSV
columns and nested fields from dotted column names. Failures such as
duplicate ids are counted, and the import goes on unless `StopOnError` is set.

```csharp
await using(Stream s = File.Create("people.json"))
{
    long n = await new MongoDbExport(cn, "people") { Filter = BsonDocument.Parse("{ age: { $gte: 18 } }") }.ExportAsync(s);
}

await using(Stream s = File.OpenRead("people.csv"))
{
    MongoDbImportResult r = await new MongoDbImport(cn, "people") { Format = MongoDbFileFormat.CSV, Mode = MongoDbImportMode.UPSERT }
                                  .ImportAsync(s, progress);
    Console.WriteLine(r.Inserted + " inserted, " + r.Failed + " failed");
}
```

`MongoDbDump` writes a database in the format of mongodump (`.bson` and
`.metadata.json`, optionally gzipped) and restores it with collection
options, indexes, views and time series. The files can be exchanged with
mongodump and mongorestore.

```csharp
await new MongoDbDump(cn, "shop") { Gzip = true }.DumpAsync(@"c:\backup");
await new MongoDbDump(cn, "shop") { Drop = true }.RestoreAsync(@"c:\backup");
```

In the shell, the same is available as `db.coll.export(path, options)`,
`db.coll.import(path, options)`, `db.dump(dir)` and `db.restore(dir)`. Shell
commands that access local files require `Allow File Access=true` in the
connection string; the classes do not.


## Extensions

Shell methods implement `IMongoDbMethod` and are registered for a target type
(`MongoDbShellDatabase`, `MongoDbShellCollection`, a cursor, or `null` for
global functions). Methods marked with `[MongoDbMethod]` are registered by
`MongoDbMethods.Discover()`; a registration replaces an existing method with
the same name:

```csharp
using Robbiblubber.Data.MongoDb.Shell;

[MongoDbMethod(typeof(MongoDbShellCollection), "hello")]
public sealed class HelloMethod: IMongoDbMethod
{
    public ValueTask<object?> InvokeAsync(MongoDbMethodCall call, CancellationToken cancellationToken)
    {
        call.CheckArguments(1, 1);
        return ValueTask.FromResult<object?>(new BsonString("Hello " + call.GetRequiredString(0) + " from " + call.GetTarget<MongoDbShellCollection>().Name));
    }
}

MongoDbMethods.Discover(typeof(Program).Assembly);    // db.people.hello('Ann')
```

`MongoDbMethods.RegisterObject()` adds global objects such as `rs` and `sh`.

Command languages implement `IMongoDbLanguage` and are added to `Languages`
of a data source or a connection. Without `MongoDbCommand.Language`, the
first language that can parse the command text runs it; the shell language
(`shell`) comes first. `MongoDbShellLanguage.IsComplete()` and `Split()`
help editors and interactive shells.
