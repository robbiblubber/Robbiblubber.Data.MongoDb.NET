namespace Robbiblubber.Data.MongoDb.UnitTests;

using MongoDB.Bson;

using Robbiblubber.Data.MongoDb.Shell;



/// <summary>This class tests the tokenizer and the parser of the shell language. The tests run without a server.</summary>
[TestFixture]
public class ShellParserTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// private static methods                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Parses a single expression statement and returns its literal value.</summary>
	/// <param name="text">Text.</param>
	/// <returns>Returns the value.</returns>
	private static BsonValue _Literal(string text)
	{
		List<_Statement> s = _Parser._Parse(text);
		Assert.That(s, Has.Count.EqualTo(1));
		_Node n = s[0].Expression!;
		if(n is _LiteralNode l) { return l.Value; }
		Assert.Fail("Not a literal: " + n.GetType().Name);
		return BsonNull.Value;
	}


	/// <summary>Parses an object literal into a document with literal values only.</summary>
	/// <param name="node">Node.</param>
	/// <returns>Returns the document.</returns>
	private static BsonValue _Value(_Node node)
	{
		return node switch
		{
			_LiteralNode l => l.Value,
			_NegateNode g => new BsonDouble(-_Value(g.Operand).ToDouble()),
			_ObjectNode o => new BsonDocument(o.Properties.Select(m => new BsonElement(m.Key, _Value(m.Value)))),
			_ArrayNode a => new BsonArray(a.Elements.Select(_Value)),
			_ => throw new InvalidOperationException(node.GetType().Name)
		};
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: literals                                                                                           //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests integer and floating point literals.</summary>
	[Test]
	public void Numbers()
	{
		Assert.That(_Literal("42"), Is.EqualTo(new BsonInt32(42)));
		Assert.That(_Literal("10000000000"), Is.EqualTo(new BsonInt64(10000000000)));
		Assert.That(_Literal("1.5"), Is.EqualTo(new BsonDouble(1.5)));
		Assert.That(_Literal("1e3"), Is.EqualTo(new BsonDouble(1000)));
		Assert.That(_Literal("0x1F"), Is.EqualTo(new BsonInt32(31)));
		Assert.That(_Literal(".5"), Is.EqualTo(new BsonDouble(0.5)));
	}


	/// <summary>Tests string literals with escapes and both quote styles.</summary>
	[Test]
	public void Strings()
	{
		Assert.That(_Literal("'it\\'s'").AsString, Is.EqualTo("it's"));
		Assert.That(_Literal("\"a\\\\\"").AsString, Is.EqualTo("a\\"));
		Assert.That(_Literal("\"tab\\tnl\\n\\u00e4\\x41\"").AsString, Is.EqualTo("tab\tnl\näA"));
		Assert.That(_Literal("`template`").AsString, Is.EqualTo("template"));
	}


	/// <summary>Tests keyword literals.</summary>
	[Test]
	public void Keywords()
	{
		Assert.That(_Literal("true"), Is.EqualTo(BsonBoolean.True));
		Assert.That(_Literal("null"), Is.EqualTo(BsonNull.Value));
		Assert.That(_Literal("undefined"), Is.EqualTo(BsonUndefined.Value));
		Assert.That(double.IsNaN(_Literal("NaN").AsDouble), Is.True);
	}


	/// <summary>Tests regular expression literals and that a slash after a value is not a regex.</summary>
	[Test]
	public void Regex()
	{
		_Node n = _Parser._Parse("({ name: /^a[/]b\\/c/i })")[0].Expression!;
		BsonRegularExpression r = _Value(n).AsBsonDocument["name"].AsBsonRegularExpression;
		Assert.That(r.Pattern, Is.EqualTo("^a[/]b\\/c"));
		Assert.That(r.Options, Is.EqualTo("i"));

		Assert.That(() => _Parser._Parse("db.a.find() / 2"), Throws.TypeOf<MongoDbSyntaxException>());
	}


	/// <summary>Tests relaxed object literals: unquoted keys, operators, trailing commas, comments, nested arrays.</summary>
	[Test]
	public void Objects()
	{
		string text = "({ a: 1, 'b c': \"x\", $or: [ { d: -2 }, { e: [1, 2,] } ], // comment\n /* block */ f: { g: null }, })";
		BsonValue v = _Value(_Parser._Parse(text)[0].Expression!);
		Assert.That(v.ToJson(), Is.EqualTo("{ \"a\" : 1, \"b c\" : \"x\", \"$or\" : [{ \"d\" : -2.0 }, { \"e\" : [1, 2] }], \"f\" : { \"g\" : null } }"));
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods: statements                                                                                         //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests chains, member access with dots and brackets, and statement separation.</summary>
	[Test]
	public void Statements()
	{
		List<_Statement> s = _Parser._Parse("db.logs.2024.find({})\n  .sort({ a: 1 })\n  .limit(3); db[\"a.b\"].count()\nuse other\nshow collections");
		Assert.That(s, Has.Count.EqualTo(4));
		Assert.That(s[0].Text, Is.EqualTo("db.logs.2024.find({})\n  .sort({ a: 1 })\n  .limit(3)"));
		Assert.That(s[1].Line, Is.EqualTo(3));
		Assert.That(s[1].Column, Is.EqualTo(14));
		Assert.That(s[2].Kind, Is.EqualTo(_StatementKind.USE));
		Assert.That(s[2].Words, Is.EqualTo(new[] { "other" }));
		Assert.That(s[3].Kind, Is.EqualTo(_StatementKind.SHOW));
		Assert.That(s[3].Words, Is.EqualTo(new[] { "collections" }));

		_CallNode limit = (_CallNode) s[0].Expression!;
		Assert.That(((_MemberNode) limit.Callee).Name, Is.EqualTo("limit"));
	}


	/// <summary>Tests that two expressions on one line without a semicolon are an error.</summary>
	[Test]
	public void MissingSeparator()
	{
		MongoDbSyntaxException ex = Assert.Throws<MongoDbSyntaxException>(() => _Parser._Parse("db.a.find() db.b.find()"))!;
		Assert.That(ex.Line, Is.EqualTo(1));
		Assert.That(ex.Column, Is.EqualTo(13));
	}


	/// <summary>Tests the positions of syntax errors.</summary>
	[Test]
	public void ErrorPositions()
	{
		MongoDbSyntaxException ex = Assert.Throws<MongoDbSyntaxException>(() => _Parser._Parse("db.a.find({\n  a: 1\n  b: 2 })"))!;
		Assert.That(ex.Line, Is.EqualTo(3));
		Assert.That(ex.Column, Is.EqualTo(3));
		Assert.That(ex.Message, Does.Contain("Expected ',' or '}'"));

		ex = Assert.Throws<MongoDbSyntaxException>(() => _Parser._Parse("db.a.find({ a: 'x })"))!;
		Assert.That(ex.Column, Is.EqualTo(16));
	}


	/// <summary>Tests the detection of incomplete statements.</summary>
	[Test]
	public void Completeness()
	{
		Assert.That(MongoDbShellLanguage.IsComplete("db.a.find({ a: 1 })"), Is.True);
		Assert.That(MongoDbShellLanguage.IsComplete("db.a.find({ a: 1 }"), Is.False);
		Assert.That(MongoDbShellLanguage.IsComplete("db.a.find({ a: 'x"), Is.False);
		Assert.That(MongoDbShellLanguage.IsComplete("db.a.find() /* comment"), Is.False);
		Assert.That(MongoDbShellLanguage.IsComplete("db.a.find() )"), Is.True);
	}


	/// <summary>Tests parameters.</summary>
	[Test]
	public void Parameters()
	{
		_ObjectNode o = (_ObjectNode) ((_CallNode) _Parser._Parse("db.a.find({ name: @name, age: { $gt: @Age1 } })")[0].Expression!).Arguments[0];
		Assert.That(((_ParameterNode) o.Properties[0].Value).Name, Is.EqualTo("name"));
		Assert.That(() => _Parser._Parse("db.a.find(@)"), Throws.TypeOf<MongoDbSyntaxException>());
	}


	/// <summary>Tests splitting a text into statements.</summary>
	[Test]
	public void Split()
	{
		IReadOnlyList<(int Offset, int Length, int Line, int Column)> s = MongoDbShellLanguage.Split("use x;\n\ndb.a.find() // c\n;db.b.drop()");
		Assert.That(s, Has.Count.EqualTo(3));
		Assert.That(s[1], Is.EqualTo((8, 11, 3, 1)));
		Assert.That(s[2].Line, Is.EqualTo(4));
	}
}
