# robbiblubber.org MongoDB JavaScript Extension

The robbiblubber.org MongoDB JavaScript Extension adds JavaScript as a command
language to the robbiblubber.org MongoDB Data Provider
(`Robbiblubber.Data.MongoDb`). Commands can use variables, functions, loops
and cursors as in mongosh. Scripts run in the Jint interpreter; all shell
objects and methods of the provider are available.

The library targets .NET 8 and .NET 10 and contains no platform-dependent code.

The repository can be found at https://github.com/robbiblubber/Robbiblubber.Data.MongoDb.NET.
For general information see http://robbiblubber.org/.

The robbiblubber.org MongoDB JavaScript Extension is provided under the MIT
license and may be used without restrictions under the conditions of this
license agreement.


## Enabling JavaScript

`UseJavaScript()` adds the language to a connection or to all connections of
a data source:

```csharp
using Robbiblubber.Data.MongoDb;
using Robbiblubber.Data.MongoDb.JavaScript;

await using MongoDbConnection cn = await MongoDbConnection.OpenAsync("mongodb://localhost:27017/shop");
cn.UseJavaScript();

await using MongoDbCommand cmd = cn.CreateCommand("const min = 30;\ndb.people.find({ age: { $gt: min } }).sort({ _id: 1 })");
await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
```

By default JavaScript comes after the shell language: everything the shell
language understands runs as before, everything else runs as JavaScript.
`MongoDbCommand.Language = MongoDbJavaScriptLanguage.NAME` (`javascript`)
forces JavaScript.

- `keepGlobals: true` keeps variables and functions between the commands of a
  connection, as an interactive shell does. By default every command runs in
  a new scope, so the same command with `const` can run more than once.
- `preferJavaScript: true` tries JavaScript first and leaves only what
  JavaScript cannot parse (`show dbs`, `use x`, `@parameter`) to the shell
  language. Use it together with `keepGlobals`, so that `a` finds the
  variable `a` of an earlier command.

```csharp
cn.UseJavaScript(keepGlobals: true, preferJavaScript: true);    // behaves like mongosh
```

`MongoDbJavaScriptLanguage.IsComplete(text)` tells an interactive shell
whether the input needs another line (open bracket, string or comment).


## Results

Every top-level expression that has a value returns a result, so
`db.people.find()` works as in the shell and `a; b` returns two results.
Declarations, assignments, `x++`, `void …` and expressions with the value
`undefined` (e.g. `print()`) return nothing. Inside blocks and loops,
`output(value, …)` returns results:

```csharp
cmd.CommandText = "function add(i) { return db.t.insertOne({ _id: i, sq: i * i }); }\n" +
                  "for(let i = 1; i <= 4; i++) { add(i); if(i % 2 == 0) { output(db.t.findOne({ _id: i })); } }\n" +
                  "db.t.countDocuments()";
```

Results are streamed in order: the script waits until the reader moves to the
next result. With `db.c.find(); db.c.deleteMany({})` the reader reads all
documents before they are deleted. If the reader is closed early, the script
stops at its next output.

Scripts run on their own thread; the `CancellationToken` stops them, even in
`while(true) {}`.


## Objects and cursors

All methods of the shell language work on `db`, collections, `rs`, `sh`,
`db.getMongo()` and GridFS. Cursors support `forEach` (stops on
`return false`), `map`, `toArray`, `hasNext`, `next`, `tryNext`, `itcount`,
`close`, `isExhausted`, `objsLeftInBatch` and `for … of`:

```javascript
let sum = 0;
db.people.find().forEach(p => { sum += p.age; });
sum;

db.people.find().sort({ age: 1 }).map(p => p.name.toUpperCase()).toArray();

const names = [];
for(const p of db.people.find().sort({ _id: -1 })) { names.push(p.name); }
names.join(',');
```

`session.withTransaction(fn, options)` starts a transaction, calls
`fn(session)` and commits; on an error it aborts and rethrows:

```javascript
const s = db.getMongo().startSession();
s.withTransaction(() => { db.t.insertOne({ _id: 1 }); db.t.insertOne({ _id: 2 }); });
```


## Types

Documents become JavaScript objects and arrays become arrays. Int32 and Double
values become numbers, dates become `Date` and regular expressions `RegExp`.
Int64, Decimal128, ObjectId, Binary, UUID, Timestamp and the other BSON types
become wrapper objects that keep their type, with `toString`, `valueOf`,
`toJSON`, `equals` and, depending on the type, `str`, `toHexString`,
`getTimestamp`, `toNumber`, `base64`, `hex` or `subtype`.

Back to BSON, integers in the Int32 range become Int32 and all other numbers
Double. A number read from the database keeps its BSON type as long as its
value does not change, so a Double `3.0` is written back as Double.
`ObjectId`, `ISODate`, `NumberLong`, `NumberDecimal`, `Double`, `NumberInt`
and the other BSON functions work with and without `new`.


## Globals

- `print`, `printjson` and `console.log/info/warn/error/debug` raise info
  messages (`MongoDbConnection.InfoMessage`); `output()` returns results.
- `params` contains the parameters of the command (without `@`):

  ```csharp
  cmd.CommandText = "db.people.findOne({ age: { $gte: params.min } }).name + params.suffix";
  cmd.Parameters.AddWithValue("@min", 35);
  cmd.Parameters.AddWithValue("suffix", "!");
  ```
- `use(name)` changes the database, `sleep(ms)` waits.
- `EJSON.stringify(value, { relaxed })` and `EJSON.parse(text)` convert
  Extended JSON.
- `load(path)` runs a script file in the same scope. It requires
  `Allow File Access=true` in the connection string.


## Errors

Server errors can be caught with `try`/`catch` and have `message`, `code`,
`codeName`, `errorLabels` and `errInfo`. Uncaught, the original
`MongoDbException` is thrown with line and column of the method call.
JavaScript errors become a `MongoDbException` with position and prefix
(`TypeError: …`, `ReferenceError: …`).


## Differences to mongosh

- There is no top-level `await`; it is not needed, because all calls behave
  synchronously.
- Change streams can be returned as a result, but not iterated in JavaScript.
- Cursors are closed at the end of each command, even if a variable keeps
  them (`keepGlobals`).
- `withTransaction()` makes one attempt and does not retry on
  `TransientTransactionError`.
