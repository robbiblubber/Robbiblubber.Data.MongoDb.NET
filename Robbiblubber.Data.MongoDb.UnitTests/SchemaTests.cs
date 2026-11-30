namespace Robbiblubber.Data.MongoDb.UnitTests;

using System.Data;
using System.Data.Common;



/// <summary>This class tests the schema collections of the connection.</summary>
[TestFixture]
[NonParallelizable]
public class SchemaTests: _ServerTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// setup methods                                                                                                    //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Creates the test data.</summary>
	/// <returns>Returns a task.</returns>
	[OneTimeSetUp]
	public async Task CreateDataAsync()
	{
		await _ExecuteAsync("db.people.insertMany([{ _id: 1, name: 'Anna', age: 31 }, { _id: 2, name: 'Bert', age: NumberLong(25), city: 'Graz' }, " +
							"{ _id: 3, name: 'Clara', age: 42.5, city: null }])");
		await _ExecuteAsync("db.people.createIndex({ name: 1, age: -1 }, { unique: true })");
		await _ExecuteAsync("db.people.createIndex({ city: 1 }, { sparse: true, hidden: true })");
		await _ExecuteAsync("db.createCollection('valid', { validator: { name: { $type: 'string' } }, validationAction: 'warn' })");
		await _ExecuteAsync("db.createView('names', 'people', [{ $project: { name: 1 } }])");
	}



	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests the general collections.</summary>
	[Test]
	public async Task MetaDataAsync()
	{
		DataTable t = Connection.GetSchema();
		Assert.That(t.Rows.Cast<DataRow>().Select(m => (string) m[DbMetaDataColumnNames.CollectionName]),
					Is.SupersetOf(new[] { "MetaDataCollections", "DataSourceInformation", "DataTypes", "Restrictions", "Databases", "Collections", "Views",
										  "Indexes", "IndexColumns", "Columns", "Users", "Roles" }));

		t = await Connection.GetSchemaAsync(DbMetaDataCollectionNames.DataSourceInformation);
		Assert.That(t.Rows[0][DbMetaDataColumnNames.DataSourceProductName], Is.EqualTo("MongoDB"));
		Assert.That((string) t.Rows[0][DbMetaDataColumnNames.DataSourceProductVersionNormalized], Does.Match(@"^\d\d\.\d\d\.\d{4}$"));

		t = Connection.GetSchema("datatypes");
		Assert.That(t.Select("TypeName = 'long'")[0][DbMetaDataColumnNames.DataType], Is.EqualTo("System.Int64"));

		t = Connection.GetSchema(DbMetaDataCollectionNames.Restrictions);
		Assert.That(t.Select("CollectionName = 'Indexes'").Select(m => (string) m["RestrictionName"]), Is.EqualTo(new[] { "Database", "Collection", "Name" }));

		Assert.That(() => Connection.GetSchema("Tables"), Throws.ArgumentException);
		Assert.That(() => Connection.GetSchema("Databases", ["a", "b"]), Throws.ArgumentException);
	}


	/// <summary>Tests databases, collections and views.</summary>
	[Test]
	public async Task CollectionsAsync()
	{
		DataTable t = await Connection.GetSchemaAsync("Databases", [DatabaseName]);
		Assert.That(t.Rows.Count, Is.EqualTo(1));
		Assert.That((await Connection.GetSchemaAsync("Databases")).Select("Name = 'admin'").Length, Is.EqualTo(1));

		t = await Connection.GetSchemaAsync("Collections");
		Assert.That(t.Rows.Cast<DataRow>().Select(m => (string) m["Name"]), Is.EqualTo(new[] { "names", "people", "valid" }));
		Assert.That((await Connection.GetSchemaAsync("Collections", [null, "system.views"])).Rows.Count, Is.EqualTo(1));
		DataRow valid = t.Select("Name = 'valid'")[0];
		Assert.That(valid["Database"], Is.EqualTo(DatabaseName));
		Assert.That(valid["Type"], Is.EqualTo("collection"));
		Assert.That((string) valid["Validator"], Does.Contain("$type"));
		Assert.That(valid["ValidationAction"], Is.EqualTo("warn"));
		Assert.That(valid["Uuid"], Is.TypeOf<Guid>());

		t = await Connection.GetSchemaAsync("Collections", [DatabaseName, null, "view"]);
		Assert.That(t.Rows.Cast<DataRow>().Select(m => (string) m["Name"]), Is.EqualTo(new[] { "names" }));

		t = await Connection.GetSchemaAsync("Views", [null, "names"]);
		Assert.That(t.Rows[0]["ViewOn"], Is.EqualTo("people"));
		Assert.That((string) t.Rows[0]["Pipeline"], Does.Contain("$project"));
	}


	/// <summary>Tests indexes and index columns.</summary>
	[Test]
	public async Task IndexesAsync()
	{
		DataTable t = await Connection.GetSchemaAsync("Indexes", [null, "people"]);
		Assert.That(t.Rows.Cast<DataRow>().Select(m => (string) m["Name"]), Is.EquivalentTo(new[] { "_id_", "name_1_age_-1", "city_1" }));
		DataRow u = t.Select("Name = 'name_1_age_-1'")[0];
		Assert.That(u["Unique"], Is.True);
		Assert.That(u["Type"], Is.EqualTo("regular"));
		Assert.That(t.Select("Name = 'city_1'")[0]["Hidden"], Is.True);
		Assert.That(t.Select("Name = 'city_1'")[0]["Sparse"], Is.True);

		t = await Connection.GetSchemaAsync("IndexColumns", [null, "people", "name_1_age_-1"]);
		Assert.That(t.Rows.Cast<DataRow>().Select(m => ((string) m["Column"], (int) m["Ordinal"], (bool) m["IsDescending"])),
					Is.EqualTo(new[] { ("name", 1, false), ("age", 2, true) }));
	}


	/// <summary>Tests the columns determined from sample documents.</summary>
	[Test]
	public async Task ColumnsAsync()
	{
		DataTable t = await Connection.GetSchemaAsync("Columns", [null, "people"]);
		Assert.That(t.Rows.Cast<DataRow>().Select(m => (string) m["Name"]), Is.EqualTo(new[] { "_id", "name", "age", "city" }));

		DataRow age = t.Select("Name = 'age'")[0];
		Assert.That(age["DataType"], Is.EqualTo("System.Double"));
		Assert.That(age["BsonTypes"], Is.EqualTo("double,int,long"));
		Assert.That(age["IsNullable"], Is.False);

		DataRow city = t.Select("Name = 'city'")[0];
		Assert.That(city["DataType"], Is.EqualTo("System.String"));
		Assert.That(city["Occurrences"], Is.EqualTo(2));
		Assert.That(city["SampleSize"], Is.EqualTo(3));
		Assert.That(city["IsNullable"], Is.True);
		Assert.That(t.Select("Name = '_id'")[0]["IsKey"], Is.True);

		t = await Connection.GetSchemaAsync("Columns", [null, "names"]);
		Assert.That(t.Rows.Cast<DataRow>().Select(m => (string) m["Name"]), Is.EqualTo(new[] { "_id", "name" }));
	}


	/// <summary>Tests users and roles.</summary>
	[Test]
	public async Task UsersAndRolesAsync()
	{
		await _ExecuteAsync("db.runCommand({ createUser: 'schemauser', pwd: 'secret', roles: [{ role: 'read', db: '" + DatabaseName + "' }] })");
		try
		{
			DataTable t = await Connection.GetSchemaAsync("Users");
			Assert.That(t.Rows.Count, Is.EqualTo(1));
			Assert.That(t.Rows[0]["Name"], Is.EqualTo("schemauser"));
			Assert.That(t.Rows[0]["Roles"], Is.EqualTo("read@" + DatabaseName));

			t = await Connection.GetSchemaAsync("Roles", [null, "readWrite"]);
			Assert.That(t.Rows.Count, Is.EqualTo(1));
			Assert.That(t.Rows[0]["IsBuiltin"], Is.True);
		}
		finally { await _ExecuteAsync("db.runCommand({ dropUser: 'schemauser' })"); }
	}
}
