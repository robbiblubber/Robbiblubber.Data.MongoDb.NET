namespace Robbiblubber.Data.MongoDb.UnitTests;

using MongoDB.Bson;
using MongoDB.Driver;

using Robbiblubber.Data.MongoDb.Sql;



/// <summary>This class tests the SQL language.</summary>
[TestFixture]
[NonParallelizable]
public class SqlTests: _ServerTests
{
    //#H setup methods

    /// <summary>Enables SQL.</summary>
    [OneTimeSetUp]
    public void EnableSql()
    {
        Connection.UseSql();
    }


    /// <summary>Creates the test collection.</summary>
    /// <returns>Returns a task.</returns>
    [SetUp]
    public async Task PeopleAsync()
    {
        IMongoCollection<BsonDocument> c = Connection.Client.GetDatabase(DatabaseName).GetCollection<BsonDocument>("people");
        await c.Database.DropCollectionAsync("people");
        await c.InsertManyAsync(
        [
            new BsonDocument { { "_id", 1 }, { "name", "Ann" }, { "age", 31 }, { "country", "AT" }, { "email", "ann@x.at" },
                               { "address", new BsonDocument { { "city", "Wien" } } }, { "tags", new BsonArray { "a", "b" } } },
            new BsonDocument { { "_id", 2 }, { "name", "Bob" }, { "age", 25 }, { "country", "DE" }, { "email", BsonNull.Value },
                               { "address", new BsonDocument { { "city", "Berlin" } } }, { "tags", new BsonArray { "b" } } },
            new BsonDocument { { "_id", 3 }, { "name", "Cid" }, { "age", 40 }, { "country", "AT" },
                               { "address", new BsonDocument { { "city", "Graz" } } } },
            new BsonDocument { { "_id", 4 }, { "name", "dora" }, { "age", 52 }, { "country", "AT" }, { "email", "dora@x.at" },
                               { "address", new BsonDocument { { "city", "Wien" } } } }
        ]);
    }



    //#H private static methods

    /// <summary>Returns the names of documents.</summary>
    /// <param name="docs">Documents.</param>
    /// <returns>Returns the names.</returns>
    private static List<string> _Names(List<BsonDocument> docs)
    {
        return docs.Select(m => m["name"].AsString).ToList();
    }


    /// <summary>Asserts that a text cannot be translated and returns the error.</summary>
    /// <param name="sql">SQL text.</param>
    /// <returns>Returns the exception.</returns>
    private static MongoDbSyntaxException _Fails(string sql)
    {
        return Assert.Throws<MongoDbSyntaxException>(() => MongoDbSqlTranslator.Translate(sql))!;
    }



    //#H test methods: translation

    /// <summary>Tests that simple queries become find().</summary>
    [Test]
    public void TranslateFind()
    {
        Assert.That(MongoDbSqlTranslator.ToShell("SELECT * FROM people"), Is.EqualTo("db.people.find({})"));
        Assert.That(MongoDbSqlTranslator.ToShell("SELECT * FROM db.people"), Is.EqualTo("db.people.find({})"));
        Assert.That(MongoDbSqlTranslator.ToShell("select name, age from people where age > 30 order by name desc limit 10 offset 5"),
                    Is.EqualTo("db.people.find({ age: { $gt: 30 } }, { name: 1, age: 1, _id: 0 }).sort({ name: -1 }).skip(5).limit(10)"));
        Assert.That(MongoDbSqlTranslator.ToShell("SELECT p.name FROM people p WHERE p.address.city = 'Wien' AND p.age >= 18 AND p.age < 65"),
                    Is.EqualTo("db.people.find({ \"address.city\": \"Wien\", age: { $gte: 18, $lt: 65 } }, { name: 1, _id: 0 })"));
        Assert.That(MongoDbSqlTranslator.ToShell("SELECT * FROM \"fs.files\" WHERE _id = ObjectId('5f1d7a1e2b3c4d5e6f708192')"),
                    Is.EqualTo("db.getCollection(\"fs.files\").find({ _id: ObjectId(\"5f1d7a1e2b3c4d5e6f708192\") })"));
        Assert.That(MongoDbSqlTranslator.ToShell("SELECT * FROM other.people WHERE a = b"),
                    Is.EqualTo("db.getSiblingDB(\"other\").people.find({ $expr: { $eq: [\"$a\", \"$b\"] } })"));
    }


    /// <summary>Tests the translation of predicates.</summary>
    [Test]
    public void TranslatePredicates()
    {
        Assert.That(MongoDbSqlTranslator.ToShell("SELECT * FROM t WHERE a LIKE 'A%' OR b ILIKE '%x_y%' OR c NOT LIKE '%.z'"),
                    Is.EqualTo("db.t.find({ $or: [{ a: /^A/ }, { b: /x.y/is }, { c: { $not: /\\.z$/ } }] })"));
        Assert.That(MongoDbSqlTranslator.ToShell("SELECT * FROM t WHERE a BETWEEN 1 AND 2 AND b IS NULL AND c IS NOT MISSING AND d IN ('x', 'y') AND e NOT IN (1)"),
                    Is.EqualTo("db.t.find({ a: { $gte: 1, $lte: 2 }, b: null, c: { $exists: true }, d: { $in: [\"x\", \"y\"] }, e: { $nin: [1] } })"));
        Assert.That(MongoDbSqlTranslator.ToShell("SELECT * FROM t WHERE NOT a = 1 AND b <> 2 AND c = @p AND d >= DATE '2024-01-01' LIMIT @n"),
                    Is.EqualTo("db.t.find({ a: { $ne: 1 }, b: { $ne: 2 }, c: @p, d: { $gte: ISODate(\"2024-01-01\") } }).limit(@n)"));
    }


    /// <summary>Tests that groups, aggregates and aliases become a pipeline.</summary>
    [Test]
    public void TranslatePipeline()
    {
        Assert.That(MongoDbSqlTranslator.ToShell("SELECT country, COUNT(*), AVG(age) AS avgAge FROM people WHERE active GROUP BY country HAVING COUNT(*) > 1 ORDER BY avgAge DESC"),
                    Is.EqualTo("db.people.aggregate([\n" +
                               "    { $match: { active: true } },\n" +
                               "    { $group: { _id: { country: \"$country\" }, count: { $sum: 1 }, avgAge: { $avg: \"$age\" } } },\n" +
                               "    { $match: { count: { $gt: 1 } } },\n" +
                               "    { $project: { _id: 0, country: \"$_id.country\", count: \"$count\", avgAge: \"$avgAge\" } },\n" +
                               "    { $sort: { avgAge: -1 } }\n" +
                               "])"));
        Assert.That(MongoDbSqlTranslator.ToShell("SELECT name, age * 2 AS dbl FROM people ORDER BY age"),
                    Is.EqualTo("db.people.aggregate([\n" +
                               "    { $sort: { age: 1 } },\n" +
                               "    { $project: { _id: 0, name: \"$name\", dbl: { $multiply: [\"$age\", 2] } } }\n" +
                               "])"));
    }


    /// <summary>Tests the errors for unsupported constructs and the positions.</summary>
    [Test]
    public void TranslateErrors()
    {
        MongoDbSyntaxException ex = _Fails("SELECT a FROM t\nFULL JOIN u ON t.x = u.y");
        Assert.That(ex.Message, Does.Contain("JOIN"));
        Assert.That((ex.Line, ex.Column), Is.EqualTo((2, 1)));

        Assert.That(_Fails("SELECT a FROM (SELECT 1)").Message, Does.Contain("Subqueries"));
        Assert.That(_Fails("SELECT a FROM t WHERE b IN (SELECT c FROM u)").Message, Does.Contain("Subqueries"));
        Assert.That(_Fails("DELETE FROM t ORDER BY a").Message, Does.Contain("not supported in INSERT, UPDATE and DELETE"));
        Assert.That(_Fails("CREATE TABLE t (a int)").Message, Does.Contain("DDL"));
        Assert.That(_Fails("COMMIT").Message, Does.Contain("Transaction"));
        Assert.That(_Fails("SELECT a FROM t WHERE a = NULL").Message, Does.Contain("IS NULL"));
        Assert.That(_Fails("SELECT name, age FROM t GROUP BY name").Message, Does.Contain("'age' must appear in GROUP BY"));
        Assert.That(_Fails("SELECT a FROM t WHERE COUNT(*) > 1").Message, Does.Contain("HAVING"));
        Assert.That(_Fails("SELECT a FROM t, u").Message, Does.Contain("use JOIN"));
        Assert.That(_Fails("SELECT a FROM t UNION SELECT b FROM u").Message, Does.Contain("UNION"));

        ex = _Fails("db.people.find()");
        Assert.That((ex.Line, ex.Column), Is.EqualTo((1, 1)));
        Assert.That(MongoDbSqlTranslator.IsSql("-- comment\nselect 1"), Is.True);
        Assert.That(MongoDbSqlTranslator.IsSql("db.people.find()"), Is.False);
    }



    /// <summary>Tests the translation of INSERT, UPDATE and DELETE.</summary>
    [Test]
    public void TranslateChanges()
    {
        Assert.That(MongoDbSqlTranslator.ToShell("INSERT INTO people (_id, name, address.city, address.zip) VALUES (5, 'Eve', 'Linz', NULL)"),
                    Is.EqualTo("db.people.insertOne({ _id: 5, name: \"Eve\", address: { city: \"Linz\", zip: null } })"));
        Assert.That(MongoDbSqlTranslator.ToShell("insert into t (a, b) values (1, @b), (-2, DATE '2024-01-01')"),
                    Is.EqualTo("db.t.insertMany([{ a: 1, b: @b }, { a: -2, b: ISODate(\"2024-01-01\") }])"));
        Assert.That(MongoDbSqlTranslator.ToShell("UPDATE people p SET p.age = p.age + 1, status = 'x', n = n - 2 WHERE p.name = 'Ann'"),
                    Is.EqualTo("db.people.updateMany({ name: \"Ann\" }, { $set: { status: \"x\" }, $inc: { age: 1, n: -2 } })"));
        Assert.That(MongoDbSqlTranslator.ToShell("UPDATE people SET label = UPPER(name), age = 0"),
                    Is.EqualTo("db.people.updateMany({}, [{ $set: { label: { $toUpper: \"$name\" }, age: { $literal: 0 } } }])"));
        Assert.That(MongoDbSqlTranslator.ToShell("DELETE FROM db.people WHERE age < 18 OR age IS NULL"),
                    Is.EqualTo("db.people.deleteMany({ $or: [{ age: { $lt: 18 } }, { age: null }] })"));

        Assert.That(_Fails("INSERT INTO t VALUES (1)").Message, Does.Contain("column list"));
        Assert.That(_Fails("INSERT INTO t (a, b) VALUES (1)").Message, Does.Contain("1 values for 2 columns"));
        Assert.That(_Fails("INSERT INTO t (a, a.b) VALUES (1, 2)").Message, Does.Contain("collides"));
        Assert.That(_Fails("INSERT INTO t (a) VALUES (b + 1)").Message, Does.Contain("literals or parameters"));
        Assert.That(_Fails("INSERT INTO t (a) SELECT a FROM u").Message, Does.Contain("INSERT … SELECT"));
        Assert.That(_Fails("UPDATE t SET a = 1 FROM u").Message, Does.Contain("UPDATE … FROM"));
        Assert.That(_Fails("UPDATE t SET a = (SELECT 1)").Message, Does.Contain("Subqueries"));
        Assert.That(_Fails("DELETE FROM t WHERE a = 1 RETURNING *").Message, Does.Contain("RETURNING"));
        Assert.That(_Fails("SELECT 1 FROM t; MERGE INTO t USING u").Message, Does.Contain("not supported"));
        Assert.That(MongoDbSqlTranslator.IsSql("delete x.y"), Is.False);
        Assert.That(MongoDbSqlTranslator.IsSql("update(1)"), Is.False);
    }



    /// <summary>Tests the translation of joins.</summary>
    [Test]
    public void TranslateJoins()
    {
        Assert.That(MongoDbSqlTranslator.ToShell("SELECT p.name, o.total FROM people p JOIN orders o ON o.person = p._id WHERE p.age > 30 AND o.total > 10 ORDER BY o.total DESC"),
                    Is.EqualTo("db.people.aggregate([\n" +
                               "    { $match: { age: { $gt: 30 } } },\n" +
                               "    { $lookup: { from: \"orders\", localField: \"_id\", foreignField: \"person\", as: \"o\" } },\n" +
                               "    { $unwind: \"$o\" },\n" +
                               "    { $match: { \"o.total\": { $gt: 10 } } },\n" +
                               "    { $project: { _id: 0, name: \"$name\", total: \"$o.total\" } },\n" +
                               "    { $sort: { total: -1 } }\n" +
                               "])"));
        Assert.That(MongoDbSqlTranslator.ToShell("SELECT * FROM people LEFT JOIN orders ON orders.person = people._id AND orders.total > 10"),
                    Is.EqualTo("db.people.aggregate([\n" +
                               "    { $lookup: { from: \"orders\", let: { v0: \"$_id\" }, pipeline: [{ $match: { $expr: { $and: [{ $eq: [\"$person\", \"$$v0\"] }, { $gt: [\"$total\", 10] }] } } }], as: \"orders\" } },\n" +
                               "    { $unwind: { path: \"$orders\", preserveNullAndEmptyArrays: true } }\n" +
                               "])"));

        Assert.That(_Fails("SELECT * FROM a RIGHT JOIN b ON a.x = b.y").Message, Does.Contain("RIGHT JOIN is not supported"));
        Assert.That(_Fails("SELECT * FROM a CROSS JOIN b").Message, Does.Contain("CROSS JOIN"));
        Assert.That(_Fails("SELECT * FROM a, b").Message, Does.Contain("use JOIN"));
        Assert.That(_Fails("SELECT * FROM a JOIN b USING (x)").Message, Does.Contain("USING"));
        Assert.That(_Fails("SELECT * FROM a x JOIN b x ON x.a = x.b").Message, Does.Contain("used twice"));
        Assert.That(_Fails("SELECT * FROM a JOIN other.b ON b.x = a.y").Message, Does.Contain("same database"));
        Assert.That(_Fails("SELECT * FROM a JOIN b ON c.x = b.y JOIN c ON c.z = a.z").Message, Does.Contain("joined after"));
        Assert.That(_Fails("SELECT * FROM a JOIN b ON a.x = 1").Message, Does.Contain("field of 'b'"));
    }



    //#H test methods: execution

    /// <summary>Tests that SELECT runs as SQL and shell commands still run as shell commands.</summary>
    /// <returns>Returns a task.</returns>
    [Test]
    public async Task ExecuteAutomatic()
    {
        Assert.That(_Names(await _QueryAsync("SELECT name FROM people WHERE age > 30 ORDER BY name")), Is.EqualTo(new[] { "Ann", "Cid", "dora" }));
        Assert.That((await _QueryAsync("db.people.find({ _id: 2 })")).Count, Is.EqualTo(1));

        List<BsonDocument> r = await _QueryAsync("SELECT name FROM people WHERE _id = 1");
        Assert.That(r[0].Names, Is.EqualTo(new[] { "name" }));
    }


    /// <summary>Tests the predicates against the server, including NULL and missing fields and arrays.</summary>
    /// <returns>Returns a task.</returns>
    [Test]
    public async Task ExecutePredicates()
    {
        Assert.That(_Names(await _QueryAsync("SELECT name FROM people WHERE name LIKE 'A%' OR name LIKE '_ob' ORDER BY name")), Is.EqualTo(new[] { "Ann", "Bob" }));
        Assert.That(_Names(await _QueryAsync("SELECT name FROM people WHERE name ILIKE 'D%'")), Is.EqualTo(new[] { "dora" }));
        Assert.That(_Names(await _QueryAsync("SELECT name FROM people WHERE name LIKE 'D%'")), Is.Empty);
        Assert.That(_Names(await _QueryAsync("SELECT name FROM people WHERE age BETWEEN 25 AND 31 ORDER BY age")), Is.EqualTo(new[] { "Bob", "Ann" }));
        Assert.That(_Names(await _QueryAsync("SELECT name FROM people WHERE country IN ('DE', 'CH')")), Is.EqualTo(new[] { "Bob" }));
        Assert.That(_Names(await _QueryAsync("SELECT name FROM people WHERE email IS NULL ORDER BY name")), Is.EqualTo(new[] { "Bob", "Cid" }));
        Assert.That(_Names(await _QueryAsync("SELECT name FROM people WHERE email IS MISSING")), Is.EqualTo(new[] { "Cid" }));
        Assert.That(_Names(await _QueryAsync("SELECT name FROM people WHERE email IS NOT NULL ORDER BY name")), Is.EqualTo(new[] { "Ann", "dora" }));
        Assert.That(_Names(await _QueryAsync("SELECT name FROM people WHERE address.city = 'Wien' ORDER BY name")), Is.EqualTo(new[] { "Ann", "dora" }));
        Assert.That(_Names(await _QueryAsync("SELECT name FROM people WHERE tags = 'b' ORDER BY name")), Is.EqualTo(new[] { "Ann", "Bob" }));
        Assert.That(_Names(await _QueryAsync("SELECT name FROM people WHERE age * 2 > 70 AND NOT (name = 'dora')")), Is.EqualTo(new[] { "Cid" }));
        Assert.That(_Names(await _QueryAsync("SELECT name FROM people WHERE age > @min ORDER BY age DESC LIMIT 1", ("min", 30))), Is.EqualTo(new[] { "dora" }));
    }


    /// <summary>Tests groups, aggregates, DISTINCT and computed columns against the server.</summary>
    /// <returns>Returns a task.</returns>
    [Test]
    public async Task ExecutePipeline()
    {
        List<BsonDocument> r = await _QueryAsync("SELECT country, COUNT(*) AS n, MAX(age) AS oldest FROM people GROUP BY country HAVING COUNT(*) > 1");
        Assert.That(r.Count, Is.EqualTo(1));
        Assert.That(r[0].ToString(), Is.EqualTo(new BsonDocument { { "country", "AT" }, { "n", 3 }, { "oldest", 52 } }.ToString()));

        r = await _QueryAsync("SELECT COUNT(email), SUM(age), AVG(age) FROM people");
        Assert.That(r[0]["count_email"].ToInt32(), Is.EqualTo(2));
        Assert.That(r[0]["sum_age"].ToInt32(), Is.EqualTo(148));
        Assert.That(r[0]["avg_age"].ToDouble(), Is.EqualTo(37.0));

        r = await _QueryAsync("SELECT DISTINCT address.city FROM people ORDER BY 1");
        Assert.That(r.Select(m => m["city"].AsString), Is.EqualTo(new[] { "Berlin", "Graz", "Wien" }));

        r = await _QueryAsync("SELECT UPPER(name) AS n, age + 1 AS next FROM people ORDER BY next DESC LIMIT 2 OFFSET 1");
        Assert.That(r.Select(m => m["n"].AsString), Is.EqualTo(new[] { "CID", "ANN" }));
        Assert.That(r[0]["next"].ToInt32(), Is.EqualTo(41));
    }


    /// <summary>Tests joins against the server.</summary>
    /// <returns>Returns a task.</returns>
    [Test]
    public async Task ExecuteJoins()
    {
        await Connection.Client.GetDatabase(DatabaseName).DropCollectionAsync("orders");
        await _ExecuteAsync("INSERT INTO orders (_id, person, total) VALUES (1, 1, 20), (2, 1, 5), (3, 3, 50), (4, 9, 7)");

        List<BsonDocument> r = await _QueryAsync("SELECT p.name, o.total FROM people p JOIN orders o ON o.person = p._id ORDER BY o.total");
        Assert.That(r.Select(m => (m["name"].AsString, m["total"].ToInt32())), Is.EqualTo(new[] { ("Ann", 5), ("Ann", 20), ("Cid", 50) }));

        r = await _QueryAsync("SELECT p.name, COUNT(o._id) AS n, SUM(o.total) AS s FROM people p LEFT JOIN orders o ON o.person = p._id GROUP BY p.name ORDER BY p.name");
        Assert.That(r.Select(m => (m["name"].AsString, m["n"].ToInt32())), Is.EqualTo(new[] { ("Ann", 2), ("Bob", 0), ("Cid", 1), ("dora", 0) }));

        r = await _QueryAsync("SELECT p.name FROM people p JOIN orders o ON o.person = p._id AND o.total > p.age ORDER BY p.name");
        Assert.That(_Names(r), Is.EqualTo(new[] { "Cid" }));
    }


    /// <summary>Tests INSERT, UPDATE and DELETE against the server.</summary>
    /// <returns>Returns a task.</returns>
    [Test]
    public async Task ExecuteChanges()
    {
        Assert.That(await _ExecuteAsync("INSERT INTO people (_id, name, age, address.city) VALUES (5, 'Eve', 20, 'Linz'), (6, 'Fay', NULL, 'Graz')"), Is.EqualTo(2));
        List<BsonDocument> r = await _QueryAsync("SELECT * FROM people WHERE _id = 5");
        Assert.That(r[0]["address"]["city"].AsString, Is.EqualTo("Linz"));
        Assert.That(r[0]["age"].ToInt32(), Is.EqualTo(20));

        Assert.That(await _ExecuteAsync("UPDATE people SET age = age + 1, seen = TRUE WHERE country = 'AT'"), Is.EqualTo(3));
        Assert.That((await _QueryAsync("SELECT age FROM people WHERE _id = 1"))[0]["age"].ToInt32(), Is.EqualTo(32));
        Assert.That(await _ExecuteAsync("UPDATE people SET label = name || '/' || country, age = age * 2 WHERE _id = 2"), Is.EqualTo(1));
        r = await _QueryAsync("SELECT label, age FROM people WHERE _id = 2");
        Assert.That(r[0]["label"].AsString, Is.EqualTo("Bob/DE"));
        Assert.That(r[0]["age"].ToInt32(), Is.EqualTo(50));

        Assert.That(await _ExecuteAsync("DELETE FROM people WHERE age IS NULL OR _id = 5"), Is.EqualTo(2));
        Assert.That((await _QueryAsync("SELECT COUNT(*) AS n FROM people"))[0]["n"].ToInt32(), Is.EqualTo(4));
    }


    /// <summary>Tests that the language raises the translation as an info message.</summary>
    /// <returns>Returns a task.</returns>
    [Test]
    public async Task ExecuteRaisingTranslation()
    {
        List<string> messages = [];
        void OnMessage(object? s, MongoDbInfoMessageEventArgs e) { messages.Add(e.Message); }

        Connection.UseSql(raiseTranslation: true);
        Connection.InfoMessage += OnMessage;
        try
        {
            await using MongoDbCommand cmd = Connection.CreateCommand("SELECT name FROM people WHERE _id = 1; SELECT COUNT(*) FROM people");
            cmd.Language = MongoDbSqlLanguage.NAME;
            await using MongoDbDataReader r = await cmd.ExecuteReaderAsync();
            int results = 0;
            do
            {
                while(await r.ReadAsync()) {}
                results++;
            }
            while(await r.NextResultAsync());
            Assert.That(results, Is.EqualTo(2));
        }
        finally
        {
            Connection.InfoMessage -= OnMessage;
            Connection.UseSql();
        }
        Assert.That(messages[0], Is.EqualTo("db.people.find({ _id: 1 }, { name: 1, _id: 0 })"));
        Assert.That(messages[1], Does.StartWith("db.people.aggregate(["));
    }
}
