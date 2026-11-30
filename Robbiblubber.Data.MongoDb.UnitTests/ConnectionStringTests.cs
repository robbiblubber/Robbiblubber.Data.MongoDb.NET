namespace Robbiblubber.Data.MongoDb.UnitTests;

using MongoDB.Driver;



/// <summary>This class tests the connection string builder. The tests run without a server.</summary>
[TestFixture]
public class ConnectionStringTests
{
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// test methods                                                                                                     //
	//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

	/// <summary>Tests that a URI is accepted as connection string.</summary>
	[Test]
	public void Uri()
	{
		MongoDbConnectionStringBuilder b = new("mongodb://u%40x:p%3Bw@h1:27018,h2/sales?replicaSet=rs0&authSource=admin");
		Assert.That(b.Uri, Does.StartWith("mongodb://"));
		MongoUrl u = b._ToUrlBuilder().ToMongoUrl();
		Assert.That(u.Username, Is.EqualTo("u@x"));
		Assert.That(u.Password, Is.EqualTo("p;w"));
		Assert.That(u.Servers.Select(m => m.Host + ":" + m.Port), Is.EqualTo(new[] { "h1:27018", "h2:27017" }));
		Assert.That(u.ReplicaSetName, Is.EqualTo("rs0"));
		Assert.That(b._GetInitialDatabase(), Is.EqualTo("sales"));
	}


	/// <summary>Tests key/value pairs with synonyms and that explicit keys override the URI.</summary>
	[Test]
	public void KeyValuePairs()
	{
		MongoDbConnectionStringBuilder b = new("Server=db1:1234,db2; Port=4000; User ID=admin; Pwd='a;b=c'; Initial Catalog=crm; Tls=yes; Result Shape=Document");
		Assert.That(b.Host, Is.EqualTo("db1:1234,db2"));
		Assert.That(b.User, Is.EqualTo("admin"));
		Assert.That(b.Password, Is.EqualTo("a;b=c"));
		Assert.That(b.ResultShape, Is.EqualTo(MongoDbResultShape.DOCUMENT));

		MongoUrl u = b._ToUrlBuilder().ToMongoUrl();
		Assert.That(u.Servers.Select(m => m.Host + ":" + m.Port), Is.EqualTo(new[] { "db1:1234", "db2:4000" }));
		Assert.That(u.DatabaseName, Is.EqualTo("crm"));
		Assert.That(u.UseTls, Is.True);

		b = new("Uri=mongodb://h/a?appName=x; Database=b; App Name=y");
		u = b._ToUrlBuilder().ToMongoUrl();
		Assert.That(u.DatabaseName, Is.EqualTo("b"));
		Assert.That(u.ApplicationName, Is.EqualTo("y"));
	}


	/// <summary>Tests that a password with special characters survives the URI.</summary>
	[Test]
	public void PasswordEscaping()
	{
		MongoDbConnectionStringBuilder b = new() { Host = "localhost", User = "a:b", Password = "p@ss/w:rd?&=" };
		MongoClientSettings s = b._ToClientSettings();
		Assert.That(s.Credential.Username, Is.EqualTo("a:b"));
		Assert.That(s.Credential.Evidence, Is.Not.Null);
	}


	/// <summary>Tests the defaults.</summary>
	[Test]
	public void Defaults()
	{
		MongoDbConnectionStringBuilder b = new("");
		Assert.That(b._GetInitialDatabase(), Is.EqualTo("test"));
		Assert.That(b.ResultShape, Is.EqualTo(MongoDbResultShape.COLUMNS));
		Assert.That(b.SchemaSampleSize, Is.EqualTo(100));
		Assert.That(b.CommandTimeout, Is.EqualTo(0));
		Assert.That(b._ToUrlBuilder().Server.Host + ":" + b._ToUrlBuilder().Server.Port, Is.EqualTo("localhost:27017"));
	}


	/// <summary>Tests that invalid settings throw.</summary>
	[Test]
	public void Errors()
	{
		Assert.That(() => new MongoDbConnectionStringBuilder("Hots=x"), Throws.ArgumentException);
		Assert.That(() => new MongoDbConnectionStringBuilder("Uri=http://x"), Throws.ArgumentException);
		Assert.That(() => new MongoDbConnectionStringBuilder("Port=abc").Port, Throws.ArgumentException);
		Assert.That(() => new MongoDbConnectionStringBuilder("Read Preference=sometimes")._ToUrlBuilder(), Throws.ArgumentException);
		Assert.That(() => new MongoDbConnectionStringBuilder() { SchemaSampleSize = 0 }, Throws.TypeOf<ArgumentOutOfRangeException>());
	}


	/// <summary>Tests the keys of the TLS files and that a missing certificate file throws.</summary>
	[Test]
	public void TlsFiles()
	{
		MongoDbConnectionStringBuilder b = new("TlsCertificateKeyFile=c.pem;Tls Certificate Password=p;Tls CA File=ca.pem");
		Assert.That(b.TlsCertificateFile, Is.EqualTo("c.pem"));
		Assert.That(b.TlsCertificatePassword, Is.EqualTo("p"));
		Assert.That(b.TlsCAFile, Is.EqualTo("ca.pem"));
		Assert.That(new MongoDbConnectionStringBuilder("Certificate File=c.pem").ConnectionString, Is.EqualTo(new MongoDbConnectionStringBuilder("Tls Certificate File=c.pem").ConnectionString));

		MongoDbConnectionStringBuilder missing = new("Tls Certificate File=" + Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".pem"));
		Assert.That(() => missing._ToClientSettings(), Throws.Exception);
	}


	/// <summary>Tests that keys are normalized, so that equal settings give equal connection strings.</summary>
	[Test]
	public void Normalization()
	{
		string a = new MongoDbConnectionStringBuilder("server=x;uid=u").ConnectionString;
		string b = new MongoDbConnectionStringBuilder("Host=x;User=u").ConnectionString;
		Assert.That(a, Is.EqualTo(b));
	}
}
