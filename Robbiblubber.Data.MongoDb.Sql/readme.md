# robbiblubber.org MongoDB SQL Extension

The robbiblubber.org MongoDB SQL Extension adds SQL as a command language to
the robbiblubber.org MongoDB Data Provider (`Robbiblubber.Data.MongoDb`). SQL
statements are translated into the shell language (MQL) and executed. The
translation can be shown, so it is also a handy way to learn MQL.

The supported subset is SELECT with INNER and LEFT JOIN, WHERE, GROUP BY,
HAVING, ORDER BY, LIMIT and OFFSET, and simple INSERT, UPDATE and DELETE.

The library targets .NET 8 and .NET 10 and contains no platform-dependent code.

The repository can be found at https://github.com/robbiblubber/Robbiblubber.Data.MongoDb.NET.
For general information see http://robbiblubber.org/.

The robbiblubber.org MongoDB SQL Extension is provided under the MIT license
and may be used without restrictions under the conditions of this license
agreement.


## Enabling SQL

`UseSql()` adds the language to a connection or to all connections of a data
source. Commands that start with SELECT, INSERT INTO, UPDATE or DELETE FROM
are translated and executed; all other commands run as before:

```csharp
using Robbiblubber.Data.MongoDb;
using Robbiblubber.Data.MongoDb.Sql;

await using MongoDbConnection cn = await MongoDbConnection.OpenAsync("mongodb://localhost:27017/shop");
cn.UseSql();

await using MongoDbCommand cmd = cn.CreateCommand("SELECT name, age FROM people WHERE age > @min ORDER BY name");
cmd.Parameters.AddWithValue("min", 30);
await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
```

`MongoDbCommand.Language = MongoDbSqlLanguage.NAME` (`sql`) forces SQL. With
`UseSql(raiseTranslation: true)` the translation of each statement is raised
as an info message (`MongoDbConnection.InfoMessage`).


## Translating

`MongoDbSqlTranslator` translates without executing. `Translate()` returns the
statements with their SQL text, shell text and position, `ToShell()` the shell
text, and `IsSql()` tells whether a text starts with an SQL statement:

```csharp
string mql = MongoDbSqlTranslator.ToShell("select name, age from people where age > 30 order by name desc limit 10 offset 5");
// db.people.find({ age: { $gt: 30 } }, { name: 1, age: 1, _id: 0 }).sort({ name: -1 }).skip(5).limit(10)

foreach(MongoDbSqlStatement i in MongoDbSqlTranslator.Translate(sql)) { Console.WriteLine(i.Line + ": " + i.Shell); }
```

Invalid or unsupported SQL throws a `MongoDbSyntaxException` with line and
column.


## Queries

Simple queries (fields without aliases) become `find()` with filter,
projection, `sort()`, `skip()` and `limit()`. GROUP BY, aggregates, DISTINCT,
aliases and computed columns become an aggregation pipeline:

```sql
SELECT country, COUNT(*), AVG(age) AS avgAge FROM people WHERE active
GROUP BY country HAVING COUNT(*) > 1 ORDER BY avgAge DESC
```

```javascript
db.people.aggregate([
    { $match: { active: true } },
    { $group: { _id: { country: "$country" }, count: { $sum: 1 }, avgAge: { $avg: "$age" } } },
    { $match: { count: { $gt: 1 } } },
    { $project: { _id: 0, country: "$_id.country", count: "$count", avgAge: "$avgAge" } },
    { $sort: { avgAge: -1 } }
])
```

Supported are:

- WHERE with `=`, `<>`, `<`, `<=`, `>`, `>=`, AND, OR, NOT, IN, LIKE and
  ILIKE (with ESCAPE), BETWEEN, IS [NOT] NULL and IS [NOT] MISSING. Conditions
  are written as query operators where possible
  (`{ age: { $gte: 18, $lt: 65 } }`), otherwise with `$expr`.
- GROUP BY and HAVING with COUNT, SUM, AVG, MIN and MAX, and DISTINCT.
- ORDER BY a field, an alias or a position, LIMIT and OFFSET (also
  `OFFSET … FETCH FIRST … ROWS ONLY`).
- Dotted paths for embedded documents (`address.city`), `FROM db.people`
  (current database), `FROM other.people` (database `other`) and quoted names
  (`"fs.files"`, `` `order` ``, `[order]`).
- Literals, `ObjectId('…')`, `DATE '…'`, `TIMESTAMP '…'` and `@parameter`.
- `+`, `-`, `*`, `/`, `%`, `||` and the functions UPPER, LOWER, LENGTH, TRIM,
  LTRIM, RTRIM, SUBSTRING, CONCAT, COALESCE, ABS, ROUND, FLOOR, CEIL, SQRT,
  POWER, MOD, YEAR, MONTH, DAY, HOUR, MINUTE, SECOND and NOW (with the usual
  synonyms such as UCASE, LEN, SUBSTR, IFNULL and NVL).


### Joins

`[INNER | LEFT [OUTER]] JOIN … ON …` becomes `$lookup` and `$unwind`. The
joined document is the field named by the alias (or by the collection name),
so `o.total` is a field of it; fields without alias belong to the first
collection:

```sql
SELECT p.name, o.total FROM people p JOIN orders o ON o.person = p._id
WHERE p.age > 30 AND o.total > 10 ORDER BY o.total DESC
```

```javascript
db.people.aggregate([
    { $match: { age: { $gt: 30 } } },
    { $lookup: { from: "orders", localField: "_id", foreignField: "person", as: "o" } },
    { $unwind: "$o" },
    { $match: { "o.total": { $gt: 10 } } },
    { $project: { _id: 0, name: "$name", total: "$o.total" } },
    { $sort: { total: -1 } }
])
```

An ON with one equality uses `localField`/`foreignField` (and an index on the
foreign field); other conditions become a pipeline with `$expr`. Conditions of
WHERE on the first collection run before the joins. Joined collections must be
in the same database. RIGHT, FULL and CROSS JOIN are not supported.


## Changes

```sql
INSERT INTO people (_id, name, address.city) VALUES (5, 'Eve', 'Linz')
UPDATE people SET age = age + 1, status = 'x' WHERE name = 'Ann'
DELETE FROM people WHERE age < 18 OR age IS NULL
```

- INSERT becomes `insertOne()` or `insertMany()`. The column list is required;
  dotted columns become embedded documents. Values are literals,
  `ObjectId('…')`, dates and parameters.
- UPDATE becomes `updateMany()` with `$set`, and `$inc` for `a = a + n`. If a
  value is computed from fields (`label = UPPER(name)`), an update pipeline is
  used; all values are computed from the document before the change, as in SQL.
- DELETE becomes `deleteMany()`. Without WHERE, all documents are changed or
  deleted, as in SQL.


## Semantics

The translation follows MongoDB where SQL and MongoDB differ:

- Keywords are case-insensitive; field and collection names are
  case-sensitive.
- `IS NULL` is true for NULL and for missing fields (as `{ f: null }`),
  `IS MISSING` only for missing fields. `<>`, `NOT IN` and `NOT LIKE` are
  true for missing fields. `= NULL` is rejected.
- A condition on an array field is true if one element matches
  (`tags = 'x'`).
- LIKE is case-sensitive, ILIKE is not.
- Aggregates without GROUP BY return no row (instead of `COUNT = 0`) if no
  document matches.
- A missing or NULL join field matches documents where the other field is
  missing or NULL too.
- In pipelines, dotted fields without alias are named by their last segment
  (`o.total` becomes `total`, `total_2` on conflicts); `find()` returns them as
  embedded documents.

Subqueries, UNION, CASE, CAST, window functions, DDL and transaction
statements are not supported and throw a clear error.
