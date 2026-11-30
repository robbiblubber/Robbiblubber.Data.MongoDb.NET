namespace Robbiblubber.Data.MongoDb;



/// <summary>File formats for import and export.</summary>
public enum MongoDbFileFormat: int
{
	/// <summary>One JSON document per line (like <c>mongoexport</c> without <c>--jsonArray</c>).</summary>
	JSON = 0,
	/// <summary>A JSON array of documents (<c>--jsonArray</c>).</summary>
	JSON_ARRAY = 1,
	/// <summary>Comma separated values with a header line.</summary>
	CSV = 2,
	/// <summary>Tab separated values with a header line.</summary>
	TSV = 3,
	/// <summary>BSON documents one after another (the <c>.bson</c> files of <c>mongodump</c>).</summary>
	BSON = 4
}



/// <summary>JSON notations for export.</summary>
public enum MongoDbJsonMode: int
{
	/// <summary>Relaxed Extended JSON (numbers as plain JSON numbers, dates as ISO strings), like <c>mongoexport</c>.</summary>
	RELAXED = 0,
	/// <summary>Canonical Extended JSON (all types preserved, for example <c>{ "$numberInt": "1" }</c>).</summary>
	CANONICAL = 1,
	/// <summary>Shell notation (<c>ObjectId("…")</c>, <c>ISODate("…")</c>); not valid JSON.</summary>
	SHELL = 2
}



/// <summary>Import modes, like <c>mongoimport --mode</c>.</summary>
public enum MongoDbImportMode: int
{
	/// <summary>Inserts the documents; existing ids are counted as failures.</summary>
	INSERT = 0,
	/// <summary>Replaces documents that match the upsert fields, inserts the others.</summary>
	UPSERT = 1,
	/// <summary>Sets the fields of documents that match the upsert fields, inserts the others.</summary>
	MERGE = 2,
	/// <summary>Deletes the documents that match the upsert fields.</summary>
	DELETE = 3
}
